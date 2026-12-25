# TaskDock for Linux (Debian / Ubuntu)

Debian ve Ubuntu masaüstü ortamları (GNOME, KDE, XFCE, MATE, Cinnamon vb.) için ultra-hafif (**native Python 3 + GTK 3 + Cairo**, Electron/Node yok), her zaman elinin altında duran haftalık görev ve Jira yardımcı uygulaması.

Windows 11 sürümüyle **birebir aynı özellik setine ve görsel tasarıma** sahiptir.

---

## Kurulum (Debian / Ubuntu)

### Seçenek 1 — Tek Komutla Kur ve Başlat (En Kolay)
```bash
chmod +x install-and-run.sh
./install-and-run.sh
```
Bu script:
- Eksikse sadece native sistem paketlerini (`python3-gi`, `python3-gi-cairo`, `gir1.2-gtk-3.0`, `gir1.2-ayatanaappindicator3-0.1`, `gir1.2-secret-1`, `libnotify-bin`) `apt` ile kurar,
- Uygulama menüsüne **TaskDock** kısayolu ekler,
- Uygulamayı anında başlatır.

### Seçenek 2 — `.deb` Paketi Oluşturup Kurma
```bash
chmod +x build-deb.sh
./build-deb.sh
sudo apt install ./taskdock_1.0.0_all.deb
```
Kurulumdan sonra terminalden `taskdock` yazarak veya uygulama menüsünden başlatabilirsin.

---

## Özellikler (Windows Sürümüyle %100 Birebir)
- **Sağ Kenar Yüzen İkon (Cairo RGBA):** Sağ üst köşenin biraz altında durur; tüm çalışma alanlarında (`stick`) görünür, görev çubuğunu kirletmez. Sol üstte kalan açık görev sayısı, sağ üstte okunmamış Jira bildirim sayısı rozet olarak görünür; beklemede hafif saydamlaşır ve dikey olarak sürüklenebilir.
- **Kompakt Açılır Panel & Sabitleme:** İkona tıklayınca açılır, dışarı tıklayınca veya `Esc` ile kapanır. Üstteki iğne (`📌`) ikonuyla sabitlenebilir; kapanıp açıldığında yazdığın taslaklar veya açık sekmen kaybolmaz.
- **5 Sütunlu Açılır/Kapanır Jira Görünümü & Sürükle-Bırak:**
  - Jira görevleri yukarıdan aşağıya **Daily Task → To Do → In Progress → In Review → Done** sırasıyla gruplanır *(son 14 günün Done görevleri dahil)*.
  - Varsayılan olarak **Daily Task** ve **To Do** açık, diğerleri kapalı gelir; tercihlerin otomatik kaydedilir.
  - **Sütunlar Arası Sürükle-Bırak:** Herhangi bir Jira görevini tutup başka bir sütunun (kapalı olsa bile, örn. `To Do → In Review`) üzerine bırakarak Jira'da anında statü geçişi yapabilirsin.
- **Filtreler:** Üst çubuktan **Tümü**, **Açık**, **Jira**, **Lokal** ve **Bitti** arasında tek tıkla geçiş.
- **Satır İçi Genişleyen Kartlar & Ayrı Düzenlenebilir Yorum Kutuları:**
  - **Lokal görevler:** Başlık, notlar, öncelik (`Düşük` / `Orta` / `Yüksek`) ve gün (`Genel`, `Pzt`–`Cum`) anında düzenlenip otomatik kaydedilir.
  - **Jira görevleri:** Başlık ve açıklamayı düzenleyip **`Jira'ya Kaydet`** diyebilir, canlı **`JIRA DURUMU`** geçiş butonlarına basabilir, checkbox ile `Done`'a çekebilir veya **`Jira'da Aç ↗`** ile tarayıcıda açabilirsin.
  - **Ayrı & Düzenlenebilir Yorum Kutucukları:** Görevdeki her yorum kendi kartında görünür, bağımsız kaydırılır (ana listeyi kaydırmaz), üzerine tıklanıp doğrudan Jira'da güncellenebilir (`Ctrl+Enter` / `Kaydet`) ve **`+`** butonuyla yeni yorum eklenebilir.
- **Jira Bildirim Kutusu (`🔔`):**
  - Arka planda 3 dakikada bir (ekranı dondurmadan) yeni yorumları, kolon değişikliklerini ve yeni atanan görevleri yakalar.
  - Hem yüzen ikonda kırmızı bildirim rozeti, hem paneldeki zil kutusu, hem de isteğe bağlı native Linux masaüstü bildirimi (`libnotify` / `notify-send`) sunar.
- **Çift Yönlü Jira Entegrasyonu (Cloud + Server / Data Center):**
  - Yeni görev eklerken **`Lokal`** veya **`Jira`** seçimi sorar.
  - **Otomatik Proje & Görev Tipi Algılama:** Proje kodunu boş bıraksan bile çalıştığın Jira projesini otomatik algılar.
  - **Güvenlik:** API Token / PAT düz metin tutulmaz; **Linux Secret Service (`libsecret` / GNOME Keyring / KWallet)** ile saklanır (keyring olmayan minimal ortamlarda `chmod 0600` makine-bağımlı korumalı depolamaya düşer).
- **Sistem Başlangıcı & Sistem Tepsisi:**
  - **Ayarlar → Sistem açılınca otomatik başlat** seçeneği standart XDG Autostart (`~/.config/autostart/taskdock.desktop`) kaydını yönetir.
  - Sistem tepsisinde (`AyatanaAppIndicator3` / `Gtk.StatusIcon`) çalışır.

---

## X11 & Wayland Notu
- **X11 (Ubuntu Xorg, Debian XFCE/MATE/Cinnamon/KDE X11):** Sağ üst yüzen ikon konumlandırması ve sürükleme doğrudan tam desteklidir.
- **Wayland:** Wayland protokolü pencere konumlandırmasını kısıtlar. `gtk-layer-shell` (`gir1.2-gtklayershell-0.1`) destekleyen ortamlarda (KDE Wayland, Sway, Hyprland, Wayfire vb.) yüzen ikon otomatik olarak sağ üst kenara sabitlenir; GNOME Wayland üzerinde ise üst çubuktaki **TaskDock sistem tepsisi ikonu** ile de tek tıkla açıp kapatabilirsin.

## Veri Saklama
- Tüm veriler standart XDG dizininde **`~/.local/share/taskdock/`** (`tasks.json`, `settings.json`, `notifications.json`) içinde `0700`/`0600` izinleriyle saklanır.
