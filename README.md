[README.md](https://github.com/user-attachments/files/35546945/README.md)
# AGS Animation Converter

Turns the animations in the game's `mov.dat` (or single `.ani` files) into normal `.avi` videos that play in any video player (for example mpv or VLC).

## How to use

1. Download `AgsConverter.exe` from the **Releases** page of this repository (entry: *AGS Animation Converter*).
2. Double-click it. Windows may say "unknown publisher": click **More info**, then **Run anyway**.
3. Press **Choose...** and select `mov.dat` (or drag the file onto the window). A single `.ani` file works too.
4. Press **Convert**. A folder named `mov_videos` is created next to the file you chose, with one `.avi` per animation. Use **Change...** to save somewhere else.
5. Press **Open video folder** when it finishes.

You do **not** need to extract `mov.dat` first. The program reads it directly and never changes the original file.

## Settings

| Setting | What it does |
|---|---|
| Only names containing | Convert only animations whose name contains this text (for example `demo2`). Empty = all. |
| Frames per second | Playback speed. Default 24, which matches the game. |
| JPEG quality | 1-100. Default 95 gives smaller files. |
| Lossless | Exact pixels, but each file can be hundreds of MB. |

Files that already exist in the output folder are skipped, so you can stop and run it again later. **Stop** halts safely and removes the unfinished video.

## What it does

The game's animation files are scrambled with a repeating 512-byte key and then compressed. The program unscrambles each file, decodes the pictures frame by frame, and writes them into an AVI (MJPG, or raw if Lossless is on). Files that are already unscrambled are left alone.

## If something goes wrong

Open `convert_log.txt` in the output folder. Each run starts with a line like `[converter v2, unscrambles files]`, then one line per animation. Lines saying **frame size changed** are normal: a few frames are a different size from the rest, so the previous picture is repeated for those. Send the log if whole files fail.

## Notes

- The unscrambling key was worked out from four sample files and checked on them. Rarely, a file from another part of the game could show a few wrong-coloured pixels.
- Windows only. Needs nothing installed (uses the .NET Framework already in Windows 10/11).
- Built automatically by GitHub Actions: the source is `AgsConverter.cs`, the recipe is `.github/workflows/ags.yml`.
