# LegacyPatcher

A [Celestine](https://github.com/PrismMods/Celestine) mod that makes old public builds of A Dance of Fire and Ice
play the way they did then. For now it covers ADOFAI 1.8.0 (macOS):

- **Editor keys:** Space plays from the selected tile, and Shift+Space makes a 360° tile.
- **Restart after a death:** play starts again from the tile it started on (or the last checkpoint), instead
  of getting stuck.
- **Async input:** each key press is judged at the moment you pressed it, not at the next frame. Keys
  pressed less than a frame apart still count once, as in 1.8.0.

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
