# Emar Kasa 2.7.0 — kayıt silme ve web POS komisyon oranı

Kaynak: 30 Kasım – 2 Aralık 2026 işleri. 2.6.0'dan bu yana EmarKasa#81–#87.

## Canlı yayın durumu (2 Aralık 2026)

`v2.7.0` etiketi `a5ba1c5fc502a453178ef21e51153e86ab781d17` commit'ini gösterir (#88'in birleştirme commit'i). Sunucu bunun bir sonrasından,
`0ff1133d5c67960318a61b1cd896b11a3ca56a92` commit'inden (#89: .NET temel imaj özetleri) yayımlandı; uygulama kodu aynıdır, fark yalnız
Dockerfile'daki iki temel imaj özetidir. Kaynak arşivi o commit'in ağacından üretildi (SHA-256
`38df1c218cbe6e6d630c0dde090986fca020c7b2df3470e77ece5f744577bb59`). Canlı `/health` başarılıdır; `/api/surum` yanıtında `surum` **2.7.0**,
Windows ve iOS `minimumIstemci` **2.7.0**'dır. Çalışan imaj `sha256:8ee62971b528e798c3b2acc892028a7717e31f59f6fef2f92f8d27e5934c2885`; yayın
manifesti `/opt/kasa/releases/20261202-2.7.0/kasa-2.7.0-published.json` içindedir.

- **Ön denetim:** bağlamalar ve çalışan imaj 2.6.0 manifestiyle aynı, veritabanı bütünlüğü sağlam (31 migration, 57 tablo), diskte 45 GB boş.
- **Temel imaj denetimi:** ilk canlı hazırlık `deploy/temel_imaj.py`'de durdu; Microsoft `sdk:10.0.404` ve `aspnet:10.0.15` imajlarını aynı
  sürümle yeniden yayımlamıştı. Özetler #89 ile güncellendi; ilk denemenin kaynak ve prova dizinleri `-a5ba1c5` ekiyle yayın dizininde durur.
- **Prova:** canlı verinin ayrı kopyasında, dışa kapalı iç ağda 2.7.0 açıldı; migration 31 → 33, `TR_Gelenler_EskiGrup_Delete` kaldırıldı,
  hiçbir tablonun kayıt sayısı değişmedi, göç öncesi yedek oluştu, günlükte hata yok. Aynı migration'lı kopyanın ayrı bir kopyasında 2.6.0
  imajı da hatasız açıldı (geri dönüş provası).
- **Canlı:** eski konteyner durduruldu, veri dizini ve güvenlik günlüğü dosya özetleriyle `/opt/kasa/releases/20261202-2.7.0/pre-upgrade`
  altına kopyalandı; yeni imajla başlatıldı (kesinti 15 saniye). Uygulama migration'dan önce `kasa-goc-oncesi-20261202-143755-32c03ec2.zip`
  yedeğini aldı. Bağlamalar, `.env` ve yapay zekâ ayarı (açık) değişmedi; kayıt tabloları aynı, güvenlik günlüğünün kontrol dosyası tutarlı,
  günlükte hata yok.
- **Geri dönüş imajı:** 2.6.0 imajı `kasa:geri-donus-2.7.0` etiketiyle saklandı (`sha256:19d8f161…944b`); `imaj-geri-donus-etiketi.txt` ve
  `compose-onceki.yml` yayın dizinindedir.
- **Windows:** [v2.7.0-windows](https://github.com/Ulysses07/EmarKasa/releases/tag/v2.7.0-windows) kararlı sürüm olarak yayımlandı (`v2.7.0`
  commit'i; iş akışında açılış, kurulum ve güncelleme denemeleri geçti; imzasız). SHA-256: Setup
  `9eb0ff0545d58cbcfa339502c3d5d5a5dccb79f43fae177c3d879b852dfbb149`, full paket `da8dfdc88f443e40b8445a4e0e221e58ed3a969c881afa2faf9464fc9e83165e`,
  ZIP `39a3a683020a3805979f968bb51aaa99d27d93e76a00134a729d32aa6b637269`. Kurulu uygulama güncellemeyi buradan görür.
- **Doğrulanmayan:** gerçek kullanıcı girişi ve kayıt akışı (canlı şifreyle giriş yapılmadı), iPhone. Sunucu dışı yedek hâlâ yapılandırılmadı.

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
