/* SPDX-License-Identifier: MIT */
#ifndef MOD_H
#define MOD_H
#include <windows.h>
#include <d3d8.h>

struct config { int widescreen, window_w, window_h, vsync, fps_limit, smooth, smooth_anim, log; };
struct view {
    int bb_w, bb_h;                 /* back buffer */
    int vp_x, vp_y, vp_w, vp_h;     /* visible game area inside it */
    float scale, logical_w;         /* pixels per logical unit, visible width */
};
extern struct config cfg;
extern struct view view;
extern HWND game_window;

void mod_log(const char *fmt, ...);
void *patch_ptr(void **slot, void *value);
void *patch_import(const char *dll, const char *name, void *replacement);

void anim_hook(IDirect3DDevice8 *dev);

#ifdef VF_TEST /* automated testing with a hidden window, never in releases */
void test_guard(void);
void test_init(void);
BOOL test_cursor(POINT *pt);
void test_frame(IDirect3DDevice8 *dev);
#endif
#endif
