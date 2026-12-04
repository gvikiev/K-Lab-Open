# Interval, bracketing, Bulb and import

## Interval shooting

`Interval` repeats a shot at a given gap. Also:

- `Start at` and `Stop at` - delayed start and end time;
- `Bracket EV` - exposure offsets back to back, for example -1, 0, +1 (Tv and M);
- `ISO bracket` - several ISO values;
- `Bulb ladder` - several exposure lengths (B);
- `Pause when 2 frames in a row need attention`.

One kind of bracket at a time. While a sequence runs it owns the shutter; `End sequence` stops it, `Continue` goes on after a pause.

## Bulb

Set `Bulb time` (seconds or M:SS, up to 60:00). The computer times it. `Close shutter now` ends early - the shorter frame is still
downloaded.

## Frames waiting in the camera

If frames are left in the camera, `Waiting in camera:` shows how many and `Import into session...` downloads them.

A sequence goes on while you look at [Review](review-basics), where the frames appear as they arrive.
