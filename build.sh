#!/usr/bin/env bash
# Builds the launcher. With --package it also makes the release archive and its checksum in dist/.
set -Eeuo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

command -v cargo >/dev/null 2>&1 || { echo "Rust is missing. Install it from https://rustup.rs" >&2; exit 1; }
cargo build --release --locked
echo "Built: $PWD/target/release/ModRack-Launcher"

if [[ "${1:-}" == "--package" ]]; then
  OUTPUT="publish/linux-x64"
  rm -rf "$OUTPUT"
  mkdir -p "$OUTPUT/ui" dist
  cp target/release/ModRack-Launcher LICENSE THIRD-PARTY-NOTICES.md assets/libsteam_api.so "$OUTPUT/"
  cp assets/icon.png "$OUTPUT/modrack-launcher.png"
  # Launchers up to 1.0.8 refuse an update without this file.
  echo "ModRack Launcher no longer needs this file. It lets version 1.0.8 and older update." > "$OUTPUT/ui/index.html"
  tar -czf dist/ModRack-Launcher-linux-x64.tar.gz -C "$OUTPUT" .
  (cd dist && sha256sum ModRack-Launcher-linux-x64.tar.gz > ModRack-Launcher-linux-x64.tar.gz.sha256)
  echo "Packed: $PWD/dist/ModRack-Launcher-linux-x64.tar.gz"
fi
