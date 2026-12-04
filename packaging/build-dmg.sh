#!/usr/bin/env bash
# Build S3Viewer-<version>-<arch>.dmg from a self-contained publish directory.
# Usage: build-dmg.sh <publish-dir> <version> <arch> <icns> <out-dir>
set -euo pipefail

PUBLISH_DIR=$1 VERSION=$2 ARCH=$3 ICNS=$4 OUT_DIR=$5
APP_NAME="S3 Viewer"
STAGE=$(mktemp -d)
APP="$STAGE/$APP_NAME.app"

mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources" "$OUT_DIR"
cp -R "$PUBLISH_DIR"/. "$APP/Contents/MacOS/"
cp "$ICNS" "$APP/Contents/Resources/S3Viewer.icns"
chmod +x "$APP/Contents/MacOS/S3Viewer"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>$APP_NAME</string>
  <key>CFBundleDisplayName</key><string>$APP_NAME</string>
  <key>CFBundleIdentifier</key><string>com.s3viewer.app</string>
  <key>CFBundleExecutable</key><string>S3Viewer</string>
  <key>CFBundleIconFile</key><string>S3Viewer</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>LSMinimumSystemVersion</key><string>11.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSPrincipalClass</key><string>NSApplication</string>
</dict>
</plist>
PLIST

# Signing: use a Developer ID identity when provided, otherwise ad-hoc.
IDENTITY=${MACOS_SIGN_IDENTITY:--}
codesign --force --deep --options runtime --sign "$IDENTITY" "$APP" 2>/dev/null \
  || codesign --force --deep --sign "$IDENTITY" "$APP"

ln -s /Applications "$STAGE/Applications"
DMG="$OUT_DIR/S3Viewer-$VERSION-macos-$ARCH.dmg"
hdiutil create -volname "$APP_NAME" -srcfolder "$STAGE" -ov -format UDZO "$DMG"
echo "Created $DMG"
