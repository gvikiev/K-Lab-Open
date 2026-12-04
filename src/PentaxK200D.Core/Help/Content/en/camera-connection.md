# Connecting the camera

## Once

1. In the camera menu: Set-up → USB Connection → **PC** (Mass Storage). The only other choice, PictBridge (PTP), does not work with K-Lab.
2. Switch the camera off, connect the cable, then switch the camera on: the K200D applies the USB mode when it starts.
3. Start the app. When the start window first checks the camera, Windows asks about the camera helper (unsigned, publisher unknown in this beta) - answer
   Yes: without administrator rights the camera cannot be commanded. If you answer No, Review still works and `Check again` asks once more.

## When the camera does not answer

The app shows a short checklist: cable and power, PC mode in the camera menu, the helper's permission. Then press `Check again`.

To check everything at once, use `Compatibility check` in [Settings](settings): Windows, the helper, the folders and the camera, with a
report.

## Shots taken on the camera

The app fires the shutter over USB only. A frame taken with the camera's button, a cable release or a remote is not downloaded by
itself. If it stayed in the camera's memory, it can be fetched: see [sequences and import](session-sequences).
