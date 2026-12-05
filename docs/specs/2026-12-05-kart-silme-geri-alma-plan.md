# Kalan silme ve geri alma işleri — uygulama planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** PDF ekstre geçmişi olan kart, kasa kontrolü kaydı ve alıcı hesabı masaüstünden gerekçeyle silinebilsin; kredi erken kapaması geri alınabilsin; silinmiş kaydın eski isteği 500 yerine 409 alsın.

**Architecture:**
- Her durum kendi sunucu ucunda, önceki silme işlerinin kuralıyla (aşağıda "Ortak silme kuralı").
- Sunucu: kart silme `FinansTakipEndpoints.KartSil`'de genişler. Kasa kontrolü ve alıcı silme kendi uç dosyalarına eklenir. Erken kapama geri alma `Change` üzerinden yeni bir uçtur.
- Erken kapamanın iptal ettiği taksitler, kapama isteğinin mevcut `FinansIstekler.OncekiJson` sütununda saklanır. Eski kapamalarda liste denetim izinden okunur. Göç yoktur.
- `Kasa.ApiClient`'a üç istemci metodu ve bir önizleme metodu eklenir. Masaüstünde görünüm modelleri (`Kasa.App.Core`) ve sayfalar (`Kasa.App`) bağlanır.

**Tech Stack:** .NET 10, ASP.NET Core minimal API, EF Core (SQLite), .NET MAUI (Windows), CommunityToolkit.Mvvm, xUnit v3. Yeni paket yok.

**Spec:** `docs/specs/2026-12-05-kart-silme-geri-alma.md` (önce onu okuyun; bağlayıcıdır).

## Global Constraints

**Sınırlar**
- Tek dal `ozellik/kart-silme-geri-alma`, tek PR. Dört parça sırayla. Her parçanın son görevi bütün paketi yeşil bırakır.
- Yeni NuGet paketi, EF göçü, sürüm değişikliği ve yayın yok. Push ve PR bu planın dışındadır.
- Yalnız Windows masaüstü değişir; web ve iPhone değişmez. Sunucu uçları istemciden bağımsızdır.
- Kapsam dışı: takipsiz eski kart, eski `KartOdemeler`, takibe geçirmeyi geri alma, başlangıç öncesi kart gideri, genel "geri al", mali onay kutuları.

**Ortak silme kuralı** (örnekler: `KrediSil` `Kasa.Api/FinansTakipEndpoints.cs:419-449`, `AlisEndpoints.Sil` `Kasa.Api/AlisEndpoints.cs:169-196`)
- Gerekçe zorunlu, 1–2000 karakter:
  - `Change` uçlarında `Text(dto.Aciklama)`.
  - Diğer uçlarda `AlisEndpoints.Sil`'deki üç 400 iletisi: `"Silme nedenini yazın."`, `"Silme nedeni en fazla 2000 karakter olabilir."`, `"Silme nedeni: " + GirdiDogrulama.GecersizKarakterIletisi(...)`. Hepsi `{ hata }` gövdesiyle.
- Değişiklikten önce `using var denetim = db.Denetle(gerekce, dto.IstekId);`. Silinen ve değişen her satır denetim izine gerekçeyle yazılır.
- Sürüm farkı 409.
- İstek kimliği `FinansHesaplari.Tekrar` ile denetlenir: aynı istek aynı yanıtı alır, başka içerik 409 `ISTEK_KIMLIGI_CAKISMASI`. Başarıda `FinansHesaplari.IstekKaydet`.
- Ay kilidi `SaveChanges` kancasında (`AyKilidiKurallari`) işler: 409 `AyKilidiKurallari.KilitIletisi`. Yalnız kart silme, PDF satırları için iletiyi önceden denetler (Task 2). Öteki uçlar kancanın iletisini kullanır.
- Bağlı etkin kayıt zincirleme silinmez. İleti, kullanıcının önce neyi kaldıracağını söyler.
- Masaüstü:
  - Kod sayfalarında kırmızı `TakipUi.Tehlikeli` düğme, XAML'de `BtnDanger`.
  - Tek `DisplayPromptAsync` hem uyarır hem gerekçe ister (`"Sil"`/`"Vazgeç"`, geri almada `"Geri al"`/`"Vazgeç"`; `maxLength: 2000`).
  - Kayıt pencere açılmadan yakalanır. `OturumluViewModel.GerekceyleAsync(..., bosGerekceGecerli: true)` kullanılır.
  - Model, seçim değiştiyse işlem yapmaz. Yeniden deneme aynı istek kimliğini kullanır (`TekrarAnahtari`).
- Uç ekleyen görev uç envanterini yeniler:
  - `KASA_UC_ENVANTERI_YAZ=1 dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~UcEnvanteriTests"`, ardından aynı komut değişkensiz → PASS.
  - `git diff Kasa.Api.Tests/Altin/uc-envanteri.txt` yalnız yeni uç bloklarını ve sonraki blokların yeniden numaralanmasını gösterir.

**Sabit iletiler** (birebir; spec'ten olanlar işaretli ✱)
- ✱ `"Bu kayıt silinmiş."`: `Change` tekrarında kart ya da kredi yok, 409.
- ✱ `"Bu kasa kontrolü silinmiş."`: kasa kontrolü oluşturma ve açıklama tekrarında, 409.
- ✱ `"Bu alıcının {n} alışı var; önce alışları Alışlar ekranından silin ya da hesabı pasif bırakın."`: 409.
- ✱ `"Bu kredinin geri alınacak erken kapaması yok."`: 409.
- ✱ `"Bu kapamanın iptal ettiği taksitler bulunamadı; taksitleri tek tek düzeltin."`: 409.
- ✱ Kart silme uyarısına eklenen cümle: `"PDF İçe Aktarma'daki ekstreleri ve satırları da silinecek."`
- ✱ Geri alma uyarısı: `"Kapama taksiti silinir ve iptal edilen {n} taksit geri gelir. Tarihi geçmiş olanlar kendi günlerinde kasaya işlenir."`
- ✱ Düğme: `"Erken kapamayı geri al"`. Alıcı satırında `"Sil"`.
- Kart engel listesi maddesi: `"{n} ekstre satırını PDF İçe Aktarma bölümünden gerekçeyle iptal edin"`.
- Kart ekstre kilidi: `"Kart silinemez: PDF İçe Aktarma'da {ay} ayına ait ekstre satırları var ve bu ay kapalı. Kartı silmek için önce {ay} ayını gerekçeyle açın."`
  - `{ay}` = `WebPosOranlari.AyAdi(yıl, ay)`, ör. `"Temmuz 2026"`.
- Kasa kontrolü: 404 `"Kasa kontrolü bulunamadı."`, sürüm 409 `"Kontrol kaydı değişmiş. Yenileyin."` (açıklama ucuyla aynı).
- Alıcı:
  - 404 `"Alıcı bulunamadı."`.
  - Ekrandan sonra değişmiş hesap 409 `"Alıcı hesabı değişmiş. Yenileyip tekrar deneyin."`.

**Doğrulama komutları**
- Dar: `dotnet test <Proje> --filter "FullyQualifiedName~<Sınıf>"`.
- Parça sonu:
  - `dotnet test Kasa.Api.Tests`
  - `dotnet test Kasa.App.Core.Tests`
  - `dotnet test Kasa.ApiClient.Tests`
  - `dotnet test Kasa.Sozlesme.Tests --filter "FullyQualifiedName~MimariTests|FullyQualifiedName~TakipSozlesme|FullyQualifiedName~KapsamTests|FullyQualifiedName~DtoEslesme|FullyQualifiedName~AylikGiderVeKontrolSozlesme|FullyQualifiedName~AlisSozlesme"`. `KapsamTests` ve `DtoEslesme` yeni istemci metotlarının sözleşme kapsamını ve DTO eşliğini denetler.
  - `dotnet build Kasa.App/Kasa.App.csproj -f net10.0-windows10.0.19041.0`: 0 hata, 0 uyarı.
  - `bash .github/scripts/maui-lint.sh`: taban içinde.
  - `dotnet format whitespace --folder . --exclude '**/bin/' '**/obj/' --verify-no-changes`: temiz.
- Bilinen kararsız test: `YapayZekaSozlesmeTests` tam koşuda 429 ile düşebilir; bu işin parçası değildir.

**Proje kuralları**
- `Kasa.App.Core`'da `using Kasa.Core;` yazılmaz. `Kasa.Core.Kodlar` serbesttir.
- App.Core testleri sırayla koşar (`TestParalelligi.cs`).
- `Kasa.App` satırları 200 karakteri aşmaz (maui-lint). Uzun iletiler birleştirilmiş dizgelerle bölünür.
- Depo herkese açık: testler uydurma veriyle yazılır.
- Commit konusu Türkçedir (`feat(api): …`, `feat(app): …`, `fix(api): …`, `docs: …`). Her mesaj `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` satırıyla biter.

## Review Focus

1. Banka ekstresinde bu karta bağlı, iptal edilmiş bir kart ödemesi satırı varken kart silinirse: banka belgesi açılmaya devam etmeli, satır iptal edilmiş görünmeli, belgenin öteki satırları değişmemeli. → Task 2 `Banka_ekstresindeki_kart_odemesi_once_iptal_ettirilir_sonra_bagi_bosalir_belge_acilir`.
2. PDF satırları birden çok kapalı aya yayılıyorsa ileti, açılması gereken en eski ayı söylemeli; o ay açılınca silme geçmeli. → Task 2 `Kapali_aydaki_pdf_satiri_silmeyi_en_eski_kapali_ay_adiyla_engeller`.
3. Kapamanın iptal ettiği bir taksit sonradan elle (PUT) geri açıldıysa geri alma onu ikinci kez saymamalı; uyarıdaki {n} yalnız gerçekten geri gelecekleri saymalı. → Task 10 `Elle_geri_acilan_taksit_ikinci_kez_sayilmaz`.
4. Geri alınmış kapamanın eski isteği aynı istek kimliğiyle yeniden gelirse kredi yeniden kapanmamalı. → Task 10 `Geri_alinan_kapamanin_eski_istegi_krediyi_yeniden_kapatmaz`.
5. Geri yükleme:
   - Yedekten sonra açılıp silinen alıcı raporda "kayboldu, yeniden açın" diye geçmemeli. → Task 7 `Yedekten_sonra_acilip_silinen_alici_kayboldu_diye_raporlanmaz`.
   - Yedekten sonra adı değiştirilip silinen alıcı yine kilitlenmeli. → Task 7 `Yedekten_sonra_adi_degistirilip_silinen_alici_de_kilitlenir`.

---

## Parça 1 — PDF ekstre geçmişi olan kart ve `Change` tekrarı

### Task 1: Silinmiş kart ya da kredinin eski isteği 409 alır

**Files:**
- Modify: `Kasa.Api/FinansTakipEndpoints.cs:673-701` (`Change`; tekrar satırı 684).
- Test: Modify `Kasa.Api.Tests/KrediKartiSilmeTests.cs`, `Kasa.Api.Tests/KrediSilmeTests.cs`.

**Interfaces:**
- Produces: `internal const string SilinmisKayitIletisi = "Bu kayıt silinmiş.";` (`FinansTakipEndpoints`).
- `Change`'in tekrar geri çağrısı önce kaydın varlığını denetler:
  - Kart için `db.KrediKartlari.Any`, kredi için `db.Krediler.Any`.
  - Kayıt yoksa `Results.Json(new { hata = SilinmisKayitIletisi }, statusCode: 409)`.
  - Varsa bugünkü `Results.Ok(Kart/Kredi)`.
- `KartMasrafEndpoints` de `Change`'i kullandığından aynı düzeltmeyi alır.

- [ ] **Step 1: Failing tests**
  - `KrediKartiSilmeTests.Silinmis_kartin_eski_istegi_tekrar_gelince_409_alir`:
    - Kart `KartTakipYaz` (istek X) ile açılır, `KartHarcamaYaz` (istek Y) ile harcama girilir.
    - Harcama iptal edilir, kart silinir (204).
    - X'in POST `/api/takip/kartlar` tekrarı ve Y'nin POST `/api/takip/kartlar/{id}/harcamalar` tekrarı → 409, `Hata(govde) == "Bu kayıt silinmiş."`.
  - `KrediSilmeTests.Silinmis_kredinin_eski_istegi_tekrar_gelince_409_alir`:
    - Kredi `KrediTakipYaz` (istek X) ile açılır, `TakipDurumYaz` (istek Y) ile arşivlenir, sonra silinir.
    - X ve Y tekrarları → 409, `"Bu kayıt silinmiş."`.
- [ ] **Step 2:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~KrediKartiSilmeTests|FullyQualifiedName~KrediSilmeTests"` → yeni iki test FAIL (`InternalServerError`).
- [ ] **Step 3:** `Change`'in geri çağrısını yukarıdaki gibi değiştirin.
- [ ] **Step 4:** Aynı komut → PASS.
- [ ] **Step 5: Commit:** `fix(api): silinmiş kartın ve kredinin eski isteği 500 yerine 409 alır`.

### Task 2: PDF ekstre geçmişi olan kart ekstreleriyle birlikte silinir

**Files:**
- Modify: `Kasa.Api/FinansTakipEndpoints.cs:454-553` (`KartSil` belge yorumu, `KartSil`, `KartSilmeEngeli`).
- Modify: `Kasa.ApiClient/FinansTakipDtos.cs:72-74` (`TakipKartSilAsync` belge yorumu: 409 nedenleri artık "etkin hareket ya da ekstre satırı, eski kayıt, kilitli ay").
- Test: Modify `Kasa.Api.Tests/KrediKartiSilmeTests.cs`. Sınıf özeti (14-21) güncellenir. 200-242'deki `Ekstre_aktarim_gecmisi_olan_kart_satir_iptal_edilse_de_silinmez` kaldırılır; yerine aşağıdaki testler gelir.

**Interfaces:**
- Consumes: `EkstreKaynakKurallari.Dogrula` (`db.EkstreDegisikligi`), `AyKilidiKurallari` (`EkstreKayitEntity` tarih kilidi, `AyKilidiKurallari.cs:118`), `WebPosOranlari.AyAdi(int, int)`.
- Produces: `private static string? KartEkstreKilidi(KasaDbContext db, IReadOnlyCollection<EkstreKayitEntity> satirlar)`. Kapalı aya düşen en eski satırın ayıyla "Kart ekstre kilidi" iletisini döner; yoksa null.

**`KartSilmeEngeli` değişiklikleri** (imza aynı):
- PDF engel bloğu (514-519) kalkar. Eski sürüm ödemesi ve başlangıç öncesi gider engelleri aynen kalır.
- Etkin PDF satırları, iptal edilmemiş ekstre satırlarıdır. Şunlardan biri doğruysa sayılır:
  - `KartHarcamaId` kartın harcamalarından birini gösterir,
  - `KartOdemeId` kartın ödemelerinden birini gösterir,
  - satır kartın kendi belgesinde değildir (`EkstreBelgeler.KartId != id`) ama `KrediKartiId == id`'dir.
- Bu satırların sahip olduğu harcama ve ödemeler "ödeme" ve "kart hareketi" sayılarından düşülür.
- Etkin PDF satırları tek maddede sayılır: `"{n} ekstre satırını PDF İçe Aktarma bölümünden gerekçeyle iptal edin"`.
- Madde sırası: ödeme → **ekstre satırı** → alış ödemesi → gider → devir → kart hareketi.
- Kartın kendi belgesinde kayıt üretmemiş etkin satır (`Eslestir`) engel değildir; belgeyle silinir.

**`KartSil` engelden sonra** (tek `SaveChanges`, `try/finally` ile `db.EkstreDegisikligi = true/false`):
1. `belgeIds` = `EkstreBelgeler.KartId == id`.
2. `kendiSatirlar` = bu belgelerin bütün `EkstreKayitlar` satırları.
3. `bagliSatirlar` = başka belgelerde `KrediKartiId == id` ya da `KartHarcamaId`/`KartOdemeId` kartın kaydını gösteren satırlar. Engelden geçtiyse hepsi iptal edilmiştir.
4. `KartEkstreKilidi(db, kendiSatirlar ∪ bagliSatirlar)` doluysa `Require(false, ileti, 409)`. Bu ön denetim değişiklikten önce yapılır.
5. Bağları ve belgeleri temizle:
   - `bagliSatirlar`'da `KrediKartiId`, `KartHarcamaId`, `KartOdemeId` null olur.
   - `YapayZekaOneriler` (`BelgeId ∈ belgeIds`) silinir.
   - `YapayZekaCagrilar.BelgeId` null olur; harcama sınırı kaydı kalır.
   - `EkstreYokSayilanlar` silinir, sonra `kendiSatirlar`, sonra `EkstreBelgeler`.
6. Ardından mevcut silmeler gelir (avans, iade, taksit, harcama, ödeme, ekstre, takip, bildirim, kart).
- PDF dosyalarına dokunulmaz (yedek bakımı 24 saat sonra temizler).
- `ErpHareketler` yalnız ERP belgelerindedir (`KartId` boş, `EkstreAktarmaEndpoints.cs` ~165-175); kart belgesinde olmaz.

- [ ] **Step 1: Test yardımcıları** (`KrediKartiSilmeTests`, mevcut 210-230 ve `EkstreAktarmaTests.Document` 43-73 deseninde):
  - `Belge(KasaWebFactory f, HttpClient c, int? kartId, params (DateOnly Tarih, string Aciklama, decimal Tutar, string Islem)[] satirlar) → Task<EkstreBelgeDto>`.
    - `kartId` null ise `Kaynak = "Banka"`, `HesapAdi = "Vadesiz"`; değilse `"Kart"`.
    - Belge veritabanına doğrudan yazılır, `GET /api/ekstre-aktar/{id}` döner.
  - `Kaydet(HttpClient c, EkstreBelgeDto belge, params EkstreSatirYaz[] satirlar) → Task<EkstreBelgeDto>`: önizleme, sonra kaydet (`TekrarOnay: true`).
  - `SatirIptal(HttpClient c, EkstreBelgeDto belge, int kayitId) → Task<EkstreBelgeDto>`.
- [ ] **Step 2: Failing tests**
  - `Pdf_ekstresi_olan_kart_belge_satirlar_ve_yapay_zeka_onerileriyle_silinir_kasa_degismez`. Kurulum: `once = Panel`; kartın belgesinde üç satır:
    - Satır 1 `KartHarcama` 100: kaydedilir, sonra `SatirIptal`.
    - Satır 2 `Eslestir`: elle girilmiş harcamaya `EslesenKayitTuru: "KartHarcama"` ile bağlanır; harcama sonra Harcamalar'dan iptal edilir.
    - Satır 3 yok sayılır (`POST /api/ekstre-aktar/{id}/yok-say`).
    - Veritabanına bir `YapayZekaCagriEntity` (`BelgeId` = belge, `MaliyetUsd = 0.02m`, `Durum = YapayZekaCagriDurumlari.Tamam`) ve bir `YapayZekaOneriEntity` eklenir.
    - Beklenen:
      - Silme 204.
      - Belge, satırları, yok sayılanı ve önerisi yoktur.
      - Çağrı durur, `BelgeId == null`. `YapayZekaServisi.AyHarcamasi(db, cagri.Ay)` değişmez.
      - `KanallarAyni(once, Panel)`.
      - `DenetimOlaylari`'nda `Tur == "Sil"`, `Varlik == "EkstreBelge"`, `Gerekce == "Yanlış kart açıldı"` olayı vardır.
  - `Pdf_ekstresinden_gelen_etkin_harcama_ve_odeme_once_PDF_ice_aktarmadan_iptal_ettirilir`:
    - Kart belgesinde `KartHarcama` 100 ve `KartOdemesi` 40 kaydedilir.
    - Silme → 409, `"Kart silinemez; önce 2 ekstre satırını PDF İçe Aktarma bölümünden gerekçeyle iptal edin."`.
    - Ödeme satırı, sonra harcama satırı PDF'ten iptal edilir → silme 204.
  - `Banka_ekstresindeki_kart_odemesi_once_iptal_ettirilir_sonra_bagi_bosalir_belge_acilir` (Review Focus 1):
    - Karta elle 100 harcama girilir. Banka belgesinde `KartOdemesi` 50 (`KrediKartiId = kart.Id`) ve `Gider` 30 kaydedilir.
    - Silme → 409, `"Kart silinemez; önce 1 ekstre satırını PDF İçe Aktarma bölümünden gerekçeyle iptal edin; 1 kart hareketini Harcamalar sekmesinden gerekçeyle iptal edin."`.
    - Banka satırı PDF'ten, harcama Harcamalar'dan iptal edilir → silme 204.
    - `GET /api/ekstre-aktar/{banka}` 200 döner:
      - Ödeme satırı `Iptal`, `KrediKartiId`, `KartOdemeId` null.
      - Gider satırı değişmemiştir (`IslemId` dolu, `Iptal == false`).
    - Panel silmeden öncekiyle aynıdır.
  - `Yalniz_eslesmeyle_bagli_banka_satirina_dokunulmaz_kayit_yok_gorunur`:
    - Karta elle 50 ödeme girilir. Banka belgesinde `Eslestir` satırı `KartOdeme` ile bu ödemeye bağlanır.
    - Ödeme Ödemeler'den iptal edilir, kart silinir (204).
    - Banka satırı `Iptal == false`, `EslesmeTuru == "KartOdeme"`, `EslesmeId` = ödeme, `EslesmeDurumu == "KayitYok"`.
  - `Kapali_aydaki_pdf_satiri_silmeyi_en_eski_kapali_ay_adiyla_engeller` (Review Focus 2):
    - Kart açılışı `Month.AddMonths(-2)` (1 Temmuz). Kart belgesinde 10 Temmuz ve 10 Ağustos `KartHarcama` satırları kaydedilir, ikisi de iptal edilir.
    - `AyiKapat(c, Old)` (kilit 31 Ağustos).
    - Silme → 409, `"Kart silinemez: PDF İçe Aktarma'da Temmuz 2026 ayına ait ekstre satırları var ve bu ay kapalı. Kartı silmek için önce Temmuz 2026 ayını gerekçeyle açın."`. Kart ve panel değişmez.
    - `AyiKapat(c, Month.AddMonths(-2), ac: true)` → silme 204.
- [ ] **Step 3:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~KrediKartiSilmeTests"` → yeni testler FAIL (eski PDF iletisi).
- [ ] **Step 4:** `KartSilmeEngeli`, `KartEkstreKilidi` ve `KartSil`'i yukarıdaki sırayla yazın. Belge yorumları spec bölüm 1'e bağlanır. `TakipKartSilAsync` yorumunu güncelleyin.
- [ ] **Step 5:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~KrediKartiSilme|FullyQualifiedName~Ekstre|FullyQualifiedName~KilitliDonem"` → PASS.
- [ ] **Step 6: Commit:** `feat(api): PDF ekstre geçmişi olan kart ekstreleriyle birlikte silinir`.

### Task 3: Masaüstü kart silme uyarısı ve eski belge (parça sonu)

**Files:**
- Modify: `Kasa.App/Views/KartTakipPage.cs:264-266` (`DisplayPromptAsync` metni).
- Modify: `docs/specs/2026-11-30-kredi-karti-silme.md:22-25` (PDF engeli maddesi) ve `:59-63` (Arayüz metni).
- Test: Modify `Kasa.App.Core.Tests/Donusturuculer/KrediKartiSilmeGorunumTests.cs`.

**Interfaces:**
- Uyarı metni birebir (200 karakter sınırı için iki parçalı dizge):
  `$"{kart.Ad}: kart, açılış borcu, ekstreleri ve iptal edilmiş hareketleri silinecek. PDF İçe Aktarma'daki ekstreleri ve satırları da silinecek. Bu işlem geri alınamaz. Silme nedenini yazın."`

- [ ] **Step 1: Failing test** `Silme_uyarisi_PDF_ekstrelerinin_de_silinecegini_soyler`:
  - `GorunumOrtami.Oku("Views/KartTakipPage.cs")`, `AlisSilmeGorunumTests.Sayfa_alisi_...` desenindedir.
  - `"PDF İçe Aktarma'daki ekstreleri ve satırları da silinecek."` ve `"Bu işlem geri alınamaz. Silme nedenini yazın."` içerilir.
- [ ] **Step 2:** `dotnet test Kasa.App.Core.Tests --filter "FullyQualifiedName~KrediKartiSilmeGorunumTests"` → FAIL.
- [ ] **Step 3:** Metni değiştirin. Aynı komut → PASS.
- [ ] **Step 4:** Eski belgeyi güncelleyin:
  - 22-25'teki madde şu cümleyle değişir: "PDF İçe Aktarma geçmişi artık engel değildir; belge ve satırları kartla birlikte silinir, etkin satır önce PDF İçe Aktarma'dan iptal edilir: bkz. `docs/specs/2026-12-05-kart-silme-geri-alma.md` §1."
  - Arayüz bölümündeki uyarı metni yukarıdakiyle aynı olur.
- [ ] **Step 5: Parça sonu doğrulaması:** Global Constraints'teki bütün parça sonu komutları → PASS, 0 hata/uyarı, lint ve biçim temiz.
- [ ] **Step 6: Commit'ler:** `feat(app): kart silme uyarısı PDF ekstrelerini söyler` ve `docs: kart silme belgesi PDF ekstre kuralına bağlandı`.

---

## Parça 2 — Kasa kontrolü silme

### Task 4: Kasa kontrolü silme ucu, tekrar düzeltmeleri ve istemci

**Files:**
- Modify: `Kasa.Api/KasaKontrolEndpoints.cs`:
  - `:20-22`: istek türü dışlama dizisi.
  - `:74-76`, `:113-115`: tekrar geri çağrıları.
  - `:144-147`: `/sonrasi` istekleri.
  - `:178`'den önce yeni `MapDelete`.
- Modify: `Kasa.Api/KasaKontrolDtos.cs:30`, `Kasa.ApiClient/KasaKontrolDtos.cs:23` ve `:39-55` (`IKasaKontrolApi`), `Kasa.ApiClient/KasaApiClient.KasaKontrol.cs:12`.
- Modify (sahteler): `Kasa.App.Core.Tests/KasaKontrolVeAylikGiderTests.cs:538-596` (`Sahte`), `Kasa.App.Core.Tests/AnaSayfaVeRaporIptalTests.cs:~359` (`KontrolSahtesi`).
- Modify: `Kasa.Api.Tests/Altin/uc-envanteri.txt` (yeniden üretilir).
- Test: Create `Kasa.Api.Tests/KasaKontrolSilmeTests.cs`. Modify `Kasa.ApiClient.Tests/KasaKontrolApiTests.cs`, `Kasa.Sozlesme.Tests/AylikGiderVeKontrolSozlesmeTests.cs:105-~140`.

**Interfaces:**
- DTO (iki tarafta aynı): `public record KasaKontrolSilYaz(Guid IstekId, int Surum, string Aciklama);`.
- Uç: `DELETE /api/kasa-kontrol/{id:int}`, gövde `[FromBody] KasaKontrolSilYaz`, `.RequireAuthorization("Editor")`, `AlisEndpoints.Mutate` içinde. Yanıt 204.
  - Gerekçe denetimi (Global Constraints).
  - `Denetle`.
  - Tekrar (`_ => Results.NoContent()`), istek türü `SilmeTuru = "KasaKontrolSil"`.
  - 404 `"Kasa kontrolü bulunamadı."`.
  - `dto.Surum != row.Surum` → `AlisEndpoints.Conflict("Kontrol kaydı değişmiş. Yenileyin.")`.
  - `Remove`, `IstekKaydet`, `SaveChanges`.
  - Kayıt ay kilidi kapsamında değildir; kapalı ayda da silinir.
- `internal const string SilinmisIletisi = "Bu kasa kontrolü silinmiş.";`. Oluşturma ve açıklama tekrarları kayıt yoksa `AlisEndpoints.Conflict(SilinmisIletisi)`.
- `private static readonly string[] SonrasiDisiIstekler = ["KasaKontrol", "KasaKontrolAciklama", "KasaKontrolSil"];` `/sonrasi` istek süzgeci bunu kullanır.
- İstemci: `Task KasaKontrolSilAsync(int id, KasaKontrolSilYaz girdi);` → `GonderJsonAsync(HttpMethod.Delete, $"api/kasa-kontrol/{id}", girdi)`.
- Sahte (`KasaKontrolVeAylikGiderTests.Sahte`): `public List<(int Id, KasaKontrolSilYaz Girdi)> KontrolSilmeleri = new(); public Exception? KontrolSilmeHatasi;`. Başarıda kaydı `Gecmis`'ten çıkarır. `KontrolSahtesi` boş uygulama alır.

- [ ] **Step 1: Failing tests** (`KasaKontrolSilmeTests`)
  - Yardımcılar `using static Kasa.Api.Tests.AylikGiderTests;` ile gelir: `Fabrika`, `Editor`, `Post`, `Panel`, `Today`, `Month`.
  - Ayrıca `Kontrol(HttpClient c, decimal gercek, string? not)` (`KasaKontrolTests.Kontrol` deseni), `Sil(HttpClient c, int id, KasaKontrolSilYaz g) → (HttpStatusCode, string)` ve `AyiKapat` (`KrediKartiSilmeTests.AyiKapat` ile aynı).
  - `Kasa_kontrolu_gerekceyle_silinir_rakamlar_degismez_denetimde_iz_kalir`:
    - 204, liste boş.
    - `/api/rapor/panel` ve `/api/rapor/haftalik` yanıt metinleri silmeden önceyle aynı.
    - Tek `Sil` olayı `Varlik == "KasaKontrol"`, `Gerekce == "Yanlış sayım"`.
  - `Ayni_istek_tekrari_204_farkli_icerik_409_eski_surum_409_silinmis_404`: sürüm+5 → 409 `"Kontrol kaydı değişmiş. Yenileyin."`; aynı istek iki kez 204; başka açıklama 409; yeni istek 404 `"Kasa kontrolü bulunamadı."`.
  - `Gerekcesiz_silme_400_kayit_kalir`: `"  "` → 400 `"Silme nedenini yazın."`.
  - `Kapali_ayda_da_silinir`: kontrol bugün kaydedilir. `((SabitSaat)f.Saat!).Ayarla(Today.AddMonths(1))`, eylül kapatılır → silme 204.
  - `Silinmis_kontrolun_eski_kayit_ve_aciklama_istegi_409_alir`: oluşturma (istek X) ve açıklama (istek Y) tekrarları silmeden sonra 409, `"Bu kasa kontrolü silinmiş."`.
  - `Silme_istegi_kontrolden_beri_degisenlere_girmez`: k1, k2 kaydedilir; k2 silinir. `GET /api/kasa-kontrol/{k1}/sonrasi`:
    - `Istekler`'de `Tur == "KasaKontrolSil"` yok.
    - `Degisiklikler`'de `Varlik == "KasaKontrol"` yok.
  - `Tek_mali_kayit_silinince_takip_baslangici_yeniden_degistirilebilir`: tek kayıt kontrolken başlangıç değişikliği 409; silmeden sonra 200.
  - `Izleyici_kontrolu_silemez` → 403.
  - `KasaKontrolApiTests.Kasa_kontrolu_silme_DELETE_govdesinde_surum_ve_gerekce_gonderir` (`FinansTakipApiTests` 37-43 deseni):
    - `(HttpMethod.Delete, "/api/kasa-kontrol/5")`.
    - Gövde `KasaKontrolSilYaz` olarak geri okunur.
  - Sözleşme: kasa kontrolü testinin `[SozlesmeKapsami]`'na `nameof(IKasaKontrolApi.KasaKontrolSilAsync)` eklenir. Testin sonunda `KasaKontrolSilAsync(kontrol.Id, new KasaKontrolSilYaz(Yeni(), kontrol.Surum, "Yanlış sayım"))` çağrılır; liste o kimliği içermez.
- [ ] **Step 2:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~KasaKontrolSilmeTests"` → FAIL (405/derleme).
- [ ] **Step 3:** Ucu, sabitleri, tekrar düzeltmelerini, DTO'ları, istemci metodunu ve iki sahteyi yazın.
- [ ] **Step 4:** Uç envanterini yenileyin (Global Constraints).
- [ ] **Step 5:** Aynı komut, `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~KasaKontrol|FullyQualifiedName~UcEnvanteri|FullyQualifiedName~UcYetki"` ve `dotnet test Kasa.ApiClient.Tests --filter "FullyQualifiedName~KasaKontrolApiTests"` → PASS. Ayrıca `dotnet build Kasa.App.Core.Tests` → 0 hata.
- [ ] **Step 6: Commit:** `feat(api): kasa kontrolü gerekçeyle silinir; silinmiş kontrolün eski isteği 409`.

### Task 5: Masaüstünde kasa kontrolü silme (parça sonu)

**Files:**
- Modify: `Kasa.App.Core/KasaKontrolViewModel.cs`: anahtarlar `:14-15`, `AciklaAsync`'ten sonra yeni metot (`:221`), `OturumTemizle` `:241-251`.
- Modify: `Kasa.App/Views/KasaKontrolPage.cs:32-37` ("Bu kontrolden beri değişenler" kartının düğme satırı).
- Test: Create `Kasa.App.Core.Tests/KasaKontrolSilmeTests.cs`. Modify `Kasa.App.Core.Tests/KasaKontrolGorunumTests.cs`.

**Interfaces:**
- Consumes: `IKasaKontrolApi.KasaKontrolSilAsync`, `KasaKontrolSilYaz` ve sahte alanları (Task 4).
- Produces: `public Task SilAsync(KasaKontrolSatiri satir, string gerekce, int onayOturumu)`:
  - `EditorMu` ve `Gecerli(onayOturumu)` değilse çıkar.
  - `Secili?.Veri.Id != satir.Veri.Id` → `Hata = "Seçili kontrol değişti. Silmek istediğiniz kontrolü yeniden seçip tekrar deneyin."`.
  - Boş gerekçe → `Hata = "Silme nedenini yazın."`.
  - `KasaKontrolSilYaz(…, satir.Veri.Surum, gerekce.Trim())`, istek kimliği `_silAnahtari.Al(new { satir.Veri.Id, g })`.
  - Başarıda: anahtar temizlenir, satır `Gecmis`'ten çıkar, `SeciliyiBirak()` çağrılır, `Mesaj = "Kasa kontrolü silindi. Kasa ve kanal bakiyeleri değişmedi."`.
  - `OturumTemizle` `_silAnahtari`'nı da temizler.
- Sayfa:
  - `var sil = Tehlikeli(new Button { Text = "Kontrolü sil" })`; kartın düğme satırı `DugmeSatiri(Editor(Açıklamayı kaydet), Editor(sil), Kapat)` olur.
  - Tıklamada önce `vm.Secili is not { } satir` yakalanır.
  - Pencere: `DisplayPromptAsync("Kontrolü sil", $"{satir.Baslik}: karşılaştırma kaydı silinecek; kasa ve kanal bakiyeleri değişmez. Bu işlem geri alınamaz. Silme nedenini yazın.", "Sil", "Vazgeç", maxLength: 2000)`.
  - Ardından `vm.SilAsync(satir, gerekce, oturum)`, `bosGerekceGecerli: true`.

Plan notu: Spec düğmeyi "Karşılaştırma geçmişi satırında 'Sil'" diye tarif ediyor. Ancak `TakipUi.Liste` satırı en çok bir hafif eylem taşır (`TakipUi.cs:328-330`) ve o eylem "Değişenleri göster"dir. Bu yüzden düğme, satır seçilince açılan "Bu kontrolden beri değişenler" kartında (spec'in gösterdiği 32-49 aralığında) "Kontrolü sil" adıyla durur.

- [ ] **Step 1: Failing tests** (`KasaKontrolSilmeTests`)
  - Kurulum: `Sahte { Gecmis = [k1, k2] }`, `TestOturumu.Ac(rol)`, `YukleAsync`, `IncelemeAsync(Gecmis[0])`.
  - Sayfa akışı yardımcısı `KrediKartiSilmeTests.Sil` deseninde (`bosGerekceGecerli: true`). Seçim burada yalnız `IncelemeAsync` ile değiştiği için pencere sırasında çalışan kanca `Func<Task>?` alır ve beklenir.
  - `Secili_kontrol_gerekceyle_silinir_listeden_kalkar_degisenler_karti_kapanir`:
    - `KontrolSilmeleri` tek `(k1.Id, k1.Surum, "Yanlış sayım")`, `IstekId != Guid.Empty`.
    - `Gecmis.Count == 1`, `Secili` ve `SonrasiOzeti` null, ileti birebir.
  - `Gerekcesiz_istek_gitmez` → istek yok, `Hata == "Silme nedenini yazın."`.
  - `Sunucu_reddederse_kontrol_kalir_yeniden_deneme_ayni_istek_kimligini_kullanir` (409 `"Kontrol kaydı değişmiş. Yenileyin."`).
  - `Gerekce_penceresi_acikken_secim_degisirse_silinmez`: pencere açıkken `await vm.IncelemeAsync(vm.Gecmis[1])`. İstek yok, seçim değişti iletisi birebir.
  - `Izleyici_silemez`.
  - `KasaKontrolGorunumTests.Degisenler_kartinda_editore_kirmizi_Kontrolu_sil_gorunur`:
    - "Değişenleri göster" tıklanınca "Kontrolü sil" görünür, `Style` `BtnDanger`'dır.
    - `GorunumOrtami.Oku("Views/KasaKontrolPage.cs")`'da `vm.Secili is not { } satir` konumu `DisplayPromptAsync(`'tan öncedir. `"Bu işlem geri alınamaz. Silme nedenini yazın."` ve `vm.SilAsync(satir, gerekce, oturum)` içerilir.
- [ ] **Step 2:** `dotnet test Kasa.App.Core.Tests --filter "FullyQualifiedName~KasaKontrolSilme|FullyQualifiedName~KasaKontrolGorunum"` → FAIL.
- [ ] **Step 3:** Model ve sayfayı yazın. Aynı komut → PASS.
- [ ] **Step 4: Parça sonu doğrulaması** (Global Constraints, hepsi).
- [ ] **Step 5: Commit:** `feat(app): kasa kontrolü silme`.

---

## Parça 3 — Alıcı hesabı silme

### Task 6: Alıcı silme ucu, güvenlik günlüğü ve istemci

**Files:**
- Modify: `Kasa.Api/AliciEndpoints.cs`: `:64`'ten önce `MapDelete` ve yeni `Sil` metodu. PUT değişmez.
- Modify: `Kasa.Api/Auth/GuvenlikGunlugu.cs:45-48` (yeni sabit).
- Modify: `Kasa.Api/AlisDtos.cs:7`, `Kasa.ApiClient/AlisDtos.cs:5`, `Kasa.ApiClient/IAlisApi.cs:24-26`, `Kasa.ApiClient/KasaApiClient.Alis.cs:69`.
- Modify (sahteler): `Kasa.App.Core.Tests/AlislarViewModelTests.cs:520-608` (`SahteAlisApi`), `Kasa.App.Core.Tests/YeniAkisTests.cs:~467` (`Sahte`).
- Modify: `Kasa.Api.Tests/Altin/uc-envanteri.txt`.
- Test: Create `Kasa.Api.Tests/AliciSilmeTests.cs`. Modify `Kasa.Api.Tests/GuvenlikGunluguTutarlilikTests.cs`, `Kasa.ApiClient.Tests/AlisApiTests.cs`, `Kasa.Sozlesme.Tests/AlisSozlesmeTests.cs`.

**Interfaces:**
- DTO (iki tarafta aynı): `public record AliciSilYaz(Guid IstekId, string Kullanici, bool Aktif, string Aciklama);`.
  - Alıcı kaydında sürüm alanı yoktur. Sürümün en yakın eşdeğeri, istemcinin gördüğü kullanıcı adı ve aktiflik durumudur (spec bunu kurucuya bırakır).
- `public const string AliciSilindi = "AliciSilindi";` (`GuvenlikGunlugu`). Belge yorumu: "Ayrıntı: aktif (silinmeden önceki durum)."
- Uç: `DELETE /api/alicilar/{id:int}`, gövde `[FromBody] AliciSilYaz`. Grup zaten `Editor`. Yanıt 204.
  - `private static IResult Sil(KasaDbContext db, GuvenlikGunlugu gunluk, int id, AliciSilYaz dto)`; sıra PUT ucunun desenindedir (`:41-62`):
    1. Gerekçe 400'leri (Global Constraints).
    2. `using var seriKilit = gunluk.IslemKilidiAl(); using var tx = db.Database.BeginTransaction(); using var denetim = db.Denetle(gerekce, dto.IstekId);`.
    3. Tekrar: tür `SilmeTuru = "AliciSil"`, özet `new { id, dto.Kullanici, dto.Aktif, aciklama }`, `_ => Results.NoContent()`.
    4. `db.Alicilar.Find(id)` null → 404 `"Alıcı bulunamadı."`.
    5. Kullanıcı adı (büyük/küçük harf duyarsız) ya da `Aktif` farklı → 409 `"Alıcı hesabı değişmiş. Yenileyip tekrar deneyin."`.
    6. `n = db.Alislar.Count(a => a.AliciId == id)` > 0 → 409 spec iletisi.
    7. `Remove`, `IstekKaydet`, `SaveChanges`.
    8. `gunluk.Yaz(GuvenlikGunlugu.AliciSilindi, e.Id, e.Kullanici, new { aktif = e.Aktif }, zorunlu: true)`. Kullanıcı adı, `AliciOlusturuldu`'daki gibi olay satırının kullanıcı alanındadır; ayrıntıda son aktiflik durumu durur.
    9. `tx.Commit()`, 204. Günlük yazılamazsa commit olmaz.
- Oturum: silinen alıcıda `OturumDamgasi.Uret` null döner (`OturumDamgasi.cs:21`), `Program.cs:77-78` oturumu reddeder. Kod değişmez; test doğrular.
- İstemci: `Task AliciSilAsync(int id, AliciSilYaz g);` → `GonderJsonAsync(HttpMethod.Delete, $"api/alicilar/{id}", g)`.
  - Belge yorumu: "Alıcı hesabını siler (yanıt 204). Alışı olan ya da ekrandan sonra değişmiş hesap 409 alır; açık oturumu sonraki istekte kapanır."
- Sahte (`SahteAlisApi`): `public List<(int Id, AliciSilYaz Govde)> AliciSilmeleri = new(); public Exception? AliciSilmeHatasi;`. Başarıda `AliciListe`'den çıkarır. `YeniAkisTests.Sahte` boş uygulama alır.

Plan notu: Spec'teki "silinmiş alıcının eski isteği 409 'artık yok' alır" maddesinin alıcıda karşılığı yok. İstek kimliği taşıyan tek alıcı isteği silmedir ve tekrarı ortak kurala göre 204 döner. Silinmiş alıcıya gelen düzenleme (PUT) bugünkü gibi 404 alır; PUT ve `GeriYuklemeTests` değişmez (denetçi kararı).

- [ ] **Step 1: Failing tests** (`AliciSilmeTests`; `AliciOturumTests.Ekle` ve `KrediKartiSilmeTests.Sil` deseninde yardımcılar)
  - `Alissiz_alici_gerekceyle_silinir_listeden_kalkar_denetimde_iz_kalir`: 204, `GET /api/alicilar` içermez, `Sil` olayı `Varlik == "Alici"`, `Gerekce == "Yanlış hesap"`.
  - `Alisi_olan_alici_silinmez_ileti_alis_sayisini_soyler`:
    - Alıcı giriş yapar, iki taslak alış açar (`AlisIsAkisiTests.Draft`).
    - Silme → 409, `"Bu alıcının 2 alışı var; önce alışları Alışlar ekranından silin ya da hesabı pasif bırakın."`. Hesap durur.
  - `Silinen_alicinin_acik_oturumu_sonraki_istekte_reddedilir`: alıcının `GET /api/alis` isteği silmeden önce 200, sonra 401.
  - `Ayni_istek_tekrari_204_farkli_icerik_409_degismis_hesap_409_silinmis_404`:
    - Hesap PUT ile pasife alınır; `Aktif: true` ile silme → 409 değişmiş iletisi.
    - Doğru durumla 204, aynı istek yine 204, başka açıklama 409, yeni istek 404 `"Alıcı bulunamadı."`.
  - `Gerekcesiz_silme_400_hesap_kalir`.
  - `Izleyici_ve_alici_hesap_silemez` → ikisi de 403.
  - `GuvenlikGunluguTutarlilikTests.Alici_silme_gunluge_AliciSilindi_yazar_yazilamazsa_hesap_silinmez` (o sınıfın `Ac`, `Editor`, `YazmayiBoz`, `Onar`, `Temizle` yardımcılarıyla):
    - İki alıcı açılır; birincinin silmesi 204.
    - `host.Services.GetRequiredService<GuvenlikGunlugu>().Oku()!.Olaylar`'da `Tur == "AliciSilindi"`, `HedefId` = birinci, `Kullanici == "alici1"`, `Mantiksal("aktif") == true` olan olay vardır.
    - Günlük bozulunca ikincinin silmesi 500 döner ve hesap veritabanında durur.
  - `AlisApiTests.Alici_silme_DELETE_govdesinde_hesap_durumu_ve_gerekce_gonderir`.
  - `AlisSozlesmeTests.Alici_silme_istemci_turlerine_birebir_uyar`, `[SozlesmeKapsami(nameof(IAlisApi.AliciOlusturAsync), nameof(IAlisApi.AliciSilAsync), nameof(IAlisApi.AlicilarAsync))]`:
    - Oluştur, sil; liste içermez.
    - Yeni istek kimliğiyle ikinci silme `KasaApiException` atar, `DurumKodu == NotFound`.
- [ ] **Step 2:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~AliciSilmeTests"` → FAIL.
- [ ] **Step 3:** Sabiti, DTO'ları, ucu, istemci metodunu ve sahteleri yazın.
- [ ] **Step 4:** Uç envanterini yenileyin.
- [ ] **Step 5:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~Alici|FullyQualifiedName~GuvenlikGunlugu|FullyQualifiedName~GeriYukleme|FullyQualifiedName~UcEnvanteri|FullyQualifiedName~UcYetki"` ve `dotnet test Kasa.ApiClient.Tests --filter "FullyQualifiedName~AlisApiTests"` → PASS. `dotnet build Kasa.App.Core.Tests` → 0 hata.
- [ ] **Step 6: Commit:** `feat(api): alıcı hesabı gerekçeyle silinir`.

### Task 7: Geri yükleme yedekten sonra silinen alıcıyı kilitler

**Files:**
- Modify: `Kasa.Api/Auth/GeriYuklemeIsleyici.cs:278-320` (`AlicilariSikilastir` ve belge yorumu).
- Test: Modify `Kasa.Api.Tests/GeriYuklemeTests.cs` (786-839'daki `Yedekte_zaten_pasif_alicinin_...` deseninde: `Fabrika(..., gunluk: true)`, `YedekAl`, `KasaDbCikar`). Yeni özel yardımcı `AliciSil(HttpClient editor, int id, string kullanici, bool aktif)`.

**Interfaces:**
- Consumes: `GuvenlikGunlugu.AliciSilindi` (Task 6).
- `AlicilariSikilastir` imzası aynı. Eklenenler:
  1. Önce `AliciSilindi` olayları işlenir.
     - Ad kümesi: olayın kullanıcı adı ve aynı hedefin yedekten sonraki `AliciGuncellendi` olaylarındaki `Kullanici`/`oncekiKullanici` adları.
     - Kimlik ve bu adlardan biri eşleşen alıcı: `SifreHash = AliciSifreKilidi`. Aktifse `Aktif = false` ve `pasif`'e eklenir.
     - Rapora birebir: `$"'{alici.Kullanici}' alıcı hesabı yedekten sonra silinmişti; geri yüklemede pasif ve şifresi geçersiz bırakıldı. Gerekirse yeni şifreyle yeniden açın ya da yeniden silin."`
     - İşlenen kimlikler `silinenler` kümesindedir.
  2. `AliciGuncellendi` döngüsü `silinenler`'deki kimliği atlar (çift rapor ve çift `pasif` yok).
  3. "Kayboldu" raporu yalnız, yedekten sonraki `AliciOlusturuldu`/`AliciSilindi` olaylarından sonuncusu `AliciOlusturuldu` olan ve yedekte bulunmayan adlar için yazılır.
- Hesap geri yüklemede silinmez. Kalıcı "silindi" işareti tutulmaz.

- [ ] **Step 1: Failing tests**
  - `Yedekten_sonra_silinen_alici_geri_yuklemede_pasif_ve_sifresi_kilitli_kalir`:
    - fA: alıcı açılır, saat ilerler, yedek alınır, saat ilerler, alıcı silinir (204).
    - fB: alıcı vardır, `Aktif == false`, `SifreHash == GeriYuklemeIsleyici.AliciSifreKilidi`.
    - Rapor `"'alici1' alıcı hesabı yedekten sonra silinmişti"` içerir.
    - `GirisDurumu(fB, "alici1", AliciSifresi) == Unauthorized`. `GeriYuklemeOlayi(fB)`'nin `pasifAlicilar`'ı kimliği içerir.
  - `Yedekten_sonra_adi_degistirilip_silinen_alici_de_kilitlenir`:
    - Yedekten sonra PUT ile kullanıcı adı `"alici1"` → `"alici1b"` yapılır, sonra silinir.
    - Geri yüklenen `"alici1"` pasif ve kilitlidir; rapor tek satır `"'alici1' alıcı hesabı yedekten sonra silinmişti"` içerir, "kullanıcı adı değiştirilmişti" satırı yoktur.
  - `Yedekten_sonra_acilip_silinen_alici_kayboldu_diye_raporlanmaz`: yedekten sonra `"alici2"` açılıp silinir. Rapor `"'alici2' alıcı hesabı yedekten sonra açılmıştı"` içermez.
- [ ] **Step 2:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~GeriYuklemeTests"` → yeni testler FAIL.
- [ ] **Step 3:** `AlicilariSikilastir`'ı yukarıdaki sırayla değiştirin. Aynı komut → PASS.
- [ ] **Step 4: Commit:** `feat(api): geri yükleme yedekten sonra silinen alıcıyı kilitler`.

### Task 8: Masaüstünde alıcı silme (parça sonu)

**Files:**
- Modify: `Kasa.App.Core/AlislarViewModel.cs`: anahtar alanı `:39` yanında, alıcı komutları `:750-775`.
- Modify: `Kasa.App/Views/AlislarPage.xaml:422-433` (alıcı satır şablonu), `Kasa.App/Views/AlislarPage.xaml.cs:100-115`'ten sonra yeni işleyici.
- Test: Create `Kasa.App.Core.Tests/AliciSilmeTests.cs`, `Kasa.App.Core.Tests/Donusturuculer/AliciSilmeGorunumTests.cs`.

**Interfaces:**
- Consumes: `IAlisApi.AliciSilAsync`, `AliciSilYaz`, `SahteAlisApi.AliciSilmeleri/AliciSilmeHatasi` (Task 6).
- Produces: `public Task AliciSilAsync(AliciDto alici, string gerekce, int onayOturumu)`:
  - `EditorMu` ve `Gecerli(onayOturumu)` değilse çıkar.
  - Boş gerekçe → `Hata = "Silme nedenini yazın."`.
  - `AliciSilYaz(…, alici.Kullanici, alici.Aktif, gerekce.Trim())`, istek kimliği `_aliciSilAnahtari.Al(new { alici.Id, g })`.
  - Başarıda: anahtar temizlenir, `Alicilar`'dan çıkar. `AliciId == alici.Id` ise `YeniAlici()` çağrılır. `Mesaj = "Alıcı hesabı silindi."`.
- XAML satırı: `ColumnDefinitions="*,Auto,Auto"`. Üçüncü sütunda `<Button Text="Sil" Clicked="AliciSilTiklandi" CommandParameter="{Binding .}" Style="{StaticResource BtnDanger}" />` (öznitelikler satırlara bölünür).
- Kod-arkası `private async void AliciSilTiklandi(object? sender, EventArgs e)`:
  - `sender is not Button { CommandParameter: AliciDto alici } dugme || _vm.Mesgul` → çık. Kayıt satırdan, pencereden önce yakalanır.
  - `DisplayPromptAsync("Alıcı hesabını sil", $"{alici.Ad} ({alici.Kullanici}): alıcı hesabı silinecek; açık oturumu kapanır. Bu işlem geri alınamaz. Silme nedenini yazın.", "Sil", "Vazgeç", placeholder: "Gerekçe", maxLength: 2000)`.
  - Ardından `_vm.AliciSilAsync(alici, gerekce, oturum)`, `bosGerekceGecerli: true`.

- [ ] **Step 1: Failing tests** (`AliciSilmeTests`)
  - Kurulum: `SahteAlisApi { AliciListe = [new(1, "ali", "Ali", true), new(2, "veli", "Veli", false)] }`, `TestOturumu.Ac(rol)`, `YukleAsync`.
  - `Alici_gerekceyle_silinir_listeden_kalkar_duzenlenen_form_bosalir`:
    - `AliciDuzenleCommand.Execute(ali)`, sonra sil.
    - `AliciSilmeleri` tek `(1, "ali", true, "Yanlış hesap")`, `IstekId != Guid.Empty`.
    - `Alicilar` yalnız veli. `AliciId == 0`. ileti birebir.
  - `Gerekcesiz_istek_gitmez` → `"Silme nedenini yazın."`.
  - `Sunucu_reddederse_hesap_kalir_yeniden_deneme_ayni_istek_kimligini_kullanir`: hata 409 alış sayısı iletisi, `vm.Hata` aynı. İkinci denemede aynı `IstekId`.
  - `Izleyici_ve_alici_hesap_silemez` → istek yok.
  - `AliciSilmeGorunumTests` (`AlisSilmeGorunumTests` metin denetimi deseninde):
    - XAML'deki alıcı satır şablonu `Text="Sil"`, `Clicked="AliciSilTiklandi"`, `CommandParameter="{Binding .}"`, `BtnDanger` içerir.
    - Kod-arkasında `CommandParameter: AliciDto alici` konumu `DisplayPromptAsync(`'tan öncedir.
    - `"Bu işlem geri alınamaz. Silme nedenini yazın."`, `"\"Sil\", \"Vazgeç\""`, `_vm.AliciSilAsync(alici, gerekce, oturum)` ve `bosGerekceGecerli: true` içerilir.
- [ ] **Step 2:** `dotnet test Kasa.App.Core.Tests --filter "FullyQualifiedName~AliciSilme"` → FAIL.
- [ ] **Step 3:** Modeli, XAML'i ve kod-arkasını yazın. Aynı komut → PASS.
- [ ] **Step 4: Parça sonu doğrulaması** (Global Constraints, hepsi).
- [ ] **Step 5: Commit:** `feat(app): alıcı hesabı silme`.

---

## Parça 4 — Kredi erken kapamasını geri alma

### Task 9: Erken kapama iptal ettiği taksitleri saklar

**Files:**
- Modify: `Kasa.Core/Kodlar.cs:197`'den sonra (yeni sabit).
- Modify: `Kasa.Api/FinansTakipEndpoints.cs:383-397` (`erken-kapat`), `:673-701` (`Change`'e parametre).
- Modify: `Kasa.Api/FinansTakipDtos.cs:96` yanında (iç kayıt).
- Test: Create `Kasa.Api.Tests/KrediErkenKapamaGeriAlmaTests.cs`.

**Interfaces:**
- Produces:
  - `public static class KrediNotlari { public const string ErkenKapama = "Erken kapama: "; }` (namespace `Kasa.Core.Kodlar`). Kapama notu `KrediNotlari.ErkenKapama + dto.Aciklama.Trim()` olur.
  - `internal sealed record KrediKapamaKaydi(int KapamaTaksitId, IReadOnlyList<int> IptalEdilenler);` (`FinansTakipServisi.Json` ile yazılır).
  - `Change(..., string? gerekce = null, Func<string?>? oncekiJson = null)`: `IstekKaydet(..., resultId, oncekiJson?.Invoke())`.
- `erken-kapat` değişiklikleri:
  - Gövde bloğa döner.
  - İptal edilenler, iptalden önce `!t.Iptal && t.Tarih >= dto.Tarih` olan satırlardır.
  - Kapama taksiti eklendikten sonra lambda içinde `db.SaveChanges()` çağrılır (`KartYeni`'deki gibi), böylece taksit kimliği gerçek olur.
  - `kayit = Json(new KrediKapamaKaydi(kapama.Id, iptaller.Select(t => t.Id).Order().ToList()))`, `oncekiJson: () => kayit`.

- [ ] **Step 1: Failing test** `Erken_kapama_iptal_ettigi_taksitleri_istek_kaydinda_saklar_once_iptal_edilmisi_saymaz`
  - Yardımcılar:
    - `Kredi(HttpClient c, DateOnly ilkTaksit, int sayi, decimal tutar)`: ad `"Banka kredisi"`, `MevcutKredi: true` (çekim kasaya girmez), kanal `[1]`, çekim `Today.AddMonths(-1)`.
    - `Kapat(c, kredi, tarih, tutar, Guid istekId)`.
    - `AyiKapat`: `KrediKartiSilmeTests.AyiKapat` ile aynı.
  - Akış:
    - Kredi 6 × 200, ilk taksit `Today.AddMonths(1)`.
    - 6. taksit `PUT …/taksitler/{id}` ile `Iptal: true` yapılır.
    - 3. taksidin tarihinde 500'e kapatılır (istek X).
  - Beklenen: `FinansIstekler.Single(f => f.IstekId == X)`:
    - `Tur == "KrediKapat"`, `SonucId == kredi.Id`.
    - `OncekiJson` → `KrediKapamaKaydi`: `KapamaTaksitId` = notu `"Erken kapama: Banka teklifi"` olan taksit, `IptalEdilenler` = 3., 4., 5. taksit kimlikleri (6. yok).
- [ ] **Step 2:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~KrediErkenKapamaGeriAlmaTests"` → FAIL.
- [ ] **Step 3:** Yazın. Aynı komut, `FullyQualifiedName~KartKrediTakipTests|FullyQualifiedName~AltinRaporTests` ile birlikte → PASS (mevcut kapama testleri değişmez).
- [ ] **Step 4: Commit:** `feat(api): erken kapama iptal ettiği taksitleri saklar`.

### Task 10: Erken kapamayı geri alma ucu, önizleme ve istemci

**Files:**
- Modify: `Kasa.Api/FinansTakipEndpoints.cs`: `MapLoans` içinde `:397`'den sonra iki uç, `KrediSil`'den sonra yeni plan metodu.
- Modify: `Kasa.Api/Denetim/DenetimOkuma.cs:31`'den sonra (yeni yardımcı).
- Modify: `Kasa.Api/FinansTakipDtos.cs:61`, `Kasa.ApiClient/FinansTakipDtos.cs:40` ve `:89-91` (`IFinansTakipApi`), `Kasa.ApiClient/KasaApiClient.FinansTakip.cs:23`.
- Modify (sahte): `Kasa.App.Core.Tests/FinansTakipTests.cs:663-737`.
- Modify: `Kasa.Api.Tests/Altin/uc-envanteri.txt`.
- Test: Modify `Kasa.Api.Tests/KrediErkenKapamaGeriAlmaTests.cs`, `Kasa.ApiClient.Tests/FinansTakipApiTests.cs`, `Kasa.Sozlesme.Tests/TakipSozlesmeTests.cs:99-145`.

**Interfaces:**
- Consumes: `KrediNotlari.ErkenKapama`, `KrediKapamaKaydi`, `Change(..., oncekiJson)` (Task 9). `SilinmisKayitIletisi` (Task 1).
- DTO'lar (iki tarafta aynı):
  - `public record KrediKapamaGeriAlYaz(Guid IstekId, int Surum, string Aciklama);`
  - `public record KrediKapamaGeriAlDto(int KapamaTaksitId, DateOnly Tarih, decimal Tutar, int GeriGelenSayisi);`
- `DenetimOkuma.AyniIstekteIptalEdilenler<TVarlik>(KasaDbContext db, int eklenenKimlik, IReadOnlyCollection<int> adaylar) → IReadOnlyList<int>?`:
  - Olay tablosu yoksa null.
  - `eklenenKimlik`'in `Ekle` olayındaki `IstekId` alınır; yoksa null.
  - `adaylar`'ın `Degistir` olaylarından `YeniJson` `"\"Iptal\":true"` içerenler okunur. `IstekId` eşitliği bellekte süzülür; kimlikler tekil döner.
- `private static (TakipKrediTaksitEntity Kapama, List<TakipKrediTaksitEntity> GeriGelenler) KapamaGeriAlmaPlani(KasaDbContext db, int krediId)`:
  1. Kredinin taksitleri okunur. Etkin kapama, `!Iptal` ve notu `KrediNotlari.ErkenKapama` ile başlayan (Ordinal) satırlar arasında `No`'su en büyük olandır. Yoksa 409 `"Bu kredinin geri alınacak erken kapaması yok."`.
  2. Liste önce istek kaydından aranır: `FinansIstekler` içinde `Tur == "KrediKapat"`, `SonucId == krediId`, `OncekiJson` dolu ve okunan `KapamaTaksitId == kapama.Id`.
  3. Bulunamazsa `DenetimOkuma.AyniIstekteIptalEdilenler<TakipKrediTaksitEntity>(db, kapama.Id, taksitKimlikleri)`. Bozuk JSON yok sayılır.
  4. Liste null ya da boşsa 409 `"Bu kapamanın iptal ettiği taksitler bulunamadı; taksitleri tek tek düzeltin."`.
  5. `GeriGelenler` = listedeki ve **hâlâ iptal edilmiş** taksitler. Elle geri açılmış taksit sayılmaz ve dokunulmaz.
- Uçlar (ikisi de `.RequireAuthorization("Editor")`):
  - `GET /api/takip/krediler/{id:int}/erken-kapama-geri-al` → `View(db, () => …)`:
    - Kredi yoksa 404 `"Kredi bulunamadı."`.
    - `ManagedLoan`, plan, `new KrediKapamaGeriAlDto(kapama.Id, kapama.Tarih, kapama.Tutar, geriGelenler.Count)`.
  - `POST /api/takip/krediler/{id:int}/erken-kapama-geri-al`, gövde `KrediKapamaGeriAlYaz` → `Change(db, false, id, dto.Surum, dto.IstekId, "KrediKapamaGeriAl", dto, …, gerekce: dto.Aciklama)`:
    - Lambda: `ManagedLoan`, `Text(dto.Aciklama)`, plan, `GeriGelenler`'de `Iptal = false`, kapama taksiti `Remove`, `return id`.
    - Kasa etkisi ve ay kilidi kendiliğinden işler (`HesapServisi.cs:417-447`, `AyKilidiKurallari.cs:109`).
- İstemci:
  - `Task<KrediKapamaGeriAlDto> TakipKrediKapamaGeriAlOnizleAsync(int id);` → `GetAsync` (aynı yol).
  - `Task<KrediTakipDto> TakipKrediKapamaGeriAlAsync(int id, KrediKapamaGeriAlYaz g);` → `GonderJsonAsync(HttpMethod.Post, …)`.
- Sahte (`FinansTakipTests.Sahte`):
  - `public KrediKapamaGeriAlDto? KapamaOnizlemesi; public Exception? KapamaOnizlemeHatasi;`
  - `public List<(int Id, KrediKapamaGeriAlYaz Govde)> KapamaGeriAlmalari = new(); public Exception? KapamaGeriAlmaHatasi;`
  - Önizleme varsayılanı `new(9, Tarih, 500, 3)`. Geri alma `Kredi` döner.

Plan notu: Spec yalnız `POST …/erken-kapama-geri-al`'ı adlandırıyor. Uyarıdaki {n} istemcide hesaplanamaz, çünkü PUT ile iptal edilmiş taksit kapamanın iptalinden ayırt edilemez. Bu yüzden aynı yola salt okunur `GET` önizleme eklendi.

- [ ] **Step 1: Failing tests** (`KrediErkenKapamaGeriAlmaTests`; `Onizle(c, id)` ve `GeriAl(c, kredi, gerekce, Guid? istekId = null)` → `(HttpStatusCode, string)` yardımcılarıyla)
  - `Gecmis_tarihli_kapama_geri_alininca_kapama_odemesi_kalkar_taksitler_kendi_gunlerinde_kasaya_isler`:
    - Kredi 4 × 200, ilk taksit `Today.AddDays(5)` (30 Eylül). `kasa0 = Panel`. `Today.AddDays(1)`'de 700'e kapatılır.
    - `Ayarla(new DateOnly(2026, 11, 5))` → kasa `kasa0 - 700`.
    - Geri alma 200, kasa `kasa0 - 400`.
    - `GET /api/takip/ozet?gun=60` olaylarında 3. ve 4. taksit (`Kaynak == "Kredi"`, `KalemId`) vardır.
    - `HaftaAyrintisiTests.Hafta(c, new DateOnly(2026, 11, 30)).Odenecekler`'de `"Banka kredisi / 3. taksit"` vardır.
    - Kapama taksidinin `Sil` olayının `Gerekce`'si `"Yanlış kapama"`dır.
  - `Ust_uste_kapamada_once_ikincisi_sonra_birincisi_geri_alinir`:
    - Kredi 6 × 200, ilk taksit `Today.AddMonths(1)`.
    - A: `Today.AddMonths(3)`, 500. B: `Today.AddMonths(1)`, 900.
    - Birinci geri almadan sonra A'nın taksiti etkindir; 1., 2. taksit geri gelir.
    - İkinci geri almadan sonra kapama notlu taksit yoktur. 6 etkin taksit, `KalanPlanliOdeme == 1200m`.
  - `Onizleme_kapama_taksitini_ve_geri_gelecek_sayiyi_verir`: `(KapamaTaksitId, Tarih, Tutar, GeriGelenSayisi)` kapamaya ve 4'e eşittir. Önizleme veriyi değiştirmez.
  - `Etkin_kapama_yoksa_409`: GET ve POST → 409, `"Bu kredinin geri alınacak erken kapaması yok."`.
  - `Kapama_kaydi_olmayan_eski_kapama_denetim_izinden_geri_alinir`: kapamadan sonra o isteğin `FinansIstekler.OncekiJson`'u veritabanında null yapılır; geri alma yine 200 ve plan eski hâline döner.
  - `Iptal_listesi_bulunamayan_kapama_409_ile_tek_tek_duzeltilmesini_ister`: iki ileri taksidin iptali ve `"Erken kapama: eski"` notlu taksit veritabanına `Denetle` olmadan yazılır. GET ve POST → 409 spec iletisi.
  - `Kapali_aya_dokunan_geri_alma_ay_kilidiyle_reddedilir`:
    - Birinci testin kurulumu, saat 5 Kasım, eylül kapatılır.
    - POST → 409, `"2026-09-30 tarihine kadar dönem kilitli."` ile başlar. Kredi ve kasa değişmez.
  - `Ayni_istek_tekrari_ayni_sonucu_verir_farkli_icerik_409_eski_surum_409`: sürüm+5 → 409 `"Kayıt değişmiş. Yenileyip tekrar deneyin."`; aynı istek iki kez 200 (ikincisi etkisiz); başka açıklama 409.
  - `Elle_geri_acilan_taksit_ikinci_kez_sayilmaz` (Review Focus 3):
    - Kapamanın iptal ettiği bir ileri taksit PUT ile `Iptal: false` yapılır.
    - Önizleme `GeriGelenSayisi` = kalan iptal sayısı.
    - Geri almadan sonra etkin taksit sayısı ilk plandakine eşittir.
  - `Geri_alinan_kapamanin_eski_istegi_krediyi_yeniden_kapatmaz` (Review Focus 4): kapama isteği (X) geri alındıktan sonra aynı gövde ve X ile yeniden gönderilir → 200. Kapama notlu taksit yoktur, kasa geri almadaki gibidir.
  - `Gerekcesiz_geri_alma_400` ve `Izleyici_geri_alamaz` (GET ve POST 403).
  - `FinansTakipApiTests.Erken_kapama_geri_alma_onizlemesi_GET_geri_alma_POST_gonderir`: yöntem ve yol `/api/takip/krediler/7/erken-kapama-geri-al`, POST gövdesi geri okunur.
  - Sözleşme (`TakipSozlesmeTests` kredi testi):
    - `[SozlesmeKapsami]`'na iki metot eklenir.
    - Kapamadan (satır 116-118) hemen sonra: önizleme `GeriGelenSayisi == kredi.Taksitler.Count(t => t.Durum == "Iptal")`.
    - Geri almadan sonra kapama notlu taksit yoktur.
- [ ] **Step 2:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~KrediErkenKapamaGeriAlmaTests"` → yeni testler FAIL.
- [ ] **Step 3:** Yardımcıyı, planı, uçları, DTO'ları, istemciyi ve sahteyi yazın.
- [ ] **Step 4:** Uç envanterini yenileyin.
- [ ] **Step 5:** `dotnet test Kasa.Api.Tests --filter "FullyQualifiedName~KrediErkenKapama|FullyQualifiedName~KartKrediTakip|FullyQualifiedName~UcEnvanteri|FullyQualifiedName~UcYetki"` ve `dotnet test Kasa.ApiClient.Tests --filter "FullyQualifiedName~FinansTakipApiTests"` → PASS. `dotnet build Kasa.App.Core.Tests` → 0 hata.
- [ ] **Step 6: Commit:** `feat(api): kredi erken kapaması geri alınır`.

### Task 11: Masaüstünde erken kapamayı geri alma (parça sonu)

**Files:**
- Modify: `Kasa.App.Core/KrediTakipViewModel.cs`: `:40` anahtarlar, `:69-84` özellikler ve `OnSeciliChanged`, `KapatAsync`'ten sonra (`:282`) yeni metotlar, `:342-351` `OturumTemizle`.
- Modify: `Kasa.App/Views/KrediTakipPage.cs:117`.
- Test: Create `Kasa.App.Core.Tests/KrediKapamaGeriAlmaTests.cs`, `Kasa.App.Core.Tests/Donusturuculer/KrediKapamaGeriAlmaGorunumTests.cs`.

**Interfaces:**
- Consumes: `IFinansTakipApi.TakipKrediKapamaGeriAlOnizleAsync/TakipKrediKapamaGeriAlAsync`, DTO'lar, sahte alanları (Task 10). `KrediNotlari.ErkenKapama` (Task 9).
- Produces (`KrediTakipViewModel`):
  - `public bool KapamaGeriAlinabilir => Secili is { YeniTakip: true } k && k.Taksitler.Any(t => t.Durum != TaksitDurumlari.Iptal && t.Not?.StartsWith(KrediNotlari.ErkenKapama, StringComparison.Ordinal) == true);`
  - `public bool KapamaDugmeleriGorunur => KapamaAcilabilir || KapamaGeriAlinabilir;` İkisi de `OnSeciliChanged` listesine, ikincisi `_kapamaAcik`'in `NotifyPropertyChangedFor`'una eklenir.
  - `public static string KapamaGeriAlmaUyarisi(string krediAdi, int sayi)` → `$"{krediAdi}: Kapama taksiti silinir ve iptal edilen {sayi} taksit geri gelir. Tarihi geçmiş olanlar kendi günlerinde kasaya işlenir. Geri alma nedenini yazın."`
  - `public async Task<KrediKapamaGeriAlDto?> KapamaGeriAlmaOnizleAsync(KrediTakipDto kredi)`:
    - `YurutAsync` içinde çağrılır; hata `Hata`'ya yazılır.
    - Sonuç yalnız `Gecerli(n) && Secili?.Id == kredi.Id` ise döner, yoksa null.
  - `public Task KapamaGeriAlAsync(KrediTakipDto kredi, string gerekce, int onayOturumu)`:
    - `EditorMu`/`Gecerli` denetlenir.
    - `Secili?.Id != kredi.Id` → `Hata = "Seçili kredi değişti. Geri almak istediğiniz krediyi yeniden seçip tekrar deneyin."`.
    - Boş gerekçe → `Hata = "Geri alma nedenini yazın."`.
    - `KrediKapamaGeriAlYaz(…, kredi.Surum, gerekce.Trim())`, istek kimliği `_kapamaGeriAl.Al(new { kredi.Id, g })`.
    - `Uygula(...)` başarılıysa anahtar temizlenir, `Mesaj = "Erken kapama geri alındı; iptal edilen taksitler plana döndü."`.
    - `OturumTemizle` anahtarı temizler.
- Sayfa (satır 117'nin yerine):
  - `Editor(DugmeSatiri(Goster(Dugme("Erken kapama", KapamaAcCommand), KapamaAcilabilir), Goster(geriAl, KapamaGeriAlinabilir)), nameof(vm.KapamaDugmeleriGorunur))`.
  - `geriAl = Tehlikeli(new Button { Text = "Erken kapamayı geri al" })`.
  - Tıklama:
    1. `vm.Secili is not { } kredi` → çık.
    2. Önizleme null ise çık.
    3. `vm.GerekceyleAsync(() => DisplayPromptAsync("Erken kapamayı geri al", KrediTakipViewModel.KapamaGeriAlmaUyarisi(kredi.Ad, onizleme.GeriGelenSayisi), "Geri al", "Vazgeç", maxLength: 2000), (gerekce, oturum) => vm.KapamaGeriAlAsync(kredi, gerekce, oturum), bosGerekceGecerli: true)`.
    4. Düğme işlem süresince kapalıdır.

- [ ] **Step 1: Failing tests** (`KrediKapamaGeriAlmaTests`; `KrediSilmeTests.Kur` deseninde, `api.Kredi`'ye `"Erken kapama: Banka"` notlu `Bekliyor` taksit eklenmiş kredi)
  - `Etkin_kapama_varken_geri_alma_acik_yokken_kapali`: `KapamaGeriAlinabilir` true. `OrnekKredi` ile false.
  - `Uyari_metni_birebir`: `KapamaGeriAlmaUyarisi("Kredi", 4)` beklenen dizgeye eşittir.
  - `Onizleme_sayiyi_verir_sunucu_reddederse_null_ve_hata`:
    - `GeriGelenSayisi == 3`.
    - `KapamaOnizlemeHatasi = 409 "Bu kredinin geri alınacak erken kapaması yok."` → null, `vm.Hata` aynı.
  - `Gerekceyle_geri_alinir_kredi_guncellenir_ileti_yazilir`: `KapamaGeriAlmalari` tek `(kredi.Id, kredi.Surum, "Yanlış kapama")`, `IstekId != Guid.Empty`, ileti birebir.
  - `Gerekcesiz_istek_gitmez` → `"Geri alma nedenini yazın."`.
  - `Sunucu_reddederse_yeniden_deneme_ayni_istek_kimligini_kullanir` (409 kilit iletisi).
  - `Pencere_acikken_secim_degisirse_geri_alinmaz`: iki kredi, pencere açıkken ikincisi seçilir; istek yok, ileti birebir.
  - `Izleyici_geri_alamaz`.
  - `KrediKapamaGeriAlmaGorunumTests` (`KrediKartiSilmeGorunumTests` deseninde `new KrediTakipPage(vm)`):
    - Etkin kapamalı kredi seçilince "Erken kapamayı geri al" görünür, `Style` `BtnDanger`'dır. Kapamasız kredide gizlidir.
    - `GorunumOrtami.Oku("Views/KrediTakipPage.cs")`'da konum sırası `vm.Secili is not { } kredi` < `KapamaGeriAlmaOnizleAsync(` < `DisplayPromptAsync(`. `"\"Geri al\", \"Vazgeç\""` içerilir.
- [ ] **Step 2:** `dotnet test Kasa.App.Core.Tests --filter "FullyQualifiedName~KrediKapamaGeriAlma"` → FAIL.
- [ ] **Step 3:** Modeli ve sayfayı yazın. Aynı komut → PASS. `DugmeVeRenkKurallariTests` ve `KrediSilmeGorunumTests` de PASS.
- [ ] **Step 4: Parça sonu doğrulaması** (Global Constraints, hepsi).
- [ ] **Step 5: Commit:** `feat(app): erken kapamayı geri alma`.
