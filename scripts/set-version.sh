#!/usr/bin/env bash
# Writes the release version X.Y.Z into the version files; scripts/release-pr.sh calls it.
set -euo pipefail
v="${1:?usage: set-version.sh X.Y.Z}"
sed -i "s/^__version__ = \".*\"/__version__ = \"$v\"/" app/moncenter.py
sed -i "s/\"Version\": \"[^\"]*\"/\"Version\": \"$v\"/" package/metadata.json
