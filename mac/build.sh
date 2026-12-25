#!/bin/zsh
# Builds build/Lidproof.app for Apple Silicon and Intel, and zips it as build/Lidproof-mac.zip.
# Signed ad hoc: a certificate would put its owner's name in the signature.
set -euo pipefail
cd "$(dirname "$0")"

ARCHS=(--arch arm64 --arch x86_64)
swift build -c release $ARCHS
APP=build/Lidproof.app
rm -rf build && mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources" build/Lidproof.iconset
cp "$(swift build -c release $ARCHS --show-bin-path)/Lidproof" "$APP/Contents/MacOS/"
cp Info.plist "$APP/Contents/"
cp -R Resources/*.lproj "$APP/Contents/Resources/"

for s in 16 32 128 256 512; do
  sips -z $s $s ../docs/icon.png --out build/Lidproof.iconset/icon_${s}x${s}.png >/dev/null
  sips -z $((s*2)) $((s*2)) ../docs/icon.png --out build/Lidproof.iconset/icon_${s}x${s}@2x.png >/dev/null
done
iconutil -c icns build/Lidproof.iconset -o "$APP/Contents/Resources/Lidproof.icns"

codesign --force --options runtime --sign - "$APP"
ditto -c -k --keepParent "$APP" build/Lidproof-mac.zip
echo "build/Lidproof-mac.zip is ready."
