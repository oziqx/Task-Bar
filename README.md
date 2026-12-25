# TaskDock

Windows 11 ve Linux (Debian / Ubuntu) için ultra-hafif, her zaman elinin altında duran haftalık görev ve çift yönlü Jira yardımcı uygulaması.

> İki işletim sistemi birbirine karışmayacak şekilde ayrı klasörlerde tutulur — kullandığın sisteme göre aşağıdaki klasöre girip tek adımda kurabilirsin.

---

## Hızlı Kurulum

### Windows 11 ([`windows/`](./windows))
1. Bu sayfada **`Code → Download ZIP`** yapıp çıkar *(veya `git clone https://github.com/oziqx/Task-Bar.git`)*.
2. **`windows/`** klasörünün içindeki **`kur-ve-calistir.bat`** dosyasına çift tıkla.
3. Ekstra SDK/program kurmadan (yerleşik `.NET Framework 4.8` ile) 1–2 saniyede `TaskDock.exe` derlenir ve açılır.
- Detaylı rehber: [`windows/README.md`](./windows/README.md)

### Linux — Debian / Ubuntu ([`linux/`](./linux))
1. Repoyu indir veya klonla:
   ```bash
   git clone https://github.com/oziqx/Task-Bar.git
   cd Task-Bar/linux
   ./install-and-run.sh
   ```
2. Eksikse yalnızca native GTK 3 / Python paketlerini `apt` ile kurar, uygulama menüsü kısayolunu ekler ve TaskDock'u başlatır.
3. İstersen kendi `.deb` paketini de oluşturabilirsin:
   ```bash
   ./build-deb.sh
   sudo apt install ./taskdock_1.0.0_all.deb
   ```
- Detaylı rehber: [`linux/README.md`](./linux/README.md)

---

## Depo Yapısı

```text
Task-Bar/
├── README.md              # Genel bakış ve hızlı kurulum
├── .gitignore             # Windows & Linux kullanıcı verilerini ve çıktıları hariç tutar
├── windows/               # Windows 11 native sürümü (C# · Win11 DWM + GDI+ · ~1–4 MB RAM)
│   ├── kur-ve-calistir.bat
│   ├── build.ps1
│   ├── README.md
│   └── src/
└── linux/                 # Debian / Ubuntu native sürümü (Python 3 · GTK 3 + Cairo)
    ├── install-and-run.sh
    ├── build-deb.sh
    ├── run.py
    ├── README.md
    └── taskdock/
```

---

## Ortak Özellikler (Windows & Linux %100 Birebir)
- **Sağ Kenar Yüzen İkon:** Sağ üst köşenin biraz altında durur; kalan açık görev sayısını ve okunmamış Jira bildirimlerini ayrı rozetlerle gösterir, beklemede hafif saydamlaşır ve dikey olarak sürüklenebilir.
- **5 Sütunlu Açılır/Kapanır Jira Görünümü & Sürükle-Bırak:** **Daily Task → To Do → In Progress → In Review → Done** sırasıyla gruplanır *(varsayılan: Daily Task & To Do açık, diğerleri kapalı)*. Görevleri kapalı sütunların üzerine bile sürükleyip bırakarak Jira'da anında statü geçişi yapabilirsin.
- **Filtreler:** **Tümü**, **Açık**, **Jira**, **Lokal** ve **Bitti** arasında tek tıkla geçiş.
- **Satır İçi Genişleyen Kartlar & Düzenlenebilir Yorumlar:** Başlık ve açıklama düzenleme, canlı **`JIRA DURUMU`** geçiş butonları, her yorumu ayrı kutucukta okuma/tıklayıp doğrudan Jira'da düzenleme (`Ctrl+Enter`) ve **`+`** butonuyla yeni yorum ekleme *(bağımsız kaydırma ile)*.
- **Jira Bildirim Kutusu (`🔔`):** Yorum/mesaj, kolon değişikliği ve yeni atanan görevleri 3 dakikada bir arka planda yakalar; yüzen ikon rozeti, zil bildirim kutusu ve isteğe bağlı masaüstü uyarısı sunar.
- **Çift Yönlü Jira Entegrasyonu (Cloud + Server / Data Center):** Yeni görev açarken **`Lokal`** veya **`Jira`** seçimi, otomatik proje & görev tipi algılama, güvenli token saklama *(Windows DPAPI / Linux Secret Service Keyring)*.
- **Sistem Başlangıcı & Sistem Tepsisi:** İşletim sistemi açılınca otomatik başlatma, Koyu / Açık tema, panel sabitleme ve taslak koruma.
