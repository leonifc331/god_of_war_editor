# God of War Editor

This is the new version of [god_of_war_browser](https://github.com/mogaika/god_of_war_browser) with better interface and new features.

Some of features of [god_of_war_browser](https://github.com/mogaika/god_of_war_browser) are not yet implemented. So it makes sense to keep both of them for now.

This editor supports only GoW1 PS2 version and tested only on NTSC version.

## Features

- Textures modification
- Meshes modification
- Static/Dynamic Collision modification
- Entity scripts modification
- Creation of new objects from GLTF

## Running

You can use releases tab to the right to download executable. But I recommend to build from source to get latest changes.

To run from executable juts drop game .TOC file or directory with .WAD files on executable:

To run from source use:

```bash
dotnet run --project src/GowEditor/GowEditor.csproj "path/to/toc/or/wads/dir"
```

## WADs modification

1. After modifying level/objects/etc go to `WAD` tab. Select directory where you want to export files in `Export Settings` section at the bottom. Since editor can break WAD files I recommend to set this directory to some temporary testing location and manually move files to some more permament place after testing that WAD file is not crashing game.

2. Click `Validate WAD` and then `Export WAD`. Validation is dumb and broken for now, but it still can catch some issues. After pressing `Export WAD` new WAD file should appear in configured directory.

3. To easily load custom WADs in game add `pcsx2-lua-scripts` directory as Lua scripts directory in [modified pcsx2-with-lua](https://github.com/mogaika/pcsx2-with-lua) emulator. After adding it restart emulator and in `Commands` tab new `GOW1 WAD Injector` section should appear. In it select directory with exported WAD. If done correctly game will try to load WAD from specified directory if it exists in it, otherwise will use iso as usual.

4. Use `Load Level` button to load custom level by its WAD name. Remember that game can crash or pause with assert if WAD is broken due to bug in editor or if resources are too large.
