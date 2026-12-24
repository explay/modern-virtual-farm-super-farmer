# Modern Virtual Farm (Super Farmer)

**Virtual Farm / Super Farmer widescreen fix, high resolution and high FPS mod for Windows 10 and Windows 11.**

Modern Virtual Farm makes the 2008 farm game **Virtual Farm** (Melesta, Alawar), sold in Poland as **Super Farmer**,
run properly on current PCs: real widescreen, 1440p and 4K, your monitor's full refresh rate, smoother animation
and sharper text.

It adds a few files next to the game and lets `VirtualFarm.exe` use up to 4 GB of memory, a single setting in the
file that uninstalling puts back. No other original file is changed.

[Website](https://explay.github.io/modern-virtual-farm-super-farmer/) | [Strona po polsku](https://explay.github.io/modern-virtual-farm-super-farmer/pl.html) | [Download](https://github.com/explay/modern-virtual-farm-super-farmer/releases/latest)

![Original game compared with Modern Virtual Farm](docs/before-after.jpg)

## What it does

- **Real widescreen (16:9)**: more of the farm on both sides, nothing stretched, and the buttons moved to the new corners
- **Full monitor resolution** in a borderless window, or a normal window of any size
- **Your monitor's refresh rate**, paced evenly
- **Smoother animation**: sprite frames are blended live while the game draws
- **Cleaner pictures**: less JPEG noise and smooth outlines at twice the resolution, in the same art style (no AI). Optional: untick it in the installer to keep the original graphics
- **Sharper text and smooth scaling** instead of blocky pixels
- **Simple installer** that also uninstalls

You need your own copy of the game; nothing from it is included here. The installer makes the wide and
cleaned artwork on your PC from the files you already have. This can take a minute or more and needs about 250 MB of disk space.
To switch between the cleaned and the original graphics later, run the installer again with the box ticked or unticked.

![Close-up of the original pictures and the cleaned ones](docs/closeup.jpg)

## Supported versions

| Game | Language tested |
|---|---|
| Super Farmer (Virtual Farm) | Polish |

Other releases of Virtual Farm may work, because the mod looks for known pieces of code instead of fixed addresses.
With an unknown `VirtualFarm.exe` it leaves the game's code alone. Reports are welcome.

## Install

1. Download `ModernVirtualFarm-Setup.exe` from [Releases](https://github.com/explay/modern-virtual-farm-super-farmer/releases/latest).
2. Run it, choose the folder with `VirtualFarm.exe`, and click **Install**.
3. Start the game as usual.

If you used dgVoodoo or another Direct3D wrapper for this game, remove its `d3d8.dll` first.

The installer is not signed, so Windows SmartScreen may show a warning. The SHA-256 checksum is in the release
notes, and you can also build it yourself.

From a command line: `ModernVirtualFarm-Setup.exe /install "C:\Games\Super Farmer"`, or `/uninstall` with the same path.

## Uninstall

Run the installer again and click **Uninstall**. This also restores `VirtualFarm.exe` exactly. Saves are not touched.

## Settings

The game's own *full screen* option switches between borderless full screen and a window. The rest is in
`widescreen.ini` in the game folder:

| Setting | Default | Meaning |
|---|---|---|
| `WindowWidth`, `WindowHeight` | 1280, 720 | Window size when full screen is off |
| `FpsLimit` | -1 | -1 = monitor refresh rate, 0 = unlimited, or a number |
| `VSync` | 0 | 1 = wait for vertical sync |
| `SmoothScaling` | 1 | 0 = blocky pixels, as in the original |
| `SmoothAnimation` | 1 | 0 = original frame-by-frame animation |
| `Log` | 0 | 1 = write `widescreen.log` |

## Questions

**Does Virtual Farm / Super Farmer work on Windows 11?** Yes. This mod was made and tested on Windows 11, and it is
meant for Windows 10 too.

**How do I play Super Farmer in widescreen, 1440p or 4K?** Install the mod; it follows your desktop resolution.

**What about 16:10, ultrawide or 4:3 monitors?** The picture stays 16:9, with black bars.

**Moving characters look a little blurry?** That is the animation blending. Set `SmoothAnimation=0` to turn it off.

**Where can I get the game?** This project cannot help with that; you need your own copy.

## Reporting a problem

Set `Log=1` in `widescreen.ini`, repeat the problem, and
[open an issue](https://github.com/explay/modern-virtual-farm-super-farmer/issues/new/choose) with `widescreen.log`.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Reports from other language versions are especially welcome.

## Building

You need Windows PowerShell, .NET Framework 4.8 and [llvm-mingw](https://github.com/mstorsjo/llvm-mingw).

```powershell
.\build.ps1 -CC C:\llvm-mingw\bin\i686-w64-mingw32-gcc.exe   # dist\ModernVirtualFarm-Setup.exe
```

| File | Contents |
|---|---|
| `src/d3d8.c` | Direct3D 8 stand-in: game patches, window, projection, mouse, frame pacing |
| `src/anim.c` | smooth scaling and animation blending |
| `src/test.c` | hidden scripted test mode, never in releases |
| `installer/Program.cs` | installer, layout changes, fonts |
| `installer/Art.cs` | reads the game's pictures and makes them wider |
| `installer/Enhance.cs` | removes JPEG noise and doubles the resolution |
| `patches/layout.txt` | where buttons and panels move |

## Legal

This is an unofficial fan project, not connected with the makers or publishers of the game. The game, its names and
the artwork in the screenshots belong to their owners. The mod's own code is under the [MIT license](LICENSE).
Please do not share the generated `widescreen.pack`, because it contains artwork from the game.

## Po polsku

Dzięki temu modowi zagrasz w *Super Farmera* (*Virtual Farm*) z 2008 roku na Windows 11 na szerokim ekranie, w pełnej
rozdzielczości i z płynniejszymi animacjami.

1. Pobierz `ModernVirtualFarm-Setup.exe` z [najnowszego wydania](https://github.com/explay/modern-virtual-farm-super-farmer/releases/latest).
2. Uruchom go, wskaż folder z plikiem `VirtualFarm.exe` i kliknij **Install**.
3. Włącz grę tak jak zwykle.

Aby usunąć mod, uruchom instalator ponownie i kliknij **Uninstall**. Zapisy gry pozostają bez zmian.
