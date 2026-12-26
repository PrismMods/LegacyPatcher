# LegacyPatcher

LegacyPatcher is a [Celestine](https://github.com/PrismMods/Celestine) mod that makes old public builds of A Dance of Fire and Ice (ADOFAI) play as later versions do. It supports **ADOFAI 1.8.0 on macOS**.

## Install

### With Celestine Client

1. [Add game version 1.8.0](https://prismmods.github.io/celestine/docs/instances/#older-game-versions).
2. [Install Celestine](https://prismmods.github.io/celestine/docs/loaders/#install-a-mod-loader) on it.
3. [Install the mod](https://prismmods.github.io/celestine/docs/browse/#install-a-mod) named **LegacyPatcher**.

### By Hand

The 1.8.0 game needs Celestine.

1. Close the game.
2. Download the zip from the [releases page](https://github.com/PrismMods/LegacyPatcher/releases).
3. Open it, and drag its contents into the game's `Mods` folder.

## Features

To change a switch, press **Ctrl+F10** in the game and click **LegacyPatcher**. All are on by default.

| Switch | Purpose |
|---|---|
| **Space plays in the editor** | Space plays from the selected tile, and Shift+Space makes a 360° tile. |
| **Restart where play started** | After a death in the editor, play restarts from the tile it started on, or the last checkpoint, instead of getting stuck. |
| **Async input (macOS)** | Judges each key press at the moment you press it, not at the next frame. Every press is a hit, so pseudos work. |
| **Forgive a double press** | Right after a hit, the first press that comes too early is not judged on short tiles (under 90° or 40 ms). |
| **Smooth song clock** | Evens out 1.8.0's song clock, which jumps by up to 11 ms every frame. The average timing stays, so your calibration stays. |
| **More hit keys** | `Tab`, `Option`, `` ` ``, `[`, `]`, `0` to `7`, `End` and `F1` to `F11` also hit. |
| **Hit error meter** | A meter at the bottom while playing, with a tick for each hit and an arrow at your average timing. **Meter shape** chooses curved or straight. |
| **Accuracy and X-Accuracy** | Shows both at the top right while playing. X-Accuracy weighs Perfect 100%, Early/Late Perfect 75%, Very Early/Late 40% and Too Early/Late 20%. |

Two fixes are always on: clicking a tile after picking one of two overlapping objects in the editor no longer fails, and planet colors are saved as soon as you pick them.

## Allow Input Monitoring for Async Input

macOS may ask on the first start. If you declined, or nothing asked:

1. Open **System Settings**.
2. Click **Privacy & Security**, then **Input Monitoring**.
3. Turn on **A Dance of Fire and Ice**.
4. Quit the game and start it again.

Until then, the game uses its own input; the other fixes work.

## Notes

- **Unofficial.** LegacyPatcher is not made by or affiliated with 7th Beat Games.
- **Stability.** Mods and mod loaders can crash the game or make it unstable. After the game updates, uninstall your mod loader, then install it again once your mods support the new version.
- **Major AI use.** AI tools wrote much of this project's code and documentation. People direct, review and test the work.

## Build from Source

This needs a [Celestine](https://github.com/PrismMods/Celestine) checkout next to this folder (or `-p:Celestine=<path>/`) and ADOFAI 1.8.0's `Managed` folder (`-p:Game18Managed=<path>/`).

```
dotnet build -c Release
```
