# Gider türleri: komisyon, banka masrafı ve öteki kalemlerin ayrı görünmesi

Tarih: 2 Aralık 2026. Sahibinin isteği ve kararları sohbette alındı ("evet doğru, belgeye dök").

## Neden

Sahibi uygulamada gelir ve giderin ayrıntılı hesabını tutmak istiyor: ekstreler eksiksiz işlensin, POS komisyonuna, banka
masrafına, faize, kiraya, vergiye giden para ay sonunda ayrı ayrı ve kanal kanal görünsün. Ortaklar da (izleyici girişi)
bunu görecek. Bir sonraki iş olan "ortakların haftalık ekranı" bu türleri kullanacak; o yüzden önce bu iş yapılır.

Bugün her gider kaydı yalnız `GiderTipi` (Cari / SabitGider / KrediKarti) taşır. Bu üçü hesabın kendisini yönetir
(haftalık kanal devri, kart gideri ertelemesi, aylık sütunlar). "Bu ay POS'a ne kadar komisyon verdim" sorusunun cevabı
yoktur; yapay zekânın ekstre satırına önerdiği kategori (`YapayZekaOneriEntity.Kategori`) kayda geçmez.

Sahibinin banka ekstresi (PDF hesap hareketleri) her kartlı satışı ayrı satırlarla yazar: satışın brüt tutarı
("... Kredi Kartı İşlemi", giriş), komisyon ("... Üye İşyeri Ücreti - Peşin", çıkış) ve komisyonun vergisi
("... İşlemi BSMV", çıkış). Web POS satırlarında "WebPOS" geçer; mağaza (fiziki) POS'u ayrı üye işyeri numarasıyla gelir.
Yani komisyonu ayırmak için ayrı POS (üye işyeri) ekstresine gerek yoktur; bilgi banka ekstresindedir. Örnek oran
(uydurma sayılarla): brüt kart satışı 1.000.000 ₺, komisyon + BSMV 34.000 ₺ → %3,4.

## Hedefler

- Her gider kaydının bir **gider türü** olur. Tür paraya dokunmaz: hiçbir tutar, kasa/kanal bakiyesi, devir, ay sonucu ya da
  `GiderTipi` davranışı değişmez. Tür yalnız sınıflandırmadır.
- Tür çoğunlukla kendiliğinden gelir: ekstre kuralı, ekstre hafızası, yapay zekâ önerisi, okuyucunun satır sınıfı, ya da
  kaydın kaynağı (aylık gider şablonu, alış, kart ödemesi, kredi taksidi, çek). Kullanıcı bir kez "bu açıklama → bu tür"
  dediğinde sonraki ekstrelerde tekrar sormak gerekmez.
- Aylık raporda giderler türe göre, kanal kanal görünür. POS komisyonu için ayrıca o ay ekstreden okunan brüt kart satışına
  oranı gösterilir ("POS komisyonu: X ₺, kart satışının %Y'si").
- Masaüstü (Windows/iOS, Kasa.App.Core + Kasa.App) ve telefona uyumlu web arayüzü (Kasa.Api/wwwroot) aynı kapsamda yapılır.

## Hedef olmayanlar (bu işte yok)

- Gelir türleri (faiz geliri, iade vb.). Gelir yine kanal geliri ve ekstre geliri olarak kalır.
- Kartla yapılan harcamaların (`TakipHarcama`) türü ve kart ödemesinin harcama türlerine bölünmesi. Kart ödemesi raporda
  "Kredi kartı ödemesi" olarak görünür; kartla ödenen tedarikçi ayrıca tedarikçi türünde görünmez. Sonraki iş olabilir.
- Uygulama içinden düzenlenebilen tür listesi, muhasebe hesap kodları (653 vb.), yevmiye/mizan, Luca'ya aktarım.
- POS üye işyeri ekstresi aktarımı; haftalık girilen web POS tutarı ile ekstredeki brüt web POS satışının mutabakatı.
- Ortakların haftalık ekranı (ayrı iş, bunun ardından).
- Excel'deki Ocak–Kasım geçmişinin aktarımı.
- Kredi taksidinin içindeki faizin anaparadan ayrılması (sahibinin kararı, 2 Aralık: "şimdilik ayırma"). Taksit raporda
  tek tutar olarak `KrediTaksidi`'dir; `KrediMasrafi` ekstredeki kredi komisyonu, BSMV, faiz/KKDF satırlarını ve çek
  kırdırma masrafını toplar. Ayırmak için kredi girişinde ödeme planındaki faiz kısmı da girilmelidir; sonraki iş olabilir.

## Olmaması gerekenler

- Kasa bir muhasebe programına dönüşmez: hesap planı, çift taraflı kayıt yoktur.
- Tür eklemek ya da değiştirmek hiçbir parayı oynatmaz; kapatılmış ayın dondurulmuş raporu değişmez.
- Sahibi her satırı elle sınıflandırmak zorunda kalmaz.
- Eski (2.7.0) masaüstü uygulaması bir kaydı düzenlediğinde kaydın türü silinmez.
- Herkese açık depoya gerçek ekstre, gerçek tutar ya da müşteri adı girmez (testler ve belgeler uydurma veriyle yazılır).

## Tür listesi (sabit, uygulamanın içinde)

Sahibinin onayladığı liste, kod adlarıyla (`Kasa.Core/Kodlar.cs` içinde `GiderTurleri`, `DagilimBicimleri` gibi):

| Kod | Görünen ad | Kullanıcı seçebilir |
|---|---|---|
| `Tedarikci` | Tedarikçi ödemesi | evet |
| `PosKomisyonu` | POS komisyonu (BSMV dahil) | evet |
| `BankaMasrafi` | Banka masrafı ve EFT ücreti | evet |
| `KrediMasrafi` | Kredi faizi ve masrafı | evet |
| `KiraAidat` | Kira ve aidat | evet |
| `VergiSgk` | Vergi ve SGK | evet |
| `Maas` | Maaş | evet |
| `KargoNakliye` | Kargo ve nakliye | evet |
| `Fatura` | Faturalar (elektrik, su, telefon, internet) | evet |
| `OrtakOdemesi` | Ortaklara ödeme | evet |
| `Diger` | Diğer | evet |
| `KartOdemesi` | Kredi kartı ödemesi | hayır (kaynağından) |
| `KrediTaksidi` | Kredi taksidi | hayır (kaynağından) |
| `CekOdemesi` | Çek ödemesi | hayır (kaynağından) |

- Kaydı olmayan tür (`null`) raporda **"Türü belirlenmemiş"** olarak ayrı satırda görünür; uydurulmaz.
- `Fatura` sahibinin listesine benim eklediğim kalemdir (aylık gider şablonlarında "Fatura" türü zaten var; "Diğer"e
  düşerse bilgi kaybolur). Sahibi istemezse `Diger`e katılır.
- Son üç tür kullanıcıya seçtirilmez: o kayıtlar takipten türetilir (kart ödemesi, kredi taksidi, çek) ve türlerini
  kaynaklarından alır.
- BSMV ayrı tür değildir: kart işleminin BSMV'si `PosKomisyonu`, kredinin BSMV'si `KrediMasrafi`, öteki banka işlemlerinin
  BSMV'si `BankaMasrafi` olur (sahibi için önemli olan toplam kesinti).

## Tür nereden gelir (öncelik sırasıyla)

1. **Kaydın kaynağı** (kullanıcı değiştiremez): kart ödemesi → `KartOdemesi`, kredi taksidi (takipli ve eski kredi) →
   `KrediTaksidi`. Çek hareketlerinin gider satırları (`CekTuretici`, Kasa.Core/Cek.cs): verilen çekin ödemesi →
   `CekOdemesi`; ciro (alınan çekle tedarikçiye ödeme) → `Tedarikci`; kırdırma masrafı → `KrediMasrafi`; cironun dönüşü
   (eksi satır) → döndürdüğü cironun türü (`Tedarikci`).
2. **Kullanıcının açık seçimi**: işlem formunda, ekstre satırı düzenleyicisinde ya da kayıtlı kaydın "türünü değiştir"
   eyleminde seçilen tür.
3. **Ekstre kuralı**: kuralın yeni "gider türü" çıktısı (boş olabilir).
4. **Ekstre hafızası**: aynı açıklamalı son gider kararının türü. Tür hafızanın "aynı karar mı" imzasına girmez (uygulamada
   verilen karar): yalnız türü değişen iki karar çelişki sayılmaz, hafıza son kararın türünü önerir; düzeltme bir kez yeter.
5. **Yapay zekâ önerisi**: öneri artık serbest metin kategori değil, listeden bir tür kodu döner.
6. **Açıklamaya göre varsayılan öneri** (aşağıdaki "Bankanın satır kalıpları"na göre, yukarıdan aşağı ilk eşleşen;
   karşılaştırma `EkstreKuralServisi.Normalize` ile):
   - "Kart İşlemleri" ile başlayan ve "Üye İşyeri Ücreti" ya da "BSMV" geçen çıkış → `PosKomisyonu`;
   - "Nakdi Kredi" ile birlikte "Komisyon", "BSMV" ya da "Masraf" geçen, ya da faiz/KKDF sınıfındaki çıkış → `KrediMasrafi`;
   - "EFT Ücreti", "Havale Ücreti", "BSMV Tahsilatı" ve öteki ücret/komisyon/BSMV çıkışları → `BankaMasrafi`;
   - "SGK Ödemesi", "Bağkur", vergi ödemesi (BSMV ve KKDF dışındaki vergi sınıfı) → `VergiSgk`;
   - "Maaş Ödemesi", "Huzur Hakkı Ödemesi" → `Maas`.
   BSMV hiçbir zaman `VergiSgk` olmaz: okuyucunun bugünkü sınıflandırması (`Classify`, EkstreMetinOkuyucu.cs) BSMV,
   KKDF ve VERGİ'yi aynı "Vergi" sınıfına koyduğu için sınıf tek başına yetmez; kural açıklamaya bakar. Kart ödemesi
   satırı ("Kart İşlemleri - ... nolu kart ödemesi") gider değildir, bugünkü gibi kart ödemesi olarak işlenir.
7. **Kaynağa göre varsayılan**: alış ödemesi → `Tedarikci`; aylık gider şablonu ödemesi → şablonun türünden
   (Kira → `KiraAidat`, Maaş → `Maas`, Fatura → `Fatura`, Diğer → `Diger`; şablonda tür seçimi yeni listeyle de yapılabilir,
   uygulayıcının kararı).
8. Hiçbiri yoksa `null` ("Türü belirlenmemiş").

Ayrım: kartla ödenmiş bir gider (`GiderTipi.KrediKarti` olan işlem, ör. kartla ödenen tedarikçi) kullanıcı türünü taşır
(`Tedarikci` vb.). `KartOdemesi`, `KrediTaksidi` ve `CekOdemesi` yalnız raporun takipten türettiği satırlara verilir
(`HesapServisi.Yukle`'nin kurduğu kart ödemesi, kredi taksidi ve çek satırları); bunlar `IslemEntity` değildir.

### Bankanın satır kalıpları

Sahibinin bir aylık banka ekstresinden (PDF "Hesap Hareketleri", tek TL hesabı) çıkarıldı; numaralar ve adlar gizlendi.
Testler bu kalıplarla uydurma satırlar kurar; gerçek ekstre depoya girmez. `<A>` web POS üye işyeri numarası, `<B>` mağaza
(fiziki) POS üye işyeri numarasıdır.

| Yön | Kalıp | Tür |
|---|---|---|
| + | Kart İşlemleri - İşyeri:`<A>` (Satış) N019 Yurt İçi Kredi Kartı WebPOS İşlemi | brüt satış (web) |
| + | Kart İşlemleri - İşyeri:`<A>` (Satış) O086 QNB Kredi Kartı WebPOS Taksitli İşlem | brüt satış (web) |
| + | Kart İşlemleri - İşyeri:`<A>` (Satış) E008 Enpara K. K. VPOS Tek Tak. Satış Taksitli İşlem | brüt satış (web) |
| + | Kart İşlemleri - İşyeri:`<A>` (Satış) O130 QNB Banka Kartı İşlemi | brüt satış (web) |
| + | Kart İşlemleri - İşyeri:`<B>` (Satış) O033 QNB Kredi Kartı İşlemi | brüt satış (mağaza) |
| + | Kart İşlemleri - İşyeri:`<B>` (Satış) E005 Enpara K. K. POS Tek Tak. Satış Taksitli İşlem | brüt satış (mağaza) |
| − | Kart İşlemleri - İşyeri:`<A>` (Satış) N019 Yurt İçi Kredi Kartı WebPOS Üye İşyeri Ücreti - Peşin | `PosKomisyonu` |
| − | Kart İşlemleri - İşyeri:`<A>` (Satış) O086 QNB Kredi Kartı WebPOS Üye İşyeri Ücreti - Taksit | `PosKomisyonu` |
| − | Kart İşlemleri - İşyeri:`<B>` (Satış) O033 QNB Kredi Kartı İşlemi BSMV | `PosKomisyonu` |
| − | Kart İşlemleri - İşyeri:`<B>` (Satış) E024 Enpara D. K. POS Tek Taks. Satış Taksitli İşlem BSMV | `PosKomisyonu` |
| − | Diğer - `#` numaralı Hesap Nakdi Kredi kullandırımına ait Komisyon Ücreti | `KrediMasrafi` |
| − | Diğer - `#` numaralı Hesap Nakdi Kredi kullandırımına ait BSMV Ücreti | `KrediMasrafi` |
| − | Transfer İşlemleri - `#` EFT Ücreti … | `BankaMasrafi` |
| − | Transfer İşlemleri - BSMV Tahsilatı … | `BankaMasrafi` |
| − | Ödeme İşlemleri - 4A Prim Borcu SGK Ödemesi | `VergiSgk` |
| − | Ödeme İşlemleri - 4B Bağkur Cari Dönem Prim Tahsilatı SGK Ödemesi | `VergiSgk` |
| − | Mevduat İşlemleri - `<ay>` Maaş Ödemesi / Huzur Hakkı Ödemesi | `Maas` |
| − | Kart İşlemleri - Cep Şube `#` nolu kart ödemesi | (kart ödemesi, gider değil) |

Gözlemler:
- Her BSMV satırı kendi kaynağını açıklamasında taşır (kart işlemi, nakdi kredi, transfer); komşu satıra bakmak gerekmez.
- Açıklamalar PDF'te iki-üç satıra bölünür; okuyucu bunları bugün birleştiriyor.
- **Web POS'u "WebPOS" sözcüğü değil üye işyeri numarası belirler.** Web üye işyerinin bazı satırlarında "WebPOS" yerine
  "VPOS" geçer ya da hiçbiri geçmez (örnek ayda web üye işyerinin 145 satırının 18'i). Kural: bir üye işyeri numarasının yüklenmiş
  banka belgelerindeki satırlarından (uygulamada verilen karar: belge başına değil, bütün belgelerden) herhangi birinde "WebPOS" ya da "VPOS" geçiyorsa o numaranın bütün satırları web POS sayılır; öteki
  numaralar mağaza POS'u. Brüt satışın ve komisyon oranının web/mağaza ayrımı buna göre yapılır.
- Örnek ayda faiz satırı ve GİB vergi ödemesi yok; bunlar okuyucu sınıfına göre öneri alır.

Ekstre satırında öneri (3–6) satırı hazırlarken alana yazılır, kullanıcı kaydetmeden değiştirebilir; kaydedilen tür
kullanıcının kararı sayılır (hafızaya o girer).

## Değişecek yerler

### Veri

- `IslemEntity`'ye `GiderTuru` (TEXT, NULL olabilir) eklenir. `GiderTipi`'ne değer eklenmez.
- `EkstreKayitEntity`'ye aynı alan eklenir (gider satırının kararı; hafıza bunu okur).
- `EkstreKuralEntity`'ye `GiderTuru` (NULL olabilir) eklenir.
- Aylık gider şablonunun mevcut `Tur` alanı korunur; ödeme kaydına tür yazılırken eşlenir.
- Yeni migration, kendi dondurulmuş şema modeliyle (`*SchemaModel`, öncekine zincir) ve anlık görüntü güncellemesiyle.
  Migration sayısı testleri 33 → 34. `SurumOncesiBaglam` yeni sütunu yok sayar.
- **Geçmiş kayıtlara tür (migration SQL'iyle)**: yalnız alışa bağlı giderler → `Tedarikci` ve aylık gider ödemeleri →
  şablon türünden. Ekstreden gelen ve elle girilmiş eski kayıtlar `null` kalır; canlı veri 1 Aralık 2026'da sıfırlandığı
  için az kayıt vardır, sahibi gerekirse "türünü değiştir" ile düzeltir (benim kararım: açıklamaya göre geriye dönük
  doldurma, Türkçe harf katlamasını SQL'de taklit etmeyi gerektirdiği için yapılmaz). Kilitli aydaki kayıtlar da aynı SQL
  ile doldurulur (para değişmediği için dondurulmuş rapor etkilenmez).

### API

- `IslemYaz`, ekstre satırı kaydı, kural yazma gövdeleri ve okuma DTO'ları `GiderTuru` taşır (ApiClient DTO'ları aynı;
  `DtoEslesmeTests`). Geçersiz kod 400 ("Gider türü listede yok.").
- **Eski istemci kuralı** (GelenEndpoints'teki web POS deseni): yazma gövdesinde alan `null` gelirse sunucu kayıtlı türü
  korur (yeni kayıtta kaynağa göre varsayılanı uygular). Türü bilerek boşaltmak için yeni istemci özel değeri gönderir
  (ör. `""`), sunucu `null` yazar. Aynı kural kural (EkstreKural) düzenlemesine de uygulanır. Tekrar (idempotency)
  özetleri alanı yalnız doluyken katar.
- **Türü değiştir**: `PUT /api/islemler/{id}/gider-turu` `{ giderTuru, surum }`. Yalnız türü değiştirir; ekstreden,
  alıştan ya da aylık giderden gelen (tam düzenlemesi kapalı) kayıtlarda da çalışır. Kaynaktan türü gelen kayıtlarda
  (kart ödemesi, kredi taksidi, çek) ve kilitli ayda reddedilir. Denetim izine yazılır. Sürüm 409, istek kimliği tekrarı
  diğer uçlarla aynı.
- **Aylık tür dağılımı**: `GET /api/rapor/gider-turleri?yil=&ay=` → kanal × tür tutarları, "Türü belirlenmemiş" satırı,
  genel (kanalsız) giderler ve POS komisyonu oranı için `{ brutKartSatisi, posKomisyonu, oran }` (brüt yoksa oran boş).
  Dondurulmuş aylık raporun parçası değildir, her açılışta kayıtlardan hesaplanır; böylece kilitli aylarda da görünür.
  Değişmez: her kanalın tür toplamları, aynı ayın aylık raporundaki o kanalın gider toplamına (cari + sabit + kart) eşittir.
  Kilitli ayda dondurulmuş rakamla eşleşmezse yanıt bir uyarı taşır, rakamlar uydurulmaz.
- **Brüt kart satışı**: ayın banka belgelerinin saklanan okunmuş satırlarından (`EkstreBelgeEntity.SatirlarJson`) giriş
  yönlü kart işlemi satırları ("Kart İşlemleri ... İşlemi", komisyon/BSMV/iade değil) toplanır. Aynı dönemi kapsayan
  belgeler iki kez sayılmaz (uygulamada verilen karar: anahtar tarih + tutar + kaynak satır metni, Excel'in "satır N:" öneki
  atılarak; bir belgedeki aynı anahtarlı satırlar tekrar sayısıyla, belgeler arasında en büyük sayı alınır). Bilinen sınır:
  aynı dönemin bir PDF'i ile bir Excel'i birbirine karşı tekilleştirilmez. Yalnız
  bilgi içindir, gelir sayılmaz (gelir haftalık kanal gelirinden gelir). Web POS ve mağaza POS ayrı ayrı da verilir
  (üye işyeri numarası kuralıyla). POS komisyonu da aynı ayrımla bölünür: kaydın bağlı olduğu ekstre satırının üye işyeri
  numarasından; ekstreye bağlı olmayan (elle girilmiş) POS komisyonu yalnız toplamda sayılır (benim kararım). Yanıt:
  toplam, web ve mağaza için ayrı `{ brutKartSatisi, posKomisyonu, oran }`.
- **Yapay zekâ**: yanıt şemasındaki kategori alanı tür kodlarının listesi (enum) olur, yönergeye liste ve kısa tarifler
  eklenir, sunucu listede olmayanı boş sayar. Hafıza örneklerine tür eklenir.
- Dışa aktarma (CSV, xlsx, HTML) bir "Gider türü" sütunu alır.
- Uç envanteri altın dosyası yeni uçlar için yeniden üretilir; rapor altın dosyası değişirse bilinçli güncellenir.
- `IstemciSurumKapisi` alt sınırı yükseltilmez (eski istemci kuralı yeterli). Yayın kararı yine sahibinde.

### Masaüstü / iOS (Kasa.App.Core + Kasa.App)

- İşlem formu: "Gider türü" seçimi (listedeki seçilebilir türler + "Belirlenmemiş"). Kaynaktan türü gelen kayıtta salt okunur.
- İşlemler listesi: tür görünür; türe göre süzme ("bu ay POS komisyonları").
- Kayıtlı kayıtta "Türünü değiştir" eylemi (tam düzenlemesi kapalı kayıtlarda da).
- Ekstre satırı düzenleyicisi: gider satırında tür seçimi; öneriden geldiyse kaynağı kısa yazar (kural / hafıza /
  yapay zekâ / ekstre).
- Kural formu: "Gider türü" seçimi (yalnız gider kuralında).
- Aylık sayfa: "Gider türleri" bölümü — türler satırda, kanallar sütunda, POS komisyonu satırında oran.

### Telefona uyumlu web arayüzü (Kasa.Api/wwwroot)

Masaüstüyle aynı: gider penceresinde tür, işlemler listesinde tür ve süzme, türünü değiştir, ekstre satırında ve kural
formunda tür, aylık raporda tür bölümü. İzleyici (ortaklar) aylık tür bölümünü ve listeyi görür, değiştiremez.

Telefonlar ayrı telefon arayüzüne (`wwwroot/m/`) yönlendirilir (uygulamada eklendi): aylık ekranda salt okunur tür bölümü
ve POS komisyonu metni, işlem listesinde ve ayrıntısında tür adı, hızlı gider formunda tür seçimi. Süzgeç ve türünü
değiştir telefonda yok (masaüstü ve web'de).

## Kabul

- Uydurma bir banka ekstresinde (kart satışı, üye işyeri ücreti, BSMV, kredi komisyonu, EFT ücreti satırlarıyla) kural
  tanımlanmadan bile komisyon ve BSMV satırları `PosKomisyonu` önerisiyle gelir; kaydedince aylık tür dağılımında
  POS komisyonu = komisyon + BSMV toplamı, oran = bu toplam / brüt kart satışı.
- Web POS komisyon satırı "web POS oranı" dağılımıyla kaydedilince tür dağılımında TOPTAN ve MEZAT'a aynı oranla bölünür.
- Tür eklemek/değiştirmek hiçbir kanal bakiyesini, devri, haftalık ya da aylık sonucu değiştirmez (önce/sonra karşılaştıran
  test).
- Her kanalda tür toplamı = aylık raporun gider toplamı.
- Türü olan bir işlemi eski istemci gövdesiyle (alan yok) düzenlemek türü silmez; kuralda da aynı.
- Kilitli ayda türünü değiştir reddedilir; dondurulmuş aylık rapor aynı kalır.
- İzleyici tür dağılımını okur, türünü değiştir 403.
- Masaüstü ve web aynı listeyi ve aynı adları gösterir.
