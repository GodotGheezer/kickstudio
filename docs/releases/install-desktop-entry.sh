#!/bin/sh
# Adds KickStudio to your desktop's application menu, with its icon, for this user only.
# Run it from the unpacked KickStudio folder; run it again if you move the folder.
# To remove it: rm ~/.local/share/applications/kickstudio.desktop
set -e
dir=$(cd "$(dirname "$0")" && pwd)
apps="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
mkdir -p "$apps"
cat > "$apps/kickstudio.desktop" <<ENTRY
[Desktop Entry]
Type=Application
Name=KickStudio
Comment=Commodore 64 game IDE for Kick Assembler
Exec="$dir/KickStudio"
Icon=$dir/kickstudio.png
Terminal=false
Categories=Development;IDE;
StartupWMClass=KickStudio
ENTRY
echo "Added KickStudio to the application menu ($apps/kickstudio.desktop)."
