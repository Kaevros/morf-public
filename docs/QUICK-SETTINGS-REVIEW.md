# Morf Hızlı Ayarlar incelemesi

8 Aralık 2026. Gemini’nin 22 maddesi Görev Adası’nın mevcut çalışma ağacı ve Windows API sınırları üzerinden incelendi. Uygulama sırası panel ve ses senkronizasyonu, bağlantı işlemleri, ardından panel içi erişilebilirlik ve yerleşimdi.

| Gemini maddeleri | Değerlendirme ve uygulama |
| --- | --- |
| 1–2. Windows sistem karoları ve Gece Işığı | Uçak modu, Enerji tasarrufu, Gece ışığı, Yakın paylaşım ve Renk profili, ilgili Windows ayarını açık bir kullanıcı eylemiyle sunan Morf ayrıntı ekranına açılır. Windows Hızlı Ayarlar panelini açıp bir karoyu tetikleyen köprü kaldırıldı. Enerji tasarrufu kartı Windows’un bildirdiği durumu gösterir. [Windows Enerji Tasarrufu](https://learn.microsoft.com/en-us/windows-hardware/design/component-guidelines/energy-saver) |
| 3–5. Panel ömrü, z sırası ve açılış | İşlem veya bağlam menüsü bittikten sonra odak başka uygulamadaysa panel kapanır. Geçici panel normal z sırasında kalır. Hotspot, ağ, süreç ve ekran topolojisi okumaları arka planda çalışır. Geciken sonuçlar panel oturumu değiştiğinde atılır. |
| 6–8. Wi-Fi ve Bluetooth | Tek karonun ana alanı radyoyu açıp kapatır, kart içindeki ok ayrıntılara gider. Windows bildiriyorsa bağlı Wi-Fi adı gösterilir. Aynı isimli Bluetooth cihazları kimliğe göre ayrı tutulur ve tarama durumunu gösterir. Wi-Fi önce önbelleği gösterir, ardından tarar. İşlem sonrası önbellekten yenilenir, bağlantı kesme WLAN bildirimiyle doğrulanır. Yeni WPA2/WPA3 kişisel ağlarda kaydetme ve otomatik bağlanma ayrı tercihlerdir. Windows profili bağlantı başarılı olduktan sonra geçerli kullanıcı için ve daha önceki profili ezmeden kaydeder. Parola maskeli kalır ve Morf ayarlarına yazılmaz. |
| 9–13. Ek donanım ve sistem işlevleri | Ses çıkışları ve varsayılan cihaz Morf’ta listelenir, mevcut Ses Karıştırıcısı aynı görünümden açılır. Yansıt ekran modlarını, Yayınla kablosuz alıcı seçimini açar. Kalem düğmesi kart sırasını düzenler ve her bırakıştan sonra sıralamayı kaydeder. Varsayılan sistem ses çıkışını değiştirme, A2DP/HID bağlama ve ayırma, aksesuar pili, Yakın paylaşımın üç modunu seçme, erişilebilirlik araçlarını kapatma ve ekran başına ICC profili açık kalemlerdir. DDC/CI için fiziksel monitör doğrulaması gerekir. |
| 14–19. Arayüz ve hata durumları | Klavye odak çerçevesi, maskeli parola kutusunun teması, etkin karo vurgusu ve ayrıntı okları eklendi. Panel sağa hizalanır, ana listede ve ayrıntılarda birer kaydırma alanı kullanılır. Alt sıra pil bilgisi, Odak ve Windows Ayarları kısayollarını sunar. Parlaklık simgesi statiktir. Ses simgesi sürükleme sırasında güncellenir. Sistem ve hotspot karoları bekleme durumunu gösterir. Windows Wi-Fi konum erişimini reddederse izin ekranı açık bir kullanıcı eylemiyle açılır. |
| 20–22. Kaynak kullanımı ve canlı durum | Parlaklık sürüklemesi donanım yazımını bırakma anına toplar. Görünür panel, ses değişikliklerini ve varsayılan çıkış değişimini Core Audio olaylarıyla takip eder. Okuma için açılan uç nokta panel oturumunda yeniden kullanılır, panel kapanınca abonelikten çıkılır. Ses yazımı işlem bazında açılır ve görüntülenen uç nokta kimliğiyle doğrulanır. Ekran ve ağ olayları durumu yeniden okutur. Windows işlemleri kendi zaman aşımı mesajını kullanır. Harici Canlı Alt Yazı veya Hotspot durumunun her değişimi için canlı izleme kapsamı ayrıca doğrulanmalıdır. |

## Yerel doğrulama

### Gizli simgeler açılış ve odak düzeltmesi (9 Aralık 2026)

- `TaskbarNativeShell.OpenOverflowWindowAsync`, Windows görev çubuğu (`Shell_TrayWnd`) Morf tarafından gizlenmişken görünmeyen çubuk üzerinde 1 sn beklemek yerine doğrudan geçici görünürlüğe geçer ve Explorer XAML ağacının hazır olması için kısa yerleşim süresi bırakır.
- `TryInvokeOverflowButton` ve `InvokeAndWaitForOverflowAsync`, önceki `SWP_HIDEWINDOW` kapatmasından dolayı Explorer’ın `ShowHiddenIcons` düğmesinin açık (`ToggleState.On` / `Expanded`) durumunda takılı kalmasını sıfırlayıp tekrar tetikler.
- `TaskbarNativeShell.InvokeTrayIconAsync`, önbellekteki gizli taşma penceresinde simge bulunamadığında tam açma akışıyla bir kez yeniden dener ve Explorer’ın asenkron tıklama dağıtımı tamamlanmadan pencereyi gizlemez.
- `TaskbarIslandWindow`, gizli simge okuması sürerken gelen yinelenen tıklamaların etkin isteği iptal etmesini engeller; `TaskbarTrayWindow`, Explorer gizleme sonrası oluşan anlık kabuk odak geçişinde kendisini kapatmadan açılır.
- **Doğrulama (Windows `10.0.26300.0`, medya: yok):** `.NET 10 SDK` Release derlemesi (`Widgates.csproj` ve `Widgates.Checks.csproj`, 0 uyarı / 0 hata), `Inbox Preview` derlemesi (`scripts/Build-InboxPreview.ps1`, `/warnaserror`, 0 hata) ve standart çevrimdışı `Widgates.Checks.exe` paketi (yinelenen gizli simge tıklaması regresyon testi dahil, çıkış kodu 0) geçti. Etkileşimli masaüstünde gerçek Explorer taşma penceresi açma, simge tıklama ve sağ tık menüsü senaryoları henüz doğrulanmadı (`UNVERIFIED`).

### Yerel 0.3.3.65 güncellemesi

Gizli simgeler okunurken Görev Adası görünür kalır. Explorer’ın gizli simge penceresi, başka bir pencerenin arkasında kaldığında görüntü alma süresince odak almadan öne taşınır. Önceki görünürlük ve konumu işlem sonunda geri yüklenir. Windows build **26300.9974** üzerinde kurulu 0.3.3.64 ile 12 simgenin görüntüsü boş geldi. Düzeltmeyle ve kurulu 0.3.3.65 ile 12 simgenin tamamı görüntüsüyle okundu.

İki derlemede standart kontroller geçti. Native kontroller, üzeri kapalı simge hücrelerinin odak değiştirmeden okunmasını ve okuma sırasında akıllı gizlemenin beklemesini doğruladı. Normal gizli simgeler düğmesi akışında çubuk ve simge paneli birlikte görünür kaldı. İmzalı 0.3.3.65 yerel olarak kuruldu. Günlükler `artifacts/hidden-tray-65` altındadır.

### Yerel 0.3.3.64 güncellemesi

Wi-Fi ve Bluetooth ayrıntı okları ilgili kartın yüzeyinde yer alır. Alt çubuktaki kalemle kartları sürüklemek veya odaktaki kartı ok tuşlarıyla taşımak mümkündür. Sıra Morf ayarlarında saklanır. Windows’a ait sistem karoları kullanıcı seçtiğinde ilgili ayarı açar. Windows Enerji Tasarrufu anahtarının durumu okunabilir. Belgelenmiş güç modu değiştirme API’si ayrı bir Windows tercihini yönetir. [Windows Enerji Tasarrufu](https://learn.microsoft.com/en-us/windows-hardware/design/component-guidelines/energy-saver)

Windows 26H2, build **26300.9974** üzerinde .NET 10 ve Inbox Preview ayrı ayrı derlendi. İki derlemede de 521 standart, 55 native panel ve 44 native görev çubuğu kontrolü geçti. Sıralamanın kaydedilmesi ve yeniden yüklenmesi programatik olarak doğrulandı. Günlükler `artifacts/quick-tile-layout-64` altındadır.

### Önceki doğrulama

Windows 26H2, build **26300.9974**. .NET SDK **10.0.403** ve Inbox Preview ayrı derlendi. Her iki çalıştırmada da standart 521 kontrol, native panel 50 kontrol, ekran olayları 58 kontrol ve yerleşim 26 kontrol başarılı oldu. Ekran olayı testi Apple Music oturumunu gördü ve yapay ekran mesajları kullandı. İlk ekran testi, sabitlenmiş ada senaryosunda sabitleme düğmesini varsayılan kapalı ayarda bırakıyordu. Test senaryosu düğmeyi etkinleştirerek tekrar çalıştırıldı.

Native görev çubuğu testi iki derlemede de 42 kontrolü geçen koşular verdi. Son koşuda iki derleme de gizli durum özetindeki iki çubuklu Wi-Fi çizim kontrolünde durdu. Karşılaştırma için uygulama öncesi Inbox derlemesi de yeniden çalıştırıldı ve son koşuda ön plan odağı denetiminde durdu. Bu senaryo tekrarlanabilir bir geçiş olarak sayılmıyor.

Wi-Fi ve Bluetooth aygıt değişiklikleri, Windows karolarının gerçek durum değişiklikleri, fiziksel ekran geçişleri ve CPU/GPU tüketim farkı açık doğrulama kalemleridir. Yerel günlükler `artifacts/quick-settings-review` altındadır.

### Yerel 0.3.3.63 güncellemesi

Ağ değişikliği sıradayken biten önceki okuma artık görev çubuğuna veya gizli özete uygulanmaz. Geciken Wi-Fi okuması sırasında özeti kapatıp Ethernet durumu ile yeniden açan regresyon testi düzeltme öncesinde başarısız oldu, düzeltmeden sonra geçti.

Windows 26H2, build **26300.9974** üzerinde .NET 10 ve Inbox Preview için ayrı ayrı 521 standart, 44 native görev çubuğu ve 50 native panel kontrolü geçti. İmzalı MSIX yerel olarak kuruldu ve çalıştırıldı. Kurulu çalıştırılabilir dosya imzalı paketteki dosyayla eşleşti. Ayar, tema ve kronometre dosyalarının SHA-256 değerleri ilk açılış sonrasında aynı kaldı. Fiziksel bağlantı geçişleri ayrıca doğrulanmalıdır. Günlükler `artifacts/taskbar-network-63` altındadır.

## Sonraki doğrulama sırası

1. Fiziksel Wi-Fi ve Bluetooth üzerinde izin reddi, radyo açma, WPA2/WPA3 bağlantısı, kaydetme, otomatik bağlanma ve cihaz eşleştirme.
2. Harici ses tuşu, varsayılan USB/Bluetooth ses cihazı değişimi, hızlı sürükleme ve paneli işlemin ortasında kapatma. Ekran modu için fiziksel çoklu monitör ve farklı DPI. Aynı senaryoları Windows 10 ve Windows 11’de ayrı çalıştırma.
3. Donanım ve işletim sistemi kapsamı doğrulandıktan sonra ICC seçimi ve DDC/CI prototipi. Sistem varsayılan ses çıkışı, Bluetooth profilleri ve Windows’a ait diğer kontroller için desteklenen arayüz bulunduğunda doğrudan işlem ekleme.

## Microsoft başvuruları

[Core Audio ses bildirimi](https://learn.microsoft.com/en-us/windows/win32/api/endpointvolume/nn-endpointvolume-iaudioendpointvolumecallback) · [Wi-Fi konum erişimi](https://learn.microsoft.com/en-us/windows/win32/nativewifi/wi-fi-access-location-changes) · [WLAN profil kaydı](https://learn.microsoft.com/en-us/windows/win32/api/wlanapi/nf-wlanapi-wlansetprofile) · [DDC/CI donanım sınırları](https://learn.microsoft.com/en-us/windows/win32/api/highlevelmonitorconfigurationapi/nf-highlevelmonitorconfigurationapi-getmonitorbrightness) · [Ekran başına ICC profil listesi](https://learn.microsoft.com/en-us/windows/win32/api/icm/nf-icm-colorprofilegetdisplaylist)
