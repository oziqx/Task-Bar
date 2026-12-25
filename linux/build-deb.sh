#!/usr/bin/env bash
set -euo pipefail

DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
VERSION="1.0.0"
PKG_NAME="taskdock_${VERSION}_all"
BUILD_DIR="$DIR/build_deb/$PKG_NAME"

rm -rf "$DIR/build_deb"
mkdir -p "$BUILD_DIR/DEBIAN"
mkdir -p "$BUILD_DIR/usr/share/taskdock/taskdock"
mkdir -p "$BUILD_DIR/usr/bin"
mkdir -p "$BUILD_DIR/usr/share/applications"

cp "$DIR/run.py" "$BUILD_DIR/usr/share/taskdock/run.py"
cp "$DIR/taskdock/"*.py "$BUILD_DIR/usr/share/taskdock/taskdock/"
chmod 755 "$BUILD_DIR/usr/share/taskdock/run.py"

cat > "$BUILD_DIR/usr/bin/taskdock" <<'EOF'
#!/usr/bin/env bash
exec python3 /usr/share/taskdock/run.py "$@"
EOF
chmod 755 "$BUILD_DIR/usr/bin/taskdock"

cat > "$BUILD_DIR/usr/share/applications/taskdock.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=TaskDock
Comment=Ultra-hafif haftalık görev ve Jira yardımcısı
Exec=/usr/bin/taskdock
Terminal=false
Categories=Utility;Office;
StartupNotify=false
EOF

cat > "$BUILD_DIR/DEBIAN/control" <<EOF
Package: taskdock
Version: ${VERSION}
Section: utils
Priority: optional
Architecture: all
Depends: python3 (>= 3.8), python3-gi, python3-gi-cairo, gir1.2-gtk-3.0
Recommends: gir1.2-ayatanaappindicator3-0.1, gir1.2-secret-1, libnotify-bin
Maintainer: TaskDock Contributors
Description: Ultra-lightweight floating weekly task and Jira widget for Linux
 Floating right-edge weekly task manager and bidirectional Jira companion
 with 5-column collapsible board, drag-and-drop transitions, editable comment
 cards, and Jira notification center.
EOF

dpkg-deb --build "$BUILD_DIR" "$DIR/${PKG_NAME}.deb"
rm -rf "$DIR/build_deb"
echo "Paket oluşturuldu: $DIR/${PKG_NAME}.deb"
echo "Kurmak için: sudo apt install ./${PKG_NAME}.deb"
