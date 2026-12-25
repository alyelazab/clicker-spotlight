#!/bin/bash
# Builds Clicker Spotlight for Apple and Intel Macs and installs it in ~/Applications.
# Set APP to build it somewhere else. A rebuilt app needs Input Monitoring allowed again.
set -euo pipefail
cd "$(dirname "$0")"
APP="${APP:-$HOME/Applications/Clicker Spotlight.app}"
mkdir -p "$APP/Contents/MacOS"
T="$(mktemp -d)"; trap 'rm -rf "$T"' EXIT
for a in arm64 x86_64; do swiftc -O -target "$a-apple-macos14.0" main.swift -o "$T/$a"; done
lipo -create "$T/arm64" "$T/x86_64" -output "$APP/Contents/MacOS/ClickerSpotlight"
cat > "$APP/Contents/Info.plist" <<'P'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>com.afterhoursegy.clicker-spotlight</string>
<key>CFBundleName</key><string>Clicker Spotlight</string>
<key>CFBundleExecutable</key><string>ClickerSpotlight</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>1.1</string>
<key>LSMinimumSystemVersion</key><string>14.0</string>
<key>LSUIElement</key><true/>
</dict></plist>
P
codesign --force --sign - "$APP"
echo "Built: $APP"
