# Sailing for Sea Power

Sailing ships that sail: wind, canvas, crew, helm, anchors and towing for any Sea Power ship that carries a `[Sail]` profile.

- **Steam Workshop:** https://steamcommunity.com/sharedfiles/filedetails/?id=3842349983
- **Version:** 0.5.14
- **Requires:** Keel (or Anchor Chain)
- **Manual:** [docs/MANUAL.md](docs/MANUAL.md)

This repository holds the source code of `Sail.dll`. To play, subscribe on the Workshop: you do not need anything from here.

## Building

You need the .NET SDK 8 (see `global.json`), Sea Power with BepInEx 5, and Anchor Chain from the Workshop.

```
dotnet build src/Sail/Sail.csproj -c Release
```

If the game is not in the default Steam folder:

```
dotnet build src/Sail/Sail.csproj -c Release /p:GameDir="D:\SteamLibrary\steamapps\common\Sea Power"
```

The result is in `src/<project>/bin/Release/netstandard2.1/`. The build is deterministic: the same source, the same game and Anchor Chain versions and the same SDK give the same file. No game, BepInEx or Anchor Chain files are included here; they are read from your own installation.

## Published builds

The DLL on the Workshop is the one this source gives. Its SHA-256:

| Version | File | SHA-256 |
|---|---|---|
| 0.5.14 | `Sail.dll` | `c7b03ca1b28615936a4b807d13230881b60179bc0c0fc9a8a4c400aaaa640cab` |
| 0.5.12 | `Sail.dll` | `2b7da071b7d9db34c78b402caa642e2d4f4de9204727610ba7135013b6eb738c` |
| 0.5.11 | `Sail.dll` | `f0594f70eed77fb2f59b34e841f74d8f097a7765679fe10d23d7df7977d042dd` |

## License

[MIT](LICENSE). Sea Power is by Triassic Games and published by MicroProse; this is an unofficial mod.
