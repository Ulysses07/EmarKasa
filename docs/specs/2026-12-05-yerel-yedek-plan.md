# Yerel yedek — uygulama planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Windows masaüstü uygulaması, editör oturumu açıkken sunucu yedeğini her gün kendiliğinden bilgisayardaki bir klasöre indirsin, doğrulasın, en yeni 30'unu tutsun. Yedek alınamıyorsa editör görsün.

**Architecture:**
- Sunucu değişmez. Mevcut `POST /api/yedek` (`IYonetimApi.YedekIndirAsync`) kendi kendine yeterli ZIP'i akıtır.
- `Kasa.App.Core`'a üç parça eklenir:
  - ZIP doğrulayıcı `YedekDogrulama`.
  - Karar, indirme, budama ve zamanlayıcıyı taşıyan `YerelYedekServisi`.
  - Bilgisayara özgü açma/kapama ayarı `DosyaYerelYedekAyari`.
- `Kasa.App` (yalnız Windows) servisi kaydeder:
  - Kabuk, oturum açılınca servisi başlatır, girişe dönünce durdurur.
  - Menü altında uyarı satırı gösterir.
  - Ayarlar'daki güvenlik alanında anahtar, durum ve "Klasörü aç" düğmesi gösterir.

**Tech Stack:** .NET 10, .NET MAUI (Windows), CommunityToolkit.Mvvm, xUnit v3. `System.IO.Compression` ve `System.Security.Cryptography` kullanılır; yeni paket yok.

**Spec:** `docs/specs/2026-12-05-yerel-yedek.md` (önce onu okuyun).

## Global Constraints

**Sınırlar**
- Yeni NuGet paketi, göç ve sürüm değişikliği yok. Sunucu kodu (`Kasa.Api`) değişmez ve yayın yapılmaz.
- Yalnız Windows masaüstü ve yalnız editör oturumu. iPhone'da servis kaydedilmez; Güvenlik alanında yerel yedek bölümü görünmez.

**Klasör ve dosyalar**
- Varsayılan klasör `%USERPROFILE%\Emar Kasa Yedekleri` (`Environment.SpecialFolder.UserProfile` + `"Emar Kasa Yedekleri"`). Belgeler klasörü kullanılmaz.
- Deneme için `KASA_YEREL_YEDEK_DIZINI` ortam değişkeni doluysa o klasör kullanılır. Bu, `KASA_API_URL` deseniyle aynıdır.
- Dosya adı `kasa-yedek-yyyyMMdd-HHmmss.zip` (yerel saat). Geçici ad `kasa-yedek-yyyyMMdd-HHmmss.zip.part`.
- Yalnız `^kasa-yedek-\d{8}-\d{6}\.zip$` ve `^kasa-yedek-\d{8}-\d{6}\.zip\.part$` kalıplarına uyan dosyalara dokunulur.

**Sayılar**
- Sıklık 24 saat. İlk denetim oturum açıldıktan 2 dakika sonra, sonra saatte bir.
- 30 kopya tutulur.
- En az 1 GB (1 073 741 824 bayt) boş alan gerekir.
- Uyarı eşiği 3 gün.

**Sabit iletiler** (birebir)
- `"Bilgisayarda yeterli boş yer yok: yerel yedek için en az 1 GB gerekir."`
- `"İndirilen yedek doğrulanamadı: "` + neden
- `"Yedek klasörüne yazılamadı: "` + klasör yolu
- `"Son deneme başarısız: "` + hata
- `"Henüz yerel yedek yok."`
- `"Kendiliğinden yerel yedek kapalı."`
- `"Yedek şimdi alınıyor."`
- Uyarı: `"Yerel yedek 3 gündür alınamadı. Ayrıntı: Ayarlar → Sürüm ve yedek."`
- Anahtar etiketi: `"Her gün bu bilgisayara kendiliğinden al"`
- Düğme: `"Klasörü aç"`

**Proje kuralları**
- `Kasa.App.Core`'da `using Kasa.Core;` yazılmaz.
- App.Core testleri sırayla koşar (`TestParalelligi.cs`). Dosya sistemi testleri her test için ayrı geçici klasör kullanır ve sonunda siler.
- CI biçim denetimi: `dotnet format whitespace --folder . --exclude '**/bin/' '**/obj/' --verify-no-changes`. MAUI lint: `bash .github/scripts/maui-lint.sh` (XAML satırı 200 karakteri aşmaz).
- Depo herkese açık: testler uydurma veriyle yazılır. Commit mesajları `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` ile biter; push yapılmaz.

## Review Focus

1. Uygulama indirme sırasında kapanırsa ya da güncelleme kurulursa kalan `.part` dosyası "son yedek" sayılmamalı ve sonraki denetimde silinmeli → Task 2 `Yarim_kalmis_part_dosyalari_silinir_ve_yedek_sayilmaz`.
2. Kullanıcı klasöre kendi dosyasını koyarsa ya da adı benzeyen ama kalıba uymayan bir dosya varsa budama ona dokunmamalı → Task 2 `Kalipa_uymayan_dosyalara_dokunulmaz`.
3. Uygulama günlerce açık kalırsa yedek yine her gün yenilenmeli → Task 3 `Gunlerce_acik_kalan_uygulamada_her_gun_yedek_alinir`.
4. Bağlantı kopukken ya da çıkış yapılmışken zamanlayıcı tetiklenirse istek gitmemeli → Task 3 `Calisamazken_zamanlayici_istek_gondermez`.
5. Editör elle "Yedeği bilgisayara kaydet" ile indirirken otomatik indirme ikinci bir istek başlatmamalı → Task 4 `Elle_indirme_surerken_otomatik_denetim_atlar`.

---

### Task 1: Yedek ZIP doğrulayıcısı

**Files:**
- Create: `Kasa.App.Core/YedekDogrulama.cs`
- Test: Create `Kasa.App.Core.Tests/YedekZipYardimcisi.cs`, `Kasa.App.Core.Tests/YedekDogrulamaTests.cs`, `Kasa.Sozlesme.Tests/YerelYedekSozlesmeTests.cs`

**Interfaces:**
- Produces: `public static class YedekDogrulama { public static string? Dogrula(string zipYolu); }`. `null` dosyanın geçerli olduğunu gösterir; değilse aşağıdaki nedenlerden biri döner.
- Produces (test yardımcısı, Task 2-4 de kullanır): `internal static class YedekZipYardimcisi { public static byte[] Gecerli(int belgeSayisi = 2); }`. Sunucunun 2.2.0 biçiminde, belgeleri gömülü geçerli bir yedeğini uydurma içerikle üretir. Bozuk varyantlar için isteğe bağlı parametreler eklenebilir.

Kurallar `deploy/restore_backup.py` `restore()` ile aynıdır, nedenler birebir:

| Durum | Neden |
|---|---|
| ZIP açılamıyor (`InvalidDataException`) | `"Yedek dosyası açılamadı (ZIP bozuk)."` |
| `manifest.json` ya da `kasa.db` yok | `"Yedekte manifest.json ya da kasa.db yok."` |
| `manifest.json` 8192 baytı aşıyor ya da JSON nesnesi değil | `"Yedek bilgisi (manifest.json) geçersiz."` |
| `surum` 2.0.0, 2.1.0 ya da 2.2.0 değil | `"Bu yedeğin biçimi tanınmıyor."` |
| `kasa.db`'nin SHA-256'sı (büyük harf onaltılık) ≠ `manifest.sha256` | `"Veritabanının sağlama toplamı tutmuyor."` |
| Yalnız 2.2.0: `belgeler.json` yok ya da SHA-256'sı ≠ `belgeListesiSha256` | `"Belge listesinin sağlama toplamı tutmuyor."` |
| Yalnız 2.2.0: gömülü `belgeler/<64 HEX>` adları listedeki özetlerle aynı küme değil; ya da `belgelerGomulu` doğru, liste dolu ama gömülü yok; ya da gömülü ad kalıba uymuyor | `"Yedekteki belgeler belge listesiyle eşleşmiyor."` |
| Gömülü bir girdinin içerik SHA-256'sı adındaki özete eşit değil | `"Bir belgenin içeriği sağlama toplamıyla eşleşmiyor."` |
| `.kasa-push-keys.json` varsa SHA-256 ≠ `bildirimAnahtariSha256`; yoksa ama `bildirimAnahtariDahil` doğru | `"Bildirim anahtarının sağlama toplamı tutmuyor."` |

- Belge listesi biçimi `{"belgeler":[{"ozet","boyut"}],"eksik":[...]}`; bkz. `YedekServisi.BelgeListesiniOku`.

- [ ] **Step 1: Failing tests** (`YedekDogrulamaTests`, ZIP'ler `YedekZipYardimcisi` ile geçici dosyaya yazılır):
  - `Gecerli_kendi_kendine_yeterli_yedek_kabul_edilir` → `Assert.Null(Dogrula(yol))`
  - `Belgesiz_yedek_kabul_edilir` (liste boş, gömülü yok) → `Null`
  - `Bozuk_zip_reddedilir` (rastgele baytlar) → `"Yedek dosyası açılamadı (ZIP bozuk)."`
  - `Manifest_yoksa_reddedilir` → `"Yedekte manifest.json ya da kasa.db yok."`
  - `Tanimadik_surum_reddedilir` (`surum: "9.0.0"`) → `"Bu yedeğin biçimi tanınmıyor."`
  - `Kasa_db_ozeti_tutmazsa_reddedilir` → `"Veritabanının sağlama toplamı tutmuyor."`
  - `Belge_listesi_ozeti_tutmazsa_reddedilir` → `"Belge listesinin sağlama toplamı tutmuyor."`
  - `Gomulu_belge_eksikse_reddedilir` (liste 2, gömülü 1) → `"Yedekteki belgeler belge listesiyle eşleşmiyor."`
  - `Gomulu_belge_icerigi_bozuksa_reddedilir` → `"Bir belgenin içeriği sağlama toplamıyla eşleşmiyor."`
  - `Bildirim_anahtari_ozeti_tutmazsa_reddedilir` → `"Bildirim anahtarının sağlama toplamı tutmuyor."`
- [ ] **Step 2:** `dotnet test Kasa.App.Core.Tests --filter "FullyQualifiedName~YedekDogrulama"` → FAIL (derleme: `YedekDogrulama` yok).
- [ ] **Step 3:** `YedekDogrulama.Dogrula`'yı yazın: `ZipFile.OpenRead`, akışla SHA-256 (`IncrementalHash`), `JsonDocument`.
- [ ] **Step 4:** Aynı komut → PASS.
- [ ] **Step 5: Sözleşme testi** `Kasa.Sozlesme.Tests/YerelYedekSozlesmeTests.cs` → `Gercek_sunucu_yedegi_belgeleriyle_dogrulanir`:
  - `AlisSozlesmeTests`'teki gibi alış oluşturup bir belge yükleyin.
  - Editör `o.Yonetim.YedekIndirAsync` ile geçici dosyaya indirsin.
  - Doğrulama: `Assert.Null(YedekDogrulama.Dogrula(yol))` ve ZIP'te `belgeler/` önekli en az bir girdi var.
  - Bozulmuş kopya (kasa.db'nin bir baytı değiştirilmiş) → `"Veritabanının sağlama toplamı tutmuyor."`
  - Komut: `dotnet test Kasa.Sozlesme.Tests --filter "FullyQualifiedName~YerelYedek"` → PASS.
- [ ] **Step 6:** `dotnet test Kasa.App.Core.Tests` tam PASS. Commit: `feat(app): yedek ZIP doğrulayıcısı`.

### Task 2: Yerel yedek servisi — karar, indirme, budama, ayar

**Files:**
- Create: `Kasa.App.Core/YerelYedekServisi.cs`, `Kasa.App.Core/YerelYedekAyari.cs`
- Test: Create `Kasa.App.Core.Tests/ElleSaat.cs`, `Kasa.App.Core.Tests/YerelYedekServisiTests.cs`

**Interfaces:**
- Consumes: `YedekDogrulama.Dogrula`, `YedekZipYardimcisi.Gecerli` (Task 1); `IYonetimApi.YedekIndirAsync(Stream, CancellationToken)`; `Yurutucu.OkumaHataMesaji(Exception)`.
- Produces:

```csharp
public interface IYerelYedekAyari { bool Acik { get; set; } }
/// <summary>Klasörde "yerel-yedek-kapali" işaret dosyası varsa kapalı; yoksa açık (varsayılan). Yazma hatası dışarı çıkmaz, değer bu süreçte bellekte kalır.</summary>
public sealed class DosyaYerelYedekAyari(string klasor) : IYerelYedekAyari { public static DosyaYerelYedekAyari Varsayilan(); /* YerelKlasor.Yol */ }

public enum YerelYedekSonucu { Alindi, Gerekmedi, Atlandi, Basarisiz, Iptal }
public sealed record YerelYedekDurumu(bool Acik, DateTimeOffset? SonYedek, long? SonBoyut, int KopyaSayisi, string? SonHata, bool Suruyor);

public sealed class YerelYedekServisi
{
    public const int SaklananKopya = 30;
    public const long EnAzBosAlan = 1L << 30;
    public static readonly TimeSpan Siklik = TimeSpan.FromHours(24);
    public static string VarsayilanKlasor { get; }
    public YerelYedekServisi(IYonetimApi api, IYerelYedekAyari ayar, string klasor, TimeProvider zaman,
        Func<bool> calisabilir, Func<string, long?>? bosAlan = null);   // bosAlan varsayılanı DriveInfo(kök).AvailableFreeSpace
    public string Klasor { get; }
    public bool Acik { get; set; }              // ayara yazar, DurumDegisti
    public YerelYedekDurumu Durum { get; }      // anlık görüntü
    public event EventHandler? DurumDegisti;    // herhangi bir iş parçacığında gelebilir
    public Task<YerelYedekSonucu> DenetleAsync(CancellationToken iptal = default);
    public IDisposable ElleIndirmeBasladi();
}
```

`DenetleAsync` şu sırayla ilerler:
1. `!calisabilir()` ya da `!Acik` ise `Atlandi`; durum değişmez.
2. Başka bir denetim ya da elle indirme sürüyorsa `Atlandi`. `Interlocked` bayrağı ve sayaç kullanılır.
3. Klasör taranır (`Durum` yenilenir).
   - En yeni geçerli adın zamanı `zaman.LocalTimeZone`'da çözülür.
   - Bu zaman `zaman.GetUtcNow()` ile kıyaslanır; aradaki süre `< Siklik` ise `SonHata = null` yapılır ve `Gerekmedi` döner.
4. Kalan `.part` dosyaları silinir.
5. Boş alan denetimi: `bosAlan(Klasor) < EnAzBosAlan` ise `Basarisiz` döner ve boş yer iletisi yazılır.
6. Klasör yoksa oluşturulur. `Suruyor = true` yapılır ve `DurumDegisti` tetiklenir.
7. İndirme `.part` dosyasına yapılır, sonra dosya doğrulanır.
8. Geçerliyse kalıcı ada taşınır (`File.Move(..., overwrite: true)`) ve budanır: kalıba uyan adlar azalan sırada dizilir, 30'dan sonrası silinir. Ardından `SonHata = null` yapılır ve `Alindi` döner.
9. Her başarısızlıkta `.part` silinir ve hata durumu ayarlanır:

| Hata | Sonuç |
|---|---|
| `OperationCanceledException` (iptal istendi) | `Iptal`; `SonHata` değişmez |
| `IOException` / `UnauthorizedAccessException` | `"Yedek klasörüne yazılamadı: " + Klasor` |
| Diğer API hataları | `Yurutucu.OkumaHataMesaji(ex)` |
| Doğrulama hatası | `"İndirilen yedek doğrulanamadı: " + neden` |

10. Sonunda `Suruyor = false` yapılır ve `DurumDegisti` tetiklenir.

- [ ] **Step 1: Failing tests** (`ElleSaat : TimeProvider`)
  - `ElleSaat`'in ayarlanabilir bir `UtcNow`'ı ve `LocalTimeZone = UTC+3` sabit dilimi olur.
  - Sahte `IYonetimApi`, verilen baytları hedef akışa yazar ya da verilen istisnayı fırlatır; çağrı sayısını tutar.
  - Testler ve beklenenleri:
    - `Hic_yedek_yokken_indirir_dogrular_ve_adlandirir`: saat 05.12.2026 09:12:00 yerel. Klasörde yalnız `kasa-yedek-20261205-091200.zip` var. Sonuç `Alindi`; `Durum.KopyaSayisi == 1`; `SonHata == null`.
    - `Son_yedek_24_saatten_yeniyse_indirmez`: 23 saat önceki adlı dosya var. Sonuç `Gerekmedi`; API çağrılmaz.
    - `Son_yedek_24_saatten_eskiyse_yeniden_indirir`: 25 saat önceki dosya var. Sonuç `Alindi`; 2 dosya.
    - `Kapaliyken_indirmez` ve `Calisamazken_indirmez`: sonuç `Atlandi`; API çağrılmaz.
    - `Ayni_anda_iki_denetim_tek_indirme`: API bir `TaskCompletionSource`'ta bekler. İkinci çağrı `Atlandi` döner; API 1 kez çağrılır.
    - `Bozuk_indirme_yedek_sayilmaz`: API çöp bayt yazar. Sonuç `Basarisiz`; `SonHata` `"İndirilen yedek doğrulanamadı: "` ile başlar; klasörde `.zip` ve `.part` yoktur.
    - `Sunucu_hatasinda_dosya_kalmaz`: API bir kısım yazıp `HttpRequestException` fırlatır. `SonHata == Yurutucu.OkumaHataMesaji(new HttpRequestException())`; klasör boştur.
    - `Iptal_edilirse_dosya_kalmaz_ve_hata_degismez`: sonuç `Iptal`; `.part` yoktur; `SonHata == null`.
    - `Bos_alan_1_GB_altindaysa_indirmez`: `bosAlan` `EnAzBosAlan - 1` döndürür. Sonuç `Basarisiz` ve sabit ileti; API çağrılmaz.
    - `En_yeni_30_kopya_kalir`: 30 eski günlük dosya ve yeni indirme. 30 dosya kalır; en eski silinir.
    - `Kalipa_uymayan_dosyalara_dokunulmaz`: `notlar.txt` ve `kasa-yedek-eski.zip` budamadan sonra durur.
    - `Yarim_kalmis_part_dosyalari_silinir_ve_yedek_sayilmaz`: eski `.part` sayılmaz, `KopyaSayisi`'na girmez ve indirmeden sonra yoktur.
    - `Klasor_yoksa_olusturulur`.
    - `Onceki_hata_taze_yedek_gorulunce_temizlenir`.
    - `DurumDegisti_indirme_basinda_ve_sonunda_tetiklenir`: en az 2 kez; ilkinde `Suruyor == true`.
    - `Ayar_varsayilan_acik_kapatinca_isaret_dosyasi_olusur_acinca_silinir` (`DosyaYerelYedekAyari`, geçici klasör).
- [ ] **Step 2:** `dotnet test Kasa.App.Core.Tests --filter "FullyQualifiedName~YerelYedek"` → FAIL.
- [ ] **Step 3:** `YerelYedekAyari.cs` ve `YerelYedekServisi.cs`'i yukarıdaki sırayla yazın.
- [ ] **Step 4:** Aynı komut → PASS. `dotnet test Kasa.App.Core.Tests` tam PASS. Commit: `feat(app): yerel yedek servisi (indirme, doğrulama, budama)`.

### Task 3: Zamanlayıcı, uyarı ve özet metni

**Files:**
- Modify: `Kasa.App.Core/YerelYedekServisi.cs`, `Kasa.App.Core.Tests/ElleSaat.cs` (zamanlayıcı desteği)
- Test: Modify `Kasa.App.Core.Tests/YerelYedekServisiTests.cs`

**Interfaces:**
- Consumes: Task 2'nin servisi; `Bicim.Boyut(long)`.
- Produces:

```csharp
public static readonly TimeSpan IlkBekleme = TimeSpan.FromMinutes(2);
public static readonly TimeSpan DenetimAraligi = TimeSpan.FromHours(1);
public static readonly TimeSpan UyariSuresi = TimeSpan.FromDays(3);
public const string UyariMetni = "Yerel yedek 3 gündür alınamadı. Ayrıntı: Ayarlar → Sürüm ve yedek.";
public void Baslat();      // tekrar çağrılırsa ikinci zamanlayıcı kurulmaz; klasörü tarar ve DurumDegisti tetikler
public void Durdur();      // zamanlayıcıyı kapatır, süren indirmeyi iptal eder
public bool UyariGerekli { get; }   // Acik && SonHata != null && (SonYedek is null || şimdi - SonYedek > UyariSuresi)
internal Task SonDenetim { get; }   // zamanlayıcının başlattığı son denetim (testler bekler)
public static string Ozet(YerelYedekDurumu d, DateTimeOffset simdi, TimeZoneInfo dilim);
```

**Zamanlayıcı:** `zaman.CreateTimer(geri, null, IlkBekleme, DenetimAraligi)`. Geri çağrı `SonDenetim = DenetleAsync(iptal)` atar ve istisna kaçırmaz.

**`Ozet` satırları:**
- 1. satır: kapalıysa `"Kendiliğinden yerel yedek kapalı."`. Açıksa bu satır yazılmaz.
- 2. satır:
  - `SonYedek` yoksa `"Henüz yerel yedek yok."`
  - Varsa `"Son yerel yedek: {gün} {HH:mm} · {Bicim.Boyut} · {n} kopya"`. `{gün}` aynı yerel günse `"bugün"`, önceki günse `"dün"`, aksi halde `"dd.MM.yyyy"`.
- 3. satır: `Suruyor` ise `"Yedek şimdi alınıyor."`
- Satırlar `\n` ile birleşir.

**Ruling:** Spec'teki "3 günden eski" uyarısı yalnız son deneme başarısızsa gösterilir. Neden: uygulama günlerce açılmadıysa yedeğin eski olması bir arıza değildir; açılınca 2 dakika içinde yedek alınır. Yanlışsa bedeli: uygulama açılır açılmaz uyarı çıkmaz, en geç ilk denemenin sonunda çıkar.

**Ruling:** Uyarı metnindeki "Güvenlik sayfası" yerine "Ayarlar → Sürüm ve yedek" yazılır. Neden: güvenlik alanı masaüstünde Ayarlar sayfasının içindedir (`AyarlarPage` → `GuvenlikAlani`, başlık "Sürüm ve yedek").

- [ ] **Step 1: Failing tests:**
  - `Baslat_ilk_denetimi_2_dakika_sonra_yapar`: 1:59 ilerletilince API çağrılmamış; 2:00'da çağrılmış.
  - `Gunlerce_acik_kalan_uygulamada_her_gun_yedek_alinir`: 3 gün boyunca saatlik ilerletme sonunda 3 indirme ve 3 dosya.
  - `Calisamazken_zamanlayici_istek_gondermez`.
  - `Durdur_zamanlayiciyi_ve_suren_indirmeyi_iptal_eder`: süren indirme `Iptal` döner; sonraki ilerletmede çağrı yok.
  - `Baslat_iki_kez_cagrilinca_tek_zamanlayici`.
  - `Uyari_yalniz_son_deneme_basarisiz_ve_3_gunden_eskiyse`: 5 durum tablo testi.
    - Başarı 4 gün önce + son deneme hatalı → true.
    - Başarı 2 gün önce + hatalı → false.
    - Yedek yok + hatalı → true.
    - Kapalı → false.
    - 5 gün eski + hata yok → false.
  - `Ozet_bugun_dun_ve_tarih`, `Ozet_yedek_yokken`, `Ozet_kapaliyken`, `Ozet_suruyorken`: satırlar birebir.
- [ ] **Step 2:** `dotnet test Kasa.App.Core.Tests --filter "FullyQualifiedName~YerelYedek"` → FAIL.
- [ ] **Step 3:** Yazın. `ElleSaat` `CreateTimer` desteği ekler: kaydedilen zamanlayıcılar `Ilerlet(TimeSpan)` sırasında sırayla tetiklenir.
- [ ] **Step 4:** Aynı komut → PASS. App.Core tam PASS. Commit: `feat(app): yerel yedek zamanlayıcısı ve uyarısı`.

### Task 4: Güvenlik görünüm modeli

**Files:**
- Modify: `Kasa.App.Core/GuvenlikViewModel.cs`
- Test: Create `Kasa.App.Core.Tests/YerelYedekGuvenlikTests.cs`

**Interfaces:**
- Consumes: `YerelYedekServisi` (Task 2-3).
- Produces (Task 5 bağlar):
  - Birincil oluşturucu: `GuvenlikViewModel(IYonetimApi api, AuthViewModel auth, string? istemciPlatformu = null, YerelYedekServisi? yerelYedek = null)`.
  - `bool YerelYedekVar` ve `string YerelYedekKlasoru`.
  - `[ObservableProperty] bool YerelYedekAcik`: değişince servisin `Acik`'ine yazar. `YerelYedekGuncelle` içindeki atama geri yazmaz.
  - `[ObservableProperty] string YerelYedekBilgisi`.
  - `[ObservableProperty] string? YerelYedekHatasi` (`"Son deneme başarısız: " + SonHata` ya da null).
  - `public void YerelYedekGuncelle()`: `Durum`'u okur, `Ozet(..., TimeProvider.System.GetUtcNow(), TimeZoneInfo.Local)` kullanır.
  - `public event EventHandler? YerelYedekDegisti`: servisin `DurumDegisti`'ne add/remove ile iletilir; servis yoksa boştur.
- `YukleAsync` başında `YerelYedekGuncelle()` çağrılır; ağ isteği eklenmez.
- `YedekIndirAsync` indirmeyi `using var _ = yerelYedek?.ElleIndirmeBasladi();` ile sarar.

- [ ] **Step 1: Failing tests** (`YeniAkisTests.Sahte`'nin `IYonetimApi`'si ya da Task 2'nin sahtesi):
  - `Yerel_yedek_yoksa_bolum_gizli`: `YerelYedekVar == false`.
  - `Guncelle_ozet_ve_hatayi_gosterir`.
  - `Anahtar_kapatilinca_ayar_kapanir`.
  - `Guncelleme_ayari_geri_yazmaz`: sahte ayardaki yazma sayısı 0 kalır.
  - `Elle_indirme_surerken_otomatik_denetim_atlar`: `vm.YedekIndirAsync` bekleyen API'de sürerken `servis.DenetleAsync()` → `Atlandi`; API 1 kez çağrılır.
- [ ] **Step 2:** `dotnet test Kasa.App.Core.Tests --filter "FullyQualifiedName~YerelYedekGuvenlik"` → FAIL.
- [ ] **Step 3:** Yazın.
- [ ] **Step 4:** Aynı komut → PASS. `dotnet test Kasa.App.Core.Tests` ve `dotnet test Kasa.Sozlesme.Tests --filter "FullyQualifiedName~MimariTests"` PASS. Commit: `feat(app): güvenlik alanında yerel yedek durumu`.

### Task 5: Masaüstü bağlantısı — kayıt, kabuk, uyarı, Güvenlik alanı

**Files:**
- Modify: `Kasa.App/MauiProgram.cs`, `Kasa.App/AppShell.xaml`, `Kasa.App/AppShell.xaml.cs`, `Kasa.App/Views/GuvenlikAlani.cs`

**Interfaces:**
- Consumes: Task 2-4.

**`MauiProgram` (yalnız `#if WINDOWS`):**
```csharp
AddSingleton(sp => new YerelYedekServisi(sp.GetRequiredService<IYonetimApi>(), DosyaYerelYedekAyari.Varsayilan(),
    Environment.GetEnvironmentVariable("KASA_YEREL_YEDEK_DIZINI") is { Length: > 0 } d ? d : YerelYedekServisi.VarsayilanKlasor,
    TimeProvider.System, () => { var a = sp.GetRequiredService<AuthViewModel>();
        return a.GirisYapildi && a.AktifRol == Rol.Editor && !sp.GetRequiredService<BaglantiDurumu>().Kopuk; }))
```
- `GuvenlikViewModel` fabrikasına `sp.GetService<YerelYedekServisi>()` geçilir.

**`AppShell`:**
- Oluşturucuya son parametre `YerelYedekServisi? yerelYedek = null` eklenir.
- `AcilisaGitAsync`'te bildirim zamanlayıcısının yanında `_yerelYedek?.Baslat()` çağrılır.
- `GiriseDonAsync`'te `_yerelYedek?.Durdur()` çağrılır ve uyarı gizlenir.
- `DurumDegisti` → `MainThread.BeginInvokeOnMainThread(UyariyiAyarla)`. Uyarı şu koşulda görünür: `_auth.GirisYapildi && _yerelYedek.UyariGerekli`.
- `AppShell.xaml` `Shell.FlyoutFooter`:
  - İçerik bir `VerticalStackLayout` olur: önce `Label x:Name="YerelYedekUyarisi"` (IsVisible False, `Neg` rengi, FontSize 13, Margin 12,8,12,0), sonra mevcut `GuncellemeDugmesi`.
  - Etikete `TapGestureRecognizer` eklenir; dokunulunca `GitAsync("ayarlar")` çağrılır.
  - Metin kodda `YerelYedekServisi.UyariMetni`'nden atanır.

**`GuvenlikAlani` ("Sürüm ve yedek"de, elle yedek düğmelerinden sonra; `vm.YerelYedekVar` ise):**
- `Baslik("Yerel yedek")`.
- `"Her gün bu bilgisayara kendiliğinden al"` satırı. Mevcut "Yeni şifreyi göster" deseninde `CheckBox` + etiket kullanılır; `YerelYedekAcik`'e TwoWay bağlanır.
- `YerelYedekBilgisi` etiketi.
- `"Klasör: " + vm.YerelYedekKlasoru` etiketi.
- `"Klasörü aç"` düğmesi: `Directory.CreateDirectory` sonra `Process.Start(new ProcessStartInfo("explorer.exe", $"\"{klasor}\"") { UseShellExecute = true })`. Hata kullanıcıya `DisplayAlertAsync` ile gösterilir.
- `YerelYedekHatasi` etiketi: `Neg` rengi, `DoluIseConverter`.
- Görünüm `Loaded`'da `vm.YerelYedekDegisti += isleyici`, `Unloaded`'da `-=` yapar. İşleyici `MainThread.BeginInvokeOnMainThread(vm.YerelYedekGuncelle)` çağırır.

- [ ] **Step 1:** Windows hedefini derleyin (`Kasa.App.csproj`'daki Windows TFM): 0 hata, yeni uyarı yok.
- [ ] **Step 2:** `bash .github/scripts/maui-lint.sh` taban içinde. `GorunumEsdegerligiTests` dahil `dotnet test Kasa.App.Core.Tests` PASS. Kabuk alt bilgisi bir görünüm testinde sabitlenmişse bilinçli güncelleyin ve ledger'a `Ruling` yazın.
- [ ] **Step 3:** Biçim denetimi temiz. Commit: `feat(app): yerel yedeği masaüstüne bağla`.

### Task 6: Geri dönüş belgesi ve gerçek deneme

**Files:**
- Modify: `docs/deploy/operasyon-runbook.md` ("Sunucu dışı yedek" bölümünden önce yeni `## Yerel yedek (masaüstü)` bölümü)

**Bölüm içeriği:**
- Ne yapar: klasör, günlük, 30 kopya, editör, yalnız Windows.
- Nereden bakılır: Ayarlar → Sürüm ve yedek; menü altındaki uyarı.
- Dosya şifresizdir; bilgisayarın korunması gerekir.
- **Geri dönüş:**
  1. En yeni `kasa-yedek-*.zip` sunucuya kopyalanır (`scp "...\Emar Kasa Yedekleri\kasa-yedek-....zip" root@<sunucu>:/opt/kasa/`).
  2. Mevcut "Uzak kopyadan geri dönüş" adımları `restore_backup.py` ile izlenir. ZIP belgeleri içerdiği için `--belge-aynasi` gerekmez.
  3. "Geri yüklemeden sonra" bölümündeki zorunlu adımlar uygulanır.

- [ ] **Step 1:** Belgeyi yazın.
- [ ] **Step 2: Deneme** ([[deneme-uygulamasi-ayri-kimlik]] düzeni; gerçek oturum dosyasının özeti önce ve sonra karşılaştırılır):
  - Yerel deneme sunucusu `http://127.0.0.1:5390` adresinde, uydurma veriyle ve en az bir belgeyle çalışır.
  - Ayrı kimlikli deneme kopyası `KASA_API_URL=http://127.0.0.1:5390` ve `KASA_YEREL_YEDEK_DIZINI=<scratchpad>\yerel-yedek-deneme` ile Start-Process'ten açılır; editör olarak girilir.
  - 2 dakika içinde klasörde `kasa-yedek-*.zip` oluşur; Ayarlar → Sürüm ve yedek'te özet görünür.
  - Sunucu durdurulup uygulama 2 dakika açık tutulamazsa sonraki saatlik denetimi beklemek gerekmez. Hata yolu birim testlerle kapsanmıştır.
  - İnen dosya `python deploy/restore_backup.py <zip> --output <boş klasör>/kasa.db` ile açılır → başarı.
- [ ] **Step 3:** Deneme ortamını temizleyin: uygulama, sunucu, deneme klasörleri. Commit: `docs: yerel yedek ve yerel yedekten geri dönüş`.
