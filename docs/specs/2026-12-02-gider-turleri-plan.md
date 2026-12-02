# Gider türleri — uygulama planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Her gider kaydına sabit listeden bir gider türü verilir (çoğunlukla kendiliğinden); aylık raporda giderler tür × kanal görünür ve POS komisyonu brüt kart satışına oranıyla gösterilir.

**Architecture:** Tür yalnız sınıflandırmadır: `Islem` çekirdek kaydına `GiderTuru` (init özelliği) eklenir, hesap motorunun tutar hesabı değişmez. Kayıtlı varlıklara (`IslemEntity`, `EkstreKayitEntity`, `EkstreKuralEntity`) NULL olabilen sütun eklenir. Tür ekstre önerisinde kural → hafıza → yapay zekâ → açıklama kalıbı sırasıyla gelir; takipten türeyen rapor satırları türünü kaynağından alır. Aylık tür dağılımı ayrı uçtan, dondurulmuş raporun dışında, her açılışta hesaplanır.

**Tech Stack:** .NET 10, ASP.NET Core minimal API, EF Core SQLite, .NET MAUI (Windows/iOS), CommunityToolkit.Mvvm, xUnit; web arayüzü düz JS + Node testleri (Kasa.Api.Ui.Tests).

**Spec:** `docs/specs/2026-12-02-gider-turleri.md` (önce onu okuyun: tür listesi, öncelik sırası, bankanın satır kalıpları ve kabul maddeleri oradadır).

## Global Constraints

- Yeni NuGet/npm paketi yok. Sürüm numarası (Directory.Build.props) ve `YonetimEndpoints.MinimumIstemci` değişmez; yayın yapılmaz.
- Tür kodları ve adları yalnız `Kasa.Core/Kodlar.cs` `GiderTurleri` sınıfında tanımlanır (web JS'teki kopya hariç; Task 7'deki test eşitliğini korur). Görünen adlar spec tablosundaki metinlerle birebir aynıdır; tür yoksa görünen ad "Türü belirlenmemiş".
- Tür hiçbir tutarı değiştirmez: `Kasa.Api.Tests/Altin/rapor-altin.json` değişmez; kanal bakiyesi, devir, haftalık/aylık sonuç aynı kalır.
- Eski istemci kuralı her yazma gövdesinde aynıdır: `GiderTuru` `null` (alan yok) → kayıtlı tür korunur (yeni kayıtta kaynağa göre varsayılan); `""` → tür boşaltılır (`null` yazılır); başka değer `GiderTurleri.Secilebilir` içinde olmalı, değilse 400 "Gider türü listede yok."
- Sabit iletiler: "Gider türü listede yok.", "Gider türü yalnız gider satırında seçilir.", "Gider türü yalnız gider kuralında seçilir.", kilitli ay için mevcut işlem güncellemesinin döndüğü ileti ve durum kodu.
- BSMV hiçbir zaman `VergiSgk` olmaz. Web POS, "WebPOS" sözcüğüyle değil üye işyeri numarasıyla ayrılır (spec "Bankanın satır kalıpları").
- Depo herkese açık: gerçek ekstre, gerçek tutar, gerçek üye işyeri numarası ya da müşteri adı eklenmez; testler spec'teki kalıplarla uydurma satır kurar.
- Uç envanteri altın dosyası (`Kasa.Api.Tests/Altin/uc-envanteri.txt`) yeni uç ve sorgu parametreleri için `KASA_UC_ENVANTERI_YAZ=1 dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~UcEnvanteri"` ile yenilenir (yazma koşusu bilerek düşer), sonra yeniden koşulup geçtiği görülür.
- Commit mesajları `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` satırıyla biter. Push yapılmaz (PR'ı ana oturum açar).

## Review Focus

1. Eski (2.7.0) masaüstü türü olan bir işlemi düzenleyince tür silinmemeli → Task 2 `Eski_istemci_turu_gondermezse_kayitli_tur_korunur`.
2. Web üye işyerinin "VPOS" yazan ya da hiç web sözcüğü geçmeyen satırı web POS sayılmalı → Task 4 `Vpos_yazan_web_uye_isyeri_satiri_web_sayilir`.
3. Aynı dönemi kapsayan iki banka belgesi yüklenince brüt kart satışı iki kez sayılmamalı → Task 4 `Ayni_donemi_kapsayan_iki_belge_brutu_iki_kez_saymaz`.
4. Kartla ödenen gider (KrediKarti tipi) türüyle birlikte aylık raporla aynı etki ayında görünmeli → Task 4 `Kartla_odenen_giderin_turu_etki_ayinda_gorunur`.
5. Ortak kanallı gider kanallara iki kez yazılmamalı; kanal tür toplamları aylık raporla eşit kalmalı → Task 4 `Ortak_giderin_turu_ortak_sutununda_kanal_toplamlari_raporla_ayni`.

---

### Task 1: Tür listesi, veri, migration ve kaynaktan gelen türler (çekirdek + sunucu veri katmanı)

**Files:**
- Modify: `Kasa.Core/Kodlar.cs`, `Kasa.Core/TemelTipler.cs` (`Islem`), `Kasa.Core/Cek.cs` (`CekTuretici` gider satırları), `Kasa.Core/KrediTuretici.cs` (taksit giderleri), `Kasa.Api/Data/TemelEntities.cs` (`IslemEntity`), `Kasa.Api/Data/EkstreAktarmaEntities.cs` (`EkstreKayitEntity`), `Kasa.Api/Data/EkstreKuralEntity.cs`, `Kasa.Api/Data/CoreMapping.cs`, `Kasa.Api/Servisler/HesapServisi.cs` (`Yukle`: kart ödemesi/iadesi satırları ~482/540/555, takipli kredi taksidi ~435), `Kasa.Api/AylikGiderEndpoints.cs` (ödeme kaydı ~81-91), `Kasa.Api/AlisEndpoints.cs` + `Kasa.Api/AlisOdemeIslemleri.cs` (alış ödemesi ve bağlanan gider), `Kasa.Api/Data/SurumOncesiBaglam.cs`, `Kasa.Api/Migrations/KasaDbContextModelSnapshot.cs`
- Create: `Kasa.Api/Migrations/20261202000100_GiderTuruSutunlari.cs`, `Kasa.Api/Migrations/GiderTuruSchemaModel.cs`
- Test: Create `Kasa.Core.Tests/GiderTurleriTests.cs`, `Kasa.Api.Tests/GiderTuruVeriTests.cs`; Modify göç sayısı 33→34 olan testler (`VeritabaniGocuTests`, `EskiGelirTests`, `BelgeDeposuGecisTests`)

**Interfaces:**
- Produces:
  - `public static class GiderTurleri` (Kasa.Core/Kodlar.cs): `const string` kodlar `Tedarikci, PosKomisyonu, BankaMasrafi, KrediMasrafi, KiraAidat, VergiSgk, Maas, KargoNakliye, Fatura, OrtakOdemesi, Diger, KartOdemesi, KrediTaksidi, CekOdemesi` (değer = ad); `IReadOnlyList<string> Secilebilir` (ilk 11, spec tablosu sırası); `IReadOnlyList<string> Tumu` (14); `string Ad(string? kod)` (spec tablosundaki görünen ad; `null` → "Türü belirlenmemiş"; bilinmeyen kod → kodun kendisi); `bool SecilebilirMi(string? kod)`; `const string BelirlenmemisSuzgeci = "Belirlenmemis"` (liste süzgecinde `null` tür).
  - `Islem.GiderTuru : string?` — `{ get; init; }` (konumsal parametre değil; `Kaynak` gibi).
  - `IslemEntity.GiderTuru`, `EkstreKayitEntity.GiderTuru`, `EkstreKuralEntity.GiderTuru` : `string?` (SQLite TEXT NULL). `IslemEntity.ToCore()` türü taşır.
  - Migration `GiderTuruSutunlari` (`public const string Kimlik = "20261202000100_GiderTuruSutunlari";`), `BuildTargetModel` → `GiderTuruSchemaModel.Build(b)` (önce `GelirWebPosSchemaModel.Build(b)`). `Up`: üç tabloya sütun; geri dolum SQL'i yalnız alışa bağlı giderler → `Tedarikci`, aylık gider ödemeleri → şablon `Tur`'undan (Kira→`KiraAidat`, Maas→`Maas`, Fatura→`Fatura`, Diger→`Diger`). `Down`: mevcut göçler gibi.
  - Kaynaktan gelen türler: takip kart ödemesi ve iadesi satırı → `KartOdemesi`; takipli ve eski kredi taksidi → `KrediTaksidi`; çek: Odeme → `CekOdemesi`, Ciro gideri → `Tedarikci`, Kirdirma masrafı → `KrediMasrafi`, ciro Donus gideri → `Tedarikci`. Yeni aylık gider ödemesi şablon eşlemesiyle; yeni alış ödemesi ve alışa bağlanan türü boş gider → `Tedarikci`.

- [ ] **Step 1: Failing tests yaz**
  - `GiderTurleriTests.Liste_spec_tablosuyla_ayni`: `Secilebilir.Count == 11`, `Tumu.Count == 14`, `Ad(PosKomisyonu) == "POS komisyonu (BSMV dahil)"`, `Ad(Fatura) == "Faturalar (elektrik, su, telefon, internet)"`, `Ad(null) == "Türü belirlenmemiş"`, `SecilebilirMi(KartOdemesi) == false`.
  - `GiderTurleriTests.Cek_gider_satirlari_kaynaktan_tur_alir`: ödeme, ciro, kırdırma (masraflı) ve ciro dönüşü olan bir çekte gider satırlarının türleri sırayla `CekOdemesi`, `Tedarikci`, `KrediMasrafi`, `Tedarikci`.
  - `GiderTurleriTests.Kredi_taksit_giderleri_kredi_taksidi_turunde`.
  - `GiderTuruVeriTests.Migration_alis_ve_aylik_gider_odemelerini_doldurur_otekileri_bos_birakir` (göç öncesi şemaya kayıt kurup göçü uygulayan mevcut test deseniyle, ör. `EskiGelirTests`): alışa bağlı gider `Tedarikci`, "Kira" şablonunun ödemesi `KiraAidat`, elle girilmiş gider `null`.
  - `GiderTuruVeriTests.Rapor_satirlari_kaynak_turunu_tasir`: takipli kart ödemesi ve takipli kredi taksidi kurulumuyla `HesapServisi`'nin yüklediği satırlarda tür `KartOdemesi` / `KrediTaksidi`.
  - `GiderTuruVeriTests.Yeni_aylik_gider_odemesi_ve_alis_odemesi_tur_alir`.
- [ ] **Step 2: Testleri koş, düştüklerini gör:** `dotnet test Kasa.Core.Tests --filter "FullyQualifiedName~GiderTurleri"` ve `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~GiderTuruVeri"` → derleme hatası / FAIL.
- [ ] **Step 3: Uygula** (yukarıdaki Interfaces; şema modeli, anlık görüntü ve `SurumOncesiBaglam.Ignore` mevcut web POS göçü örneğiyle).
- [ ] **Step 4: Koş:** aynı iki komut PASS; ardından `dotnet test Kasa.Core.Tests` ve `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~Goc|FullyQualifiedName~Altin|FullyQualifiedName~EskiGelir|FullyQualifiedName~BelgeDeposu"` PASS (`rapor-altin.json` değişmeden).
- [ ] **Step 5: Commit** `feat(core): gider türü listesi, sütunlar ve kaynaktan gelen türler`

### Task 2: İşlem uçları — tür yazma, türünü değiştir, liste süzgeci, dışa aktarma (sunucu)

**Files:**
- Modify: `Kasa.Api/Dtos.cs` (`IslemYazDto`), `Kasa.Api/KayitGirdileri.cs` (`Islem`, `IslemOzeti`), `Kasa.Api/IslemEndpoints.cs`, `Kasa.Api/Servisler/IslemListeServisi.cs` (liste DTO'su + süzgeç), `Kasa.Api/RaporDosyasi.cs` (CSV/xlsx/HTML sütunu; dosya adını `git grep -n "class RaporDosyasi"` ile doğrulayın), `Kasa.Api.Tests/Altin/uc-envanteri.txt`
- Create: `Kasa.Api/GiderTuruGirdisi.cs`
- Test: Create `Kasa.Api.Tests/GiderTuruIslemTests.cs`

**Interfaces:**
- Consumes: Task 1 `GiderTurleri`, `IslemEntity.GiderTuru`.
- Produces:
  - `internal static class GiderTuruGirdisi { internal static (string? Deger, string? Hata) Coz(string? gelen, string? mevcut, bool yeniKayit, string? varsayilan = null); }` — Global Constraints'teki eski istemci kuralı; `Hata` = "Gider türü listede yok.".
  - `IslemYazDto(..., int? Surum = null, string? GiderTuru = null)`; okuma DTO'su (`IslemListeServisi` kaydı) `string? GiderTuru` taşır.
  - `public record GiderTuruYazDto(string? GiderTuru, int Surum, Guid? IstekId = null);` `PUT /api/islemler/{id}/gider-turu` → 200 güncel işlem; yok 404; sürüm 409; kilitli ay mevcut kilit yanıtı; geçersiz 400; `RequireAuthorization("Editor")`. Ekstreden, alıştan, aylık giderden, hesaptan ya da krediden gelen (tam düzenlemesi kapalı) işlemlerde de çalışır; yalnız türü değiştirir; değişiklik denetim izine düşer.
  - `GET /api/islemler` ve `/api/islemler/sayfa` yeni sorgu parametresi `string? giderTuru` (kod; `Belirlenmemis` → türü null olanlar; bilinmeyen → 400).
  - Dışa aktarma: "Gider türü" sütunu (`GiderTurleri.Ad`).
  - Tekrar özeti (`IslemOzeti`) türü yalnız doluyken katar.

- [ ] **Step 1: Failing tests yaz** (`GiderTuruIslemTests`)
  - `Islem_turuyle_kaydedilir_ve_okunur` (`PosKomisyonu`).
  - `Eski_istemci_turu_gondermezse_kayitli_tur_korunur`: türlü kayıt; gövdede alan yok, tutar değişik → tür aynı, tutar yeni.
  - `Bos_dize_turu_bosaltir`; `Listede_olmayan_tur_reddedilir` (400, `errors["giderTuru"]` = "Gider türü listede yok."); `Kaynak_turu_secilemez` (`KartOdemesi` → 400 aynı ileti).
  - `Turunu_degistir_ekstreden_gelen_kayitta_calisir_tutar_degismez`: ekstreden kaydedilmiş gider (mevcut ekstre testlerinin kurulumu) → PUT gider-turu 200; tutar, kanal, aylık rapor aynı.
  - `Turunu_degistir_kilitli_ayda_reddedilir` ve dondurulmuş aylık rapor aynı kalır.
  - `Turunu_degistir_izleyiciye_kapali` (403); `Turunu_degistir_eski_surumle_409`.
  - `Liste_ture_gore_suzer` (`giderTuru=PosKomisyonu` ve `giderTuru=Belirlenmemis`).
  - `Disari_aktarmada_gider_turu_sutunu_var` (CSV başlığında "Gider türü", satırda görünen ad).
- [ ] **Step 2:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~GiderTuruIslem"` → FAIL.
- [ ] **Step 3: Uygula.**
- [ ] **Step 4:** aynı komut PASS; uç envanterini yenile (Global Constraints) ve `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~UcEnvanteri|FullyQualifiedName~Islem"` PASS.
- [ ] **Step 5: Commit** `feat(api): işlemde gider türü, türünü değiştir ve tür süzgeci`

### Task 3: Ekstre — satırda tür, kurallar, hafıza, yapay zekâ ve açıklama kalıbı önerisi (sunucu)

**Files:**
- Modify: `Kasa.Api/EkstreAktarmaDtos.cs` (`EkstreSatirYaz`), `Kasa.Api/EkstreAktarmaEndpoints.cs` (Apply ~623-700: gider satırının `IslemEntity` ve `EkstreKayitEntity`'sine tür), `Kasa.Api/EkstreKuralDtos.cs` (`EkstreKuralYaz`, `EkstreKuralDto`, `EkstreKuralOnerisi`, `EkstreHafizaOnerisi`), `Kasa.Api/EkstreAktarmaEndpoints.Kurallar.cs` (doğrulama, kayıt, kural özeti), `Kasa.Api/EkstreKuralServisi.cs` (öneri önceliği), `Kasa.Api/EkstreHafizaServisi.cs` (imzaya tür), `Kasa.Api/YapayZeka/YapayZekaServisi.cs` (şema enum, yönerge, `Coz`)
- Create: `Kasa.Api/GiderTuruOnerisi.cs`
- Test: Create `Kasa.Api.Tests/GiderTuruEkstreTests.cs`; Modify mevcut kural/hafıza/yapay zekâ testleri yalnız yeni alan gerekiyorsa

**Interfaces:**
- Consumes: Task 1 sabitleri ve sütunları; Task 2 `GiderTuruGirdisi.Coz`.
- Produces:
  - `internal static class GiderTuruOnerisi { internal static string? Aciklamadan(string aciklama, decimal? tutar); }` — spec "Tür nereden gelir" madde 6, yukarıdan aşağı ilk eşleşen; karşılaştırma `EkstreKuralServisi.Normalize` ile; giriş (tutar > 0) için `null`.
  - `EkstreSatirYaz(..., string? GiderTuru = null)`: yalnız `IslemTuru == Gider` satırında dolu olabilir (öteki satırda dolu → 400 "Gider türü yalnız gider satırında seçilir."); gider satırında `null` (eski istemci) → `GiderTuruOnerisi.Aciklamadan`; `""` → `null`.
  - `EkstreKuralYaz(..., bool Aktif = true, string? GiderTuru = null)`, `EkstreKuralDto(..., bool Aktif, string? GiderTuru = null)`: yalnız gider kuralında (aksi 400 "Gider türü yalnız gider kuralında seçilir."); düzenlemede `null` korur.
  - `EkstreKuralOnerisi(..., string? GiderTuru = null, string? GiderTuruKaynagi = null)`; `GiderTuruKaynagi` ∈ `"Kural" | "Hafiza" | "YapayZeka" | "Aciklama"`. Öncelik: kural türü → hafızanın son kararının türü → yapay zekâ türü → `Aciklamadan`. Türsüz kural sonraki adıma düşer.
  - Hafıza imzası `IslemTuru|DagilimTuru|Kanallar|Kart|GiderTuru`; `EkstreHafizaOnerisi` türü taşır.
  - Yapay zekâ: yanıt şemasında kategori `enum` = `GiderTurleri.Secilebilir` + `""`; yönergeye kodlar ve görünen adlar; listede olmayan → `""`; `EkstreYapayZekaOnerisi.Kategori` artık koddur, öneri metni görünen adı yazar.

- [ ] **Step 1: Failing tests yaz** (`GiderTuruEkstreTests`; satırlar spec "Bankanın satır kalıpları"ndaki kalıplarla, uydurma numara/tutar)
  - `Aciklamadan_kart_ucreti_ve_bsmv_pos_komisyonu` (Peşin, Taksit, VPOS, mağaza BSMV kalıpları → `PosKomisyonu`).
  - `Aciklamadan_nakdi_kredi_komisyon_ve_bsmv_kredi_masrafi`; `Aciklamadan_eft_ucreti_ve_bsmv_tahsilati_banka_masrafi`; `Aciklamadan_sgk_ve_bagkur_vergi_sgk`; `Aciklamadan_maas_ve_huzur_hakki_maas`; `Aciklamadan_kart_odemesi_ve_giris_bos`.
  - `Bsmv_hicbir_zaman_vergi_sgk_olmaz` (kart, kredi, transfer BSMV kalıpları).
  - `Kuralsiz_ekstrede_komisyon_satirlari_pos_komisyonu_onerisiyle_gelir`: öneri `GiderTuru == PosKomisyonu`, `GiderTuruKaynagi == "Aciklama"`.
  - `Kayitli_gider_satiri_turu_isleme_ve_ekstre_kaydina_yazar`; `Eski_istemci_ekstre_satiri_turu_aciklamadan_alir`; `Gider_olmayan_satirda_tur_reddedilir`.
  - `Kural_turu_oneride_once_gelir`; `Gider_olmayan_kuralda_tur_reddedilir`; `Eski_istemci_kural_duzenlemesi_turu_korur`.
  - `Hafiza_son_kararin_turunu_onerir`.
  - `Yapay_zeka_listede_olmayan_kategoriyi_bos_sayar` (mevcut sahte yapay zekâ yanıtı deseniyle).
- [ ] **Step 2:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~GiderTuruEkstre"` → FAIL.
- [ ] **Step 3: Uygula.**
- [ ] **Step 4:** aynı komut PASS; `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~Ekstre|FullyQualifiedName~YapayZeka"` ve `dotnet test Kasa.Sozlesme.Tests` PASS.
- [ ] **Step 5: Commit** `feat(api): ekstre satırında, kuralda ve önerilerde gider türü`

### Task 4: Aylık tür dağılımı ve POS komisyonu oranı (çekirdek + sunucu)

**Files:**
- Modify: `Kasa.Core/HesapMotoru.cs` (yeni yöntem; `EtkiAyi` aynı sınıfta özel kalır), `Kasa.Api/Servisler/HesapServisi.cs`, `Kasa.Api/RaporEndpoints.cs`, `Kasa.Api/Dtos.cs`, `Kasa.Api.Tests/Altin/uc-envanteri.txt`
- Create: `Kasa.Api/PosOzeti.cs`
- Test: Create `Kasa.Core.Tests/GiderTuruDagilimiTests.cs`, `Kasa.Api.Tests/GiderTuruRaporTests.cs`

**Interfaces:**
- Consumes: Task 1 `Islem.GiderTuru`, `EkstreKayitEntity.GiderTuru`; Task 3 ile kaydedilmiş gider satırları.
- Produces:
  - Kasa.Core: `public record GiderTuruKanalTutari(string Kanal, decimal Tutar);` `public record GiderTuruSatiri(string? Tur, string Ad, IReadOnlyList<GiderTuruKanalTutari> Kanallar, decimal Ortak, decimal Genel, decimal DagilimBekleyen, decimal Toplam);` `public record GiderTuruDagilimi(int Yil, int Ay, IReadOnlyList<GiderTuruSatiri> Satirlar);`
  - `public static GiderTuruDagilimi HesapMotoru.GiderTurleriHesapla(int yil, int ay, IReadOnlyList<Kanal> kanallar, IReadOnlyList<Islem> islemler)` — `AylikHesapla` ile aynı etki ayı ve aynı süzgeçler; `Kanallar` her satırda raporun kanal sırasıyla (sıfırlar dahil); kanal adı `Ortak` olan satırlar `Ortak`, `YalnizGenelKasa` olanlar `Genel`, `DagilimBekliyor` olanlar `DagilimBekleyen` sütununa; satırlar `GiderTurleri.Tumu` sırası, `null` en sonda, yalnız sıfır olmayanlar. **Değişmez:** her kanal için satır toplamı = aynı girdilerle `AylikHesapla`'nın `CariGiden + SabitGider + KrediKarti`'si; `Ortak` toplamı = ortak gider toplamı; `Genel` toplamı = `GenelGider`; `DagilimBekleyen` toplamı = `DagilimBekleyenTutar`.
  - Kasa.Api: `public record PosKalemiDto(decimal BrutKartSatisi, decimal PosKomisyonu, decimal? Oran);` `public record PosOzetiDto(PosKalemiDto Toplam, PosKalemiDto Web, PosKalemiDto Magaza);` `public record GiderTuruRaporuDto(int Yil, int Ay, IReadOnlyList<GiderTuruSatiri> Satirlar, PosOzetiDto Pos, string? Uyari);`
  - `internal static class PosOzeti` (Kasa.Api/PosOzeti.cs): `internal static string? UyeIsyeriNumarasi(string aciklama)`; `internal static IReadOnlySet<string> WebNumaralari(IEnumerable<string> aciklamalar)` (satırında "WEBPOS" ya da "VPOS" geçen numaralar, `Normalize` sonrası); `internal static PosOzetiDto Ay(KasaDbContext db, int yil, int ay, decimal toplamPosKomisyonu)`. Brüt: ayın banka belgelerinin `SatirlarJson` satırlarından, giriş yönlü, "KART ISLEMLERI" ile başlayan, "UCRETI"/"BSMV" geçmeyen kart satışları; aynı (Tarih, Tutar, KaynakSatir) bir kez. Web/mağaza komisyonu: iptal edilmemiş, `GiderTuru == PosKomisyonu` ekstre kayıtlarının açıklamasındaki üye işyeri numarasından. `Toplam.PosKomisyonu` = tür dağılımındaki `PosKomisyonu` satırının toplamı (elle girilenler dahil). `Oran` = komisyon / brüt (brüt 0 ise null), 4 basamak.
  - `HesapServisi.GiderTurleri(int yil, int ay, CancellationToken ct) : GiderTuruRaporuDto` — açık ayda `AylikVeKarantina` ile aynı yükleme; kilitli ayda kanal toplamları dondurulmuş raporla karşılaştırılır, farkta `Uyari` = "Bu ay kapatıldıktan sonra kayıtları değişti; tür dağılımı kapatılmış rapordan farklı." (rakamlar uydurulmaz).
  - `GET /api/rapor/gider-turleri?yil=&ay=` → `GiderTuruRaporuDto`; yetki `/rapor/aylik` ile aynı (izleyici okur); `yil`/`ay` doğrulaması aylık uçla aynı.

- [ ] **Step 1: Failing tests yaz**
  - Kasa.Core `GiderTuruDagilimiTests`: `Kanal_tur_toplamlari_aylik_raporla_ayni` (karışık türler, üç tip, iki kanal); `Ortak_giderin_turu_ortak_sutununda_kanal_toplamlari_raporla_ayni`; `Kartla_odenen_giderin_turu_etki_ayinda_gorunur` (KrediKarti tipi, ertesi ayın dağılımında); `Turu_olmayan_satir_belirlenmemis_satirinda_en_sonda`; `Genel_ve_dagilim_bekleyen_ayri_sutunda`.
  - Kasa.Api `GiderTuruRaporTests`: `Pos_komisyonu_ve_orani_web_ve_magaza_ayri` (uydurma belge: web ve mağaza brüt satışları, ücret ve BSMV satırları kaydedilmiş); `Vpos_yazan_web_uye_isyeri_satiri_web_sayilir`; `Ayni_donemi_kapsayan_iki_belge_brutu_iki_kez_saymaz`; `Elle_girilen_pos_komisyonu_yalniz_toplamda`; `Web_pos_oraniyla_bolunen_komisyon_toptan_ve_mezata_ayni_oranla_gelir`; `Tur_eklemek_hicbir_kanal_bakiyesini_ve_ay_sonucunu_degistirmez` (önce/sonra panel, haftalık, aylık); `Izleyici_tur_dagilimini_okur`; `Kilitli_ayda_dagilim_gorunur`.
- [ ] **Step 2:** `dotnet test Kasa.Core.Tests --filter "FullyQualifiedName~GiderTuruDagilimi"` ve `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~GiderTuruRapor"` → FAIL.
- [ ] **Step 3: Uygula.**
- [ ] **Step 4:** aynı komutlar PASS; uç envanterini yenile; `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~Altin|FullyQualifiedName~Rapor|FullyQualifiedName~UcEnvanteri"` PASS.
- [ ] **Step 5: Commit** `feat(rapor): aylık gider türü dağılımı ve POS komisyonu oranı`

### Task 5: İstemci sözleşmesi ve görünüm modelleri (Kasa.ApiClient + Kasa.App.Core)

**Files:**
- Modify: `Kasa.ApiClient/Dtos.cs` (`IslemDto`, `IslemYaz`), `Kasa.ApiClient/EkstreAktarmaDtos.cs` (+ kural ve öneri DTO'ları; dosyayı `git grep -n "record EkstreKuralYaz" Kasa.ApiClient` ile bulun), `Kasa.ApiClient/IKasaApi.cs`, `Kasa.ApiClient/KasaApiClient.cs`, `Kasa.App.Core/IslemlerViewModel*.cs`, `Kasa.App.Core/EkstreAktarmaModelleri.cs` (`EkstreSatirEditor`) ve ilgili `EkstreSatirEditor.*.cs`, `Kasa.App.Core/EkstreAktarmaViewModel.Kurallar.cs`, `Kasa.App.Core/AylikViewModel.cs`, testlerdeki sahte API (`Kasa.App.Core.Tests/SahteApi.cs`)
- Create: `Kasa.App.Core/GiderTuruSecimi.cs`
- Test: Create `Kasa.App.Core.Tests/GiderTuruTests.cs`, `Kasa.Sozlesme.Tests/GiderTuruSozlesmeTests.cs`; Modify `Kasa.ApiClient.Tests` (yeni uçların istek biçimi)

**Interfaces:**
- Consumes: Task 2–4 DTO'ları ve uçları (alan adları birebir; `DtoEslesmeTests` eşitliği arar).
- Produces:
  - ApiClient: `IslemDto(..., string? GiderTuru = null)`, `IslemYaz(..., int Surum = 0, string? GiderTuru = null)`, `EkstreSatirYaz(..., string? GiderTuru = null)`, kural yaz/dto `string? GiderTuru = null`, öneri `GiderTuru`, `GiderTuruKaynagi`; `GiderTuruYaz(string? GiderTuru, int Surum, Guid? IstekId = null)`; `GiderTuruRaporuDto` ve alt kayıtları (sunucuyla aynı adlar).
  - `IKasaApi`: `Task<IslemDto> GiderTuruDegistirAsync(int id, GiderTuruYaz yaz, CancellationToken ct = default)`; `Task<GiderTuruRaporuDto> GiderTurleriAsync(int yil, int ay, CancellationToken ct = default)`; `IslemlerAsync(..., string? cari = null, string? giderTuru = null)`.
  - `public sealed record GiderTuruSecenegi(string Kod, string Ad);` `public static class GiderTuruSecimi { public static IReadOnlyList<GiderTuruSecenegi> Secenekler { get; } }` — ilk öğe `("", "Türü belirlenmemiş")`, sonra `GiderTurleri.Secilebilir` sırasıyla. Yeni istemci her yazmada türü açıkça gönderir (`""` dahil).
  - `IslemlerViewModel`: formda `SeciliGiderTuru : GiderTuruSecenegi`; listede satır türü adı; `FiltreGiderTurleri` + seçili süzgeç (`IslemlerAsync`'e geçer); `GiderTuruDegistirCommand` (satır, seçenek) → `GiderTuruDegistirAsync`, başarıda satır yenilenir, 409'da mevcut çakışma iletisi deseni.
  - `EkstreSatirEditor`: `GiderTuru` (yalnız gider satırında görünür, `GiderTuruGorunur`), öneriden dolar, `GiderTuruKaynagiMetni` ("kural", "hafıza", "yapay zekâ", "ekstre açıklaması"); gider dışı satırda gönderilmez.
  - Kural düzenleyicisi: `GiderTuru` seçimi yalnız gider kuralında.
  - `AylikViewModel`: aylık rapordan bağımsız `GiderTurleriAsync` yüklemesi; `GiderTuruSatirlari`, `PosOzetiMetni` ("POS komisyonu: X ₺, kart satışının %Y'si"; oran yoksa yalnız tutar), `GiderTuruUyarisi`, kendi hata metni (aylık rapor yine görünür).

- [ ] **Step 1: Failing tests yaz:** `GiderTuruTests` — `Secenekler_belirlenmemis_ile_baslar_ve_11_tur_icerir`; `Islem_formu_turu_acikca_gonderir_bos_secim_bos_dize`; `Duzenleme_kayitli_turu_secili_getirir`; `Tur_suzgeci_istege_gecer`; `Turunu_degistir_basarida_satiri_yeniler`; `Ekstre_gider_satiri_oneriden_turu_ve_kaynagini_alir`; `Gider_disi_ekstre_satiri_turu_gondermez`; `Aylik_tur_dagilimi_hatasi_raporu_bozmaz`; `Pos_ozeti_metni_oranla_yazilir`. `GiderTuruSozlesmeTests` — gerçek sunucuyla gidiş-dönüş: işlem türü, türünü değiştir, tür dağılımı ucu.
- [ ] **Step 2:** `dotnet test Kasa.App.Core.Tests --filter "FullyQualifiedName~GiderTuru"` ve `dotnet test Kasa.Sozlesme.Tests --filter "FullyQualifiedName~GiderTuru"` → FAIL.
- [ ] **Step 3: Uygula.**
- [ ] **Step 4:** `dotnet test Kasa.App.Core.Tests`, `dotnet test Kasa.ApiClient.Tests`, `dotnet test Kasa.Sozlesme.Tests` PASS.
- [ ] **Step 5: Commit** `feat(app): gider türü görünüm modelleri ve istemci sözleşmesi`

### Task 6: MAUI görünümleri (Kasa.App)

**Files:**
- Modify: `Kasa.App/Views/IslemlerPage.xaml` (+ `.cs`), ekstre satır düzenleyicisi (`Kasa.App/Views/EkstreHareketPenceresi*.cs` ve `EkstreAktarmaPage*.cs`), kural formu (`Kasa.App/Views/EkstreAktarmaPage.Kurallar.cs`), `Kasa.App/Views/AylikPage.xaml` (+ `.cs`)

**Interfaces:**
- Consumes: Task 5 görünüm modeli özellikleri ve komutları (adlar birebir).

- [ ] **Step 1:** İşlem formuna "Gider türü" seçimi; listeye tür sütunu ve süzgeç; satır menüsüne "Türünü değiştir" (seçenek listesi açılır). Ekstre satırında ve kural formunda tür seçimi (yalnız gider). Aylık sayfada "Gider türleri" bölümü: türler satırda, kanallar + Ortak/Genel/Dağılım bekleyen sütunlarda, altında POS özeti metni ve uyarı. İzleyicide yalnız okuma (mevcut rol deseni).
- [ ] **Step 2:** `dotnet build Kasa.App -f net10.0-windows10.0.19041.0` (projede kullanılan Windows hedefini `Kasa.App.csproj`'dan doğrulayın) hatasız; `dotnet test Kasa.App.Core.Tests` PASS.
- [ ] **Step 3: Commit** `feat(app): gider türü ekranları`

### Task 7: Web arayüzü (Kasa.Api/wwwroot), liste eşitliği testi ve belge

**Files:**
- Modify: `Kasa.Api/wwwroot/ui-core.js` (tür listesi, ad yardımcısı), `Kasa.Api/wwwroot/app.js` (gider penceresi ~1020-1130, işlemler listesi ~777-830, aylık rapor ~676-724), `Kasa.Api/wwwroot/statement-import-ui.js` (satır ~393, gövde ~671/756), `Kasa.Api/wwwroot/statement-rules-ui.js` (~95, ~209), `README.md` (bir cümle)
- Test: Modify/Create `Kasa.Api.Ui.Tests` testleri; Create `Kasa.Api.Tests/GiderTuruWebListesiTests.cs`

**Interfaces:**
- Consumes: Task 2–4 uçları; `GiderTurleri` adları.
- Produces: `ui-core.js` içinde `GIDER_TURLERI` (kod → görünen ad, `GiderTurleri.Secilebilir` sırası) ve `giderTuruAdi(kod)`.

- [ ] **Step 1: Failing tests yaz:** `GiderTuruWebListesiTests.Web_listesi_sunucu_listesiyle_ayni` (`ui-core.js` metninde her seçilebilir kod ve görünen ad, aynı sırada); Node: gider penceresi türü gönderir (boş seçim `""`), düzenlemede kayıtlı tür seçili; işlemler listesi tür süzgecini sorguya koyar; türünü değiştir isteği; ekstre satırında öneri türü ve kaynağı, gider dışı satırda alan yok; kural formunda tür yalnız gider kuralında; aylık raporda tür tablosu ve POS özeti; izleyicide türünü değiştir yok.
- [ ] **Step 2:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~GiderTuruWebListesi"` ve `npm test --prefix Kasa.Api.Ui.Tests` → FAIL.
- [ ] **Step 3: Uygula;** README'ye bir cümle (gider türleri ve POS komisyonu oranı).
- [ ] **Step 4:** aynı komutlar PASS; ESLint/Prettier (`npm run lint --prefix Kasa.Ui.E2E` ve projede tanımlı biçim denetimi) ve `node --check` değişen dosyalarda temiz.
- [ ] **Step 5: Commit** `feat(web): gider türü seçimi, süzgeci ve aylık tür dağılımı`

### Son doğrulama (ana oturum)

- `dotnet test` tüm test projeleri (Kasa.Core.Tests, Kasa.Api.Tests, Kasa.ApiClient.Tests, Kasa.App.Core.Tests, Kasa.Sozlesme.Tests) ve `npm test --prefix Kasa.Api.Ui.Tests` yeşil; `dotnet format --verify-no-changes` temiz; `rapor-altin.json` değişmemiş (`git diff --stat origin/release/2.x -- Kasa.Api.Tests/Altin/rapor-altin.json` boş).
- Spec "Kabul" maddelerinin her biri bir testle eşleşir (yukarıdaki test adları).
