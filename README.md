This is a Gani animation editor and a level editor in one interface, with world, particle and script tools, written in C# on Avalonia and running natively on Windows, Linux and macOS.

<div align="center">

[Build from source](#build-from-source) · [Tools](#tools)


</div>

## What it is

A C# port of [GScript.Suite](https://github.com/MorenoLand/GScript.Suite), loosely based on Stefan/39sters level editor work. It is one program with its own title bar and toolkit, built in layers so that the editor can be embedded in other programs:

- **`Alpaxis.Forge.Core`:** everything that needs no screen: level and animation formats, particles and scripts.
- **`Alpaxis.Forge.UI`:** the immediate-mode toolkit and the editor, embeddable through `IForgeHost` and `IForgeStorage`.
- **`Alpaxis.Forge.Mcp`:** the Model Context Protocol server, over HTTP and stdio.
- **`Alpaxis.Forge.Desktop`:** the Windows, Linux and macOS head, published as one self-contained file. `Alpaxis.Forge.Browser` is the browser head and does not start yet.

## Tools

| Tool | What it does |
| --- | --- |
| Gani editor | Edit `.gani` animations, sprites, effects, sounds and Movie Mode scenes, and export GIF or video previews |
| Level editor | Build `.nw`, `.graal` and `.zelda` levels with layers, NPC scripts, tiles and objects, and try them in play mode |
| Level generator | Paint a terrain map, then generate linked `.nw` levels and a `.gmap` |
| GMAP generator | Assemble and save connected world maps |
| ParticleEmu | Preview GS2 particle effects with raw code, visual and node graph editors |
| Setshape2 / setimgpart editor | Build tile shapes and generate GS1 or GS2 output |
| Code beautifier | Format GameScript code |
| Theme editor | Restyle the editor with custom CSS |
| GScript reference | Look up GameScript functions and search your own script folders |
| MCP server | Let AI agents drive the desktop app to build content and view the results; it serves HTTP and stdio (`--mcp-stdio`) |

## Build from source

Requires the .NET SDK pinned in `global.json`.

```sh
dotnet build Alpaxis.Forge.slnx -c Release
dotnet publish src/Alpaxis.Forge.Desktop/Alpaxis.Forge.Desktop.csproj -c Release -r win-x64 -o bin/win-x64
```

Use `linux-x64`, `osx-x64` or `osx-arm64` as the runtime identifier for the other systems.

The browser build can carry a folder of tilesets and other files, which it resolves by name like a working directory:

```sh
dotnet publish src/Alpaxis.Forge.Browser -c Release -p:ForgeBundle=path/to/folder
```

## Releases and updates

Pushing a tag `v<version>` (or running the "Release Forge" workflow with a version) builds `AlpaxisForge.exe` for Windows and `AlpaxisForge` for Linux, each one file, and publishes them with `update.json`. The version must match `ForgeVersion` in `Directory.Build.props` and the newest entry of `changelog.json`. `update.json` lists each build's size, SHA-256 and an ECDSA P-256 signature made with the repository secret `FORGE_UPDATER_PRIVATE_KEY`; `packaging/update-manifest.py` writes it and checks it against the public key in `src/Alpaxis.Forge.Desktop/Updater.cs`. The editor's "Check for Updates" reads the latest release's `update.json`, downloads the build for its system, checks it and replaces itself.

## Use it inside Remote Control

`Alpaxis.Forge.Plugin` is the editor as a plugin library for Remote Control. Build it with `dotnet build src/Alpaxis.Forge.Plugin/Alpaxis.Forge.Plugin.csproj -c Release`, copy the contents of `bin/plugin` into a folder of its own under Remote Control's `extensions/` (for example `extensions/forge/`), turn on "Extensions" in the RC options and restart. A "Alpaxis Forge" item then appears in the Misc menu of the main window and opens the editor in its own window. `lib/RemoteControl.Plugins.dll` is the plugin contract the project builds against.

## "Legal Stoof"

This is a fan project, not affiliated with [ToonsLab](https://www.toonslab.com). Some default images, sprites, and the favicon included here come with the official client. All related assets belong to their respective owners. This project makes no money and is for educational/fan purposes only.

If you're a copyright holder and want something removed, contact [denveous@moreno.land](mailto:denveous@moreno.land) and I'll take it down.
