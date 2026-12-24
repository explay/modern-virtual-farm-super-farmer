# Virtual Farm Widescreen

Unofficial widescreen and modern Windows mod for **Virtual Farm** (2008), also sold as **Super Farmer**.

- **True 16:9 view.** The farm, buildings, market, menus and title screen extend further left and right. The picture is not stretched or cropped, and the HUD moves to the new corners.
- **Borderless full screen** at your desktop resolution, or a window of any size.
- **High frame rate**, matched to your monitor by default.
- **Smoother animation.** Sprite frames are blended live while the game draws.
- **Smooth scaling and larger font textures** for high resolutions.
- **Original files stay untouched.** Uninstalling removes only what the mod added.

You need your own copy of the game. This repository contains no game files: the installer builds the wide artwork on your PC from the files you already have.

## Install

1. Download `VirtualFarmWidescreen-Setup.exe` from Releases.
2. Run it, choose the folder that contains `VirtualFarm.exe`, and click **Install**.
3. Start the game as usual.

To remove the mod, run the installer again and click **Uninstall**. Saves are never touched.

The installer is not code-signed, so Windows SmartScreen may warn about it. Each release lists its SHA-256 checksum, and you can build it yourself (see below).

From a command line: `VirtualFarmWidescreen-Setup.exe /install "C:\Path\To\Game"`, or `/uninstall` with the same path.

## Settings

Edit `widescreen.ini` in the game folder.

| Setting | Default | Meaning |
| --- | --- | --- |
| `WindowWidth`, `WindowHeight` | 1280, 720 | Window size when full screen is off in the game options |
| `FpsLimit` | -1 | -1 = monitor refresh rate, 0 = unlimited, or a number |
| `VSync` | 0 | 1 = wait for vertical sync |
| `SmoothScaling` | 1 | 0 = the game's own texture filter |
| `SmoothAnimation` | 1 | 0 = original frame-by-frame animation |
| `Log` | 0 | 1 = write `widescreen.log` for bug reports |

## Compatibility

- Tested on Windows 11 with the Polish release (*Super Farmer*). Other releases may work, because the mod looks for known code patterns instead of fixed addresses. With an unknown `VirtualFarm.exe` the mod leaves the game's code alone.
- The view is 16:9. Wider and narrower monitors get black bars.
- It cannot be combined with another `d3d8.dll` mod, such as dgVoodoo or d3d8to9.

## How it works

`d3d8.dll` is a small proxy in front of the Windows Direct3D 8 library. It widens the projection, handles the window, mouse and frame rate, and blends animation frames. `Data\widescreen.pack` holds the adjusted layout and artwork, which the game loads on top of its own packs.

## Build

Needs Windows, .NET Framework 4.8 and [llvm-mingw](https://github.com/mstorsjo/llvm-mingw).

```powershell
.\build.ps1 -CC C:\llvm-mingw\bin\i686-w64-mingw32-gcc.exe
```

The result is `dist\VirtualFarmWidescreen-Setup.exe`.

## Legal

The code is under the [MIT licence](LICENSE). This is a fan project, not affiliated with or endorsed by the game's developers or publishers. All game names and assets belong to their owners. Please don't upload the generated `widescreen.pack`, because it contains artwork derived from the game.
