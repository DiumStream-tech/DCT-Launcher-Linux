
#!/usr/bin/env bash
set -Eeuo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT="$ROOT_DIR/src/LinuxApp/LinuxApp.csproj"
OUTPUT="$ROOT_DIR/publish/linux-x64"

command -v dotnet >/dev/null 2>&1 || { echo "Erreur : .NET SDK est introuvable." >&2; exit 1; }
[[ -f "$PROJECT" ]] || { echo "Erreur : LinuxApp.csproj introuvable." >&2; exit 1; }

echo '==> Nettoyage des anciens fichiers de compilation...'
rm -rf "$ROOT_DIR/src/CoreLinux/bin" "$ROOT_DIR/src/CoreLinux/obj" \
       "$ROOT_DIR/src/LinuxApp/bin" "$ROOT_DIR/src/LinuxApp/obj"

echo '==> Restauration des dépendances Linux...'
dotnet restore "$PROJECT" -r linux-x64

echo '==> Compilation Release Linux...'
dotnet build "$PROJECT" -c Release -r linux-x64 --no-restore

echo '==> Publication Linux x64...'
rm -rf "$OUTPUT"
dotnet publish "$PROJECT" -c Release -r linux-x64 --self-contained false --no-restore -o "$OUTPUT"

[[ -f "$OUTPUT/ui/index.html" ]] || { echo 'Erreur : ui/index.html absent après publication.' >&2; exit 1; }

[[ -f "$OUTPUT/ui/linux-update-manager.js" && -f "$OUTPUT/ui/linux-update-manager.css" ]] || {
  echo 'Erreur : les fichiers du gestionnaire de mises à jour Linux sont absents.' >&2
  exit 1
}

[[ -f "$OUTPUT/modrack-launcher.png" ]] || {
  echo 'Erreur : l’icône PNG Linux est absente.' >&2
  exit 1
}

for size in 48x48 128x128 256x256; do
  if [[ ! -f "$OUTPUT/icons/$size/apps/modrack-launcher.png" ]]; then
    echo "Avertissement : icône Linux $size absente, ignorée."
  fi
done

chmod +x "$OUTPUT/ModRack-Launcher"

echo "Build terminé : $OUTPUT"
echo "Lancement : $OUTPUT/ModRack-Launcher"

if [[ "${1:-}" == "--package" ]]; then
  PACKAGE_DIR="$ROOT_DIR/publish"
  PACKAGE="$PACKAGE_DIR/ModRack-Launcher-linux-x64.tar.gz"

  mkdir -p "$PACKAGE_DIR"

  echo '==> Création de l’archive Linux...'
  tar -czf "$PACKAGE" -C "$OUTPUT" .

  echo '==> Génération SHA-256...'
  sha256sum "$PACKAGE" > "$PACKAGE.sha256"

  echo "Archive Linux créée : $PACKAGE"
  echo "SHA-256 créé : $PACKAGE.sha256"
fi
