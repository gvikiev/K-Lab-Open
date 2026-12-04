# Contributing to K-Lab Open

Thank you for helping. Bug reports and ideas: open an issue. For a camera problem, attach the protocol trace from
`%AppData%\PentaxK200D\logs\` and say which camera mode and settings you used.

## Contributor agreement

The code here also ships inside the closed K-Lab application. So that the authors can keep doing that, every pull request
needs this agreement. By opening a pull request you confirm, for the code in it:

1. You wrote it yourself (or have the right to contribute it), on your own time and equipment, and no employer or other
   party has rights in it.
2. You license it under the GNU LGPL v3.0, like the rest of this repository.
3. You also grant Stanislav Kvashchuk and Vitalii Hlushchenko a perpetual, worldwide, royalty-free, non-exclusive licence to
   use, modify and distribute it under other terms, including inside the closed K-Lab application.

Write "I agree to the contributor agreement in CONTRIBUTING.md" in the pull request description.

## How this repository is updated

This repository is exported from the authors' development repository for each K-Lab release (`build/export-open.ps1`
there). Accepted changes are applied there and come back with the next export; the history here is a series of release
snapshots.

## Before you open a pull request

```powershell
dotnet build
dotnet test
```

Keep files UTF-8 without BOM and do not reformat existing files. Comments marked `⚠ Hardware-unverified` are real caveats -
do not drop one unless you have checked the behaviour on a K200D (say how in the pull request).
