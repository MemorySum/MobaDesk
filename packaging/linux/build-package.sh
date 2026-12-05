#!/usr/bin/env bash
# Builds portable tar.gz and .deb packages for Linux.
# Usage: build-package.sh <version> [rid] [output-dir]
#   rid defaults to linux-x64 (linux-arm64 is also supported).
set -euo pipefail

VERSION="${1:?usage: build-package.sh <version> [rid] [output-dir]}"
RID="${2:-linux-x64}"
OUT="${3:-installer/output}"

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
ARCH="${RID#linux-}"
PUB="$ROOT/build/linux-$ARCH"
STAGE="$ROOT/build/MobaDesk-$VERSION-linux-$ARCH"
DEBROOT="$ROOT/build/deb-$ARCH"

case "$ARCH" in
  x64) DEB_ARCH=amd64 ;;
  arm64) DEB_ARCH=arm64 ;;
  *) echo "unsupported linux arch: $ARCH" >&2; exit 1 ;;
esac

echo "== publish ($RID) =="
rm -rf "$PUB"
dotnet publish "$ROOT/src/MobaDesk/MobaDesk.csproj" \
  -c Release -f net10.0 -r "$RID" --self-contained true \
  -p:Version="$VERSION" -p:UseAppHost=true \
  -p:DebugType=None -p:DebugSymbols=false \
  -o "$PUB"

mkdir -p "$ROOT/$OUT"

echo "== portable tar.gz =="
rm -rf "$STAGE"
mkdir -p "$STAGE"
cp -a "$PUB/." "$STAGE/"
install -m644 "$ROOT/packaging/linux/MobaDesk.desktop" "$STAGE/MobaDesk.desktop"
install -m644 "$ROOT/src/MobaDesk/Assets/logo.png" "$STAGE/MobaDesk.png"
chmod +x "$STAGE/MobaDesk"
tar -C "$STAGE" -czf "$ROOT/$OUT/MobaDesk-$VERSION-linux-$ARCH.tar.gz" .

echo "== .deb =="
rm -rf "$DEBROOT"
mkdir -p "$DEBROOT/DEBIAN" \
         "$DEBROOT/usr/lib/mobadesk" \
         "$DEBROOT/usr/bin" \
         "$DEBROOT/usr/share/applications" \
         "$DEBROOT/usr/share/icons/hicolor/256x256/apps"

cp -a "$PUB/." "$DEBROOT/usr/lib/mobadesk/"
chmod +x "$DEBROOT/usr/lib/mobadesk/MobaDesk"
install -m644 "$ROOT/packaging/linux/MobaDesk.desktop" \
  "$DEBROOT/usr/share/applications/mobadesk.desktop"
install -m644 "$ROOT/src/MobaDesk/Assets/logo.png" \
  "$DEBROOT/usr/share/icons/hicolor/256x256/apps/mobadesk.png"

cat > "$DEBROOT/usr/bin/mobadesk" <<'LAUNCHER'
#!/bin/sh
exec /usr/lib/mobadesk/MobaDesk "$@"
LAUNCHER
chmod +x "$DEBROOT/usr/bin/mobadesk"

cat > "$DEBROOT/DEBIAN/control" <<CONTROL
Package: mobadesk
Version: $VERSION
Section: net
Priority: optional
Architecture: $DEB_ARCH
Depends: libgtk-3-0, libwebkit2gtk-4.1-0 | libwebkit2gtk-4.0-37
Maintainer: MobaDesk
Description: Multi-protocol remote server workspace
 SSH, SFTP, FTP/FTPS, RDP and Linux server monitoring client.
CONTROL

dpkg-deb --root-owner-group --build "$DEBROOT" \
  "$ROOT/$OUT/MobaDesk-$VERSION-linux-$ARCH.deb"

echo "== done =="
ls -lh "$ROOT/$OUT"/MobaDesk-"$VERSION"-linux-"$ARCH".*
