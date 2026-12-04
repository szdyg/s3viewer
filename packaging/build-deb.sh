#!/usr/bin/env bash
# Build s3viewer_<version>_<arch>.deb from a self-contained publish directory.
# Usage: build-deb.sh <publish-dir> <version> <deb-arch> <icon.png> <out-dir>
set -euo pipefail

PUBLISH_DIR=$1 VERSION=$2 DEB_ARCH=$3 ICON=$4 OUT_DIR=$5
ROOT=$(mktemp -d)
PKG=s3viewer

install -d "$ROOT/opt/$PKG" "$ROOT/usr/bin" "$ROOT/usr/share/applications" \
  "$ROOT/usr/share/icons/hicolor/512x512/apps" "$ROOT/DEBIAN" "$OUT_DIR"

cp -R "$PUBLISH_DIR"/. "$ROOT/opt/$PKG/"
chmod 755 "$ROOT/opt/$PKG/S3Viewer"
ln -s "/opt/$PKG/S3Viewer" "$ROOT/usr/bin/$PKG"
install -m 644 "$ICON" "$ROOT/usr/share/icons/hicolor/512x512/apps/$PKG.png"

cat > "$ROOT/usr/share/applications/$PKG.desktop" <<DESKTOP
[Desktop Entry]
Type=Application
Name=S3 Viewer
Comment=Desktop client for AWS S3 and S3-compatible services
Exec=/usr/bin/$PKG
Icon=$PKG
Terminal=false
Categories=Network;Utility;FileTransfer;
StartupWMClass=S3Viewer
DESKTOP

INSTALLED_KB=$(du -sk "$ROOT" | cut -f1)
cat > "$ROOT/DEBIAN/control" <<CONTROL
Package: $PKG
Version: $VERSION
Section: net
Priority: optional
Architecture: $DEB_ARCH
Maintainer: S3 Viewer Maintainers <noreply@users.noreply.github.com>
Installed-Size: $INSTALLED_KB
Depends: libc6, libfontconfig1, libx11-6, libice6, libsm6
Recommends: libsecret-tools, libicu74 | libicu72 | libicu70 | libicu67 | libicu66
Description: Cross-platform desktop client for AWS S3 and S3-compatible services
 Manage connections, buckets, objects, transfers, synchronization and
 advanced bucket configuration. Credentials are stored via Secret Service
 (secret-tool).
CONTROL

DEB="$OUT_DIR/${PKG}_${VERSION}_${DEB_ARCH}.deb"
dpkg-deb --root-owner-group --build "$ROOT" "$DEB"
echo "Created $DEB"
