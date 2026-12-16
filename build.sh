#!/usr/bin/env bash
set -Eeuo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT="$ROOT_DIR/src/LinuxApp/LinuxApp.csproj"
OUTPUT="$ROOT_DIR/publish/linux-x64"

command -v dotnet >/dev/null 2>&1 || { echo "Erreur : .NET SDK est introuvable." >&2; exit 1; }
[[ -f "$PROJECT" ]] || { echo "Erreur : LinuxApp.csproj introuvable." >&2; exit 1; }

echo '==> Restauration des dépendances Linux...'
dotnet restore "$PROJECT" -r linux-x64

echo '==> Compilation Release Linux...'
dotnet build "$PROJECT" -c Release -r linux-x64 --no-restore

echo '==> Publication Linux x64...'
rm -rf "$OUTPUT"
dotnet publish "$PROJECT" -c Release -r linux-x64 --self-contained false --no-restore -o "$OUTPUT"

# Copy the complete frontend tree explicitly so all relative assets are beside index.html.
mkdir -p "$OUTPUT/ui"
cp -a "$ROOT_DIR/src/LinuxApp/ui/." "$OUTPUT/ui/"
[[ -f "$OUTPUT/ui/index.html" ]] || { echo 'Erreur : ui/index.html absent après publication.' >&2; exit 1; }
chmod +x "$OUTPUT/ModRack-Launcher"
echo "Build terminé : $OUTPUT"
echo "Lancement : $OUTPUT/ModRack-Launcher"

if [[ "${1:-}" == "--package" ]]; then
  PACKAGE_DIR="$ROOT_DIR/dist"
  PACKAGE="$PACKAGE_DIR/ModRack-Launcher-linux-x64.tar.gz"
  mkdir -p "$PACKAGE_DIR"
  tar -czf "$PACKAGE" -C "$OUTPUT" .
  sha256sum "$PACKAGE" > "$PACKAGE.sha256"
  echo "Archive Linux créée : $PACKAGE"
fi
