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

icon() {   # size, name: up to 32 pixels, a simpler drawing that stays readable
  local from=icon.png; [[ $1 -gt 32 ]] || from=icon-small.png
  sips -z $1 $1 ../docs/$from --out build/Lidproof.iconset/icon_$2.png >/dev/null
}
for s in 16 32 128 256 512; do
  icon $s ${s}x${s}
  icon $((s*2)) ${s}x${s}@2x
done
iconutil -c icns build/Lidproof.iconset -o "$APP/Contents/Resources/Lidproof.icns"

codesign --force --options runtime --sign - "$APP"
ditto -c -k --keepParent "$APP" build/Lidproof-mac.zip
echo "build/Lidproof-mac.zip is ready."
