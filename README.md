# Game Tuner

Gaming tweaks for an HP Victus 15 (i5-13420H, RTX 4050), in a dark Windows 98 look borrowed from [my site](https://rzxreaper.github.io). One C# file, no dependencies.

- **game.cfg**: Overwatch on the RTX 4050, Xbox Game Bar recording off, Overwatch FPS cap. Undo restores the originals from a one-time backup.
- **cpu_profile.pwr**: Max FPS / Cool / Stock power profiles, on a copy of Balanced (plugged-in only).
- **pinning.exe**: pins ZZZ, Overwatch, Tekken 8, Deadlock and any running app you pick from the list to the P-cores and pushes background apps onto the E-cores.
- **close_before_playing.bat**: closes the ticked background apps.
- **Check temps**: CPU and GPU temperature and load.

## Build and run

Needs Windows 10/11 (it uses the C# compiler that ships with .NET Framework 4).

```
build.cmd
GameTuner.exe
```

It asks for admin rights, because power plans and other processes need them. `install.cmd` adds a Start menu entry you can pin, and `uninstall.cmd` removes it. `GameTuner.exe --selftest` runs the self-check (exit code 0 = OK).

The core masks, power settings and game paths are tuned for this one laptop. Check them before using it on another machine.

Title font: [Press Start 2P](https://fonts.google.com/specimen/Press+Start+2P), SIL Open Font License (see `OFL.txt`).
