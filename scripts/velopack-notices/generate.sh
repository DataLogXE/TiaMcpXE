#!/usr/bin/env bash
# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
# If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
#
# Generates THIRD-PARTY-NOTICES-Velopack.txt: the licenses of the Rust crates that Velopack compiles into setup.exe
# and update.exe, which the TiaMcpXE setup ships. Runs on Linux or macOS with git and a Rust toolchain (cargo).
#
# Usage: scripts/velopack-notices/generate.sh [VELOPACK_VERSION] [OUTPUT_FILE]
#   VELOPACK_VERSION  default: version of the PackageReference Velopack in TiaMcpXE.UI/TiaMcpXE.UI.csproj
#   OUTPUT_FILE       default: THIRD-PARTY-NOTICES-Velopack.txt in the repository root
#
# The GitHub workflow "Velopack notices" runs this script; Pack-TiaMcpUI.ps1 refuses to pack when the first line of
# the file names another Velopack version than the project uses.

set -euo pipefail

CARGO_ABOUT_VERSION='0.9.3'
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"

VERSION="${1:-}"
if [[ -z "$VERSION" ]]; then
  VERSION="$(grep -oP '<PackageReference\s+Include="Velopack"\s+Version="\K[^"]+' "$REPO_ROOT/TiaMcpXE.UI/TiaMcpXE.UI.csproj" | head -n1)"
fi
if [[ ! "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "Velopack version not found or invalid: '$VERSION'" >&2
  exit 1
fi
OUTPUT="${2:-$REPO_ROOT/THIRD-PARTY-NOTICES-Velopack.txt}"

if ! cargo about --version 2>/dev/null | grep -q " $CARGO_ABOUT_VERSION\$"; then
  echo "==> Installing cargo-about $CARGO_ABOUT_VERSION"
  cargo install cargo-about --version "$CARGO_ABOUT_VERSION" --locked --features cli
fi

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

echo "==> Fetching Velopack $VERSION"
git -C "$WORK" init -q velopack
git -C "$WORK/velopack" fetch -q --depth 1 https://github.com/velopack/velopack "refs/tags/$VERSION"
git -C "$WORK/velopack" checkout -q FETCH_HEAD

sed "s/__VELOPACK_VERSION__/$VERSION/g" "$SCRIPT_DIR/about.hbs" > "$WORK/about.hbs"

echo "==> Generating $OUTPUT"
(cd "$WORK/velopack" && cargo about generate -c "$SCRIPT_DIR/about.toml" -m src/bins/Cargo.toml --features windows \
  "$WORK/about.hbs" -o "$WORK/notices.txt")

# No trailing whitespace, LF line endings (git normalizes them for the checkout).
sed -e 's/[[:space:]]*$//' "$WORK/notices.txt" > "$OUTPUT"
echo "==> Done: $(grep -c '' "$OUTPUT") lines, Velopack $VERSION"
