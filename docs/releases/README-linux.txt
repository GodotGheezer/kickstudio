KickStudio for Linux (x64)
==========================

1. Unpack: tar -xzf KickStudio-*-linux-x64.tar.gz
2. Run: KickStudio/KickStudio
3. Optional: run KickStudio/install-desktop-entry.sh to add KickStudio, with its icon, to your
   application menu.

To check the download, run "sha256sum -c SHA256SUMS.txt --ignore-missing" in the folder with
the tar.gz and SHA256SUMS.txt from the release page.

What you need
- Kick Assembler: download KickAss.jar from http://theweb.dk/KickAssembler/ and set its path in
  Tools > Settings. Java is included (the jre folder).
- VICE: install it from your package manager (for example "sudo apt install vice"; Debian and
  Ubuntu also need the C64 ROMs, see the VICE documentation). KickStudio finds x64sc on the PATH,
  or set its path in Tools > Settings.

Start with the samples: File > Open Project, pick kickstudio.json in one of the folders below, and
press F5. Press F1 for help.
- examples/kick-assembler: sample-game, scroll-sample, sprite-swarm
- examples/kickstudio-basic: alien-dodge, coin-hills, helix, lighthouse, moon-cargo

Reporting a problem: Help > About KickStudio > Copy Version, and include it with what you did,
what you expected and what happened. If KickStudio crashed, attach crash.log from the folder
shown in the About window.

KickStudio is free software under the GNU GPL, version 3 or later (LICENSE.txt). The licenses of the
software it includes are in the licenses folder. Games you make with it can have any license
(LICENSE-EXCEPTION.txt).
