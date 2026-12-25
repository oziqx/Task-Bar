#!/usr/bin/env bash
set -euo pipefail

DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

echo "=== TaskDock Linux (Debian / Ubuntu) Kurulum ==="

check_gtk() {
    python3 -c "import gi, cairo; gi.require_version('Gtk', '3.0'); from gi.repository import Gtk" 2>/dev/null
}

if ! check_gtk; then
    echo "Gerekli GTK3 / Python paketleri kuruluyor..."
    sudo apt-get update
    sudo apt-get install -y python3 python3-gi python3-gi-cairo gir1.2-gtk-3.0 libnotify-bin
fi

# Opsiyonel sistem tepsisi & GNOME Keyring paketleri (varsa sessizce geç)
for pkg in gir1.2-ayatanaappindicator3-0.1 gir1.2-secret-1; do
    if ! dpkg -s "$pkg" >/dev/null 2>&1; then
        sudo apt-get install -y "$pkg" >/dev/null 2>&1 || true
    fi
done

chmod +x "$DIR/run.py"

# Uygulama menüsü kısayolu oluştur
APP_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
mkdir -p "$APP_DIR"
cat > "$APP_DIR/taskdock.desktop" <<EOF
[Desktop Entry]
Type=Application
Name=TaskDock
Comment=Ultra-hafif haftalık görev ve Jira yardımcısı
Exec=python3 "$DIR/run.py"
Terminal=false
Categories=Utility;Office;
StartupNotify=false
EOF

echo "TaskDock başlatılıyor..."
nohup python3 "$DIR/run.py" >/dev/null 2>&1 &
disown || true
echo "Hazır! Sağ üst kenarda yüzen simge ve sistem tepsisinde TaskDock görünecektir."
