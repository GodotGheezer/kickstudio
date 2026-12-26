KickStudio for Windows
======================

1. Unzip this folder anywhere, for example to Documents\KickStudio.
2. Run KickStudio.exe.

KickStudio is not code-signed. Windows SmartScreen may say "Windows protected your PC": click
"More info", then "Run anyway". To check that the zip is the one we published, open PowerShell
in the folder with the zip and run:

    Get-FileHash KickStudio-*-win-x64.zip -Algorithm SHA256

The hash must match the zip's line in SHA256SUMS.txt on the release page.

What you need
- Kick Assembler: download KickAss.jar from http://theweb.dk/KickAssembler/ and set its path in
  Tools > Settings. Java is included (the jre folder).
- VICE: KickStudio finds an installed VICE, or downloads it from Tools > Settings.

Start with the samples: File > Open Project, pick kickstudio.json in one of the folders below, and
press F5. Press F1 for help.
- examples\kick-assembler: sample-game, scroll-sample, sprite-swarm
- examples\kickstudio-basic: alien-dodge, coin-hills, helix, lighthouse, moon-cargo

Reporting a problem: Help > About KickStudio > Copy Version, and include it with what you did,
what you expected and what happened. If KickStudio crashed, attach crash.log from the folder
shown in the About window.

KickStudio is free software under the GNU GPL, version 3 or later (LICENSE.txt). The licenses of the
software it includes are in the licenses folder. Games you make with it can have any license
(LICENSE-EXCEPTION.txt).
