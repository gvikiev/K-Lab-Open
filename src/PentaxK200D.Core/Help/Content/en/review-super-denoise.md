# Super Denoise: less noise from several shots

Combines 4-32 shots of one still scene into one with less noise.

## How to shoot

- DNG;
- the same manual exposure, white balance and focus;
- preferably on a tripod.

## How to run

1. In Review, select the shots (**Ctrl/Shift+click** or **Ctrl+A**).
2. Press `Super Denoise`.
3. For a plain folder choose where to save; in a session the result goes to its _super subfolder.
4. `Combine`.

`Compare` shows one frame and the combined picture side by side. `Open result` and `Show in folder` open it.

## What you get

result.jpg, result.tif (16-bit), single.tif (the sharpest frame developed the same way), mask.png (white = from one frame only) and
report.json. Compare against single.tif, not the camera's JPEG: colours differ.

Blurred frames and frames that cannot be lined up are left out and named. What moved comes from a single frame. The photos are only read.
Not yet checked on real bursts from the camera.
