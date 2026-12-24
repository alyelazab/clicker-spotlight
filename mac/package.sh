#!/bin/bash
# Makes dist/Clicker-Spotlight-Mac.dmg: the app, a shortcut to Applications, and the install steps.
set -euo pipefail
cd "$(dirname "$0")"
W="$(mktemp -d)"; trap 'rm -rf "$W"' EXIT
APP="$W/Clicker Spotlight.app" ./build.sh
ln -s /Applications "$W/Applications"
cp "READ ME FIRST.txt" "$W/"
mkdir -p ../dist
hdiutil create -quiet -ov -volname "Clicker Spotlight" -srcfolder "$W" -format UDZO ../dist/Clicker-Spotlight-Mac.dmg
echo "Made: dist/Clicker-Spotlight-Mac.dmg"
