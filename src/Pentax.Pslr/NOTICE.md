# Notice

`Pentax.Pslr` is a C# port of the Pentax camera control protocol implemented by the
[pkTriggerCord](https://github.com/asalamon74/pktriggercord) project.

- **pkTriggerCord** — Copyright (C) 2011-2019 Andras Salamon <andras.salamon@melda.info>.
  Licensed under the GNU Lesser General Public License v3.0 (see `LICENSE-LGPL-3.0.txt`).
- pkTriggerCord is itself based on **PK-Remote** — Copyright (C) 2008 Pontus Lidman
  <pontus@lysator.liu.se>, also LGPL-3.0.

This library is a derivative work (direct C#-port) of the protocol, transport and camera-profile
logic in pkTriggerCord's `pslr.c`, `pslr_model.c`, `pslr_enum.c`, `pslr_scsi.c` / `pslr_scsi_win.c`,
and `pslr_utils.c`. The GUI, CLI, Android app, and non-Windows transports were **not** ported.

As required by LGPL-3.0, this project:

- is licensed under LGPL-3.0 (see `LICENSE-LGPL-3.0.txt` in this directory),
- is kept as its own separate, independently replaceable assembly (`Pentax.Pslr.dll`), not
  statically merged into the consuming application,
- keeps its full source available as part of K-Lab Open (https://github.com/gvikiev/K-Lab-Open); every release of the application also
  carries it as `Licenses\K-Lab-Open-source.zip`, with this licence, the GNU GPL text the LGPL refers to and this notice.
  The application that uses this library is closed and has its own licence agreement, which does not limit your rights
  under the LGPL: you may replace `Pentax.Pslr.dll` with your own build and debug that replacement.

Changes beyond the direct port (all in this directory, under the same license):

- `WindowsScsiTransport` can interrupt an in-flight SCSI pass-through when its operation is cancelled
  (`CancelSynchronousIo`, audit F-10). pkTriggerCord always waits for the command timeout. Since 27 Nov 2026 this is
  opt-in (`abortExchangeOnCancel`, off by default) until it has been seen on a K200D; by default a cancel waits for the
  running command, like pkTriggerCord.
- `Models/K200dExtendedStatus` and `Diagnostics/K200dBatteryDecoder` read status fields that pkTriggerCord's K200D
  parser does not (white balance, metering, flash mode, colour space, the battery bytes). Their offsets come from this
  project's own field run on a K200D (21 Nov 2026), not from pkTriggerCord; `PslrStatus` itself stays a direct port.
- `PentaxCamera.SetApertureAsync` sends the aperture write inside the `[00 09]` DSP wake-up wrap, like the other
  settings. pkTriggerCord sends it unwrapped, which a K200D accepts and ignores (field run, 30 Nov 2026).

No warranty is implied; see the license text for the full disclaimer.
