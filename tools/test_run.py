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


class Memory(C.Structure):
    _fields_ = [('cb', W.DWORD), ('faults', W.DWORD)] + [(n, C.c_size_t) for n in (
        'PeakWorkingSet', 'WorkingSet', 'a', 'b', 'c', 'd', 'Pagefile', 'PeakPagefile')]


mem = Memory(cb=C.sizeof(Memory))
memory = C.WinDLL('kernel32').K32GetProcessMemoryInfo
memory.argtypes = [W.HANDLE, C.c_void_p, W.DWORD]
end = time.time() + limit
while proc.poll() is None:
    user32.EnumWindows(check, 0)
    memory(int(proc._handle), C.byref(mem), mem.cb)
    if visible or time.time() > end:
        proc.kill()
        print('VISIBLE WINDOW, killed' if visible else 'timeout, killed')
        break
    time.sleep(0.02)
print('exit 0x%x' % (proc.wait() & 0xffffffff))
print('peak memory %d MB' % (mem.PeakPagefile >> 20))
