/* Test harness: scripted mouse input and back buffer dumps.
 * Script file (VF_TEST_SCRIPT), one command per line:
 *   wait MS | move X Y | down | up | click X Y | shot FILE.bmp | fps | quit

 * The window is never shown: every route to a visible window is blocked.
 * SPDX-License-Identifier: MIT */
#ifdef VF_TEST
#define COBJMACROS
#define DIRECTINPUT_VERSION 0x0800
#include <windows.h>
#include <d3d8.h>
#include <dinput.h>
#include <stdio.h>
#include "mod.h"

static FILE *script;
static POINT cur = { 400, 300 };
static POINT seen;
static BOOL btn, btn_sent;
static DWORD wake, frames, fps_t;
static void *mouse_dev;

#define ONCE(n) do { static int c; if (c++ < 2) mod_log("call %s", n); } while (0)
/* Physical screen position, so the real conversion back is tested too. */
BOOL test_cursor(POINT *pt)
{
    if (!script || view.scale <= 0) return FALSE;
    pt->x = view.vp_x + view.vp_w / 2 + (LONG)((cur.x - 400) * view.scale);
    pt->y = view.vp_y + view.vp_h / 2 + (LONG)((cur.y - 300) * view.scale);
    ClientToScreen(game_window, pt);
    return TRUE;
}

static HRESULT (WINAPI *o_DICreate)(HINSTANCE, DWORD, REFIID, LPVOID *, LPUNKNOWN);
static HRESULT (WINAPI *o_CreateDev)(IDirectInput8W *, REFGUID, IDirectInputDevice8W **, LPUNKNOWN);

static HRESULT WINAPI h_ok(IDirectInputDevice8W *d) { (void)d; return DI_OK; }
static HRESULT WINAPI h_coop(IDirectInputDevice8W *d, HWND w, DWORD f) { (void)d; (void)w; (void)f; return DI_OK; }
static HRESULT WINAPI h_state(IDirectInputDevice8W *d, DWORD cb, LPVOID p)
{
    ONCE(d == mouse_dev ? "mouse state" : "kbd state");
    memset(p, 0, cb);
    if ((void *)d == mouse_dev && cb >= sizeof(DIMOUSESTATE))
        ((DIMOUSESTATE *)p)->rgbButtons[0] = btn ? 0x80 : 0;
    return DI_OK;
}
static HRESULT WINAPI h_data(IDirectInputDevice8W *d, DWORD cb, LPDIDEVICEOBJECTDATA o, LPDWORD n, DWORD f)
{
    DWORD cap = *n;
    ONCE(d == mouse_dev ? "mouse data" : "kbd data");
    (void)f;
    *n = 0;
    if ((void *)d == mouse_dev && o && cap && (seen.x != cur.x || seen.y != cur.y)) {
        memset(o, 0, cb);
        o->dwOfs = DIMOFS_X;
        o->dwData = cur.x != seen.x ? cur.x - seen.x : 1;
        o->dwTimeStamp = GetTickCount();
        seen = cur;
        *n = 1;
    } else if ((void *)d == mouse_dev && o && cap && btn != btn_sent) {
        memset(o, 0, cb);
        o->dwOfs = DIMOFS_BUTTON0;
        o->dwData = btn ? 0x80 : 0;
        o->dwTimeStamp = GetTickCount();
        btn_sent = btn;
        mod_log("button %d sent", btn);
        *n = 1;
    }
    return DI_OK;
}
static HRESULT WINAPI h_CreateDev(IDirectInput8W *di, REFGUID g, IDirectInputDevice8W **out, LPUNKNOWN u)
{
    HRESULT hr = o_CreateDev(di, g, out, u);
    mod_log("dinput device: %08lx", hr);
    if (SUCCEEDED(hr)) {
        IDirectInputDevice8WVtbl *v = (*out)->lpVtbl;
        if (IsEqualGUID(g, &GUID_SysMouse)) mouse_dev = *out;
        patch_ptr((void **)&v->Acquire, (void *)h_ok);
        patch_ptr((void **)&v->Poll, (void *)h_ok);
        patch_ptr((void **)&v->SetCooperativeLevel, (void *)h_coop);
        patch_ptr((void **)&v->GetDeviceState, (void *)h_state);
        patch_ptr((void **)&v->GetDeviceData, (void *)h_data);
    }
    return hr;
}
static HRESULT WINAPI h_DICreate(HINSTANCE i, DWORD v, REFIID r, LPVOID *out, LPUNKNOWN u)
{
    HRESULT hr = o_DICreate(i, v, r, out, u);
    if (SUCCEEDED(hr)) {
        void *p = patch_ptr((void **)&(*(IDirectInput8W **)out)->lpVtbl->CreateDevice, (void *)h_CreateDev);
        if (p != (void *)h_CreateDev) o_CreateDev = p;
    }
    return hr;
}

static HWND (WINAPI *o_CreateWnd)(DWORD, LPCWSTR, LPCWSTR, DWORD, int, int, int, int,
                                  HWND, HMENU, HINSTANCE, LPVOID);
static HWND WINAPI h_CreateWnd(DWORD ex, LPCWSTR c, LPCWSTR t, DWORD s, int x, int y, int w, int h,
                               HWND p, HMENU m, HINSTANCE i, LPVOID a)
{
    return o_CreateWnd(ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, c, t, s & ~WS_VISIBLE, x, y, w, h, p, m, i, a);
}
static BOOL WINAPI h_Show(HWND w, int c) { (void)w; (void)c; return FALSE; }
static int WINAPI h_MsgBox(HWND w, LPCWSTR text, LPCWSTR title, UINT t, WORD l, DWORD ms)
{
    (void)w; (void)t; (void)l; (void)ms;
    mod_log("MESSAGE BOX: %ls: %ls", title ? title : L"", text ? text : L"");
    ExitProcess(3);
}
static void jump(const char *name, void *to)
{
    BYTE *p = (BYTE *)GetProcAddress(GetModuleHandleA("user32.dll"), name);
    DWORD old;
    if (!p || !VirtualProtect(p, 5, PAGE_EXECUTE_READWRITE, &old)) ExitProcess(4);
    p[0] = 0xe9;
    *(LONG *)(p + 1) = (LONG)((BYTE *)to - p - 5);
    VirtualProtect(p, 5, old, &old);
}

/* Runs before anything else in DllMain. */
void test_guard(void)
{
    const char *p = getenv("VF_TEST_SCRIPT");
    if (p) script = fopen(p, "r");
    if (!script) ExitProcess(5);
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);
    jump("ShowWindow", (void *)h_Show);
    jump("ShowWindowAsync", (void *)h_Show);
    jump("MessageBoxTimeoutW", (void *)h_MsgBox);
    o_CreateWnd = patch_import("USER32.dll", "CreateWindowExW", (void *)h_CreateWnd);
    if (!o_CreateWnd) ExitProcess(6);
}

void test_init(void)
{
    o_DICreate = patch_import("DINPUT8.dll", "DirectInput8Create", (void *)h_DICreate);
}

static void shot(IDirect3DDevice8 *dev, const char *name)
{
    IDirect3DSurface8 *bb = NULL, *sys = NULL;
    D3DSURFACE_DESC d;
    D3DLOCKED_RECT lr;
    HRESULT hr = IDirect3DDevice8_GetBackBuffer(dev, 0, D3DBACKBUFFER_TYPE_MONO, &bb);
    if (SUCCEEDED(hr)) {
        IDirect3DSurface8_GetDesc(bb, &d);
        hr = IDirect3DDevice8_CreateImageSurface(dev, d.Width, d.Height, d.Format, &sys);
    }
    if (SUCCEEDED(hr)) hr = IDirect3DDevice8_CopyRects(dev, bb, NULL, 0, sys, NULL);
    if (SUCCEEDED(hr)) hr = IDirect3DSurface8_LockRect(sys, &lr, NULL, D3DLOCK_READONLY);
    if (SUCCEEDED(hr)) {
        BITMAPINFOHEADER bi = { sizeof bi, d.Width, -(LONG)d.Height, 1, 32, BI_RGB };
        BITMAPFILEHEADER bf = { 0x4d42, 54 + d.Width * d.Height * 4, 0, 0, 54 };
        FILE *f = fopen(name, "wb");
        if (f) {
            UINT y;
            fwrite(&bf, 14, 1, f);
            fwrite(&bi, 40, 1, f);
            for (y = 0; y < d.Height; y++) fwrite((BYTE *)lr.pBits + y * lr.Pitch, 4, d.Width, f);
            fclose(f);
        }
        IDirect3DSurface8_UnlockRect(sys);
    }
    mod_log("shot %s: %08lx", name, hr);
    if (sys) IDirect3DSurface8_Release(sys);
    if (bb) IDirect3DSurface8_Release(bb);
}

void test_frame(IDirect3DDevice8 *dev)
{
    static int release_pending, press_next;
    static POINT last;
    char line[300], arg[260];
    DWORD now = GetTickCount();
    int x, y;
    if (!fps_t) { /* a hidden window is never activated, tell the game it is */
        fps_t = now;
        PostMessageW(game_window, WM_ACTIVATEAPP, 1, 0);
        PostMessageW(game_window, WM_ACTIVATE, WA_ACTIVE, 0);
    }
    frames++;
    if (last.x != cur.x || last.y != cur.y) {
        last = cur;
        PostMessageW(game_window, WM_MOUSEMOVE, 0, MAKELPARAM(cur.x, cur.y));
    }
    if (!script || (LONG)(now - wake) < 0) return;
    if (release_pending) { release_pending = 0; btn = FALSE; wake = now + 100; return; }
    if (press_next) { press_next = 0; btn = TRUE; release_pending = 1; wake = now + 100; return; }
    if (!fgets(line, sizeof line, script)) return;
    if (sscanf(line, "wait %d", &x) == 1) wake = now + x;
    else if (sscanf(line, "move %d %d", &x, &y) == 2) { cur.x = x; cur.y = y; wake = now + 50; }
    else if (sscanf(line, "click %d %d", &x, &y) == 2) {
        if (cur.x != x || cur.y != y) { /* hover first, then press */
            cur.x = x; cur.y = y; wake = now + 150;
            press_next = 1;
            return;
        }
        btn = TRUE; release_pending = 1; wake = now + 100;
    }
    else if (!strncmp(line, "down", 4)) { btn = TRUE; wake = now + 50; }
    else if (!strncmp(line, "up", 2)) { btn = FALSE; wake = now + 50; }
    else if (sscanf(line, "shot %259[^\r\n]", arg) == 1) shot(dev, arg);
    else if (!strncmp(line, "fps", 3)) {
        mod_log("fps %.1f", frames * 1000.0 / (now - fps_t + 1));
        frames = 0; fps_t = now;
    }
    else if (!strncmp(line, "quit", 4)) ExitProcess(0);
}
#endif
