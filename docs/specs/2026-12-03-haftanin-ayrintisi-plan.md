# Haftanın ayrıntısı — uygulama planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Haftalık'ta seçilen hafta için kanal kanal ödenenler, ödenecekler (gecikmişler dahil) ve tahmini hafta sonu; masaüstü, web ve telefonda, ortaklar salt okunur.

**Architecture:** Yeni salt okunur uç `GET /api/rapor/hafta?tarih=` ve onu kuran `HaftaAyrintisiServisi`. Ödenenler ve özet, Kasa kontrolündeki hareket dökümünün (bugünle sınırlı `HesapServisi.Dokum` → `HesapMotoru.KasaHareketleri`) aynısından gelir; böylece haftalık raporla aynı kural kullanılır. Ödenecekler mevcut takip okumalarından (çek, kart ekstresi, kredi taksidi, aylık gider, ileri tarihli gider) toplanır. Veri modeli ve mevcut raporlar değişmez.

**Tech Stack:** .NET 10, ASP.NET Core minimal API, EF Core SQLite, .NET MAUI (Windows/iOS), CommunityToolkit.Mvvm, xUnit; web arayüzü düz JS + Node testleri (Kasa.Api.Ui.Tests), uçtan uca Playwright (Kasa.Ui.E2E).

**Spec:** `docs/specs/2026-12-03-haftanin-ayrintisi.md` (önce onu okuyun: kurallar, ödenecekler tablosu, gecikmiş sınırı, ileri tarihli kayıtlar, kabul).

## Global Constraints

- Yeni NuGet/npm paketi, göç (migration) ve sürüm değişikliği yok; yayın yapılmaz. `Kasa.Api.Tests/Altin/rapor-altin.json` değişmez; hiçbir mevcut uç ya da rapor rakamı değişmez.
- Ödenenlerin her kanal sütun toplamı, aynı haftanın bugünle sınırlı haftalık rakamındaki o kanalın Giden'ine birebir eşittir; ödenenler kanal + "Kanal dışı" toplamı ToplamGiden'e eşittir. İkinci bir hesap kuralı yazılmaz.
- Bir kalem hem ödenen hem ödenecek olmaz. Kanal payı bilinmiyorsa "Kanal dışı"na yazılır, uydurulmaz.
- Hafta = `DonemUretici` dönemi (pazartesi–pazar, ay sonunda kesilir). İleriye en çok 8 hafta (bugün + 56 gün) bakılır.
- Sabit iletiler: "En çok 8 hafta ileriye bakılabilir.", "Tarih takip başlangıcından önce olamaz.", "Ekstre henüz kesilmedi, tutar artabilir.", "Bu hafta ödeme yok.", "Bu haftaya vadesi düşen ödeme yok.", "Bugüne kadar girilmiş gelir ve giderle." (bu hafta özetinin ve tahminin notu).
- Kod değerleri yalnız `Kasa.Core/Kodlar.cs` sabitlerinden (Kodlar ad alanında yalnız `public const string`; MimariTests). Kasa.App.Core'da `using Kasa.Core;` yazılmaz (gerekirse tür takma adı).
- İzleyici (`Finans` yetkisi) okur; ekranda hiçbir yazma eylemi yok.
- CI biçim denetimi: `dotnet format whitespace --folder . --exclude '**/bin/' '**/obj/' --verify-no-changes`; MAUI lint: XAML satırı 200 karakteri aşmaz (`bash .github/scripts/maui-lint.sh`). Web: `node --test Kasa.Api.Ui.Tests/*.test.mjs`, `npm run lint:web --prefix Kasa.Ui.E2E`, `npm run format:web:check --prefix Kasa.Ui.E2E`. `replaceChildren`/`append`'e dizi ya da boş değer verilmez.
- Depo herkese açık: testler uydurma veriyle. Commit mesajları `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` ile biter; push yapılmaz.

## Review Focus

1. Ay sonunda kesilen hafta (ör. 28–31 Aralık ve 1–3 Ocak ayrı dönem): ödenenler ve ödenecekler doğru döneme düşmeli → Task 1 `Ay_sonunda_kesilen_haftanin_donemi_dogru` ve Task 2 `Ay_sonunda_kesilen_haftada_odenecekler_dogru_donemde`.
2. Bu haftanın bugünden önceki gününe vadeli kredi taksidi kendiliğinden işlendiği için ödenenlerde olmalı, ödeneceklerde olmamalı → Task 2 `Bugunden_onceki_taksit_odenende_sonraki_odenecekte`.
3. Kısmen ödenmiş çek yalnız kalan tutarıyla ödenecek olmalı → Task 2 `Kismen_odenmis_cekte_kalan_tutar`.
4. Pasif kanalın o haftadaki payı kaybolmamalı (sütun görünür) → Task 1 `Pasif_kanalin_payi_sutunda_gorunur`.
5. Aynı kart ekstresi hem gecikmiş hem bu hafta olarak iki kez listelenmemeli → Task 2 `Kart_ekstresi_bir_kez_listelenir`.

---

### Task 1: Haftanın ayrıntısı ucu — ödenenler, özet, dönem (sunucu)

**Files:**
- Create: `Kasa.Api/Servisler/HaftaAyrintisiServisi.cs`, `Kasa.Api/HaftaAyrintisiDtos.cs`
- Modify: `Kasa.Core/Kodlar.cs` (`HaftaDurumlari`), `Kasa.Api/RaporEndpoints.cs`, `Kasa.Api/Program.cs` (servis kaydı, mevcut desenle), `Kasa.Api.Tests/Altin/uc-envanteri.txt`
- Test: Create `Kasa.Api.Tests/HaftaAyrintisiTests.cs`

**Interfaces:**
- Produces:
  - `public static class HaftaDurumlari { public const string Gecmis = "Gecmis", BuHafta = "BuHafta", Gelecek = "Gelecek"; }` (Kodlar).
  - DTO'lar (Kasa.Api/HaftaAyrintisiDtos.cs):
    `public record HaftaKanalTutari(string Kanal, decimal Tutar);`
    `public record HaftaKalemiDto(DateOnly Tarih, string Aciklama, string Kaynak, string? GiderTuru, bool Otomatik, bool Gecikmis, string? Not, IReadOnlyList<HaftaKanalTutari> Kanallar, decimal KanalDisi, decimal Toplam);`
    `public record HaftaOzetiDto(IReadOnlyList<KanalHaftalik> Kanallar, decimal ToplamGelen, decimal ToplamGiden, decimal KasaSonucu, decimal KasaDevir);` (mevcut haftalık satır tipleriyle)
    `public record HaftaToplamlariDto(IReadOnlyList<HaftaKanalTutari> Odenen, decimal OdenenKanalDisi, IReadOnlyList<HaftaKanalTutari> Odenecek, decimal OdenecekKanalDisi);`
    `public record HaftaTahminiDto(IReadOnlyList<HaftaKanalTutari> Kanallar, decimal KanalDisi, decimal GenelKasa);`
    `public record HaftaAyrintisiDto(DateOnly Baslangic, DateOnly Bitis, string Durum, IReadOnlyList<string> Kanallar, HaftaOzetiDto? Ozet, IReadOnlyList<HaftaKalemiDto> Odenenler, IReadOnlyList<HaftaKalemiDto> Odenecekler, HaftaToplamlariDto Toplamlar, HaftaTahminiDto? Tahmin);`
  - `public sealed class HaftaAyrintisiServisi(KasaDbContext db, HesapServisi hesap)` → `public HaftaAyrintisiDto Hafta(DateOnly tarih, CancellationToken ct)`; Task 2 aynı sınıfa `Odenecekler`/`Tahmin` ekler (aynı dosya ya da `partial` ikinci dosya).
  - `GET /api/rapor/hafta?tarih=YYYY-MM-DD`: `/rapor/haftalik` ile aynı grup ve yetki. Tarih > bugün + 56 → 400 `errors["tarih"]` = "En çok 8 hafta ileriye bakılabilir."; tarih < takip başlangıcı → 400 "Tarih takip başlangıcından önce olamaz.".
- Kurallar: dönem = `DonemUretici.Uret(ayBaşı, aySonu)` içinde tarihi içeren dönem. Durum: Bitiş < bugün → Gecmis; Başlangıç ≤ bugün ≤ Bitiş → BuHafta; Başlangıç > bugün → Gelecek. Özet ve ödenenler bugünle sınırlı yüklemeden (`HesapServisi.Dokum` ve aynı `Yukle(takip, bugun)` ile `HesapMotoru.HaftalikHesapla`); Gelecek'te özet null, ödenenler boş. Ödenenler: dönemde (ve bugüne kadar) `Islem` taşıyan döküm satırları, aynı `KaynakAnahtari` tek satır; kanal tutarı = −KanalEtkisi, Toplam = −GenelKasaEtkisi toplamı, KanalDisi = Toplam − kanal tutarları; `Kaynak` = `KasaDokumu.Tur`, `Otomatik` = `KasaDokumu.Otomatik`, `GiderTuru` = satırın türü, `Aciklama` döküm açıklamasıyla aynı; iade/eksi satırlar dahil. Sıra: tarih, sonra Toplam büyükten. `Kanallar`: raporun kanal sırası; pasif kanal o hafta tutarı varsa dahil. Task 1'de `Odenecekler` boş liste, `Tahmin` null, toplamların ödenecek kısmı 0.

- [ ] **Step 1: Failing tests yaz** (`HaftaAyrintisiTests`; tutarlar uydurma):
  - `Gecmis_haftanin_odenen_sutunlari_haftalik_raporun_gideriyle_ayni`: aynı geçmiş haftada tek kanallı ve çok kanallı elle gider, Ortak gider, sabit gider, aylık gider ödemesi, takipli kart ödemesi, işlenmiş takipli kredi taksidi, verilen çek ödemesi → her kanal sütun toplamı = `/api/rapor/haftalik` o dönemin Giden'i; kanal + KanalDisi = ToplamGiden.
  - `Ayni_kaynagin_kanal_paylari_tek_satirda`; `Ortak_ve_sabit_gider_kanal_disi_sutununda`; `Iade_eksi_satiri_toplamlari_bozmaz`.
  - `Bu_haftanin_ozeti_bugune_kadar_ileri_tarihli_gider_odenenlerde_degil` (bugünden sonraya tarihli elle gider ödenenlerde yok; özet Giden'i onu içermez).
  - `Gelecek_haftada_ozet_yok_odenenler_bos`; `Sekiz_haftadan_ileri_400`; `Takip_baslangicindan_once_400`.
  - `Ay_sonunda_kesilen_haftanin_donemi_dogru` (ayın son günü → dönem ay sonunda biter; ertesi günü ayrı dönem).
  - `Pasif_kanalin_payi_sutunda_gorunur`; `Izleyici_okur` (izleyici 200; kimliksiz isteğin yanıtı `/rapor/haftalik` ile aynı).
- [ ] **Step 2:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~HaftaAyrintisi"` → FAIL (RED çıktısını kaydet).
- [ ] **Step 3: Uygula** (Interfaces ve kurallar).
- [ ] **Step 4:** aynı komut PASS; uç envanterini `KASA_UC_ENVANTERI_YAZ=1 dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~UcEnvanteri"` ile yenile, değişkensiz yeniden koş → PASS; `dotnet test Kasa.Api.Tests` tam PASS (rapor-altin.json değişmeden); `dotnet test Kasa.Sozlesme.Tests --filter "FullyQualifiedName~MimariTests"` 7/7.
- [ ] **Step 5: Commit** `feat(rapor): haftanın ayrıntısı ucu, ödenenler ve özet`

### Task 2: Ödenecekler, gecikmişler ve tahmini hafta sonu (sunucu)

**Files:**
- Modify: `Kasa.Api/Servisler/HaftaAyrintisiServisi.cs` (ya da `HaftaAyrintisiServisi.Odenecekler.cs`), `Kasa.Core/Kodlar.cs` (`HaftaOdenecekTurleri`), `Kasa.Api/AylikGiderEndpoints.cs` (ay satırlarını kuran kodu `internal static IReadOnlyList<AylikGiderSatirDto> AySatirlari(KasaDbContext db, int yil, int ay)` olarak çıkar; uç onu kullanır, davranışı aynı), `Kasa.Api/FinansTakipServisi.cs` (tek ekstrenin kanal payları)
- Test: Create `Kasa.Api.Tests/HaftaOdeneceklerTests.cs`

**Interfaces:**
- Consumes: Task 1 DTO'ları ve servis.
- Produces:
  - `public static class HaftaOdenecekTurleri { Cek, KartEkstresi, KrediTaksidi, AylikGider, IleriTarihliGider }` (değerler MimariTests'le çakışmayacak biçimde; mevcut sabit değerlerden biri aynı anlamdaysa onu kullanın). Ödenecek kalemin `Kaynak`'ı bunlardan biri.
  - `internal static IReadOnlyList<TakipKanalPayi> EkstreKanalPaylari(TakipHesapBaglami b, int kartId, int ekstreId)` (FinansTakipServisi): mevcut `KalanKartBorcPaylari` yönteminin yalnız o ekstrenin kalan taksitleriyle sınırlanmış hâli; kuruş dağıtımı aynı yardımcıyla.
- Kurallar (spec "Ödenecekler" tablosu ve "Gecikmiş"): dönemin vadesi içindeki ve (BuHafta'da) bugünden önce vadesi geçmiş ödenmemiş kalemler:
  - verilen çek ve senet (`CekServisi.Oku`): teminat değil, kalan > 0, durumu Portföyde/Kısmen ödendi/Karşılıksız; tutar = kalan; kanal = çekin kanalı, yoksa KanalDisi; Aciklama "Çek / {kişi} / {no}" (senette "Senet").
  - takipli kart ekstresi (`FinansTakipServisi.Kart`): kalan > 0, `SonOdemeTarihi` dönemde; kesim tarihi bugünden sonraysa `Not` = "Ekstre henüz kesilmedi, tutar artabilir."; gecikmiş yalnız kesilmiş ekstrede; bir ekstre bir kez listelenir.
  - takipli kredi taksidi: durumu Bekliyor (tarihi bugünden sonra), tarihi dönemde; dağılım taksidin saklanan dağılımı, yoksa KanalDisi; gecikmiş yok (tarihi gelen kendiliğinden işlenir).
  - aylık gider (`AySatirlari`): durumu Planlandı, planlanan tarih dönemde; gecikmiş yalnız kapatılmamış aylar (takip başlangıcı ayından bu aya); `Genel` dağılım KanalDisi.
  - ileri tarihli gider: tam (sınırsız) yüklemede `KaynakAnahtari` "Islem:" ile başlayan, tarihi bugünden sonra ve dönemde olan satırlar (aynı kaynak tek satır, döküm kuralıyla kanal/KanalDisi).
  - Sıra: gecikmişler önce, sonra vade, sonra Toplam büyükten. Gecmis durumunda ödenecekler boş.
  - Tahmin (yalnız BuHafta): kanal başına = özet Devir − o kanalın ödenecek payları; KanalDisi = ödeneceklerin KanalDisi toplamı; GenelKasa = özet KasaDevir − bütün ödeneceklerin Toplam'ı. Toplamlar'ın ödenecek kısmı doldurulur.

- [ ] **Step 1: Failing tests yaz** (`HaftaOdeneceklerTests`):
  - `Acik_verilen_cek_vadesindeki_haftada_cekin_kanaliyla`; `Teminat_cek_sayilmaz`; `Karsiliksiz_verilen_cek_sayilir`; `Kanalsiz_cek_kanal_disi`; `Kismen_odenmis_cekte_kalan_tutar`.
  - `Kalanli_kart_ekstresi_son_odeme_haftasinda_harcama_paylariyla`; `Kesilmemis_ekstre_notla_gorunur`; `Kart_ekstresi_bir_kez_listelenir`.
  - `Bugunden_onceki_taksit_odenende_sonraki_odenecekte` (aynı haftada iki taksit).
  - `Planlanmis_aylik_gider_odenecek_odeninca_odenenlere_gecer`.
  - `Ileri_tarihli_gider_odenecek_sayilir_iki_kez_dusulmez`.
  - `Gecikmis_cek_ve_aylik_gider_bu_haftada_gecmis_haftada_degil`; `Kapatilmis_ayin_plani_gecikmis_sayilmaz`.
  - `Ay_sonunda_kesilen_haftada_odenecekler_dogru_donemde`.
  - `Tahmini_hafta_sonu_devirden_kalan_odenecekler_dusulerek` (yalnız bu hafta; geçmiş ve gelecekte Tahmin null).
  - `Aylik_gider_ucu_davranisi_degismedi` (çıkarılan `AySatirlari` ile `/api/aylik-giderler` yanıtı öncekiyle aynı alanlar).
- [ ] **Step 2:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~HaftaOdenecekler"` → FAIL.
- [ ] **Step 3: Uygula.**
- [ ] **Step 4:** aynı komut PASS; `dotnet test Kasa.Api.Tests` tam PASS; MimariTests 7/7.
- [ ] **Step 5: Commit** `feat(rapor): haftanın ödenecekleri, gecikmişler ve tahmini hafta sonu`

### Task 3: İstemci sözleşmesi ve görünüm modeli (Kasa.ApiClient + Kasa.App.Core)

**Files:**
- Modify: `Kasa.ApiClient/Dtos.cs` (ya da yeni `Kasa.ApiClient/HaftaAyrintisiDtos.cs`), `Kasa.ApiClient/IKasaApi.cs`, `Kasa.ApiClient/KasaApiClient.cs`, `Kasa.App.Core/HaftalikViewModel.cs`, test sahte API (`Kasa.App.Core.Tests/SahteApi.cs`)
- Create: `Kasa.App.Core/HaftaAyrintisiViewModel.cs`
- Test: Create `Kasa.App.Core.Tests/HaftaAyrintisiTests.cs`, `Kasa.Sozlesme.Tests/HaftaAyrintisiSozlesmeTests.cs`; Modify `Kasa.ApiClient.Tests` (istek biçimi)

**Interfaces:**
- Consumes: Task 1–2 DTO'ları (alan adları birebir; `DtoEslesmeTests` çiftleri açık listeliyorsa yeni çiftleri ekleyin).
- Produces:
  - ApiClient: aynı adlı DTO'lar (ApiClient Kasa.Core'a başvurmaz; haftalık kanal satırı için mevcut `KanalHaftalikDto`); `Task<HaftaAyrintisiDto> HaftaAyrintisiAsync(DateOnly tarih, CancellationToken ct = default)`.
  - `public partial class HaftaAyrintisiViewModel` (mevcut rapor görünüm modeli desenleri: oturum sıfırlama, son istek kazanır, kendi hata metni): `Task YukleAsync(DateOnly tarih)`; özellikler `Baslik` ("1–7 Aralık 2026" biçimi), `Durum`, `KanalAdlari`, `OzetSatirlari`, `Odenenler`, `Odenecekler` (satır görünümü: tarih metni, açıklama, tür adı `GiderTuruListesi.Ad` ile, kaynak, gecikmiş/otomatik/not, kanal tutarları sırayla, KanalDisi, Toplam), `OdenenBos`/`OdenecekBos` metinleri, `TahminSatirlari`, `BuguneKadarNotu`, `Hata`; komutlar `OncekiHaftaCommand`, `SonrakiHaftaCommand` (sonraki bugün + 56 günü aşmaz; önceki takip başlangıcından önceye gitmez).
  - `HaftalikViewModel`: `HaftaSecCommand(HaftalikSatir)` ayrıntıyı açar (gezinme Task 4'te; VM tarafında seçilen haftanın tarihi `SeciliHaftaTarihi`), ayrıca "Sonraki haftalar" için bugünden ileri 8 haftalık tarih listesi `GelecekHaftalar`.
- [ ] **Step 1: Failing tests:** `Ayrinti_yuklenir_satirlar_kanal_sirasiyla`, `Gecmis_haftada_tahmin_yok_bu_haftada_var`, `Sonraki_hafta_sekiz_haftayi_asmaz`, `Hata_kendi_metninde_haftalik_bozulmaz`, `Gecikmis_ve_not_satirda_gorunur`, `Bos_bolum_metinleri`; Sozlesme: gerçek sunucuyla gidiş-dönüş (geçmiş, bu hafta, gelecek, 400).
- [ ] **Step 2:** `dotnet test Kasa.App.Core.Tests --filter "FullyQualifiedName~HaftaAyrintisi"` ve `dotnet test Kasa.Sozlesme.Tests --filter "FullyQualifiedName~HaftaAyrintisi"` → FAIL.
- [ ] **Step 3: Uygula.**
- [ ] **Step 4:** `dotnet test Kasa.App.Core.Tests`, `dotnet test Kasa.ApiClient.Tests`, `dotnet test Kasa.Sozlesme.Tests` (tamamı yeşil, MimariTests dahil) PASS.
- [ ] **Step 5: Commit** `feat(app): haftanın ayrıntısı görünüm modeli ve istemci sözleşmesi`

### Task 4: MAUI ekranı (Kasa.App)

**Files:**
- Create: `Kasa.App/Views/HaftaAyrintisiPage.xaml` (+ `.cs`)
- Modify: `Kasa.App/Views/HaftalikPage.xaml` (+ `.cs`), kabuk gezinmesi (`Kasa.App/AppShell.xaml.cs` ya da mevcut gezinme deseni), DI kaydı (`Kasa.App/MauiProgram.cs`)

**Interfaces:**
- Consumes: Task 3 görünüm modeli (adlar birebir).

- [ ] **Step 1:** Haftalık listesinde bir haftaya dokunmak ayrıntı sayfasını açar (route + `tarih` parametresi; mevcut gezinme desenine uygun); listede "Sonraki haftalar" erişimi. Ayrıntı: başlık ve önceki/sonraki hafta düğmeleri; özet; Ödenenler ve Ödenecekler tabloları (kanal sütunları + Kanal dışı + Toplam; tutarlar sağa yaslı, gider eksi ve kırmızı, gecikmiş satır belirgin, not küçük yazı); bu haftada tahmin ve "Bugüne kadar..." notu; boş bölüm metinleri; kendi hata kutusu. İzleyicide de aynı (yazma eylemi yok). Sade arayüz kuralları (tek yeşil ana düğme vb.) ve erişilebilirlik etiketleri mevcut sayfalardaki gibi.
- [ ] **Step 2:** Windows hedefini derle (`Kasa.App.csproj`'daki Windows TFM ile) 0 hata 0 yeni uyarı; `bash .github/scripts/maui-lint.sh` taban içinde; `dotnet test Kasa.App.Core.Tests` PASS.
- [ ] **Step 3: Commit** `feat(app): haftanın ayrıntısı ekranı`

### Task 5: Web ve telefon arayüzü (Kasa.Api/wwwroot)

**Files:**
- Modify: `Kasa.Api/wwwroot/app.js` (`renderWeekly` ~625-679), `Kasa.Api/wwwroot/ui-core.js` (ortak biçim yardımcıları gerekiyorsa), `Kasa.Api/wwwroot/m/app.js` (`EKRANLAR.haftalik` ~682, `EKRANLAR.donem` ~765), gerekiyorsa `m/app.css`
- Test: Modify `Kasa.Api.Ui.Tests/ui-core.test.mjs` (ya da ilgili test dosyası), `Kasa.Api.Ui.Tests/mobil.test.mjs`

**Interfaces:**
- Consumes: Task 1–2 uç ve JSON alanları (camelCase).

- [ ] **Step 1: Failing Node tests:** web — dönem seçicisi gelecek 8 haftayı da sunar; seçilen haftada kanal tablosunun altında Ödenenler/Ödenecekler tabloları (kanal sütunları, Kanal dışı, Toplam), gecikmiş ve not görünür, bu haftada tahmin ve not, boş metinler, yükleme hatası yalnız kendi bölümünde, izleyicide yazma eylemi yok. Telefon — "Dönem ayrıntısı" ekranı `/api/rapor/hafta` yükler; kalem başına kutu (sıfırdan farklı kanal payları), gecikmiş işaretli, bu haftada tahmin, gelecek haftalara geçiş; hata kendi satırında. Sahte DOM gerçek DOM gibi (dizi/boş değer metne döner); çıktıda "null", "undefined", "[object" geçmez.
- [ ] **Step 2:** `node --test Kasa.Api.Ui.Tests/*.test.mjs` → yeni testler FAIL.
- [ ] **Step 3: Uygula.**
- [ ] **Step 4:** `node --test Kasa.Api.Ui.Tests/*.test.mjs` PASS; `node --input-type=module --check < Kasa.Api/wwwroot/app.js` ve `< Kasa.Api/wwwroot/m/app.js` temiz; `npm run lint:web --prefix Kasa.Ui.E2E`, `npm run format:web:check --prefix Kasa.Ui.E2E` temiz.
- [ ] **Step 5: Commit** `feat(web): haftanın ayrıntısı web ve telefon arayüzünde`

### Son doğrulama (ana oturum)

- Bütün test projeleri, Node testleri, CI biçim komutu, MAUI lint yeşil; `rapor-altin.json` değişmemiş.
- Uçtan uca tabanlar: değişen ekranlar (haftalık, dönem ayrıntısı) için Docker Desktop açıkken `bash Kasa.Ui.E2E/linux-kosu.sh --update-snapshots=changed`; değişen ARIA ve ekran görüntüleri tek tek gözden geçirilir (yalnız beklenen değişiklikler), sonra commit.
- Spec "Kabul" maddelerinin her biri bir testle eşleşir.
