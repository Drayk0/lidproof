#!/bin/zsh
# Puts build/Lidproof.app, made by build.sh, in build/Lidproof.dmg.
set -euo pipefail
cd "$(dirname "$0")"
python3 -m venv build/tools
build/tools/bin/pip -q --disable-pip-version-check install dmgbuild==1.6.5
build/tools/bin/dmgbuild -s dmg.py Lidproof build/Lidproof.dmg >/dev/null
echo "build/Lidproof.dmg is ready."
