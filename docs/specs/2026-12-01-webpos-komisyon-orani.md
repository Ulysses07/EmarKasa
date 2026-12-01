# Web POS komisyonunun kanallara oranlı bölünmesi

Tarih: 1 Aralık 2026. Sahibinin kararı (sohbette onaylandı: "A ile devam et").

## Neden

TOPTAN ve MEZAT aynı web POS'u kullanıyor. Banka ekstresinde web POS satırlarının açıklamasında "WEBPOS" geçiyor ama
paranın ya da komisyonun hangi kanala ait olduğu yazmıyor. Mağazalar (PERAKENDE) fiziki POS kullanıyor; onlar karışmıyor.
Bugün web POS komisyon satırı ya kanallara eşit bölünüyor ya da kanal tutarları her satırda elle yazılıyor.

Sahibi kanal başına web POS'tan çekilen tutarı kendisi bilir ve girer (ör. Aralık: TOPTAN 1.000.000 ₺, MEZAT 1.000.000 ₺).
Ekstreden yalnız web POS komisyonları alınır; uygulama her komisyonu kanalların web POS tutarı oranında böler
(1M/1M → %50/%50; 1,5M/0,5M → %75/%25). Web POS para girişleri ekstreden alınmaz (atlanır): para zaten haftalık kanal
gelirinde sayılıyor, ekstreden de alınırsa iki kez gelir yazılır.

## Kararlar (sahibi)

- Web POS tutarı **haftalık kanal gelirinin içindedir** (ayrı gelir kaydı değildir). Haftalık gelir girilirken yanına
  "Bunun web POS ile gelen kısmı" yazılır. Kasaya giren toplam değişmez; web POS kısmı yalnız oran için kullanılır.
- **Yaklaşım A — kaydederken böl ve sabitle.** Komisyon satırı kaydedilirken o ayın web POS toplamlarına bakılır, kanal
  tutarları hesaplanıp satıra kalıcı yazılır (bugünkü "Özel kanal tutarları" gibi saklanır). Haftalık gelir sonradan
  değişirse kaydedilmiş komisyonlar kendiliğinden yeniden bölünmez; gerekirse satır iptal edilip yeniden kaydedilir.
  Reddedilen yaklaşım B (canlı oran: raporlar her açılışta güncel oranla böler): kapatılmış ayların raporu ve kanal
  bakiyeleri geriye dönük oynar, ay kilidi kuralıyla çelişir.

## Kurallar (sohbette gösterilen, sahibi itiraz etmedi)

1. **Oranın ayı:** satırın tarihinin takvim ayı. O ayın dönem başlangıcına (DonemStart) sahip, eski yinelenen grupta olmayan
   gelir satırlarının web POS tutarları kanal başına toplanır. Haftalık dönemler ay sonunda kesildiği için her dönem tek aya
   aittir. Sahibi doğruladı: banka web POS komisyonunu tahsilatla aynı günlerde keser (ay sonunda toplu kesmez), bu yüzden
   önceki aya bakılmaz.
2. **Tutar yoksa kaydedilmez:** o ayda hiçbir kanalın web POS tutarı yoksa (toplam 0) satır reddedilir, tahmin yapılmaz.
   İleti: "{Ay Yıl} için web POS tutarı girilmemiş. Önce o ayın haftalık kanal gelirlerine web POS tutarını girin."
   (ör. "Aralık 2026 için…").
3. **Katılan kanallar:** o ay web POS tutarı > 0 olan kanallar. Kanal adı koda gömülmez (TOPTAN/MEZAT yazılmaz).
   Pasif kanal da o ay web POS tutarı varsa katılır (geçmiş ayın gerçeği).
4. **Yuvarlama:** uygulamanın mevcut oranlı bölme yardımcısı kullanılır (`FinansTakipServisi.Oranla` →
   `AlisDagitici.Dagit`, kuruş bazında D'Hondt; eşitlikte küçük kanal kimliği). Payların toplamı satır tutarına birebir
   eşittir; payı 0 kuruşa düşen kanal dağılıma yazılmaz. Yardımcı, tutar ağırlık toplamını aşınca istisna fırlatır; bu yüzden
   satır tutarı o ayın web POS toplamını aşarsa satır reddedilir: "Tutar, {Ay Yıl} web POS toplamından ({X} ₺) büyük; web POS
   tutarlarını kontrol edin." (komisyon satıştan büyük olamaz).
5. **Hangi satırlar:** yalnız banka belgesinin Gelir ve Gider satırları (kart ekstresi ve ERP aktarımı hayır; kart
   ödemesi/iadesi ve eşleştirme hayır). Komisyon Gider'dir; Gelir'e de izin verilir (sahibi web POS para girişini ileride
   ekstreden almak isterse aynı oranla bölünür).

## Değişecek yerler

### Veri
- `GelenEntity.WebPosTutarTl` (decimal, varsayılan 0, null olamaz). Yeni migration; mevcut satırlar 0 olur. Göç öncesi
  yedek mevcut düzenekle otomatik alınır. Eski yinelenen gruplarda 0 kalır ve düzenlenemez.
- Değişmez: `0 ≤ WebPosTutarTl ≤ max(TutarTl, 0)`.
- Yeni dağılım kodu: `DagilimBicimleri.WebPosOrani = "WebPosOrani"` (Kasa.Core/Kodlar.cs). Ekstre kaydında (`EkstreKayitEntity`)
  `DagilimTuru = "WebPosOrani"` ve `DagilimJson` = hesaplanan kanal payları (Özel ile aynı biçim). Hesap motoru (HesapServisi),
  benzer kayıt servisi ve raporlar Genel olmayan her türü DagilimJson'dan okuduğu için değişmez.

### API
- `PUT /api/gelenler` (`GelenUpsertDto`) ve istemcideki `GelenYaz`: `decimal? WebPosTutarTl = null`.
  - Yeni satır: null → 0.
  - Güncelleme: null (eski istemci) → mevcut değer korunur ama yeni toplamı aşamaz: `min(mevcut, max(yeni TutarTl, 0))`.
  - Doğrulama (alan `webPosTutarTl`): negatif olamaz, kuruş hassasiyeti, toplamı aşamaz: "Web POS kısmı dönem gelirini
    aşamaz."
  - Hesaba bağlı gelir (HesapHareket.GelenId): bugün tutar buradan değiştirilemiyor; web POS tutarı farklıysa da aynı
    biçimde 409: "Hesaba bağlı gelirin web POS kısmı buradan değiştirilemez."
  - Denetim izi (KancaDisiOlaylar.GelenUpsert) web POS değişikliğini de kaydeder.
- `GelenDto` (istemci) ve `GET /api/gelenler` yanıtı: `WebPosTutarTl`.
- Yeni okuma ucu (editör): `GET /api/gelenler/webpos?yil=2026&ay=12` → `{ Yil, Ay, Toplam, GirilenDonem, DonemSayisi,
  Kanallar: [{ KanalId, Kanal, WebPosTutarTl }] }` (kanallar yalnız > 0 olanlar, kanal kimliğine göre sıralı). Ekstre ekranı
  oranın dayanağını göstermek için kullanır; geçersiz ay/yıl 400. Uç envanteri altın dosyası yenilenir.
- Ekstre satırı (`EkstreSatirYaz`): `DagilimTuru = "WebPosOrani"` ve `Dagilimlar = []` (kanal ya da tutar gönderilirse 400:
  "Web POS oranında kanal ve tutar sunucuda hesaplanır."). `ResolveShares` payları kural 1–4 ile hesaplar; önizleme ve kayıt
  aynı yoldan geçtiği için önizleme hesaplanan payları gösterir. Önizleme ile kayıt arasında haftalık gelir değişirse önizleme
  özeti tutmaz ve mevcut düzenek yeniden önizleme ister.
- Ekstre kuralları (`EkstreAktarmaEndpoints.Kurallar`): `DagilimTuru = "WebPosOrani"`, `KanalIds = []`, kaynak Banka,
  işlem türü Gelir ya da Gider ise kabul edilir. İleti güncellenir: "Dağılım genel kasa, seçilen kanallara eşit ya da web POS
  oranı olmalı."
- İşlem hafızası (`EkstreHafizaServisi.Dagilim`): WebPosOrani kararı kanalsız taşınır `(WebPosOrani, [])` ve "Hazır" sayılır
  (Özel gibi "yeniden girin" demez); sonraki ekstrede aynı açıklama yine web POS oranıyla dolar.
- Yapay zekâ önerileri değişmez (Genel/Eşit önermeye devam eder; ölçümde WebPosOrani satırları dışarıda kalır).

### Masaüstü / iOS (Kasa.App.Core + Kasa.App)
- **İşlemler → dönem geliri:** tutarın altına "Web POS ile gelen (₺)" alanı. Boş = 0. Kayıtlı satır açılınca mevcut değer
  gelir. Eski yinelenen grupta salt okunur. Bilgi satırı web POS kısmını da söyler (ör. "… 1.200.000 ₺, bunun 1.000.000 ₺'si
  web POS").
- **Ekstre satırı dağılım seçimi:** banka belgesinin Gelir/Gider satırında yeni seçenek "Web POS oranına göre". Seçilince kanal
  listesi gizlenir; altında dayanak gösterilir: "Aralık 2026 web POS (girilen dönem 3/5): TOPTAN 1.000.000,00 ₺ · MEZAT
  1.000.000,00 ₺ → %50 / %50" (yüzde en çok bir ondalık, sondaki sıfır yazılmaz: %33,3 / %66,7).
  O ay için tutar yoksa bu satırda uyarı: kural 2 iletisi (kayıt denemesinden önce görünür). Tablo sütununda "Web POS oranı".
  Kaydedilmiş satırın özeti hesaplanan kanal paylarını gösterir (bugünkü gibi).
- **Toplu dağılım (banka):** seçeneklere "Web POS oranına göre" eklenir.
- **Kurallar ekranı ve satırdan kural oluşturma:** dağılım seçeneklerine "Web POS oranına göre" eklenir (kanal seçimi yok).
  Örnek kurallar sahibi tarafından kurulur: "WEBPOS" + çıkış → Gider, Web POS oranı; "WEBPOS" + giriş → Atla.
- **Hafıza notu:** "Gider · Web POS oranı".

### Telefona uyumlu web arayüzü (Kasa.Api/wwwroot) — aynı kapsamda (uygulayıcının kararı)
README'ye göre web arayüzü aktif ve aynı API'yi kullanıyor; dokunulmazsa veri bozulur: kural düzenleyicisi tanımadığı
WebPosOrani'yi ilk seçeneğe ("Genel") düşürüp kaydeder, ekstre ekranı WebPosOrani önerisini düşürür. Bu yüzden:
- Gelir penceresi (`app.js`): "Web POS ile gelen" alanı; kayıtlı değerle dolar, boş bırakılırsa 0 gönderilir (alanı hiç göndermeyen eski istemcide sunucu mevcut değeri korur).
- Ekstre ekranı (`statement-import-ui.js`): banka Gelir/Gider satırında "Web POS oranına göre" seçeneği ve dayanak satırı.
- Kural düzenleyicisi (`statement-rules-ui.js`): "Web POS oranına göre" seçeneği; kanal seçimi gizlenir.
- Eski masaüstü sürümleri aynı düşürmeyi yapar (`EkstreAktarmaPage.Kurallar.cs`): bu sürüm yayımlanırken masaüstü en düşük
  istemci sürümü bu sürüme yükseltilir (`IstemciSurumKapisi`; yayın kararı sahibinde, yayın notuna yazılır).

### Ayın tamamlanmamış olması (uygulayıcının kararı)
Ekstre ayın ortasında yüklenebilir; o zaman oran o ana kadar girilmiş haftalardan hesaplanır ve (yaklaşım A) öyle kalır.
Engellenmez; dayanak satırı kaç dönemin girildiğini de söyler: "Aralık 2026 web POS (girilen dönem 3/5): …".
Sahibi isterse ay tamamlanınca kaydeder. Kayıtlı satırların sonradan işaretlenmesi kapsam dışıdır (yaklaşım B'ye yakın).
"Girilmiş dönem" = o ayın bitmiş ya da süren dönemlerinden (takip başlangıcından itibaren) web POS tutarı > 0 olan sayısı;
payda o ayın takip başlangıcı ile bugün arasında başlayan dönem sayısıdır.

### Uygulama notu
`ResolveShares` banka, kart ve ERP satırlarına ortaktır; WebPosOrani'yi yalnız banka belgesiyle sınırlamak için belge
kaynağı içeri verilir.

## Kapsam dışı
- Fiziki POS ↔ PERAKENDE: bugün tek kanallı kuralla zaten yapılabiliyor; değişiklik yok.
- Kaydedilmiş komisyonların gelir değişince otomatik yeniden bölünmesi (yaklaşım B).
- Haftalık/aylık raporda web POS kolonu.
- Kart ekstresi ve ERP aktarımında web POS oranı.
- "WEBPOS" sözcüğüne özel okuyucu sınıflandırması: kurallar ve hafıza yeterli.

## Kabul
- Aralık'ta iki kanalın web POS'u 1.000.000'er iken 1.000,01 ₺ komisyon → küçük kimlikli kanal 500,01, diğeri 500,00
  (eşitlikte kalan kuruş küçük kimliğe); toplam 1.000,01.
- Web POS toplamı 100 ₺ iken 150 ₺'lik WebPosOrani satırı reddedilir (kural 4 iletisi), 500 sunucu hatası olmaz.
- TOPTAN 1.500.000, MEZAT 500.000 → 100,00 ₺ komisyon 75,00 / 25,00.
- Aralık'ta web POS tutarı yokken WebPosOrani satırı kaydedilmez, ileti ayı adıyla söyler; Kasım'ın tutarları Aralık satırına
  kullanılmaz.
- Eski istemcinin (alan göndermeyen) gelir düzenlemesi web POS tutarını sıfırlamaz; toplam web POS'un altına inerse web POS
  toplama indirilir.
- Kural, hafıza ve toplu seçimle gelen WebPosOrani satırları da aynı payları alır; ay kilidi, sürüm ve istek kimliği
  kuralları değişmez.
