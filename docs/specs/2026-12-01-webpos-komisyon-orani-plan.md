# Web POS komisyon oranı — uygulama planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Haftalık kanal gelirine "web POS ile gelen" kısmı eklenir; banka ekstresindeki web POS komisyon satırları kanallara o ayın web POS tutarları oranında bölünüp sabitlenir.

**Architecture:** `GelenEntity.WebPosTutarTl` yeni sütun (migration). Sunucuda tek yardımcı (`WebPosOranlari`) ayın web POS ağırlıklarını okur; hem yeni okuma ucu hem ekstre `ResolveShares` onu kullanır, bölme mevcut `FinansTakipServisi.Oranla` ile yapılır ve sonuç `DagilimJson`'a yazılır (hesap motoru değişmez). Masaüstü (Kasa.App.Core + Kasa.App) ve web arayüzü (Kasa.Api/wwwroot) yeni dağılım kodunu ve gelir alanını gösterir.

**Tech Stack:** .NET 10, ASP.NET Core minimal API, EF Core SQLite, .NET MAUI (Windows/iOS), CommunityToolkit.Mvvm, xUnit; web arayüzü düz JS + Node testleri (Kasa.Api.Ui.Tests).

**Spec:** `docs/specs/2026-12-01-webpos-komisyon-orani.md` (önce onu okuyun; kurallar 1–5 ve iletiler oradadır).

## Global Constraints

- Yeni NuGet/npm paketi yok. Sürüm numarası (Directory.Build.props) değişmez; yayın yapılmaz.
- Dağılım kodu: `DagilimBicimleri.WebPosOrani = "WebPosOrani"` (Kasa.Core/Kodlar.cs); dize başka yerde elle yazılmaz (web JS hariç).
- Kullanıcıya görünen iletiler spec'teki metinlerle birebir aynıdır; ay adı tr-TR "MMMM yyyy" (ör. "Aralık 2026").
- Değişmez: `0 ≤ WebPosTutarTl ≤ max(TutarTl, 0)`; para kuruş hassasiyetinde.
- WebPosOrani yalnız banka belgesinin Gelir/Gider satırında; kart/ERP/kart ödemesi/iade/eşleştirmede reddedilir.
- Uç envanteri altın dosyası (`Kasa.Api.Tests/Altin/uc-envanteri.txt`) `KASA_UC_ENVANTERI_YAZ=1 dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~UcEnvanteri"` ile yenilenir (yazma koşusu bilerek düşer), sonra yeniden koşulup geçtiği görülür.
- Depo herkese açık: gerçek müşteri verisi, banka ekstresi ya da PDF eklenmez.
- Commit mesajları `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` satırıyla biter. Push yapılmaz (PR'ı ana oturum açar).

## Review Focus

1. Ayın ilk günündeki komisyon satırı önceki ayın (ör. 24–30 Kasım dönemi) web POS'unu kullanmamalı → Task 2 `Ayin_ilk_gunundeki_satir_onceki_ayin_donemini_kullanmaz`.
2. Eksi ya da sıfır dönem geliriyle web POS > 0 kabul edilmemeli → Task 1 `Eksi_donem_gelirinde_web_pos_sifirdan_buyuk_olamaz`.
3. Önizlemeden sonra haftalık web POS değişirse kayıt eski oranla yazılmamalı, yeniden önizleme istenmeli → Task 2 `Onizlemeden_sonra_web_pos_degisirse_kayit_yeniden_onizleme_ister`.
4. O ay web POS'u olan pasif kanal orandan düşmemeli → Task 2 `Pasif_kanalin_web_pos_tutari_da_orana_katilir`.
5. Kapatılmış ayda web POS tutarı da (tutar gibi) değiştirilememeli → Task 1 `Kilitli_aydaki_gelirin_web_pos_tutari_degistirilemez`.

---

### Task 1: Gelir verisi, gelir ucu ve web POS okuma ucu (sunucu)

**Files:**
- Modify: `Kasa.Api/Data/TemelEntities.cs` (GelenEntity), `Kasa.Api/GelenEndpoints.cs`, `Kasa.Api/Dtos.cs` (GelenUpsertDto + yeni DTO'lar), denetim izi `KancaDisiOlaylar.GelenUpsert` (dosyayı `git grep -n "static .* GelenUpsert"` ile bulun), `Kasa.Api/Migrations/KasaDbContextModelSnapshot.cs`
- Create: `Kasa.Api/WebPosOranlari.cs`, `Kasa.Api/Migrations/20261201000100_GelirWebPos.cs`, `Kasa.Api/Migrations/GelirWebPosSchemaModel.cs`
- Test: Create `Kasa.Api.Tests/WebPosGelirTests.cs` (kurulum/oturum yardımcıları için `Kasa.Api.Tests/KanalGeliriSilmeTests.cs`'i örnek alın); Modify göç sayısı 32→33 olan testler (`EskiGelirTests`, `BelgeDeposuGecisTests` — bekleyen göç listesine `GelirWebPos.Kimlik`, `VeritabaniGocuTests`), `Kasa.Api.Tests/Altin/uc-envanteri.txt`

**Interfaces:**
- Produces:
  - `GelenEntity.WebPosTutarTl : decimal` (SQLite TEXT, varsayılan 0, NOT NULL).
  - `public record GelenUpsertDto(..., decimal? WebPosTutarTl = null)` — mevcut parametrelerin sonuna.
  - `public record WebPosKanalDto(int KanalId, string Kanal, decimal WebPosTutarTl);`
    `public record WebPosAyDto(int Yil, int Ay, decimal Toplam, int GirilenDonem, int DonemSayisi, IReadOnlyList<WebPosKanalDto> Kanallar);` (Kasa.Api/Dtos.cs)
  - `internal static class WebPosOranlari` (Kasa.Api/WebPosOranlari.cs):
    - `internal static WebPosAyDto Ay(KasaDbContext db, int yil, int ay)` — ayın (DonemStart o ayda, `EskiYinelenenGrup = false`) gelir satırlarının web POS'u kanal başına toplanır, yalnız > 0 kanallar, KanalId sıralı, `Kanal` = kanal kaydının güncel adı. `DonemSayisi` = `DonemUretici.Uret(max(ayBaşı, TakipBaslangic), min(aySonu, bugün))` sayısı (aralık boşsa 0); `GirilenDonem` = web POS > 0 olan farklı DonemStart sayısı. Bugün: uç ve servislerde kullanılan mevcut saat (`db.Bugunu()`).
    - `internal static string AyAdi(int yil, int ay)` → tr-TR "MMMM yyyy" ("Aralık 2026").
  - `GET /api/gelenler/webpos?yil={int}&ay={int}` → `WebPosAyDto`, `RequireAuthorization("Editor")`; `ay` 1–12, `yil` 2000–2100 değilse 400 (GirdiDogrulama biçimi).
  - Migration sınıfı `GelirWebPos` (`public const string Kimlik = "20261201000100_GelirWebPos";`), `BuildTargetModel` → `GelirWebPosSchemaModel.Build(b)`; o da önce `YapayZekaSchemaModel.Build(b)` çağırıp `GelenEntity`'ye `WebPosTutarTl` (decimal, "TEXT") ekler. Snapshot aynı modele geçer. `Down` mevcut göçler gibi.

- [ ] **Step 1: Failing tests yaz** (`WebPosGelirTests`; tutarlar TL):
  - `Web_pos_tutari_gelirle_kaydedilir_ve_okunur`: PUT {TutarTl 1200000, WebPosTutarTl 1000000} → 200; GET /api/gelenler satırında `webPosTutarTl == 1000000`.
  - `Web_pos_tutari_donem_gelirini_asamaz`: {1000, 1000.01} → 400, `errors["webPosTutarTl"]` = "Web POS kısmı dönem gelirini aşamaz."
  - `Negatif_web_pos_tutari_reddedilir`: WebPos -1 → 400 (`webPosTutarTl`).
  - `Eksi_donem_gelirinde_web_pos_sifirdan_buyuk_olamaz`: {-500, 1} → 400; {-500, 0} → 200.
  - `Alan_gondermeyen_eski_istemci_web_pos_tutarini_korur_ve_toplama_indirir`: {1200000, 1000000} kaydı; alan yok + TutarTl 1300000 → web POS 1000000; alan yok + TutarTl 800000 → web POS 800000; yeni satır alan yok → 0.
  - `Hesaba_bagli_gelirin_web_pos_tutari_degistirilemez`: hesaba bağlı gelirde (mevcut testlerdeki kurulum) aynı tutar + farklı web POS → 409 "Hesaba bağlı gelirin web POS kısmı buradan değiştirilemez."
  - `Kilitli_aydaki_gelirin_web_pos_tutari_degistirilemez`: ay kapatıldıktan sonra yalnız web POS değişikliği, aynı ayda tutar değişikliğinin aldığı durum koduyla reddedilir ve değer değişmez.
  - `Web_pos_degisikligi_denetim_izine_yazilir`: denetim olayında eski/yeni web POS görünür (mevcut GelenUpsert izinin biçimiyle).
  - `Web_pos_ayi_kanal_toplamlarini_ve_girilen_donem_sayisini_verir`: takip başlangıcı 2026-11-01, bugün ≥ 2026-11-30; 2 Kasım dönemine A 300000 / B 100000, 9 Kasım dönemine A 0 / B 100000 → `/api/gelenler/webpos?yil=2026&ay=11` = {Toplam 500000, GirilenDonem 2, DonemSayisi 6, Kanallar [A 300000, B 200000]} (Kasım 2026 dönemleri: 1, 2–8, 9–15, 16–22, 23–29, 30). Eski yinelenen grup satırları sayılmaz.
  - `Web_pos_ayi_gecersiz_ay_icin_400`: ay=13 → 400; izleyici → 403.
  - Göç: `Gelir_web_pos_gocu_mevcut_satirlari_sifirla_doldurur` (mevcut göç testlerinin kalıbıyla: eski şemada satır → göç sonrası `WebPosTutarTl = 0`).
- [ ] **Step 2: Koş, düştüğünü gör:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~WebPosGelir"` → derleme hatası/FAIL.
- [ ] **Step 3: Uygula.** Yazılacak web POS değeri C#'ta hesaplanıp upsert'e parametre olarak verilir (decimal SQLite'ta TEXT saklandığı için SQL içinde MIN/MAX yapılmaz): `dto.WebPosTutarTl ?? (onceki is null ? 0 : Math.Min(onceki.WebPosTutarTl, Math.Max(dto.TutarTl, 0)))`; INSERT ve `DO UPDATE SET` aynı parametreyi yazar. Hesaba bağlı satırda (`affected == 0` dalı) web POS farkı 409. Doğrulama `GirdiDogrulama` ile, alan adı `webPosTutarTl`.
- [ ] **Step 4: Göç sayısı testlerini 33'e güncelle, altın envanteri yenile, koş:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~WebPosGelir|FullyQualifiedName~EskiGelir|FullyQualifiedName~BelgeDeposuGecis|FullyQualifiedName~VeritabaniGocu|FullyQualifiedName~UcEnvanteri"` → PASS.
- [ ] **Step 5: Tüm Kasa.Api.Tests ve Kasa.Sozlesme.Tests'i koş** (`dotnet test Kasa.Api.Tests`, `dotnet test Kasa.Sozlesme.Tests`) → PASS. (Sozlesme testleri ApiClient DTO uyumunu da denetler; düşerse Task 3'ün DTO alanlarını burada ekleyin: `GelenDto.WebPosTutarTl = 0`, `GelenYaz.WebPosTutarTl = null`, `WebPosAyDto`/`WebPosKanalDto`.)
- [ ] **Step 6: Commit** `feat(api): haftalık gelire web POS kısmı ve web POS ay ucu`.

### Task 2: Ekstre satırında web POS oranı, kurallar ve hafıza (sunucu)

**Files:**
- Modify: `Kasa.Core/Kodlar.cs` (DagilimBicimleri), `Kasa.Api/EkstreAktarmaEndpoints.cs` (`ResolveShares` ve çağıranları: 426, 633, 671 civarı), `Kasa.Api/EkstreAktarmaEndpoints.Kurallar.cs` (67-68), `Kasa.Api/EkstreHafizaServisi.cs` (`Dagilim`, 88-94)
- Test: Create `Kasa.Api.Tests/WebPosOraniTests.cs` (ekstre kurulumu için `EkstreAktarmaTests.cs` yardımcılarını kullanın); Modify `Kasa.Api.Tests/EkstreKuralTests.cs`, `Kasa.Api.Tests/EkstreHafizaTests.cs`

**Interfaces:**
- Consumes: `WebPosOranlari.Ay`, `WebPosOranlari.AyAdi` (Task 1); `FinansTakipServisi.Oranla(IReadOnlyList<KanalPayYaz>, decimal)`.
- Produces: `DagilimBicimleri.WebPosOrani = "WebPosOrani"` (XML özeti: "Banka gelir/gideri satır ayının web POS tutarları oranında kanallara bölünür; paylar sunucuda hesaplanıp sabitlenir."). `ResolveShares(KasaDbContext db, EkstreBelgeEntity doc, EkstreSatirYaz row)` — belge parametresi eklenir.

- [ ] **Step 1: Failing tests yaz** (`WebPosOraniTests`; banka belgesi, Gider satırı, `DagilimTuru = "WebPosOrani"`, `Dagilimlar = []`):
  - `Web_pos_orani_komisyonu_ayin_web_pos_tutarlarina_gore_boler`: Aralık: A 1500000, B 500000 → 100,00 komisyon kaydı: dağılım A 75,00 / B 25,00; kayıt DTO'sunda `DagilimTuru == "WebPosOrani"`; önizleme aynı payları gösterir.
  - `Esit_web_pos_tutarinda_kalan_kurus_kucuk_kimlikli_kanala_gider`: 1000000 / 1000000, 1000,01 → küçük KanalId 500,01, diğeri 500,00.
  - `Ayda_web_pos_tutari_yoksa_satir_kaydedilmez`: yalnız Kasım'da web POS varken Aralık satırı → 400 "Satır N: Aralık 2026 için web POS tutarı girilmemiş. Önce o ayın haftalık kanal gelirlerine web POS tutarını girin."
  - `Ayin_ilk_gunundeki_satir_onceki_ayin_donemini_kullanmaz`: 23–29 Kasım döneminde yalnız A, 1 Aralık döneminde yalnız B → 1 Aralık tarihli satırın tamamı B'ye.
  - `Tutar_web_pos_toplamini_asarsa_reddedilir`: Aralık toplamı 100,00 iken 150,00 → 400, ileti "Tutar, Aralık 2026 web POS toplamından (100,00 ₺) büyük; web POS tutarlarını kontrol edin." (500 değil).
  - `Web_pos_oraninda_kanal_ya_da_tutar_gonderilirse_reddedilir` → 400 "Web POS oranında kanal ve tutar sunucuda hesaplanır."
  - `Web_pos_orani_yalniz_banka_gelir_giderinde_kullanilir`: kart belgesinde KartHarcama ve ERP belgesinde Gider + WebPosOrani → 400.
  - `Pasif_kanalin_web_pos_tutari_da_orana_katilir`: B pasif ama Aralık web POS'u var → pay alır.
  - `Onizlemeden_sonra_web_pos_degisirse_kayit_yeniden_onizleme_ister`: önizle → gelirin web POS'unu değiştir → aynı önizleme özetiyle kaydet → mevcut "önizleme değişti" yanıtı (EkstreAktarmaTests'teki önizleme uyuşmazlığı testinin durum kodu ve iletisiyle), kayıt yazılmaz.
  - `EkstreKuralTests.Web_pos_orani_kurali_banka_gelir_giderinde_kanalsiz_kaydedilir` ve `Web_pos_orani_kurali_kanalli_kart_kaynakli_ya_da_atla_turunde_reddedilir` (ileti: "Dağılım genel kasa, seçilen kanallara eşit ya da web POS oranı olmalı.").
  - `EkstreHafizaTests.Web_pos_orani_karari_kanalsiz_hazir_oneri_olur`: WebPosOrani ile kaydedilmiş satır → aynı açıklamalı yeni satırın önerisi `DagilimTuru == "WebPosOrani"`, `KanalIds` boş, durum `Hafiza` (Kontrol değil).
- [ ] **Step 2: Koş, düştüğünü gör:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~WebPosOrani|FullyQualifiedName~EkstreKural|FullyQualifiedName~EkstreHafiza"` → FAIL.
- [ ] **Step 3: Uygula.** `ResolveShares`: WebPosOrani → `Require(doc.Kaynak == Banka && row.IslemTuru is Gelir or Gider, …)`, `Require(row.Dagilimlar.Count == 0, …)`, `var ay = WebPosOranlari.Ay(db, row.Tarih.Year, row.Tarih.Month)`, kural 2 ve 4 `Require` ile (400), sonra `Oranla(ay.Kanallar.Select(k => new KanalPayYaz(k.KanalId, k.WebPosTutarTl)).ToList(), row.Tutar)` KanalId sıralı. Kurallar: WebPosOrani + KanalIds boş + Banka + Gelir/Gider kabul. Hafıza `Dagilim`: WebPosOrani → `(WebPosOrani, [])`.
- [ ] **Step 4: Koş:** aynı filtre → PASS; sonra `dotnet test Kasa.Api.Tests` → PASS.
- [ ] **Step 5: Commit** `feat(api): ekstre satırında web POS oranına göre kanal dağılımı`.

### Task 3: İstemci sözleşmesi ve görünüm modelleri (Kasa.ApiClient + Kasa.App.Core)

**Files:**
- Modify: `Kasa.ApiClient/Dtos.cs` (GelenDto, GelenYaz, WebPosAyDto, WebPosKanalDto), `Kasa.ApiClient/IKasaApi.cs`, `Kasa.ApiClient/KasaApiClient.cs` (gelen metotlarının yanında), `Kasa.App.Core/GelirSecimi.cs`, `Kasa.App.Core/IslemlerViewModel.Gelen.cs`, `Kasa.App.Core/EkstreAktarmaModelleri.cs`, `Kasa.App.Core/EkstreSatirEditor.Tablo.cs`, `Kasa.App.Core/EkstreSatirEditor.Kurallar.cs`, `Kasa.App.Core/EkstreSatirEditor.Hafiza.cs`, `Kasa.App.Core/EkstreAktarmaViewModel.cs`, `Kasa.App.Core/EkstreAktarmaViewModel.Satirlar.cs`, `Kasa.App.Core/EkstreAktarmaViewModel.Hafiza.cs`, `Kasa.App.Core/EkstreAktarmaViewModel.Kurallar.cs`
- Test: Create `Kasa.App.Core.Tests/WebPosTests.cs`; Modify `Kasa.App.Core.Tests/SahteApi.cs`, `Kasa.ApiClient.Tests/OkumaTests.cs` (yeni uç yolu)

**Interfaces:**
- Consumes: Task 1/2 sözleşmesi (`GET /api/gelenler/webpos`, `GelenUpsertDto.WebPosTutarTl`, `"WebPosOrani"`).
- Produces:
  - `GelenDto(..., decimal WebPosTutarTl = 0)`, `GelenYaz(..., decimal? WebPosTutarTl = null)` (sona), `WebPosAyDto`, `WebPosKanalDto` (sunucuyla aynı alanlar).
  - `IKasaApi.WebPosAyAsync(int yil, int ay) : Task<WebPosAyDto>` → `GET api/gelenler/webpos?yil=..&ay=..`.
  - `GelirSecimSonucu(..., decimal WebPos = 0)` (seçili satırların web POS toplamı).
  - `IslemlerViewModel`: `[ObservableProperty] decimal _gelenWebPos` — seçim değişince `GelirSecimSonucu.WebPos` ile dolar.
  - `EkstreSatirEditor`: `DagilimTurleri` ctor'da kurulur; banka belgesinde `new(DagilimBicimleri.WebPosOrani, "Web POS oranına göre")` eklenir. `public bool WebPosMu`, `[ObservableProperty] WebPosAyDto? _webPosAyi`, `public string? WebPosDayanagi`.
  - `EkstreAktarmaViewModel.WebPosAyiniYukleAsync(EkstreSatirEditor satir) : Task` — ay başına önbellekli; satır WebPosOrani olunca ya da tarihi değişince ve belge açılınca (kural/hafıza doldurmuş satırlar için) çağrılır; belge yenilenince önbellek boşalır.

- [ ] **Step 1: Failing tests yaz** (`WebPosTests`, SahteApi'ye `WebPosAyAsync` ve gelen kaydında son `GelenYaz`'ın yakalanması):
  - `Gelir_web_pos_tutariyla_kaydedilir`: GelenTutar 1200000, GelenWebPos 1000000 → `GelenYaz.WebPosTutarTl == 1000000`.
  - `Web_pos_toplamdan_buyukse_kaydedilmez`: Hata = "Web POS kısmı dönem gelirini aşamaz.", API çağrılmaz.
  - `Yalniz_web_pos_degisince_kayit_yapilir`: tutar aynı, web POS farklı → kayıt gider ("Tutar değişmedi." denmez); ikisi de aynıysa "Tutar değişmedi."
  - `Kayitli_satir_secilince_web_pos_forma_dolar` ve bilgi satırı "…, bunun 1.000.000,00 ₺'si web POS" içerir (biçim `Bicim.Tl`).
  - `Banka_satirinda_web_pos_orani_secenegi_var_kart_belgesinde_yok`.
  - `Web_pos_orani_satiri_kanalsiz_gonderilir`: Gider + WebPosOrani → `EkstreSatirYaz.DagilimTuru == "WebPosOrani"`, `Dagilimlar` boş, hata yok; Gelir de aynı.
  - `Web_pos_dayanagi_ayin_kanal_tutarlarini_ve_oranlari_gosterir`: WebPosAyDto(2026,12, 2000000, 3, 5, [TOPTAN 1500000, MEZAT 500000]) → "Aralık 2026 web POS (girilen dönem 3/5): TOPTAN 1.500.000,00 ₺ · MEZAT 500.000,00 ₺ → %75 / %25"; [1,2]-ağırlıklı durumda "%33,3 / %66,7".
  - `Web_pos_tutari_olmayan_ayda_dayanak_uyari_verir`: Toplam 0 → "Aralık 2026 için web POS tutarı girilmemiş. Önce o ayın haftalık kanal gelirlerine web POS tutarını girin."
  - `Web_pos_ayi_bir_kez_yuklenir`: aynı aydaki iki satır → `WebPosAyAsync` bir kez.
  - `Toplu_dagilimda_banka_icin_web_pos_orani_secilebilir`: banka belgesi toplu seçeneklerinde var, kart belgesinde yok; uygulanınca Gelir/Gider satırları WebPosOrani olur.
  - `Satirdan_web_pos_orani_kurali_olusturulur`: kural taslağı `DagilimTuru "WebPosOrani"`, `KanalIds` boş.
  - `Hafiza_notu_web_pos_oranini_soyler`: not "Gider · Web POS oranı"; tablo dağılım metni "Web POS oranı".
- [ ] **Step 2: Koş, düştüğünü gör:** `dotnet test Kasa.App.Core.Tests --filter "FullyQualifiedName~WebPos"` → FAIL.
- [ ] **Step 3: Uygula** (yüzde: `Math.Round(100m * k / Toplam, 1)`, tr-TR, `0.#` biçimi; para `Bicim.Tl`). Kanal payı düzenleyicileri WebPosMu iken görünmez (mevcut `DagilimGorunur`/pay görünürlüğü özelliğine eklenir).
- [ ] **Step 4: Koş:** `dotnet test Kasa.App.Core.Tests`, `dotnet test Kasa.ApiClient.Tests`, `dotnet test Kasa.Sozlesme.Tests` → PASS.
- [ ] **Step 5: Commit** `feat(app): gelirde web POS alanı ve ekstrede web POS oranı seçeneği`.

### Task 4: MAUI görünümleri (Kasa.App)

**Files:**
- Modify: `Kasa.App/Views/IslemlerPage.xaml` (dönem geliri formu, tutar alanının altı), `Kasa.App/Views/EkstreHareketPenceresi.Panel.cs` (dağılım bölümü), `Kasa.App/Views/EkstreAktarmaPage.Kurallar.cs` (79-84, 102-103: seçenekler ve kanal seçimi)
- Test: `Kasa.App.Core.Tests/EkstreHareketPenceresiTests.cs` (pencere bu derlemede derleniyor)

**Interfaces:**
- Consumes: Task 3 özellikleri (`GelenWebPos`, `WebPosMu`, `WebPosDayanagi`, kural VM'indeki dağılım seçenekleri).

- [ ] **Step 1: Failing test:** `Web_pos_oraninda_kanal_paylari_gizlenir_dayanak_gorunur` (EkstreHareketPenceresiTests kalıbıyla: WebPosOrani seçili satırda pay düzenleyicileri görünmez, dayanak etiketi `WebPosDayanagi`'ya bağlı ve görünür; Eşit'e dönünce tersine).
- [ ] **Step 2: Koş:** `dotnet test Kasa.App.Core.Tests --filter "FullyQualifiedName~EkstreHareketPenceresi"` → FAIL.
- [ ] **Step 3: Uygula.** Gelir formu: etiket "Web POS ile gelen (₺)", mevcut para giriş stilinde, `GelenWebPos`'a bağlı, `GelenSaltOkunur` iken kapalı. Kural düzenleyicisi: WebPosOrani seçeneği yalnız kaynak Banka ve tür Gelir/Gider iken; seçilince kanal listesi gizlenir; mevcut WebPosOrani kuralı düzenlenirken seçenek korunur (Genel'e düşmez).
- [ ] **Step 4: Koş ve derle:** `dotnet test Kasa.App.Core.Tests` → PASS; `dotnet build Kasa.App -c Release -f net10.0-windows10.0.19041.0` (hedef çatıyı Kasa.App.csproj'dan doğrulayın) → 0 hata.
- [ ] **Step 5: Commit** `feat(app): web POS alanı ve oran seçeneği ekranlarda`.

### Task 5: Web arayüzü (Kasa.Api/wwwroot) ve belge

**Files:**
- Modify: `Kasa.Api/wwwroot/app.js` (`incomeDialog`, 918-990), `Kasa.Api/wwwroot/statement-import-ui.js` (308-310 seçenekler, 593 öneri süzgeci, 619-628 satırdan kural), `Kasa.Api/wwwroot/statement-rules-ui.js` (56 liste metni, 127-160 düzenleyici), `README.md` (ekstre paragrafına bir cümle)
- Test: `Kasa.Api.Ui.Tests/` içinde ilgili `*.test.mjs` (mevcut çalıştırma biçimini `Kasa.Api.Ui.Tests` README/package.json ya da CI iş akışından alın)

**Interfaces:**
- Consumes: `GET /api/gelenler/webpos`, `webPosTutarTl` (JSON camelCase), `"WebPosOrani"`.

- [ ] **Step 1: Failing Node testleri:**
  - Kural düzenleyicisi: `WebPosOrani` kuralı açılıp kaydedilince `dagilimTuru` "WebPosOrani" kalır, `kanalIds` boş; seçenek yalnız Banka + Gelir/Gider'de.
  - Ekstre satırı: "Web POS oranına göre" seçilince gönderilen satırda `dagilimTuru: 'WebPosOrani'`, `dagilimlar: []`; hafıza/kural önerisi `WebPosOrani` ise süzülmez.
  - Gelir penceresi: web POS alanı doluysa `webPosTutarTl` gönderilir; boşsa alan gönderilmez; mevcut satırın web POS'u alana dolar.
  - Mevcut UI testleri bu bileşenleri yükleyemiyorsa (yalnız saf fonksiyonlar test ediliyorsa) yeni mantığı saf fonksiyonlara ayırıp onları test edin; ayırma yapılamıyorsa nedenini commit mesajına yazın.
- [ ] **Step 2: Koş, düştüğünü gör.**
- [ ] **Step 3: Uygula.** Dayanak metni ve iletiler Task 3 ile aynı biçimde (tr-TR para ve yüzde). README: "Banka ekstresinde web POS komisyonları, haftalık gelire girilen web POS tutarları oranında kanallara bölünebilir."
- [ ] **Step 4: Koş:** UI testleri → PASS; `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~Statik|FullyQualifiedName~Ui"` (wwwroot'u denetleyen sunucu testleri varsa) → PASS.
- [ ] **Step 5: Commit** `feat(web): web POS alanı ve oran seçeneği web arayüzünde`.

### Son doğrulama (ana oturum)
- `dotnet test` (Kasa.Api.Tests, Kasa.Sozlesme.Tests, Kasa.ApiClient.Tests, Kasa.App.Core.Tests, Kasa.Core.Tests) ve UI testleri; Windows derlemesi.
- Bütün dal için tek, taze gözden geçirme; PR açıklamasına yayın notu: "Bu sürüm yayımlanırken masaüstü en düşük istemci sürümü bu sürüme yükseltilmeli (eski sürüm WebPosOrani kuralını Genel'e çevirir)."
