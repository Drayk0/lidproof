#!/bin/bash
# Installs the latest Lidproof release into /Applications and opens it.
#   curl -fsSL https://raw.githubusercontent.com/Drayk0/lidproof/main/install.sh | bash
set -euo pipefail

tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT

echo "Downloading Lidproof…"
curl -fsSL -o "$tmp/Lidproof.zip" https://github.com/Drayk0/lidproof/releases/latest/download/Lidproof-mac.zip
ditto -x -k "$tmp/Lidproof.zip" "$tmp"
[ -d "$tmp/Lidproof.app" ] || { echo "The download does not contain Lidproof.app." >&2; exit 1; }

pkill -x Lidproof 2>/dev/null || true # a running copy would keep the old version in memory
rm -rf /Applications/Lidproof.app
mv "$tmp/Lidproof.app" /Applications/
open /Applications/Lidproof.app
echo "Lidproof is installed in /Applications. Look for the laptop icon in the menu bar."
