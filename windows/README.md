# TaskDock

Windows 11 için ultra-hafif (~1–4 MB boşta bellek), her zaman elinin altında duran haftalık görev ve Jira yardımcı uygulaması.

## Kurulum (Tek Tıkla — Ekstra Program Gerekmez)

1. Bu sayfada **`Code → Download ZIP`** butonuna basıp dosyayı bir klasöre çıkar *(veya `git clone https://github.com/oziqx/Task-Bar.git`)*.
2. Klasörün içindeki **`kur-ve-calistir.bat`** dosyasına çift tıkla.
3. Windows'un yerleşik derleyicisiyle 1–2 saniyede `TaskDock.exe` otomatik oluşturulur ve uygulama açılır *(sağ üst köşenin biraz altında yüzen ikon görünür)*.
4. Sonraki kullanımlarda doğrudan oluşan **`TaskDock.exe`** dosyasına tıklayabilir veya panelden **Ayarlar → Windows ile otomatik başlat** seçeneğini açabilirsin.

> **Not:** Node.js, Python veya .NET SDK kurmanıza gerek yoktur; Windows 10/11'de yerleşik bulunan `.NET Framework 4.8` altyapısını kullanır.

---

## Özellikler
- **Sağ Kenar Yüzen İkon:** Sağ üst köşenin biraz altında, pencerelerin kapatma (`X`) tuşuna çarpmadan durur. Kalan açık görev sayısını mavi/mor rozetle, okunmamış Jira bildirim sayısını kırmızı rozetle gösterir; beklemede hafif saydamlaşır ve yukarı/aşağı sürüklenebilir.
- **Kompakt Açılır Panel & Sabitleme:** İkona tıklayınca yumuşak animasyonla açılır, dışarı tıklayınca veya `Esc` ile kapanır. Üstteki iğne ikonuyla sabitlenebilir; kapanıp açıldığında yazdığın taslaklar veya açık sekmen kaybolmaz.
- **5 Sütunlu Açılır/Kapanır Jira Görünümü & Sürükle-Bırak:**
  - Jira görevleri yukarıdan aşağıya **Daily Task → To Do → In Progress → In Review → Done** sırasıyla gruplanır *(son 14 günün Done görevleri dahil)*.
  - Varsayılan olarak **Daily Task** ve **To Do** açık, diğerleri kapalı gelir; her bölüm başlığına tıklayıp açıp kapatabilirsin ve tercihin otomatik hatırlanır.
  - **Sütunlar Arası Sürükle-Bırak:** Herhangi bir Jira görevini tutup başka bir sütunun üzerine (kapalı olsa bile, örn. `To Do → In Review`) sürükleyip bırakarak Jira'da anında statü geçişi yapabilirsin.
- **Filtreler:** Üst çubuktan **Tümü**, **Açık**, **Jira**, **Lokal** ve **Bitti** arasında tek tıkla geçiş yapılabilir.
- **Satır İçi Genişleyen Kartlar & Düzenlenebilir Yorum Kutuları:**
  - **Lokal görevler:** Başlık, notlar, öncelik (`Düşük` / `Orta` / `Yüksek`) ve gün (`Genel`, `Pzt`–`Cum`) anında düzenlenip otomatik kaydedilir.
  - **Jira görevleri:** Başlık ve açıklamayı düzenleyip **`Jira'ya Kaydet`** diyebilir, canlı **`JIRA DURUMU`** butonlarıyla statü değiştirebilir, checkbox ile `Done`'a çekebilir veya **`Jira'da Aç ↗`** ile tarayıcıda açabilirsin.
  - **Ayrı & Düzenlenebilir Yorum Kutucukları:** Görevdeki her yorum kendi ayrı kutucuğunda (yazar + tarih/saat) listelenir; bağımsız olarak kaydırılır, herhangi bir yorum kutucuğuna tıklanıp doğrudan Jira'da güncellenebilir (`Ctrl+Enter` / `Kaydet`) ve **`+`** butonuyla yeni yorum eklenebilir.
- **Çift Yönlü Jira Entegrasyonu (Cloud + Server / Data Center):**
  - Sana atanmış görevleri 3 dakikada bir arka planda (ekranı dondurmadan) eşitler; üstteki `↻` ikonuyla manuel yenilenebilir.
  - **Jira Bildirim Kutusu (`🔔`):** Görevine yeni bir yorum/mesaj geldiğinde, görevin kolonu/statüsü değiştiğinde veya sana yeni bir görev atandığında hem yüzen ikonda kırmızı bildirim rozeti hem de paneldeki zil ikonunda okunmamış sayısı görünür *(istersen Windows sağ alt popup uyarısıyla)*. Zile tıklayıp tüm bildirimleri görebilir, bir bildirime tıklayınca doğrudan ilgili göreve gidebilirsin.
  - Yeni görev eklerken **`Lokal`** veya **`Jira`** seçimi sorar.
  - **Otomatik Proje Algılama:** Proje kodunu boş bıraksan bile çalıştığın Jira projesini ve görev tipini otomatik algılar; yeni görevler Jira'da otomatik sıradaki ID ile sana atanmış şekilde açılır.
  - **Güvenlik:** API Token / PAT düz metin tutulmaz; Windows **DPAPI** (`ProtectedData`) ile yalnızca mevcut Windows oturumunun çözebileceği şekilde şifrelenir.
- **Ayarlar & Sistem Tepsisi:** Windows ile otomatik başlatma, Koyu / Açık tema, beklemede saydamlık, Jira popup bildirim tercihi, konum sıfırlama ve sistem tepsisi kısayolları.

---

## Jira Bağlantısı Kurulumu
1. Paneli aç → üstteki **Ayarlar (dişli)** ikonuna tıkla → **Jira Bağlantısı** sekmesine geç.
2. **Jira Cloud (`*.atlassian.net`):** `https://id.atlassian.com/manage-profile/security/api-tokens` üzerinden API token oluştur; URL, e-posta ve token'ı gir.
3. **Jira Server / Data Center:** Jira profilindeki **Personal Access Tokens (PAT)** bölümünden token oluştur; PAT kullanıyorsan e-posta alanını boş bırakabilirsin.
4. **Bağlantıyı Test Et** → **Kaydet & Eşitle** butonuna bas *(Proje Kodu alanı opsiyoneldir, otomatik algılanır)*.

## Veri Saklama
- Tüm lokal görevler, bildirim geçmişi ve şifrelenmiş ayarlar uygulamanın yanındaki `data\` klasöründe (`tasks.json`, `settings.json`, `notifications.json`) saklanır.
- Kodda değişiklik yapıp yeniden derlemek için `build.ps1` veya `kur-ve-calistir.bat` dosyasını çalıştırabilirsin.
