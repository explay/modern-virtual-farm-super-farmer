/* Sprite drawing: smooth scaling and live animation smoothing. Sprite sheets run at 8-25 frames per second. When a
 * sprite moves on to its next cell, blend the previous cell into the new one
 * over the time a cell normally lasts. Everything happens while drawing.
 *
 * SPDX-License-Identifier: MIT */
#define COBJMACROS
#include <windows.h>
#include <d3d8.h>
#include <math.h>
#include "mod.h"

#define SPRITE_FVF (D3DFVF_XYZ | D3DFVF_DIFFUSE | D3DFVF_TEX1)
struct vtx { float x, y, z; DWORD c; float u, v; };
struct vtx2 { float x, y, z; DWORD c; float u0, v0, u1, v1; };

/* ------------------------------- CPU copy of the engine's sprite vertices */

struct shadow { IDirect3DVertexBuffer8 *vb; BYTE *mem, *real; UINT size, off, len; };
static struct shadow shadows[4];
static HRESULT (WINAPI *o_CreateVB)(IDirect3DDevice8 *, UINT, DWORD, DWORD, D3DPOOL, IDirect3DVertexBuffer8 **);
static HRESULT (WINAPI *o_Lock)(IDirect3DVertexBuffer8 *, UINT, UINT, BYTE **, DWORD);
static HRESULT (WINAPI *o_Unlock)(IDirect3DVertexBuffer8 *);
static HRESULT (WINAPI *o_DIP)(IDirect3DDevice8 *, D3DPRIMITIVETYPE, UINT, UINT, UINT, UINT);
static HRESULT (WINAPI *o_TSS)(IDirect3DDevice8 *, DWORD, D3DTEXTURESTAGESTATETYPE, DWORD);

static struct shadow *find_shadow(IDirect3DVertexBuffer8 *vb)
{
    int i;
    for (i = 0; vb && i < 4; i++) if (shadows[i].vb == vb) return &shadows[i];
    return NULL;
}

static HRESULT WINAPI h_Lock(IDirect3DVertexBuffer8 *vb, UINT off, UINT len, BYTE **out, DWORD flags)
{
    HRESULT hr = o_Lock(vb, off, len, out, flags);
    struct shadow *s = find_shadow(vb);
    if (FAILED(hr) || !s || off >= s->size) return hr;
    s->real = *out;
    s->off = off;
    s->len = len && len <= s->size - off ? len : s->size - off;
    *out = s->mem + off;
    return hr;
}

static HRESULT WINAPI h_Unlock(IDirect3DVertexBuffer8 *vb)
{
    struct shadow *s = find_shadow(vb);
    if (s && s->real) { memcpy(s->real, s->mem + s->off, s->len); s->real = NULL; }
    return o_Unlock(vb);
}

static HRESULT WINAPI h_CreateVB(IDirect3DDevice8 *dev, UINT size, DWORD usage, DWORD fvf, D3DPOOL pool,
                                 IDirect3DVertexBuffer8 **out)
{
    HRESULT hr = o_CreateVB(dev, size, usage, fvf, pool, out);
    struct shadow *s;
    void *p;
    if (FAILED(hr)) return hr;
    s = find_shadow(*out); /* an address can be reused by an unrelated buffer */
    if (s) s->vb = NULL;
    if (!(usage & D3DUSAGE_DYNAMIC) || size < 4 * sizeof(struct vtx)) return hr;
    if (!s) {
        static int next;
        s = &shadows[next++ & 3];
        s->vb = NULL;
    }
    free(s->mem);
    s->real = NULL;
    s->mem = calloc(1, size);
    if (!s->mem) return hr;
    s->size = size;
    s->vb = *out;
    mod_log("sprite buffer: %u bytes, fvf %lx", size, fvf);
    p = patch_ptr((void **)&(*out)->lpVtbl->Lock, (void *)h_Lock);
    if (p != (void *)h_Lock) o_Lock = p;
    p = patch_ptr((void **)&(*out)->lpVtbl->Unlock, (void *)h_Unlock);
    if (p != (void *)h_Unlock) o_Unlock = p;
    return hr;
}

static struct shadow *bound_shadow(IDirect3DDevice8 *dev)
{
    IDirect3DVertexBuffer8 *vb = NULL;
    UINT stride = 0;
    IDirect3DDevice8_GetStreamSource(dev, 0, &vb, &stride);
    if (vb) IDirect3DVertexBuffer8_Release(vb); /* the device keeps it alive */
    return stride == sizeof(struct vtx) ? find_shadow(vb) : NULL;
}
/* --------------------------------------------------------------- tracking */

struct track {
    void *tex;
    float x, y, w, h;
    float prev[8], cur[8]; /* u,v of the four corners */
    double changed, length, seen;
};
static struct track tracks[192];

static double now_ms(void)
{
    static LARGE_INTEGER f;
    LARGE_INTEGER t;
    if (!f.QuadPart) QueryPerformanceFrequency(&f);
    QueryPerformanceCounter(&t);
    return t.QuadPart * 1000.0 / f.QuadPart;
}

/* Is this quad one cell of an animation sheet? Text, icons and buttons are not. */
static BOOL is_cell(const struct vtx *v)
{
    float du = fabsf(v[2].u - v[0].u) + fabsf(v[2].v - v[0].v), dv;
    float x0 = v[0].x, x1 = x0, y0 = v[0].y, y1 = y0, u0 = v[0].u, u1 = u0, v0 = v[0].v, v1 = v0;
    int i, cols, rows;
    if (du == 0) return FALSE;
    for (i = 1; i < 4; i++) {
        x0 = min(x0, v[i].x); x1 = max(x1, v[i].x); y0 = min(y0, v[i].y); y1 = max(y1, v[i].y);
        u0 = min(u0, v[i].u); u1 = max(u1, v[i].u); v0 = min(v0, v[i].v); v1 = max(v1, v[i].v);
    }
    if (x1 - x0 < 60 || y1 - y0 < 60) return FALSE;
    du = u1 - u0; dv = v1 - v0;
    if (du < 0.11f || dv < 0.11f || du > 0.55f || dv > 0.55f) return FALSE;
    cols = (int)(1 / du + 0.5f); rows = (int)(1 / dv + 0.5f);
    return cols * rows >= 8 && fabsf(du * cols - 1) < 0.04f && fabsf(dv * rows - 1) < 0.04f;
}

/* Returns the blend weight of the current cell, 1 when there is nothing to blend. */
static float advance(void *tex, const struct vtx *v, double now, float *prev)
{
    struct track *best = NULL, *old = &tracks[0];
    float w = fabsf(v[2].x - v[0].x), h = fabsf(v[2].y - v[0].y), bd = 0, uv[8];
    float cx = (v[0].x + v[2].x) / 2, cy = (v[0].y + v[2].y) / 2;
    double t;
    int i;
    for (i = 0; i < 4; i++) { uv[2 * i] = v[i].u; uv[2 * i + 1] = v[i].v; }
    for (i = 0; i < (int)(sizeof tracks / sizeof *tracks); i++) {
        struct track *k = &tracks[i];
        float d = fabsf(k->x - cx) + fabsf(k->y - cy);
        if (k->seen < old->seen) old = k;
        if (k->tex != tex || now - k->seen > 100 || fabsf(k->w - w) > 1 || fabsf(k->h - h) > 1) continue;
        if (d < 20 && (!best || d < bd)) { best = k; bd = d; }
    }
    if (!best) {
        best = old;
        best->tex = tex;
        best->w = w; best->h = h;
        best->length = 0;
        best->changed = now;
        memcpy(best->cur, uv, sizeof uv);
        memcpy(best->prev, uv, sizeof uv);
    } else if (memcmp(best->cur, uv, sizeof uv)) {
        double took = now - best->changed;
        /* a mirrored sprite has turned around, that is not a frame step */
        BOOL turned = (uv[4] - uv[0]) * (best->cur[4] - best->cur[0]) < 0;
        best->length = turned ? 0 : took > 150 ? 100 : took;
        best->changed = now;
        memcpy(best->prev, best->cur, sizeof uv);
        memcpy(best->cur, uv, sizeof uv);
    }
    best->x = cx; best->y = cy;
    best->seen = now;
    memcpy(prev, best->prev, sizeof uv);
    if (best->length <= 0) return 1;
    t = (now - best->changed) / best->length;
    return t < 1 ? (float)t : 1;
}

/* ---------------------------------------------------------------- drawing */

static void draw_blend(IDirect3DDevice8 *dev, const struct vtx *v, const float *prev, float weight, IDirect3DBaseTexture8 *tex,
                       IDirect3DVertexBuffer8 *vb)
{
    static const struct { DWORD stage; D3DTEXTURESTAGESTATETYPE t; DWORD v; } st[] = {
        {0, D3DTSS_COLOROP, D3DTOP_SELECTARG1}, {0, D3DTSS_COLORARG1, D3DTA_TEXTURE},
        {0, D3DTSS_ALPHAOP, D3DTOP_SELECTARG1}, {0, D3DTSS_ALPHAARG1, D3DTA_TEXTURE},
        {1, D3DTSS_COLOROP, D3DTOP_BLENDFACTORALPHA}, {1, D3DTSS_COLORARG1, D3DTA_TEXTURE}, {1, D3DTSS_COLORARG2, D3DTA_CURRENT},
        {1, D3DTSS_ALPHAOP, D3DTOP_BLENDFACTORALPHA}, {1, D3DTSS_ALPHAARG1, D3DTA_TEXTURE}, {1, D3DTSS_ALPHAARG2, D3DTA_CURRENT},
        {1, D3DTSS_TEXCOORDINDEX, 1}, {1, D3DTSS_MINFILTER, D3DTEXF_LINEAR}, {1, D3DTSS_MAGFILTER, D3DTEXF_LINEAR},
        {2, D3DTSS_COLOROP, D3DTOP_MODULATE}, {2, D3DTSS_COLORARG1, D3DTA_CURRENT}, {2, D3DTSS_COLORARG2, D3DTA_DIFFUSE},
        {2, D3DTSS_ALPHAOP, D3DTOP_MODULATE}, {2, D3DTSS_ALPHAARG1, D3DTA_CURRENT}, {2, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE},
        {3, D3DTSS_COLOROP, D3DTOP_DISABLE}, {3, D3DTSS_ALPHAOP, D3DTOP_DISABLE},
    };
    enum { N = sizeof st / sizeof *st };
    DWORD old[N], factor;
    IDirect3DBaseTexture8 *tex1 = NULL;
    struct vtx2 q[4];
    BOOL fan = v[0].x != v[2].x && v[0].y != v[2].y;
    int i;
    for (i = 0; i < 4; i++)
        q[i] = (struct vtx2){ v[i].x, v[i].y, v[i].z, v[i].c, prev[2 * i], prev[2 * i + 1], v[i].u, v[i].v };
    for (i = 0; i < N; i++) {
        IDirect3DDevice8_GetTextureStageState(dev, st[i].stage, st[i].t, &old[i]);
        o_TSS(dev, st[i].stage, st[i].t, st[i].v);
    }
    IDirect3DDevice8_GetRenderState(dev, D3DRS_TEXTUREFACTOR, &factor);
    IDirect3DDevice8_SetRenderState(dev, D3DRS_TEXTUREFACTOR, (DWORD)(weight * 255 + 0.5f) << 24);
    IDirect3DDevice8_GetTexture(dev, 1, &tex1);
    IDirect3DDevice8_SetTexture(dev, 1, tex);
    IDirect3DDevice8_SetVertexShader(dev, D3DFVF_XYZ | D3DFVF_DIFFUSE | D3DFVF_TEX2);
    IDirect3DDevice8_DrawPrimitiveUP(dev, fan ? D3DPT_TRIANGLEFAN : D3DPT_TRIANGLESTRIP, 2, q, sizeof *q);
    IDirect3DDevice8_SetVertexShader(dev, SPRITE_FVF);
    IDirect3DDevice8_SetTexture(dev, 1, tex1);
    if (tex1) IDirect3DBaseTexture8_Release(tex1);
    IDirect3DDevice8_SetRenderState(dev, D3DRS_TEXTUREFACTOR, factor);
    for (i = 0; i < N; i++) o_TSS(dev, st[i].stage, st[i].t, old[i]);
    IDirect3DDevice8_SetStreamSource(dev, 0, vb, sizeof(struct vtx)); /* DrawPrimitiveUP clears it */
}

static HRESULT WINAPI h_DIP(IDirect3DDevice8 *dev, D3DPRIMITIVETYPE type, UINT minv, UINT nv, UINT start, UINT prims)
{
    UINT quads = prims / 2, q, done = 0;
    IDirect3DBaseTexture8 *tex = NULL;
    const struct shadow *s = bound_shadow(dev);
    const struct vtx *v;
    double now = 0;
    DWORD fvf = 0, op = 0;
    if (cfg.smooth) { /* the engine asks for point sampling, made for 1:1 pixels */
        o_TSS(dev, 0, D3DTSS_MAGFILTER, D3DTEXF_LINEAR);
        o_TSS(dev, 0, D3DTSS_MINFILTER, D3DTEXF_LINEAR);
    }
    if (!cfg.smooth_anim) goto plain;
    /* only plain runs of quads: 4 vertices and 6 indices each */
    if (!s || type != D3DPT_TRIANGLELIST || prims & 1 || nv != quads * 4 || start * 4 != minv * 6
        || (minv + nv) * sizeof *v > s->size) goto plain;
    v = (const struct vtx *)s->mem + minv;
    for (q = 0; q < quads; q++) {
        float prev[8], w;
        if (!is_cell(v + q * 4)) continue;
        if (!tex) {
            IDirect3DDevice8_GetVertexShader(dev, &fvf);
            IDirect3DDevice8_GetTextureStageState(dev, 0, D3DTSS_COLOROP, &op);
            if (fvf != SPRITE_FVF || op != D3DTOP_MODULATE) break;
            IDirect3DDevice8_GetTexture(dev, 0, &tex);
            if (!tex) break;
            IDirect3DBaseTexture8_Release(tex); /* the device keeps it alive */
            now = now_ms();
        }
        w = advance(tex, v + q * 4, now, prev);
        if (w >= 1) continue;
        if (q > done) o_DIP(dev, type, minv + done * 4, (q - done) * 4, start + done * 6, (q - done) * 2);
        draw_blend(dev, v + q * 4, prev, w, tex, s->vb);
        done = q + 1;
#ifdef VF_TEST
        { static int n; if (n++ % 500 == 0) mod_log("blend %d: weight %.2f at %.0f,%.0f", n, w, v[q*4].x, v[q*4].y); }
#endif
    }
    if (!done) goto plain;
    if (done < quads) o_DIP(dev, type, minv + done * 4, (quads - done) * 4, start + done * 6, (quads - done) * 2);
    return D3D_OK;
plain:
    return o_DIP(dev, type, minv, nv, start, prims);
}

void anim_hook(IDirect3DDevice8 *dev)
{
    IDirect3DDevice8Vtbl *vt = dev->lpVtbl;
    o_TSS = vt->SetTextureStageState;
#define HOOK(field, fn, orig) do { void *p = patch_ptr((void **)&vt->field, (void *)fn); \
                                   if (p != (void *)fn) orig = p; } while (0)
    HOOK(CreateVertexBuffer, h_CreateVB, o_CreateVB);
    HOOK(DrawIndexedPrimitive, h_DIP, o_DIP);
}