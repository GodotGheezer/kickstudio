#!/usr/bin/env bash
# Downloads the Java runtime that goes into a KickStudio package, checks it and puts it in a folder.
# Usage: bundle-jre.sh windows-x64|linux-x64|macos-arm64|macos-x64 <folder to create>
#
# The version and the checksums are fixed here on purpose: a file that isn't exactly the one that was reviewed fails the
# build before it is unpacked. To update Java, change the version and all four checksums in one pull request.
# Don't copy a new checksum from the download alone: compare it with a second source first, such as the release's
# GPG signature (https://adoptium.net/installation/gpg-verification/).
set -euo pipefail

version=21.0.13.1
build=2

platform=$1
target=$2

case "$platform" in
  windows-x64) name=x64_windows ext=zip    sha256=e15ee1e54a5a3b38027a09cedfa87bc3348d7dd3ce50866dd3d9671d7fffc6c1 ;;
  linux-x64)   name=x64_linux   ext=tar.gz sha256=18f44fab9065217f3ba61d0eef8a7b5f3c3713aa7293001b0d4ac10ede3850f0 ;;
  macos-arm64) name=aarch64_mac ext=tar.gz sha256=848feb1906c7de79de4f8391636042193fbd46eff86e26299506c4656f62c260 ;;
  macos-x64)   name=x64_mac     ext=tar.gz sha256=10cee6ba4cd83fd4613a3f0bb3ef9dddd68c68d5f3ccfcc7e456707c9e1eafe0 ;;
  *) echo "::error::Unknown platform $platform"; exit 1 ;;
esac

file="OpenJDK21U-jre_${name}_hotspot_${version}_${build}.${ext}"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

curl -fsSL --retry 3 -o "$work/$file" \
  "https://github.com/adoptium/temurin21-binaries/releases/download/jdk-${version}%2B${build}/$file"

# Git Bash on Windows has only sha256sum on its path; older macOS versions have only shasum.
if command -v sha256sum > /dev/null; then hash=(sha256sum); else hash=(shasum -a 256); fi
actual=$("${hash[@]}" < "$work/$file" | cut -d ' ' -f 1)
if [ "$actual" != "$sha256" ]; then
  echo "::error::$file has SHA-256 $actual, not the expected $sha256. Not using it."
  exit 1
fi
echo "$file matches its SHA-256 $sha256"

mkdir "$work/jre"
if [ "$ext" = zip ]; then
  # Only Windows gets a zip. Git Bash there has no unzip, but Windows' own tar reads zip files.
  (cd "$work/jre" && /c/Windows/System32/tar.exe -xf "../$file")
else
  tar -xzf "$work/$file" -C "$work/jre"
fi

# The archive holds one folder; on macOS the runtime is in Contents/Home inside it.
home=$(echo "$work"/jre/*/)
if [ -d "${home}Contents/Home" ]; then
  home="${home}Contents/Home"
fi
mv "$home" "$target"
"$target/bin/java" -version
