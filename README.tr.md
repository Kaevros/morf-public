<p align="center">
  <img src="src/Widgates/Assets/Brand/morf-256.png" alt="Morf" width="80" />
</p>

<h1 align="center">Morf</h1>

<p align="center">Windows için dinamik medya adası, uygulama sesleri, dosya rafı ve isteğe bağlı görev çubuğu.</p>

<p align="center">
  <a href="README.md">English</a> ·
  <a href="#başlangıç">Başlangıç</a> ·
  <a href="docs/BUILDING.md">Derleme</a> ·
  <a href="docs/PLAN.md">Yol haritası</a> ·
  <a href="LICENSE">MIT lisansı</a>
</p>

**Ctrl + Alt + M** ile Morf’u açıp çalan parçayı yönetin, uygulama seslerini ayarlayın veya yerel dosyaları pencereler arasında kopyalayın. Medya adasını serbest konumda kullanabilir veya ekran kenarına yerleştirebilirsiniz. İsteğe bağlı **Görev Adası**, ekranın altına Başlat, Hızlı Ayarlar, bildirimler ve takvim ekler.

**`0.3.3-preview`** · Açık depoda kaynak kod ve derleme adımları bulunur. Kurulum paketinin genel dağıtımı [yayın hazırlığında](docs/RELEASING.md) takip edilir.

## Görünüm

<table>
  <tr>
    <td align="center"><img src="docs/images/player-dark.png" alt="Oynatma ve ses denetimleriyle koyu temada dinamik ada" width="380" /></td>
    <td align="center"><img src="docs/images/mixer-dark.png" alt="Uygulamaların sesini ayrı ayarlayan karıştırıcı" width="440" /></td>
  </tr>
  <tr>
    <td align="center">Dinamik ada</td>
    <td align="center">Uygulama sesleri</td>
  </tr>
</table>

<p><img src="docs/images/player-capsule.png" alt="Ekran kenarında çalan parçanın adını gösteren Kapsül görünümü" width="210" /></p>

<details>
  <summary>Açık tema ve ayarlar</summary>
  <p><img src="docs/images/player-light.png" alt="Açık temada dinamik ada" width="380" /></p>
  <p><img src="docs/images/settings-light.png" alt="Morf görünüm ayarları" width="840" /></p>
</details>

Görüntüler Türkçe Morf arayüzünü örnek verilerle gösterir.

## Görev çubuğunu ayarlama

**Ayarlar → Görev Adası** bölümünü açıp ekranın alt kenarını nasıl kullanmak istediğinizi seçin.

| İstediğiniz davranış | Kullanılacak ayar |
| --- | --- |
| Windows görev çubuğunu kullanmak ve gizliyken durumu görmek | **Görev Adası** kapalı kalsın. Windows’ta görev çubuğunun otomatik gizlemesini, Morf’ta ise **Windows görev çubuğu gizliyken durum özeti** seçeneğini açın. |
| Pencere Morf çubuğuyla çakışınca alt kenarı boş bırakmak | **Görev Adası**’nı açıp **Akıllı gizleme**’yi seçin. Çubuğu geri getirmek için fareyi ekranın alt kenarına götürün. |
| Büyütülmüş pencerelerin Morf çubuğunun üstünde bitmesini sağlamak | **Görev Adası**’nı açıp **Çubuğa yer ayır** seçeneğini seçin. |

Durum özeti, Wi-Fi çekim gücünü veya ağ türünü, saati ve pili gösterir. Her öğe rengini kendi arka planına göre ayarlar. Tıklamalar alttaki uygulamaya gider. Görev çubuğu geri geldiğinde ve bir uygulama tam ekrana geçtiğinde özet gizlenir.

Windows’un gizli simgelerini görmek için Görev Adası’ndaki oku kullanın. Hızlı Ayarlar’da kalem düğmesiyle kartların sırasını değiştirebilirsiniz.

<table>
  <tr>
    <td align="center"><img src="docs/images/taskbar-settings-dark.png" alt="Görev Adası ayarları ve üstündeki Windows görev çubuğu durum özeti anahtarı" width="480" /></td>
    <td align="center"><img src="docs/images/quick-settings-dark.png" alt="Wi-Fi, Bluetooth, ekran, parlaklık ve ses denetimleriyle Morf Hızlı Ayarlar paneli" width="360" /></td>
  </tr>
  <tr><td align="center">Görev çubuğu tercihini seçin</td><td align="center">Çubuktan Hızlı Ayarlar’ı açın</td></tr>
</table>

## Özellikler

- **Medya denetimleri:** kaynak seçimi, oynat/duraklat, önceki/sonraki, zaman çizelgesi ve kaynağın desteklediği karıştırma/tekrar seçenekleri. Oynatma kaynak uygulamada sürer.
- **Uygulama sesleri:** Windows ses oturumları için ayrı ses düzeyi ve sessize alma, çıkış seçimi ve anlık değişiklik takibi. Uygulamaya özel çıkış atamak için Windows ayarları açılır.
- **Geçici dosya rafı:** yerel dosya ve klasörleri bırakın, sıralayın veya gruplayın; ardından başka pencereye kopya olarak sürükleyin ya da yapıştırmak için kopyalayın. Asıllar yerinde kalır.
- **Windows bildirimleri:** uygulama tercihleri, içerik gizleme, okunabilir metin, kaydırarak kapatma ve kaynak uygulamayı açma. WhatsApp sohbeti uygulama içinden seçilir. Canlı bildirimler MSIX sürümü ve Windows izni gerektirir.
- **Kapalı görünümler:** kapsül, ince çizgi, otomatik gizleme ve dinamik ada. Uygun görünür modlarda boşta saat gösterilir.
- **Zaman araçları:** oynatıcının altında geri sayım ve kronometre denetimleri, kapalı görünümde sayaç göstergesi. Kronometre yeniden açılışta kayıtlı süresinden duraklatılmış olarak devam etmeye hazırdır; geri sayım mevcut uygulama oturumu boyunca tutulur.
- **Görünüm ve davranış:** açık, koyu ve sistem temaları, renklendirilebilir Cam ve Yumuşak Cam, ayrı Liquid Glass seviyeleri, ekran seçimi ve azaltılmış hareket desteği.
- **Medya geçişi:** diğer kaynakları isteğe bağlı duraklatma ve Morf'un daha önce duraklattığı müziğe kontrollü dönüş.
- **Tarayıcı PiP:** **Ayarlar → Medya ve ses** bölümünde PiP’yi etkinleştirin ve **Eklentiyi kur** ile yerel uzantıyı hazırlayın. Standart tarayıcı penceresi, tıklayınca denetimleri gösteren çerçevesiz pencere ve gelişmiş tarayıcı oynatıcısı arasından seçim yapabilirsiniz. [Kurulum ve desteklenen akışlar](browser-extension/README.md)

**Ses çıkışları** görünümü mevcut Windows çıkışını en üstte gösterir. Çoklu ses oynatmayı açtıktan sonra sesi yansıtılacak ek cihazları seçebilirsiniz. Yansıtılan her akış, kendi sürgüsünü değiştirene kadar ana çıkış düzeyini izler; çoklu ses kapatıldığında bu özel düzeyler sıfırlanır. Bluetooth gecikmesi, cihaz saatleri ve korumalı/özel akışlar oynatmayı etkileyebilir. Fiziksel hoparlör + Bluetooth denemesi henüz tamamlanmadı.

## Başlangıç

### Gereksinimler

- Windows masaüstü. API tabanı **Windows 10 1809 / derleme 17763**; ana geliştirme ortamı Windows 11'dir. Her Windows sürümü ve edisyonunda uyumluluk doğrulanmış değildir.
- **Taşınabilir önizleme:** .NET Framework 4.8; derleme için 64 bit PowerShell.
- **SDK sürümü:** derleme için .NET 10 SDK; çalıştırma için ilgili .NET Desktop Runtime'ın desteklediği bir Windows sürümü.
- **Canlı bildirimler:** güvenilir şekilde imzalanmış MSIX ve açık Windows bildirim erişimi.

### Derleme ve çalıştırma

Depo kökünde Windows PowerShell kullanın:

```powershell
dotnet build src/Widgates/Widgates.csproj -c Release
dotnet run --project src/Widgates/Widgates.csproj -c Release --no-build
```

Windows'un .NET Framework derleyicisiyle taşınabilir önizleme:

```powershell
.\scripts\Build-InboxPreview.ps1
.\artifacts\inbox-preview\WindowsWidgates.exe
```

Kontroller, mevcut kullanıcıya kurulum ve bildirimli MSIX için [derleme belgesine](docs/BUILDING.md) bakın.

> Önceki önizleme dosyaları Kaspersky tarafından işaretlendi. Bunların yanlış pozitif olduğu kesinleştirilmedi. Başarılı derleme ve kontroller antivirüs bulgusunu çözmez; Morf'u çalıştırmak için korumayı kapatmayın. Ayrıntılar [yayın hazırlığında](docs/RELEASING.md).

### Temel kullanım

| İşlem | Denetim |
| --- | --- |
| Paneli aç/kapat | `Ctrl + Alt + M` |
| Ayarları aç | Dişli simgesi veya adaya sağ tıklama |
| Paneli açık tut | Sabitleme simgesi |
| Ses karıştırıcısını aç | Dikey sürgü simgesi |
| Geri sayım veya kronometreyi aç | Medya uygulaması başlatma menüsündeki saat simgesi |
| Parça değiştir | Önceki/sonraki düğmeleri veya açık parça alanını kaydırma |
| Paneli kapat | `Esc` |
| Uygulamadan çık | Ayarlar veya bildirim alanı menüsü; onay gerekir |

**Ayarlar → Kısayollar** bölümünden oynatma denetimlerine, Ayarlar’a ve Görev Adası’na tuş atayabilirsiniz. Oyun ve uygulama gizleme kuralları panel açılmasına göre önceliklidir.

## Veriler ve izinler

Morf mevcut kullanıcı yetkileriyle çalışır. Tercihler `%LOCALAPPDATA%\Morf` altında, raf ve bildirim metinleri bellekte tutulur. Raf en fazla **24 yerel yol** içerir ve çıkışta temizlenir. Dosya bırakmak aslını taşımaz. Pano yalnızca açık kopyalama işleminizle değişir.

Kronometre süresi, çalışırken alınan ara kayıtlarla birlikte yerel `stopwatch.state` dosyasına kaydedilir. Yeniden açılışta duraklatılmış olarak yüklenir; Morf kapalıyken geçen süre eklenmez. Sıfırlama kayıtlı süreyi temizler. Geri sayım durumu bellekte tutulur.

Raf; ağ yollarını, reparse point içeren yolları ve bazı bulut yer tutucularını kabul etmez. Eksik veya desteklenmeyen dosyalar çalıştırılmaz. Ses çoğaltma, oynatma çıkışının sesini bellekte okur; mikrofon kaydı özelliği değildir ve ses dosyası oluşturmaz.

Bildirimler açıkken paketli sürüm uygun Windows başlık tercihlerini geçici yönetebilir; kapatıldığında veya normal çıkışta önceki değerleri geri alır. Windows davranışına bağlı bu bütünleştirmenin kurtarma sınırları vardır. Etkinleştirmeden önce [gizlilik ve Windows bütünleştirmesini](docs/PRIVACY.md) okuyun.

## Mevcut sınırlar

- Medya kaynağı ve kullanılabilir komutlar, uygulamanın Windows'a sunduklarına bağlıdır. Tarayıcı sekmeleri tek oturumda birleşebilir.
- Taşınabilir sürüm canlı Windows bildirimi alamaz. Hızlı yanıt ve çağrı denetimi yoktur.
- Saydam yüzeyler Apple benzeri arka plan kırılması veya yerel bulanıklık garantisi sunmaz.
- Çoklu ses çıkışı eşitlemesi, fiziksel çoklu ekran/DPI geçişleri ve daha geniş Windows uyumluluğu için cihaz denemeleri gerekir.
- Tarayıcı eklentili pencere içinde video (PiP), geliştirme önizlemesidir. [Kurulum](browser-extension/README.md) ve [doğrulama sınırları](docs/PICTURE-IN-PICTURE.md): mağaza dağıtımı, geniş tarayıcı/cihaz desteği, masaüstlerine sabitleme ve pil ölçümleri henüz tamamlanmadı.

## Geliştirme

Morf **C#, WPF, Win32 ve Windows medya/Core Audio API'lerini** kullanır. Gömülü web çalışma zamanı gerektirmez.

```text
src/Widgates/            Uygulama ve gömülü görseller
tests/Widgates.Checks/   Regresyon, yerleşim ve Windows bütünleştirme kontrolleri
scripts/                Derleme, paketleme ve mevcut kullanıcı kurulum araçları
docs/                   Mimari, gizlilik, yayın rehberi ve ekran görüntüleri
```

[Katkı rehberi](CONTRIBUTING.md) ve [mimari](docs/ARCHITECTURE.md) ile başlayın. Derleme çıktıları, yerel test raporları ve geliştirme arşivleri Git'in dışında tutulan `artifacts/` klasöründedir.

## Lisans

[MIT](LICENSE) · Copyright © 2026 Mustafa Günay.
