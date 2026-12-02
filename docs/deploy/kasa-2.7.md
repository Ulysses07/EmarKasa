# Emar Kasa 2.7.0 — kayıt silme ve web POS komisyon oranı

Kaynak: 30 Kasım – 2 Aralık 2026 işleri. 2.6.0'dan bu yana EmarKasa#81–#87.

## Değişiklikler

- **Kayıt silme** (#81–#86): kredi, kanal geliri, aylık gider şablonu, alış (belgeleriyle birlikte), kredi kartı ve eski yinelenen gelir
  grubu gerekçe yazılarak silinebilir. Her silme denetim izine yazılır; kapalı ay korunur; kayda bağlı etkin başka kayıt varsa önce onun
  iptali istenir. Eski yinelenen gelir grubu yalnız bütün olarak silinir. Tasarımlar: [kredi](../specs/2026-11-30-kredi-silme.md),
  [kanal geliri](../specs/2026-11-30-kanal-geliri-silme.md), [aylık gider şablonu](../specs/2026-11-30-aylik-gider-sablonu-silme.md),
  [alış](../specs/2026-11-30-alis-silme.md), [kredi kartı](../specs/2026-11-30-kredi-karti-silme.md).
- **Web POS komisyon oranı** (#87): haftalık kanal gelirinde "Web POS ile gelen" tutarı girilir. Banka ekstresinde dağılım "Web POS oranı"
  seçilen satır (ör. WEBPOS komisyonu), o ayın kanal web POS tutarları oranında kanallara bölünür; pay kayıt anında hesaplanır ve sonra
  değişmez. Seçenek yalnız banka ekstresinin gelir/gider satırlarında vardır; ayın web POS tutarı girilmemişse kayıt reddedilir.
  [Tasarım](../specs/2026-12-01-webpos-komisyon-orani.md)

## Veritabanı

İki yeni migration (31 → 33):

- `20261130000100_EskiGelirGrubuSilme`: yalnız `TR_Gelenler_EskiGrup_Delete` tetikleyicisini kaldırır; tablo ve kayıt değişmez.
- `20261201000100_GelirWebPos`: `Gelenler` tablosuna `WebPosTutarTl` sütunu ekler (NOT NULL, varsayılan 0). Mevcut gelirler 0 olur.

Yeni tablo yoktur; hiçbir tablonun kayıt sayısı değişmez. Uygulama migration'dan önce kendi göç öncesi yedeğini alır. İki migration'ın
`Down` adımı bilerek desteklenmez: geri dönüşte doğrulanmış yedek kullanılır.

## İstemciler

- `minimumIstemci` **2.7.0**'a yükselir (`YonetimEndpoints.MinimumIstemci`; Windows ve iOS için aynı alt sınır). Gerekçe: 2.6.0 masaüstü
  kural formu "web POS oranı" kuralını düzenlerken onu sessizce "genel kasa"ya çevirir. Daha eski uygulama okumaya devam eder; kayıt
  değiştirmek istediğinde "Bu uygulama sürümü artık desteklenmiyor" yanıtı alır ve güncellemeyi ister.
- Windows 2.7.0 paketi [Windows desktop release](windows-exe.md) iş akışıyla (`v2.7.0-windows` taslağı) üretilir ve kararlı GitHub sürümü
  olarak yayımlanır; kurulu uygulama güncellemeyi oradan görür (kurulum Haftalık sayfasından yapılır).
- Web arayüzü sunucuyla birlikte güncellenir.
- iOS bu yayında güncellenmez (TestFlight imzası gerekir); alt sınır iOS için de 2.7.0'dır.

## Yayın sırası

1. `v2.7.0` etiketi; Windows paketinin `v2.7.0-windows` taslağıyla üretilmesi.
2. Sunucuda bağlamaların ve son yayın manifestinin (`/opt/kasa/releases/20261128-2.6.0/kasa-2.6.0-published.json`) doğrulanması.
3. Canlı verinin ayrı kopyasında 2.7.0 imajıyla açılış: `/health`, `/api/surum`, iki yeni migration, tablo kayıt sayıları değişmemeli;
   aynı kopyada 2.6.0 imajının yeni şemayla açıldığı da denenir (geri dönüş provası).
4. [Dağıtım rehberindeki](../../deploy/README.md) "Güncelleme" 2–8 (geri dönüş etiketi `kasa:geri-donus-2.7.0`), yükseltme öncesi anlık görüntü
   (`/opt/kasa/releases/<tarih>-2.7.0/pre-upgrade`), sonra aynı doğrulamalar canlıda. Yapay zekâ ayarı (`deploy/.env`) olduğu gibi kalır.
5. Windows taslağının kararlı sürüm olarak yayımlanması; masaüstü uygulamalarının güncellenmesi.

## Geri dönüş

Yeni sütunun varsayılanı olduğu ve kaldırılan tetikleyiciyi 2.6.0 kullanmadığı için 2.6.0 imajı yeni şemayla açılabilir (provada denenir):
rehberdeki "Geri dönüş" `kasa:geri-donus-2.7.0` etiketiyle uygulanır, yeni kayıtlar korunur ama web POS tutarları 2.6.0'da görünmez.
Şemayı da geri almak gerekirse `pre-upgrade` kopyası geri yüklenir; yükseltmeden sonra girilen kayıtlar o zaman kaybolur.
