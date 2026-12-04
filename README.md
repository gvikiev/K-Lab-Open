# K-Lab Open

The open layer of **K-Lab**, a Windows app that drives a **Pentax K200D** over USB while the camera is in Mass Storage
(`[PC]`) mode. This repository holds the libraries that talk to the camera and the helper process that gets administrator
rights - so anyone can read exactly what runs with those rights and what is sent to the camera.

The K-Lab application itself (user interface, photo analysis, advice rules, local AI, the MCP server) is free of charge but
closed; it is built on these libraries. This repository is a snapshot of the open layer for each K-Lab release - the tag
names the release.

## Download K-Lab

### ⬇ [Download K-Lab 0.10.0 for Windows (zip)](https://github.com/gvikiev/K-Lab-Open/releases/download/v0.10.0/K-Lab-0.10.0-win-x64.zip)

**⬇ [Скачать K-Lab 0.10.0 для Windows (zip)](https://github.com/gvikiev/K-Lab-Open/releases/download/v0.10.0/K-Lab-0.10.0-win-x64.zip)**

The ready-to-run program is attached to each release of this repository:
**[Releases](https://github.com/gvikiev/K-Lab-Open/releases)** → the newest release → Assets → `K-Lab-<version>-win-x64.zip`
(Windows 10/11 x64, nothing else to install). Unzip it and follow `INSTALL-EN.md` (English) or `INSTALL-RU.md` (Russian)
inside the archive.

Note: that zip is the **closed K-Lab application**, free of charge under its own licence agreement (`LICENSE.txt` in the
zip) - it is not covered by the LGPL of this repository. The source in this repository is the open layer it is built on;
the release's tag is the exact snapshot it was built from.

## What is here

| Project | What it does |
|---|---|
| `src/Pentax.Pslr` | SCSI pass-through transport, the Pentax protocol and the K200D profile - a C# port of [pkTriggerCord](https://github.com/asalamon74/pktriggercord). See `src/Pentax.Pslr/NOTICE.md`. |
| `src/PentaxK200D.Core` | Models, the `ICameraService` contract, settings, localization and help texts. Platform-neutral `net10.0`. |
| `src/PentaxK200D.Sessions` | Sessions on disk: the session file, shot journal, frame marks, plain-folder library. |
| `src/PentaxK200D.Camera` | Camera orchestration (the serialized command gate, capture, download, Bulb, import), value parsers, capture-file validation, the camera helper's pipe protocol (`Broker/`) and the camera simulator (`Simulation/`). |
| `src/PentaxK200D.CameraBroker` | **The elevated camera helper** - the only part of K-Lab that runs with administrator rights. |
| `src/Pentax.Pslr.Tests`, `src/PentaxK200D.Camera.Tests` | Tests against fakes and the simulator - no camera needed. |

## Why a helper with administrator rights, and what it can do

Windows only allows SCSI pass-through to the camera from an elevated process. K-Lab itself runs with normal rights and starts
`PentaxK200D.CameraBroker.exe` once, through the Windows prompt, only for the camera. In this repository you can check that
the helper:

- talks to exactly one client over a named pipe whose name the app chose, with only one pipe instance;
- admits only the Windows user who runs the app (and SYSTEM) on that pipe, denies network logons, and accepts the connection
  only from the process that started it (its process id is checked);
- refuses to start when the process that started it runs as another Windows user (when it can read that process's token);
- carries out only a fixed list of camera operations (`src/PentaxK200D.Camera/Broker`), nothing else - no shell, no
  arbitrary files;
- writes photos only into the folder the photographer chose, after refusing system folders and links and after a test write
  made *as the user*, so it cannot write where the user could not;
- has no network code.

Its behaviour on a real camera is partly unverified: comments marked `⚠ Hardware-unverified` say where.

### Checking that a release runs this code

Each K-Lab release gives the SHA-256 of `PentaxK200D.CameraBroker.exe` and the tag it was built from. The build is not
byte-for-byte reproducible yet, so a hash is a check against tampering with the release, not yet a proof built from this
source. Build it yourself to compare behaviour:

```powershell
dotnet build
dotnet test
```

A .NET 10 SDK is required (`global.json`). No camera is needed for the tests.

## Privacy

Nothing in this layer uses the network. The camera library and the helper read the camera and write files only where the
photographer chose; logs (in `%AppData%\PentaxK200D\logs\`) never contain EXIF serial numbers or full metadata.

## Licence

Copyright (c) 2026 Stanislav Kvashchuk and Vitalii Hlushchenko.

Everything here is licensed under the **GNU Lesser General Public License v3.0** - see [`LICENSE`](LICENSE) and the GNU GPL
it builds on, [`COPYING-GPL.txt`](COPYING-GPL.txt). `Pentax.Pslr` is a derivative work of pkTriggerCord (LGPL-3.0; see its
`NOTICE.md`). The closed K-Lab application uses these libraries as separate, replaceable assemblies, as the LGPL allows: you
may build your own version of any of them and put it in place of the one shipped with K-Lab.

## Contributing

Issues and pull requests are welcome. See [`CONTRIBUTING.md`](CONTRIBUTING.md) - a contribution needs a short agreement,
because the same code also ships inside the closed application.
