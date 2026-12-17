# LegacyPatcher

A [Celestine](https://github.com/PrismMods/Celestine) mod that makes old public builds of A Dance of Fire and Ice
play the way they did then. For now it covers ADOFAI 1.8.0 (macOS):

- **Editor keys:** Space plays from the selected tile, and Shift+Space makes a 360° tile.
- **Hit error meter:** a meter at the bottom while playing, drawn like 3.4.0's: a tick for each hit and an arrow at
  your average timing. "Meter shape" picks 3.4.0's curved or straight meter.
- **Accuracy and X-Accuracy** at the top right while playing. 1.8.0 has no X-Accuracy, so it is worked out here with
  3.4.0's weights: Perfect 100%, Early/Late Perfect 75%, Very Early/Late 40%, Too Early/Late 20%.
- **Editor clicks:** clicking a tile after picking one of two overlapping objects no longer fails with an error.
- **Planet colors are saved** as soon as you pick them, not only when the game quits.
- **Restart after a death:** play starts again from the tile it started on (or the last checkpoint), instead
  of getting stuck.
- **Async input:** each key press is judged at the moment you pressed it, not at the next frame, and every press
  is a hit, so pseudos work.
- **More hit keys:** Tab, Option, `, [, ], 0-7, End and F1-F11 also hit, as with 3.4.0's async input.
- **Forgive a double press:** right after a hit, the first press that comes too early isn't judged on short tiles
  (under 90°, or under 40 ms), as 3.4.0 does. 1.8.0 marked it Too Early and filled the fail bar.
- **Smooth song clock:** 1.8.0's song clock jumps up to 11 ms back and forth every frame, so the planet moves
  unevenly and hits are judged unevenly. It is smoothed, with the same average timing, so your calibration stays.

Each one can be turned on or off: press **Ctrl+F10** in the game, click **LegacyPatcher**, and use the switches.

## Notes

- **Unofficial.** LegacyPatcher isn't made by or affiliated with 7th Beat Games.
- **Stability.** Mods and mod loaders can crash the game or make it unstable. After the game updates, uninstall your mod loader, then install it again once your mods support the new version.
- **Major AI use.** AI tools wrote much of this project's code and documentation. People direct, review and test the work.

## Install

Install it from Celestine Client's mod list on a 1.x build, or unzip the release into the game's `Mods` folder.

## Async input needs Input Monitoring (macOS)

The first time the game starts with LegacyPatcher, macOS may ask to let it monitor input. If you said no, or
nothing asked:

1. Open **System Settings**.
2. Click **Privacy & Security**, then **Input Monitoring**.
3. Turn on **A Dance of Fire and Ice**.
4. Quit and start the game again.

Until then the game keeps its own input, and the other fixes still work.

## Build

Needs a [Celestine](https://github.com/PrismMods/Celestine) checkout next to this folder (or `-p:Celestine=<path>/`)
and ADOFAI 1.8.0's `Managed` folder (`-p:Game18Managed=<path>/`).

```
dotnet build -c Release
```
