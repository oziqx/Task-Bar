# TaskDock

Windows 11 için ultra-hafif (~1–4 MB boşta bellek), her zaman elinin altında duran haftalık görev ve Jira yardımcı uygulaması.

## Özellikler
- **Sağ Kenar Yüzen İkon:** Sağ üst köşenin biraz altında, pencerelerin kapatma (`X`) tuşuna çarpmadan durur. Kalan açık görev sayısını rozet olarak gösterir, beklemede hafif saydamlaşır ve yukarı/aşağı sürüklenebilir.
- **Kompakt Açılır Panel & Sabitleme:** İkona tıklayınca yumuşak animasyonla açılır, dışarı tıklayınca veya `Esc` ile kapanır. Üstteki iğne ikonuyla sabitlenebilir; kapanıp açıldığında yazdığın taslaklar veya açık sekmen kaybolmaz.
- **5 Sütunlu Açılır/Kapanır Jira Görünümü:**
  - Jira görevleri yukarıdan aşağıya **Daily Task → To Do → In Progress → In Review → Done** sırasıyla gruplanır *(son 14 günün Done görevleri dahil)*.
  - Varsayılan olarak **Daily Task** ve **To Do** açık, diğerleri kapalı gelir; her bölüm başlığına tıklayıp açıp kapatabilirsin ve tercihin otomatik hatırlanır.
- **Filtreler:** Üst çubuktan **Tümü**, **Açık**, **Jira**, **Lokal** ve **Bitti** arasında tek tıkla geçiş yapılabilir.
- **Satır İçi Genişleyen Kartlar:** Herhangi bir göreve tıkladığında satır akordeon gibi genişler:
  - **Lokal görevler:** Başlık, notlar, öncelik (`Düşük` / `Orta` / `Yüksek`) ve gün (`Genel`, `Pzt`–`Cum`) anında düzenlenip otomatik kaydedilir.
  - **Jira görevleri:** Başlık ve açıklamayı düzenleyip **`Jira'ya Kaydet`** diyebilir, canlı **`JIRA DURUMU`** butonlarıyla statü değiştirebilir, checkbox ile `Done`'a çekebilir veya **`Jira'da Aç ↗`** ile tarayıcıda açabilirsin.
- **Çift Yönlü Jira Entegrasyonu (Cloud + Server / Data Center):**
  - Sana atanmış görevleri 5 dakikada bir arka planda (ekranı dondurmadan) eşitler; üstteki `↻` ikonuyla manuel yenilenebilir.
  - Yeni görev eklerken **`Lokal`** veya **`Jira`** seçimi sorar.
  - **Otomatik Proje Algılama:** Proje kodunu boş bıraksan bile çalıştığın Jira projesini ve görev tipini otomatik algılar; yeni görevler Jira'da otomatik sıradaki ID ile sana atanmış şekilde açılır.
  - **Güvenlik:** API Token / PAT düz metin tutulmaz; Windows **DPAPI** (`ProtectedData`) ile yalnızca mevcut Windows oturumunun çözebileceği şekilde şifrelenir.
- **Ayarlar & Sistem Tepsisi:** Windows ile otomatik başlatma, Koyu / Açık tema, beklemede saydamlık, konum sıfırlama ve sistem tepsisi kısayolları.

## Jira Bağlantısı Kurulumu
1. Paneli aç → üstteki **Ayarlar (dişli)** ikonuna tıkla → **Jira Bağlantısı** sekmesine geç.
2. **Jira Cloud (`*.atlassian.net`):** `https://id.atlassian.com/manage-profile/security/api-tokens` üzerinden API token oluştur; URL, e-posta ve token'ı gir.
3. **Jira Server / Data Center:** Jira profilindeki **Personal Access Tokens (PAT)** bölümünden token oluştur; PAT kullanıyorsan e-posta alanını boş bırakabilirsin.
4. **Bağlantıyı Test Et** → **Kaydet & Eşitle** butonuna bas *(Proje Kodu alanı opsiyoneldir, otomatik algılanır)*.

## Çalıştırma & Derleme
- Doğrudan **`TaskDock.exe`** dosyasını çalıştırabilirsin (ekstra kurulum/runtime gerektirmez).
- Kaynak kodda değişiklik yaparsan **`build.ps1`** scriptini PowerShell ile çalıştırarak Windows 11'in yerleşik C# derleyicisiyle saniyeler içinde yeniden derleyebilirsin.
- Tüm lokal veriler uygulamanın yanındaki `data\` klasöründe (`tasks.json` ve `settings.json`) saklanır.
