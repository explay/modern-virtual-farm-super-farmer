/* Virtual Farm / Super Farmer widescreen mod - d3d8.dll proxy.
 *
 * The engine draws everything in an 800x600 logical space. We keep that space
 * untouched and widen what is visible: x runs from 400-view/2 to 400+view/2.
 * The engine is kept in its own "windowed" code path (1:1, no borders), while
 * the real back buffer, window, projection and mouse are handled here.
 *
 * SPDX-License-Identifier: MIT
 */
#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d8.h>
#include <stdio.h>
#include <stdarg.h>
#include "mod.h"

#define LOGICAL_W 800.0f
#define LOGICAL_H 600.0f
#define WIDE_W 1067.0f

/* Offset of cGraphics::m_is_full_screen from its D3DPRESENT_PARAMETERS. */
#define FULLSCREEN_FLAG_OFFSET (0x10c - 0xd8)

struct config cfg;
struct view view;
HWND game_window;
static char mod_dir[MAX_PATH];
static BOOL engine_patched;

/* ---------------------------------------------------------------- logging */

void mod_log(const char *fmt, ...)
{
    static FILE *f;
    va_list ap;
    if (!cfg.log) return;
    if (!f) {
        char p[MAX_PATH + 32];
        snprintf(p, sizeof p, "%swidescreen.log", mod_dir);
        f = fopen(p, "w");
        if (!f) { cfg.log = 0; return; }
    }
    va_start(ap, fmt);
    vfprintf(f, fmt, ap);
    va_end(ap);
    fputc('\n', f);
    fflush(f);
}

static void load_config(HMODULE self)
{
    char ini[MAX_PATH + 32], pack[MAX_PATH + 32], *slash;
    GetModuleFileNameA(self, mod_dir, sizeof mod_dir);
    slash = strrchr(mod_dir, '\\');
    if (slash) slash[1] = 0;
    snprintf(ini, sizeof ini, "%swidescreen.ini", mod_dir);
    /* The wide layout lives in the pack. Without it the original 4:3 view is right. */
    snprintf(pack, sizeof pack, "%sData\\widescreen.pack", mod_dir);
    cfg.widescreen = GetFileAttributesA(pack) != INVALID_FILE_ATTRIBUTES;
    cfg.window_w = GetPrivateProfileIntA("Display", "WindowWidth", 1280, ini);
    cfg.window_h = GetPrivateProfileIntA("Display", "WindowHeight", 720, ini);
    cfg.vsync = GetPrivateProfileIntA("Display", "VSync", 0, ini);
    cfg.fps_limit = GetPrivateProfileIntA("Display", "FpsLimit", -1, ini);
    cfg.smooth = GetPrivateProfileIntA("Display", "SmoothScaling", 1, ini);
    cfg.smooth_anim = GetPrivateProfileIntA("Display", "SmoothAnimation", 1, ini);
    cfg.log = GetPrivateProfileIntA("Debug", "Log", 0, ini);
    if (cfg.window_w < 320) cfg.window_w = 320;
    if (cfg.window_h < 240) cfg.window_h = 240;
}

/* --------------------------------------------------------------- patching */

void *patch_ptr(void **slot, void *value)
{
    DWORD old;
    void *prev = *slot;
    if (prev == value) return prev;
    if (!VirtualProtect(slot, sizeof *slot, PAGE_EXECUTE_READWRITE, &old)) return prev;
    *slot = value;
    VirtualProtect(slot, sizeof *slot, old, &old);
    return prev;
}

void *patch_import(const char *dll, const char *name, void *replacement)
{
    BYTE *base = (BYTE *)GetModuleHandleA(NULL);
    IMAGE_NT_HEADERS *nt = (IMAGE_NT_HEADERS *)(base + ((IMAGE_DOS_HEADER *)base)->e_lfanew);
    IMAGE_IMPORT_DESCRIPTOR *d = (IMAGE_IMPORT_DESCRIPTOR *)(base +
        nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT].VirtualAddress);
    for (; d->Name; d++) {
        IMAGE_THUNK_DATA *n, *a;
        if (lstrcmpiA((char *)base + d->Name, dll) || !d->OriginalFirstThunk) continue;
        n = (IMAGE_THUNK_DATA *)(base + d->OriginalFirstThunk);
        a = (IMAGE_THUNK_DATA *)(base + d->FirstThunk);
        for (; n->u1.AddressOfData; n++, a++) {
            if (IMAGE_SNAP_BY_ORDINAL(n->u1.Ordinal)) continue;
            if (!strcmp((char *)((IMAGE_IMPORT_BY_NAME *)(base + n->u1.AddressOfData))->Name, name))
                return patch_ptr((void **)&a->u1.Function, replacement);
        }
    }
    return NULL;
}

/* Reads of m_is_full_screen in the renderer and cursor code. All must take the windowed
 * path. Found by byte pattern so other builds of the engine can match too. */
struct sig { const char *name; BYTE bytes[20]; int len; BYTE fix[2]; };
static const struct sig sigs[] = {
    {"client rect", {0x8a,0x86,0x0c,0x01,0,0, 0x84,0xc0, 0x8b,0x4c,0x24}, 11, {0x32,0xc0}},
    {"projection",  {0x8a,0x86,0x0c,0x01,0,0, 0x68,0x00,0x80,0x3b,0x45}, 11, {0x32,0xc0}},
    {"overlay",     {0x8a,0x86,0x0c,0x01,0,0, 0x84,0xc0, 0x0f,0x84,0xcf,0,0,0, 0xf6}, 15, {0x32,0xc0}},
    {"borders",     {0x8a,0x86,0x0c,0x01,0,0, 0x84,0xc0, 0x74,0x39}, 10, {0x32,0xc0}},
    {"sprite 1",    {0x8a,0x86,0x0c,0x01,0,0, 0x84,0xc0, 0x75,0x29}, 10, {0x32,0xc0}},
    {"sprite 2",    {0x8a,0x86,0x0c,0x01,0,0, 0x84,0xc0, 0x74,0x6f}, 10, {0x32,0xc0}},
    {"parameters",  {0x38,0x9e,0x0c,0x01,0,0, 0x8b,0x86,0x30,0x02,0,0}, 12, {0x38,0xc0}},
    {"cursor",      {0x8a,0x91,0x0c,0x01,0,0, 0x84,0xd2, 0x5e, 0x74,0x2c}, 11, {0x32,0xd2}},
};
#define NSIGS ((int)(sizeof sigs / sizeof *sigs))

static BOOL patch_engine(void)
{
    static const BYTE nop4[4] = {0x0f,0x1f,0x40,0x00};
    BYTE *base = (BYTE *)GetModuleHandleA(NULL), *hit[NSIGS];
    IMAGE_NT_HEADERS *nt = (IMAGE_NT_HEADERS *)(base + ((IMAGE_DOS_HEADER *)base)->e_lfanew);
    IMAGE_SECTION_HEADER *text = IMAGE_FIRST_SECTION(nt);
    BYTE *start = base + text->VirtualAddress, *end = start + text->Misc.VirtualSize - 32, *p;
    int i;
    for (i = 0; i < NSIGS; i++) {
        int found = 0;
        for (p = start; p < end; p++)
            if (*p == sigs[i].bytes[0] && !memcmp(p, sigs[i].bytes, sigs[i].len)) { hit[i] = p; found++; }
        if (found != 1) {
            mod_log("signature '%s': %d matches, unsupported game version", sigs[i].name, found);
            return FALSE;
        }
    }
    for (i = 0; i < NSIGS; i++) {
        DWORD old;
        if (!VirtualProtect(hit[i], 6, PAGE_EXECUTE_READWRITE, &old)) return FALSE;
        memcpy(hit[i], sigs[i].fix, 2); /* xor r8,r8 or cmp al,al */
        memcpy(hit[i] + 2, nop4, 4);
        VirtualProtect(hit[i], 6, old, &old);
        FlushInstructionCache(GetCurrentProcess(), hit[i], 6);
        mod_log("patched '%s' at %p", sigs[i].name, (void *)hit[i]);
    }
    return TRUE;
}

/* Screens slide in and out by a hard-coded 800 units (immediates 799.0f and
 * -801.0f). Use the wide view so a parked screen never shows at the edge. */
static void patch_slides(void)
{
    const float from[2] = {799.0f, -801.0f}, to[2] = {WIDE_W, -WIDE_W - 2.0f};
    BYTE *base = (BYTE *)GetModuleHandleA(NULL), *hit[2][4], *p;
    IMAGE_NT_HEADERS *nt = (IMAGE_NT_HEADERS *)(base + ((IMAGE_DOS_HEADER *)base)->e_lfanew);
    IMAGE_SECTION_HEADER *text = IMAGE_FIRST_SECTION(nt);
    BYTE *start = base + text->VirtualAddress, *end = start + text->Misc.VirtualSize - 16;
    int n[2] = {0, 0}, i, k;
    for (p = start; p < end; p++) {
        if (p[0] != 0xc7 || p[1] != 0x85) continue; /* mov dword [ebp+disp32], imm32 */
        for (i = 0; i < 2; i++)
            if (!memcmp(p + 6, &from[i], 4)) { if (n[i] < 4) hit[i][n[i]] = p + 6; n[i]++; }
    }
    mod_log("slide distances: %d and %d matches", n[0], n[1]);
    if (n[0] != 4 || n[1] != 4) return;
    for (i = 0; i < 2; i++)
        for (k = 0; k < 4; k++) {
            DWORD old;
            if (!VirtualProtect(hit[i][k], 4, PAGE_EXECUTE_READWRITE, &old)) return;
            memcpy(hit[i][k], &to[i], 4);
            VirtualProtect(hit[i][k], 4, old, &old);
        }
}

/* ----------------------------------------------------------------- window */

static HWND (WINAPI *o_CreateWindowExW)(DWORD, LPCWSTR, LPCWSTR, DWORD, int, int, int, int,
                                        HWND, HMENU, HINSTANCE, LPVOID);
static BOOL (WINAPI *o_SetWindowPos)(HWND, HWND, int, int, int, int, UINT);
static BOOL (WINAPI *o_GetCursorPos)(LPPOINT);
static BOOL (WINAPI *o_GetWindowInfo)(HWND, PWINDOWINFO);

static void place_window(BOOL fullscreen, int *w, int *h)
{
    MONITORINFO mi = { .cbSize = sizeof mi };
    RECT r;
    DWORD style;
    GetMonitorInfoA(MonitorFromWindow(game_window, MONITOR_DEFAULTTOPRIMARY), &mi);
    if (fullscreen) {
        style = WS_POPUP;
        r = mi.rcMonitor;
    } else {
        int cw = cfg.window_w, ch = cfg.window_h;
        style = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX;
        SetRect(&r, 0, 0, cw, ch);
        AdjustWindowRect(&r, style, FALSE);
        cw = r.right - r.left;
        ch = r.bottom - r.top;
        r.left = mi.rcWork.left + (mi.rcWork.right - mi.rcWork.left - cw) / 2;
        r.top = mi.rcWork.top + (mi.rcWork.bottom - mi.rcWork.top - ch) / 2;
        if (r.top < mi.rcWork.top) r.top = mi.rcWork.top;
        r.right = r.left + cw;
        r.bottom = r.top + ch;
    }
    SetWindowLongW(game_window, GWL_STYLE, style | (GetWindowLongW(game_window, GWL_STYLE) & WS_VISIBLE));
    o_SetWindowPos(game_window, HWND_NOTOPMOST, r.left, r.top, r.right - r.left, r.bottom - r.top,
                   SWP_FRAMECHANGED | SWP_NOACTIVATE);
    GetClientRect(game_window, &r);
    *w = r.right > 0 ? r.right : cfg.window_w;
    *h = r.bottom > 0 ? r.bottom : cfg.window_h;
}

static HWND WINAPI h_CreateWindowExW(DWORD ex, LPCWSTR cls, LPCWSTR title, DWORD style, int x, int y,
                                     int w, int h, HWND parent, HMENU menu, HINSTANCE inst, LPVOID arg)
{
    HWND wnd = o_CreateWindowExW(ex, cls, title, style, x, y, w, h, parent, menu, inst, arg);
    if (!game_window && !parent) game_window = wnd;
    return wnd;
}

static BOOL WINAPI h_SetWindowPos(HWND wnd, HWND after, int x, int y, int w, int h, UINT flags)
{
    if (wnd == game_window) return TRUE; /* place_window() owns the geometry */
    return o_SetWindowPos(wnd, after, x, y, w, h, flags);
}

/* The engine computes cursor - client origin. Report a client area at 0,0 and
 * hand it the cursor already converted to logical coordinates. */
static BOOL WINAPI h_GetWindowInfo(HWND wnd, PWINDOWINFO wi)
{
    BOOL ok = o_GetWindowInfo(wnd, wi);
    if (ok && wnd == game_window) {
        SetRect(&wi->rcClient, 0, 0, (int)LOGICAL_W, (int)LOGICAL_H);
        wi->rcWindow = wi->rcClient;
    }
    return ok;
}

static BOOL WINAPI h_GetCursorPos(LPPOINT pt)
{
#ifdef VF_TEST
    if (!test_cursor(pt))
#endif
    if (!o_GetCursorPos(pt)) return FALSE;
    if (view.scale > 0) {
        float x, y;
        ScreenToClient(game_window, pt);
        x = (pt->x - view.vp_x - view.vp_w * 0.5f) / view.scale + LOGICAL_W * 0.5f;
        y = (pt->y - view.vp_y - view.vp_h * 0.5f) / view.scale + LOGICAL_H * 0.5f;
        pt->x = (LONG)(x < 0 ? x - 0.5f : x + 0.5f);
        pt->y = (LONG)(y < 0 ? y - 0.5f : y + 0.5f);
    }
    return TRUE;
}

/* --------------------------------------------------------------- Direct3D */

typedef HRESULT (WINAPI *CreateDevice_t)(IDirect3D8 *, UINT, D3DDEVTYPE, HWND, DWORD,
                                         D3DPRESENT_PARAMETERS *, IDirect3DDevice8 **);
typedef HRESULT (WINAPI *Reset_t)(IDirect3DDevice8 *, D3DPRESENT_PARAMETERS *);
typedef HRESULT (WINAPI *Present_t)(IDirect3DDevice8 *, const RECT *, const RECT *, HWND, const RGNDATA *);
typedef HRESULT (WINAPI *SetTransform_t)(IDirect3DDevice8 *, D3DTRANSFORMSTATETYPE, const D3DMATRIX *);
typedef HRESULT (WINAPI *SetViewport_t)(IDirect3DDevice8 *, const D3DVIEWPORT8 *);
static CreateDevice_t o_CreateDevice;
static Reset_t o_Reset;
static Present_t o_Present;
static SetTransform_t o_SetTransform;
static SetViewport_t o_SetViewport;

static int refresh_rate = 60;

static void compute_view(int w, int h)
{
    /* The HUD sits at the edges of the wide view, so never show less than that. */
    float lw = cfg.widescreen ? LOGICAL_H * 16.0f / 9.0f : LOGICAL_W;
    view.bb_w = w;
    view.bb_h = h;
    view.scale = h / LOGICAL_H;
    if (lw * view.scale > w) view.scale = w / lw;
    view.logical_w = lw;
    view.vp_w = (int)(lw * view.scale + 0.5f);
    view.vp_h = (int)(LOGICAL_H * view.scale + 0.5f);
    if (view.vp_w > w) view.vp_w = w;
    if (view.vp_h > h) view.vp_h = h;
    view.vp_x = (w - view.vp_w) / 2;
    view.vp_y = (h - view.vp_h) / 2;
    mod_log("back buffer %dx%d, viewport %d,%d %dx%d, logical width %.1f",
            w, h, view.vp_x, view.vp_y, view.vp_w, view.vp_h, lw);
}

static void apply_viewport(IDirect3DDevice8 *dev)
{
    D3DVIEWPORT8 v = { view.vp_x, view.vp_y, view.vp_w, view.vp_h, 0.0f, 1.0f };
    o_SetViewport(dev, &v);
}

static void adjust_params(IDirect3D8 *d3d, D3DPRESENT_PARAMETERS *pp)
{
    BOOL fullscreen = *((BYTE *)pp + FULLSCREEN_FLAG_OFFSET) != 0;
    D3DDISPLAYMODE mode;
    int w, h;
    place_window(fullscreen, &w, &h);
    if (SUCCEEDED(IDirect3D8_GetAdapterDisplayMode(d3d, D3DADAPTER_DEFAULT, &mode)))
        pp->BackBufferFormat = mode.Format;
    {
        MONITORINFOEXA mi = { .cbSize = sizeof mi };
        DEVMODEA dm = { .dmSize = sizeof dm };
        GetMonitorInfoA(MonitorFromWindow(game_window, MONITOR_DEFAULTTOPRIMARY), (MONITORINFO *)&mi);
        if (EnumDisplaySettingsA(mi.szDevice, ENUM_CURRENT_SETTINGS, &dm) && dm.dmDisplayFrequency > 1)
            refresh_rate = dm.dmDisplayFrequency;
        mod_log("refresh rate %d", refresh_rate);
    }
    pp->BackBufferWidth = w;
    pp->BackBufferHeight = h;
    pp->BackBufferCount = 1;
    pp->Windowed = TRUE;
    pp->SwapEffect = cfg.vsync ? D3DSWAPEFFECT_COPY_VSYNC : D3DSWAPEFFECT_COPY;
    pp->FullScreen_RefreshRateInHz = 0;
    pp->FullScreen_PresentationInterval = 0;
    compute_view(w, h);
}

static void install_hooks(IDirect3DDevice8 *dev);

static HRESULT WINAPI h_Reset(IDirect3DDevice8 *dev, D3DPRESENT_PARAMETERS *pp)
{
    D3DPRESENT_PARAMETERS mine;
    IDirect3D8 *d3d;
    HRESULT hr;
    if (FAILED(IDirect3DDevice8_GetDirect3D(dev, &d3d))) return o_Reset(dev, pp);
    adjust_params(d3d, pp);
    IDirect3D8_Release(d3d);
    mine = *pp;
    hr = o_Reset(dev, &mine);
    mod_log("Reset: %08lx", hr);
    if (SUCCEEDED(hr)) {
        install_hooks(dev);
        apply_viewport(dev);
    }
    return hr;
}

/* The engine's own limiter is only a Sleep(1), so it runs at 500+ FPS. */
static void limit_fps(void)
{
    static HANDLE timer;
    static LARGE_INTEGER freq, next;
    LARGE_INTEGER now;
    LONGLONG step, wait;
    int fps = cfg.fps_limit < 0 ? refresh_rate : cfg.fps_limit;
    if (fps <= 0) return;
    if (!freq.QuadPart) {
        QueryPerformanceFrequency(&freq);
        timer = CreateWaitableTimerExW(NULL, NULL, 2 /* high resolution */, TIMER_ALL_ACCESS);
        if (!timer) timer = CreateWaitableTimerW(NULL, TRUE, NULL);
    }
    step = freq.QuadPart / fps;
    QueryPerformanceCounter(&now);
    if (now.QuadPart - next.QuadPart > step * 4) next = now; /* fell behind, resync */
    wait = next.QuadPart - now.QuadPart;
    if (wait > 0) {
        LARGE_INTEGER due;
        due.QuadPart = -(wait * 10000000 / freq.QuadPart);
        if (timer && SetWaitableTimer(timer, &due, 0, NULL, NULL, FALSE)) WaitForSingleObject(timer, 100);
    }
    next.QuadPart += step;
}

static HRESULT WINAPI h_Present(IDirect3DDevice8 *dev, const RECT *s, const RECT *d, HWND w, const RGNDATA *r)
{
    if (view.vp_w != view.bb_w || view.vp_h != view.bb_h) {
        D3DVIEWPORT8 full = { 0, 0, view.bb_w, view.bb_h, 0.0f, 1.0f };
        D3DRECT bars[2];
        if (view.vp_x) {
            bars[0] = (D3DRECT){ 0, 0, view.vp_x, view.bb_h };
            bars[1] = (D3DRECT){ view.vp_x + view.vp_w, 0, view.bb_w, view.bb_h };
        } else {
            bars[0] = (D3DRECT){ 0, 0, view.bb_w, view.vp_y };
            bars[1] = (D3DRECT){ 0, view.vp_y + view.vp_h, view.bb_w, view.bb_h };
        }
        o_SetViewport(dev, &full);
        IDirect3DDevice8_Clear(dev, 2, bars, D3DCLEAR_TARGET, 0, 1.0f, 0);
        apply_viewport(dev);
    }
#ifdef VF_TEST
    test_frame(dev);
#endif
    limit_fps();
    return o_Present(dev, s, d, w, r);
}

static HRESULT WINAPI h_SetTransform(IDirect3DDevice8 *dev, D3DTRANSFORMSTATETYPE t, const D3DMATRIX *m)
{
    /* Orthographic projection: rescale x around the screen centre and undo the
     * engine's half-pixel offset, which is only right at 1:1 scale. */
    if (t == D3DTS_PROJECTION && m && m->_44 == 1.0f && m->_34 == 0.0f && view.scale > 0) {
        D3DMATRIX n = *m;
        float k = LOGICAL_W / view.logical_w;
        n._11 *= k; n._21 *= k; n._31 *= k; n._41 *= k;
        n._41 += (view.scale - 1.0f) / view.vp_w;
        n._42 -= (view.scale - 1.0f) / view.vp_h;
        return o_SetTransform(dev, t, &n);
    }
    return o_SetTransform(dev, t, m);
}

static HRESULT WINAPI h_SetViewport(IDirect3DDevice8 *dev, const D3DVIEWPORT8 *v)
{
    (void)v; /* the engine only ever asks for the full logical screen */
    apply_viewport(dev);
    return D3D_OK;
}

/* The runtime rebuilds the device's method table on Reset, so this runs again then. */
static void install_hooks(IDirect3DDevice8 *dev)
{
    IDirect3DDevice8Vtbl *vt = dev->lpVtbl;
#define HOOK(field, fn, orig) do { void *p = patch_ptr((void **)&vt->field, (void *)fn); \
                                   if (p != (void *)fn) orig = p; } while (0)
    HOOK(Reset, h_Reset, o_Reset);
    HOOK(Present, h_Present, o_Present);
    HOOK(SetTransform, h_SetTransform, o_SetTransform);
    HOOK(SetViewport, h_SetViewport, o_SetViewport);
    if (cfg.smooth || cfg.smooth_anim) anim_hook(dev);
}
static HRESULT WINAPI h_CreateDevice(IDirect3D8 *d3d, UINT adapter, D3DDEVTYPE type, HWND focus,
                                     DWORD flags, D3DPRESENT_PARAMETERS *pp, IDirect3DDevice8 **out)
{
    D3DPRESENT_PARAMETERS mine;
    HRESULT hr;
    if (!game_window) game_window = focus;
    adjust_params(d3d, pp);
    mine = *pp;
    hr = o_CreateDevice(d3d, adapter, type, focus, flags, &mine, out);
    mod_log("CreateDevice: %08lx", hr);
    if (FAILED(hr)) return hr;
    install_hooks(*out);
    apply_viewport(*out);
    return hr;
}

IDirect3D8 *WINAPI Direct3DCreate8(UINT sdk)
{
    static IDirect3D8 *(WINAPI *real)(UINT);
    IDirect3D8 *d3d;
    if (!real) {
        char p[MAX_PATH + 16];
        UINT n = GetSystemDirectoryA(p, MAX_PATH);
        lstrcpyA(p + n, "\\d3d8.dll");
        real = (void *)GetProcAddress(LoadLibraryA(p), "Direct3DCreate8");
        if (!real) return NULL;
    }
    d3d = real(sdk);
    if (d3d && engine_patched) {
        void *p = patch_ptr((void **)&d3d->lpVtbl->CreateDevice, (void *)h_CreateDevice);
        if (p != (void *)h_CreateDevice) o_CreateDevice = p;
    }
    return d3d;
}

BOOL WINAPI DllMain(HINSTANCE self, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason != DLL_PROCESS_ATTACH) return TRUE;
    DisableThreadLibraryCalls(self);
    load_config(self);
#ifdef VF_TEST
    test_guard();
#endif
    /* Unknown executable: act as a plain pass-through instead of guessing. */
    engine_patched = patch_engine();
    if (!engine_patched) return TRUE;
    {
        BOOL (WINAPI *ctx)(HANDLE) = (void *)GetProcAddress(GetModuleHandleA("user32.dll"),
                                                          "SetProcessDpiAwarenessContext");
        if (!ctx || !ctx((HANDLE)-4)) SetProcessDPIAware();
    }
    o_CreateWindowExW = patch_import("USER32.dll", "CreateWindowExW", (void *)h_CreateWindowExW);
    o_SetWindowPos = patch_import("USER32.dll", "SetWindowPos", (void *)h_SetWindowPos);
    o_GetCursorPos = patch_import("USER32.dll", "GetCursorPos", (void *)h_GetCursorPos);
    o_GetWindowInfo = patch_import("USER32.dll", "GetWindowInfo", (void *)h_GetWindowInfo);
    if (cfg.widescreen) patch_slides();
#ifdef VF_TEST
    test_init();
#endif
    return TRUE;
}
