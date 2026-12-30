#!/usr/bin/env bash
set -euo pipefail

# Packages GuguPet.Desktop for Linux x64 (.AppImage + portable .tar.gz)
# and executes real-OS Xvfb --self-test, --render-qa, and --gui-smoke-test.
# Usage: ./scripts/package-linux.sh [output-dir]

OUT_DIR="${1:-artifacts-linux}"
REPO_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT_ABS="$(mkdir -p "$OUT_DIR" && cd "$OUT_DIR" && pwd)"

VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$REPO_ROOT/Directory.Build.props" | tr -d '[:space:]')"
if [[ -z "$VERSION" ]]; then
  echo "ERROR: Could not read Version from Directory.Build.props" >&2
  exit 1
fi

APPDIR="$OUT_ABS/GuguPet.AppDir"
TAR_NAME="GuguPet-Linux-x64-v${VERSION}.tar.gz"
TAR_PATH="$OUT_ABS/$TAR_NAME"
APPIMAGE_NAME="GuguPet-Linux-x64-v${VERSION}.AppImage"
APPIMAGE_PATH="$OUT_ABS/$APPIMAGE_NAME"
QA_PNG="$OUT_ABS/qa-linux-x64.png"
PANEL_PNG="$OUT_ABS/panel-linux-x64.png"

echo "=== Publishing GuguPet.Desktop for linux-x64 (v$VERSION) ==="
rm -rf "$APPDIR" "$TAR_PATH" "$APPIMAGE_PATH"
mkdir -p "$APPDIR/usr/bin" "$APPDIR/usr/share/applications" "$APPDIR/usr/share/icons/hicolor/256x256/apps"

dotnet publish "$REPO_ROOT/src/GuguPet.Desktop/GuguPet.Desktop.csproj" \
  -c Release \
  -r linux-x64 \
  --self-contained true \
  -p:PublishSingleFile=false \
  -p:DebugSymbols=false \
  -p:DebugType=None \
  -o "$APPDIR/usr/bin"

chmod +x "$APPDIR/usr/bin/GuguPet"
cp "$REPO_ROOT/Assets/gugu-icon.png" "$APPDIR/gugupet.png"
cp "$REPO_ROOT/Assets/gugu-icon.png" "$APPDIR/usr/share/icons/hicolor/256x256/apps/gugupet.png"
cp "$REPO_ROOT/LICENSE" "$REPO_ROOT/ASSET_NOTICE.md" "$REPO_ROOT/PRIVACY.md" "$APPDIR/usr/bin/"

cat > "$APPDIR/gugupet.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=GuguPet
Comment=Cross-platform 3D/2D desktop companion for Codex, DSH & Antigravity
Exec=GuguPet
Icon=gugupet
Categories=Utility;Amusement;
Terminal=false
EOF
cp "$APPDIR/gugupet.desktop" "$APPDIR/usr/share/applications/gugupet.desktop"

cat > "$APPDIR/AppRun" <<'EOF'
#!/usr/bin/env bash
HERE="$(dirname "$(readlink -f "$0")")"
exec "$HERE/usr/bin/GuguPet" "$@"
EOF
chmod +x "$APPDIR/AppRun"

echo "=== Running real Linux Xvfb self-test, Render QA & GUI smoke test ==="
if command -v xvfb-run >/dev/null 2>&1; then
  xvfb-run -a -s "-screen 0 1280x800x24" "$APPDIR/AppRun" --self-test "--render-qa=$QA_PNG"
  xvfb-run -a -s "-screen 0 1280x800x24" "$APPDIR/AppRun" --gui-smoke-test "--panel-qa=$PANEL_PNG"
else
  "$APPDIR/AppRun" --self-test "--render-qa=$QA_PNG"
fi

if [[ ! -s "$QA_PNG" ]]; then
  echo "ERROR: Expected QA image at $QA_PNG" >&2
  exit 1
fi

echo "=== Creating portable tarball ($TAR_NAME) ==="
tar -C "$APPDIR/usr" -czf "$TAR_PATH" --transform "s/^bin/GuguPet-Linux-x64-v${VERSION}/" bin

echo "=== Building AppImage ($APPIMAGE_NAME) ==="
APPIMAGETOOL=""
if command -v appimagetool >/dev/null 2>&1; then
  APPIMAGETOOL="$(command -v appimagetool)"
else
  APPIMAGETOOL="$OUT_ABS/appimagetool-x86_64.AppImage"
  curl -fsSL -o "$APPIMAGETOOL" \
    "https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage"
  chmod +x "$APPIMAGETOOL"
fi

ARCH=x86_64 APPIMAGE_EXTRACT_AND_RUN=1 "$APPIMAGETOOL" --no-appstream "$APPDIR" "$APPIMAGE_PATH"
chmod +x "$APPIMAGE_PATH"

{
  sha256sum "$APPIMAGE_PATH" | awk -v name="$APPIMAGE_NAME" '{print toupper($1) "  " name}'
  sha256sum "$TAR_PATH" | awk -v name="$TAR_NAME" '{print toupper($1) "  " name}'
} > "$OUT_ABS/SHA256-Linux-x64-v${VERSION}.txt"

echo "Packaged: $APPIMAGE_PATH and $TAR_PATH"
cat "$OUT_ABS/SHA256-Linux-x64-v${VERSION}.txt"
