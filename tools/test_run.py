"""Run the game with a never-shown window, using a test build of d3d8.dll.

usage: test_run.py GAME_DIR SCRIPT [timeout_s]

The test DLL blocks every way of showing a window. As a second safety net this
runner kills the game if any of its windows ever becomes visible.
SPDX-License-Identifier: MIT
"""
import os
import subprocess
import sys
import time
import ctypes as C
from ctypes import wintypes as W

user32 = C.WinDLL('user32')
game, script = map(os.path.abspath, sys.argv[1:3])
limit = float(sys.argv[3]) if len(sys.argv) > 3 else 60

with open(os.path.join(game, 'd3d8.dll'), 'rb') as f:
    if b'VF_TEST_SCRIPT' not in f.read():
        sys.exit('d3d8.dll is not a test build, refusing to start')

si = subprocess.STARTUPINFO(dwFlags=subprocess.STARTF_USESHOWWINDOW, wShowWindow=0)
proc = subprocess.Popen([os.path.join(game, 'VirtualFarm.exe')], cwd=game, startupinfo=si,
                        env=dict(os.environ, VF_TEST_SCRIPT=script))
visible = []


@C.WINFUNCTYPE(W.BOOL, W.HWND, W.LPARAM)
def check(hwnd, _):
    pid = W.DWORD()
    user32.GetWindowThreadProcessId(W.HWND(hwnd), C.byref(pid))
    if pid.value == proc.pid and user32.IsWindowVisible(W.HWND(hwnd)):
        visible.append(hwnd)
    return True


end = time.time() + limit
while proc.poll() is None:
    user32.EnumWindows(check, 0)
    if visible or time.time() > end:
        proc.kill()
        print('VISIBLE WINDOW, killed' if visible else 'timeout, killed')
        break
    time.sleep(0.02)
print('exit 0x%x' % (proc.wait() & 0xffffffff))
