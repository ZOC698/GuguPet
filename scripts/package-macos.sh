#!/usr/bin/env bash
set -euo pipefail

# Packages GuguPet.Desktop into a signed (ad-hoc) macOS .app bundle + .dmg
# and executes real-OS --self-test + --render-qa right from the packed .app.
# Usage: ./scripts/package-macos.sh <osx-arm64|osx-x64> [output-dir]

RID="${1:-osx-arm64}"
OUT_DIR="${2:-artifacts-macos}"
REPO_ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT_ABS="$(mkdir -p "$OUT_DIR" && cd "$OUT_DIR" && pwd)"

VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$REPO_ROOT/Directory.Build.props" | tr -d '[:space:]')"
if [[ -z "$VERSION" ]]; then
  echo "ERROR: Could not read Version from Directory.Build.props" >&2
  exit 1
fi

ARCH_LABEL="${RID#osx-}"
CF_NUM_VER="${VERSION%%-*}"
APP_NAME="GuguPet.app"
APP_DIR="$OUT_ABS/$APP_NAME"
PUBLISH_DIR="$OUT_ABS/publish-$RID"
DMG_STAGE="$OUT_ABS/dmg-stage-$RID"
DMG_NAME="GuguPet-macOS-${ARCH_LABEL}-v${VERSION}.dmg"
DMG_PATH="$OUT_ABS/$DMG_NAME"
QA_PNG="$OUT_ABS/qa-macos-${ARCH_LABEL}.png"

echo "=== Publishing GuguPet.Desktop for $RID (v$VERSION) ==="
rm -rf "$APP_DIR" "$PUBLISH_DIR" "$DMG_STAGE" "$DMG_PATH"

dotnet publish "$REPO_ROOT/src/GuguPet.Desktop/GuguPet.Desktop.csproj" \
  -c Release \
  -r "$RID" \
  --self-contained true \
  -p:PublishSingleFile=false \
  -p:DebugSymbols=false \
  -p:DebugType=None \
  -o "$PUBLISH_DIR"

echo "=== Assembling $APP_NAME bundle ==="
mkdir -p "$APP_DIR/Contents/MacOS" "$APP_DIR/Contents/Resources"
cp -R "$PUBLISH_DIR/"* "$APP_DIR/Contents/MacOS/"
chmod +x "$APP_DIR/Contents/MacOS/GuguPet"

# Build macOS .icns icon using built-in sips + iconutil
ICONSET="$OUT_ABS/AppIcon.iconset"
rm -rf "$ICONSET"
mkdir -p "$ICONSET"
SRC_ICON="$REPO_ROOT/Assets/gugu-icon.png"
for sz in 16 32 128 256 512; do
  sips -z "$sz" "$sz" "$SRC_ICON" --out "$ICONSET/icon_${sz}x${sz}.png" >/dev/null
  sz2=$((sz * 2))
  sips -z "$sz2" "$sz2" "$SRC_ICON" --out "$ICONSET/icon_${sz}x${sz}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$APP_DIR/Contents/Resources/AppIcon.icns"
rm -rf "$ICONSET"

cat > "$APP_DIR/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key>
  <string>GuguPet</string>
  <key>CFBundleDisplayName</key>
  <string>GuguPet</string>
  <key>CFBundleIdentifier</key>
  <string>com.gugupet.desktop</string>
  <key>CFBundleVersion</key>
  <string>${CF_NUM_VER}</string>
  <key>CFBundleShortVersionString</key>
  <string>${VERSION}</string>
  <key>CFBundleExecutable</key>
  <string>GuguPet</string>
  <key>CFBundleIconFile</key>
  <string>AppIcon</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>LSMinimumSystemVersion</key>
  <string>12.0</string>
  <key>LSUIElement</key>
  <true/>
  <key>NSHighResolutionCapable</key>
  <true/>
  <key>NSSupportsAutomaticGraphicsSwitching</key>
  <true/>
</dict>
</plist>
EOF

echo "=== Ad-hoc codesigning $APP_NAME ==="
codesign --force --deep --sign - "$APP_DIR"
codesign --verify --deep --strict "$APP_DIR"

echo "=== Running real macOS self-test & SkiaSharp Render QA ==="
"$APP_DIR/Contents/MacOS/GuguPet" --self-test "--render-qa=$QA_PNG"
if [[ ! -s "$QA_PNG" ]]; then
  echo "ERROR: Expected QA image at $QA_PNG" >&2
  exit 1
fi

echo "=== Creating compressed DMG ($DMG_NAME) ==="
mkdir -p "$DMG_STAGE"
cp -R "$APP_DIR" "$DMG_STAGE/"
ln -s /Applications "$DMG_STAGE/Applications"
cp "$REPO_ROOT/LICENSE" "$REPO_ROOT/ASSET_NOTICE.md" "$REPO_ROOT/PRIVACY.md" "$DMG_STAGE/"

hdiutil create \
  -volname "GuguPet v${VERSION}" \
  -srcfolder "$DMG_STAGE" \
  -ov \
  -format UDZO \
  "$DMG_PATH"

shasum -a 256 "$DMG_PATH" | awk -v name="$DMG_NAME" '{print toupper($1) "  " name}' > "$OUT_ABS/SHA256-macOS-${ARCH_LABEL}-v${VERSION}.txt"
echo "Packaged: $DMG_PATH"
cat "$OUT_ABS/SHA256-macOS-${ARCH_LABEL}-v${VERSION}.txt"
