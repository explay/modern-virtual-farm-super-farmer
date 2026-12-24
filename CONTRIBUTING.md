# Contributing

Bug reports, testing on other language versions, and pull requests are all welcome.

## Reporting a bug

Set `Log=1` in `widescreen.ini`, repeat the problem, then open an issue with the *Bug report* form and attach
`widescreen.log` from the game folder. Every start overwrites the log.

## Other versions of the game

If the log says *unsupported game version*, open an issue with that line, the language, and where your copy comes
from. Please do not upload the exe or any other game file.

## Changing the code

1. Fork the repository and make a branch.
2. Build with `build.ps1` and install with the new setup file.
3. Try it in the game: main menu, farm, market, buildings, the full screen option, Alt+Tab.
4. Open a pull request that says what changed and which language version you tested.

Some things to know:

- The game draws in an 800x600 space. The mod keeps it and shows x from -133 to 933.
- Game code is found by byte patterns that must match exactly once. If one does not match, nothing is patched.
- Changes go into `Data\widescreen.pack`, never into the game's own packs. The only edit to an original file is the
  4 GB flag in `VirtualFarm.exe`, and uninstalling must restore the exact original.
- `src/test.c` is built with `-DVF_TEST`. It runs the game hidden and follows a script; see the top of the file.

Never add game files, or images and fonts taken from them. Screenshots are fine.

By contributing you agree that your work is published under the MIT license.
