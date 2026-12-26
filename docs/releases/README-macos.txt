KickStudio for macOS
====================

Pick the zip for your Mac: macos-arm64 for Apple Silicon (M1 and later), macos-x64 for Intel.

1. Unzip it and move KickStudio.app to Applications (or anywhere).
2. Open KickStudio.app.

KickStudio is not notarized by Apple, so macOS will refuse to open it the first time. Then open
System Settings > Privacy & Security, scroll down to the message about KickStudio and click
"Open Anyway". Or, in Terminal: xattr -dr com.apple.quarantine /Applications/KickStudio.app

To check the download, run "shasum -a 256 -c SHA256SUMS.txt --ignore-missing" in the folder
with the zip and SHA256SUMS.txt from the release page.

What you need
- Kick Assembler: download KickAss.jar from http://theweb.dk/KickAssembler/ and set its path in
  Tools > Settings. Java is included inside the app.
- VICE: install it (for example "brew install vice", or the app from vice-emu.sourceforge.io),
  then set the path of x64sc in Tools > Settings if KickStudio doesn't find it.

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
