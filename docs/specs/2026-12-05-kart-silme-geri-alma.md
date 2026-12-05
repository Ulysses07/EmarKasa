# Kalan silme ve geri alma işleri: PDF ekstreli kart ve üç işlem (2026-12-05)

Tarih: 5 Aralık 2026 · Dal: `ozellik/kart-silme-geri-alma` (taban `release/2.x` 751ffa0) · Durum: sahibi 5 Aralık 2026'da onayladı

## Neden

Sahibinin 30 Kasım 2026 kuralı: kullanıcının girdiği her kayıt silinebilir ya da geri alınabilir olmalı. O gün kuzen yanlış girdiği krediyi
silemedi; kredi, kart, alış, aylık gider şablonu ve kanal geliri silme 2.7.0 ile canlıya çıktı (#81–#86). Geride, bugün hiçbir ekrandan
silinemeyen ya da geri alınamayan kayıtlar kaldı.

5 Aralık 2026'da sahibi bunların silinebilmesini ve geri alınabilmesini istedi. Mali onay kutularına dokunulmayacak.

1 Aralık 2026'da canlı veritabanı sıfırlandı. O günden beri uygulama yeni kartı ve krediyi hep takipli kuruyor; eski tür kart ve kredi
ekleme uçları 409 dönüyor (`KrediKartiEndpoints.cs:46`, `KrediEndpoints.cs:16`). Bu yüzden şu üç durum canlıda artık oluşamaz ve
sahibinin kararıyla (5 Aralık, "beşini yap") kapsam dışıdır:

- takipsiz eski kart,
- eski sürümden kalma kart ödemesi (`KartOdemeler`),
- kartı ya da krediyi takibe geçirmeyi geri alma.

Sahibi o gün beş durumu seçti. Tasarım denetiminde beşinciye de aynısının uyduğu görüldü: açılış tarihinden önceye girilmiş kart gideri
yalnız takibe geçirilmiş eski kartta bulunabilir. Yeni kartta sunucu 2.3.0'dan beri bunu her giriş yolunda reddediyor
(`KayitGirdileri.cs` ~60-61, `AlisEndpoints.cs` ~234-235, `EkstreAktarmaEndpoints.cs` ~440); kartın açılış tarihi sonradan
değiştirilemiyor. Bu durum da kapsam dışıdır.

Kapsamdaki dört durum:

1. PDF ekstre geçmişi olan kart,
2. kasa kontrolü kaydı,
3. alıcı hesabı,
4. kredi erken kapama.

## Hedefler

- Dört durumun her biri masaüstü uygulamasından silinebilsin ya da geri alınabilsin.
- Bugünkü silme kuralı aynen uygulansın (aşağıda "Ortak kural").
- Silinmiş bir kaydın eski isteği yeniden gelince sunucu 500 vermesin.

## Hedef dışı

- Yukarıdaki eski kayıt durumları (takibe geçirilmiş kartın başlangıç öncesi gideri dahil).
- Web ve iPhone istemcileri. Web'de bugün kart silme de yok; bu iş önceki silme işleri gibi yalnız masaüstüne gelir. Sunucu uçları
  istemciden bağımsızdır.
- Genel bir "son işlemi geri al" düğmesi.
- Mali onay kutuları.

## Başarısızlık sayılacaklar

- Silme ya da geri alma sonrasında kasa, haftalık rapor ya da kart borcu rakamının tasarımın söylemediği bir biçimde değişmesi.
- Kapalı bir ayın rakamlarının değişmesi.
- Yarım kalan silme (bir kısmı silinmiş, bir kısmı kalmış kayıt).
- Gerekçesiz ya da denetim izi bırakmayan silme.
- Bir alışı kimin girdiği bilgisinin sessizce kaybolması.
- Silinmiş bir alıcının eski bir yedek geri yüklenince kendiliğinden yeniden açılması.

## Ortak kural

Önceki silme uçlarının kuralı (örnek: `KrediSil`, `Kasa.Api/FinansTakipEndpoints.cs` ~423-449):

- gerekçe zorunlu (1-2000 karakter), `db.Denetle(gerekçe, istekKimliği)`,
- sürüm denetimi (409),
- istek kimliği tekrarı (`FinansHesaplari.Tekrar`),
- ay kilidi `SaveChanges` kancasında; kapalı aya dokunan silme reddedilir,
- kayda bağlı ama kendi ekranından ayrıca silinebilen ya da iptal edilebilen etkin kayıt varsa zincirleme silinmez; uç, kullanıcının önce
  neyi kaldıracağını listeler,
- masaüstünde kırmızı `TakipUi.Tehlikeli` düğme ve tek `DisplayPromptAsync` uyarısıyla gerekçe. Kayıt pencere açılmadan yakalanır; seçim
  değişirse silinmez.
- Uç envanteri altın dosyası `KASA_UC_ENVANTERI_YAZ=1` ile yenilenir.

## Yaklaşımlar

1. **Var olan uçlara ve silme kuralına eklemek (seçilen).** Her durum kendi ucunda, bugünkü kuralla. Önceki altı silme işiyle aynı
   biçimdedir ve testleri, arayüzü, denetim izi hazırdır.
2. **Denetim izinden genel "geri al".** Denetim izi her değişikliği tutuyor, ama iş kurallarını ve türetilmiş kayıtları yeniden kurmak için
   tasarlanmadı. Kart ve kredi kayıtları türetilmiş satırlar üretiyor; genel geri alma bunları tutarsız bırakır. Elendi.
3. **Silmek yerine gizlemek.** Sahibi silme istedi; kod tabanı da gerçek silme ve denetim izi kullanıyor. Elendi.

Durumlara özgü seçimler:

- **PDF ekstreler:** Kartla birlikte silinmeleri seçildi. Örnek, alış silinince belgelerinin de silinmesi (#84, sahibin kararı).
  Ekstreleri kartsız bırakmak eşleşmesiz, sahipsiz satırlar bırakırdı.
- **Alışı olan alıcı:** Önce alışların silinmesi ya da hesabın pasif bırakılması istenir. Alışları "Editör"e devretmek, kimin girdiği
  bilgisini kaybettirirdi.
- **Tarihi geçmiş erken kapama:** Sahibi A'yı seçti (5 Aralık): geri alınabilir. Geçmiş kasa değişir, kapalı ay yine korunur.

## 1. PDF ekstre geçmişi olan kart

**Bugün:** `KartSilmeEngeli` (`FinansTakipEndpoints.cs` ~512-519), karta PDF İçe Aktarma'dan belge ya da satır bağlıysa silmeyi
reddediyor. PDF ekstre belgesini ya da satırını silen bir kod yok.

**Yeni kural:** Bu engel kalkar. Diğer engeller ve "önce şunları kaldırın" listesi kalır: ödemeler, alış ödemeleri, giderler, devir ve
kart hareketleri. Tek değişiklik: ekstreden gelmiş etkin bir kart harcaması ya da ödemesi Harcamalar ve Ödemeler sekmelerinden iptal
edilemez (`EkstreKaynakKurallari.cs` ~22-25). Bunlar için liste "PDF İçe Aktarma bölümünden gerekçeyle iptal edin" der. Bugün bu yanlış
yönlendirme görünmüyor, çünkü PDF engeli önce çalışıyor. Engel kalmayınca, kartla birlikte aynı işlemde şunlar da yapılır:

- **Kartın kendi ekstreleri:** `EkstreBelgeler.KartId == kart` olan belgeler ve bu belgelerin bütün `EkstreKayitlar` ve
  `EkstreYokSayilan` satırları silinir. Bu belgelerin her satırı kartın kendisinindir (`EkstreAktarmaEndpoints.cs` ~620, ~640-647).
- **Yapay zekâ kayıtları:**
  - Bu belgelerin `YapayZekaCagri` satırları silinmez; `BelgeId` boşaltılır. Bu satırlar aylık harcama sınırının kaydıdır
    (`YapayZekaServisi.cs` ~34, ~40); silinseler ayın harcaması düşük görünürdü.
  - `YapayZekaOneri` satırları silinir. `BelgeId` zorunlu; doğruluk ölçümü bu belgenin satırlarını kaybeder ve bu kabul edilir.
- **Başka belgelerdeki bu karta yabancı anahtarla bağlı satırlar:**
  - Banka ekstresi kartın değildir ve silinmez.
  - İçindeki bir satır `KrediKartiId`, `KartHarcamaId` ya da `KartOdemeId` ile bu karta bağlı olabilir. Böyle satırlar, bağlı ödeme ya
    da harcama önce iptal edildiği için silme anında iptal edilmiş olur. Kart silinirken bu bağlar boşaltılır; satır iptal edilmiş olarak
    görünmeye devam eder.
  - Hâlâ etkin bir böyle satır varsa, "önce şunları kaldırın" listesine "PDF İçe Aktarma bölümünden iptal edin" olarak girer.
- **Yalnız eşleşmeyle (`EslesmeTuru`/`EslesmeId`) bağlı satırlar:** Bu satırlar yabancı anahtar değildir, ERP satırları dahil. Kartın
  harcamasına, taksitine ya da ödemesine eşleşmiş olabilirler. Dokunulmaz.
  - Ekran, bugün İşlemler'den silinmiş bir gidere eşleşmiş satırda olduğu gibi "kayıt yok" durumunu gösterir
    (`EkstreAktarmaEndpoints.cs` ~810-838).
  - Bugünkü engelin bu eşleşmeleri saymasının nedeni ekstre geçmişini korumaktı; o neden kalktı.
- Ekstre satırlarına dokunulabilmesi için silme işlemi `db.EkstreDegisikligi = true` kurar; `EkstreKaynakKurallari.Dogrula` aksi halde
  reddeder.
- **Ay kilidi:** Ekstre satırı kilidi satır tarihine göredir (`AyKilidiKurallari.cs` ~118). Silinecek ya da değişecek bir satır kapalı
  bir aydaysa kart silinmez. Kullanıcıya anlaşılır bir ileti gösterilir: hangi ay kapalı ve neden silinemiyor.
- **PDF dosyaları:** Doğrudan silinmez. Hiçbir satırın göstermediği dosyalar sunucunun yedek bakımında kendiliğinden temizlenir
  (`YedekServisi.DepoBakimi` → `BelgeDeposu.Temizle`, 24 saatten eski başvurusuz dosyalar). Alış silmesi de böyle çalışıyor.
- **Öğrenilmiş öneriler:** `EkstreHafizaServisi` bu satırlardan öğrendiği önerileri kaybeder; kabul edilir.

**Arayüz:** `KartTakipPage.cs` ~256-269'daki silme uyarısına "PDF İçe Aktarma'daki ekstreleri ve satırları da silinecek" eklenir.

**Belge:** `docs/specs/2026-11-30-kredi-karti-silme.md`'deki "belge silme yolu yoktur" notu bu belgeye bağlanarak güncellenir.

## 2. Kasa kontrolü kaydını silme

**Bugün:** `KasaKontrolEndpoints.cs` kaydı oluşturuyor, listeliyor ve açıklamasını değiştiriyor; silme yok. Kayıt o anki sayımın bir
görüntüsüdür (`Data/KasaKontrolEntities.cs` ~23-47, `Surum` var). Hiçbir rakam bu satırlardan hesaplanmaz. Haftalık rapor ve bakiyeler
kasa dökümünden yeniden hesaplanır. Kayıt ay kilidi kapsamında değildir.

**Yeni:** `DELETE /api/kasa-kontrol/{id}`. Gövdede sürüm, istek kimliği ve gerekçe; ortak kural uygulanır.

- Silme hiçbir rakamı değiştirmez.
- Tek yan etki: Silinen kayıt veritabanındaki tek mali kayıtsa takip başlangıcı yeniden değiştirilebilir hale gelir
  (`FinansHesaplari.IlkMaliKayitTuru`, `AyarEndpoints.cs` ~44). Bu kabul edilir.
- Yeni istek türü (ör. "KasaKontrolSil"), `/sonrasi` listesinin dışında tutulan türlere eklenir (`KasaKontrolEndpoints.cs` ~145).
- Kapalı ayda da silinebilir; kayıt ay kilidi kapsamında değildir ve hiçbir rakamı taşımaz. (Kurucunun değil, bu belgenin kararı.)
- Oluşturma isteğinin tekrarı (~74-76) ve açıklama isteğinin tekrarı (~114), kayıt silinmişse 500 yerine 409 "Bu kasa kontrolü
  silinmiş." döner.

**Arayüz:** `KasaKontrolPage.cs` ~36-47, "Karşılaştırma geçmişi" satırında (editör) kırmızı "Sil" düğmesi, uyarı ve gerekçe.

## 3. Alıcı hesabını silme

**Bugün:**

- `AliciEndpoints.cs` hesap ekliyor, listeliyor ve düzenliyor; silme yok.
- Hesap pasifleştirilebiliyor (`Aktif = false`): oturum damgası değişir ve giriş reddedilir.
- Güvenlik günlüğüne (`guvenlik-gunlugu.jsonl`) zorunlu olarak `AliciOlusturuldu` ve `AliciGuncellendi` yazılıyor (~35, ~59-60).
- Yedekten geri yüklemede `GeriYuklemeIsleyici.AlicilariSikilastir` (~283-320), yedekten sonraki alıcı olaylarını uygulayıp ilgili
  hesapları kilitliyor.

**Yeni:** `DELETE /api/alicilar/{id}`, gövdede gerekçe; ortak kural uygulanır.

- **Alışı olan alıcı:** Alıcının alışı varsa (`Alislar.AliciId`, FK Restrict) şu iletiyle 409 döner: "Bu alıcının {n} alışı var; önce
  alışları Alışlar ekranından silin ya da hesabı pasif bırakın." Alışlar başka kimseye devredilmez.
- **Güvenlik günlüğü:** Silme, aynı kilit ve işlem içinde zorunlu `AliciSilindi` olayı yazar. Ayrıntıda kullanıcı adı ve hesabın son
  aktiflik durumu bulunur.
- **Geri yükleme:** `AlicilariSikilastir`, yedekten sonraki `AliciSilindi` olayını uygular. Yedekte bulunan o alıcı (kimlik ve ad
  eşleşmesiyle) pasif ve şifresi kilitli (`AliciSifreKilidi`) kalır; geri yükleme raporuna bir satır yazılır. Hesap geri yüklemede
  silinmez, çünkü yedekte o alıcının alışları olabilir. Editör isterse hesabı bilerek, yeni bir şifreyle yeniden açabilir; kalıcı bir
  "silindi" işareti tutulmaz.
- **Oturum:** Silinen alıcının açık oturumu bir sonraki istekte reddedilir. Bulunamayan alıcı için damga üretimi ve denetimi bunu
  sağlamalıdır; kurucu doğrular (`OturumDamgasi.cs` ~21, `Program.cs` ~77-78).
- **Başka kayıtlardaki bağlar:** `Belge.YukleyenId`/`SilenId` ve denetim izindeki aktör kimliği yabancı anahtar değildir; ad bulunamayınca
  bugün de "Alıcı" gösteriliyor. Bunlar kabul edilir.
- **Sürüm ve tekrar:** Alıcı kaydında silme için bir sürüm alanı yoksa kurucu en yakın eşdeğeri seçer. İstek tekrarı ortak kurala uyar;
  silme isteğinin tekrarı aynı yanıtı alır. Silinmiş alıcıya gelen düzenleme bugünkü gibi 404 alır.

**Arayüz:** `AlislarPage.xaml` ~406-430 ve `AlislarViewModel.cs` ~752-773'teki alıcı bölümüne kırmızı "Sil" düğmesi, uyarı ve gerekçe.

## 4. Kredi erken kapamayı geri alma

**Bugün:**

- `POST /api/takip/krediler/{id}/erken-kapat` (`FinansTakipEndpoints.cs` ~383-397, `Change(…, "KrediKapat")`), tarihi kapama
  tarihinden sonra gelen ve iptal edilmemiş bütün taksitleri iptal eder. Ardından `No = max+1`, `Not = "Erken kapama: " + açıklama`
  olan bir kapama taksiti ekler.
- Hangi taksitlerin iptal edildiği saklanmıyor. Taksit, gelecekteki satırlar için `PUT …/taksitler/{id}` ile de iptal edilebildiğinden
  satırlardan ayırt edilemiyor.
- İptal edilmemiş her taksit, kendi tarihinde kasaya işlenir (`HesapServisi.cs` ~417-447).

**Yeni:** `POST /api/takip/krediler/{id}/erken-kapama-geri-al`. `Change` üzerinden, sürüm, istek kimliği ve gerekçeyle; ortak kural
uygulanır.

- **Hangi kapama:** Kredinin etkin kapaması geri alınır, yani iptal edilmemiş, notu "Erken kapama: " ile başlayan ve `No`'su en büyük
  taksit. Yoksa 409: "Bu kredinin geri alınacak erken kapaması yok."
- **Kapamanın iptal ettikleri:**
  - Bundan sonra her erken kapama, iptal ettiği taksitlerin kimliklerini saklar. Yeri kurucunun seçimidir: `FinansIstekler` satırı ya da
    yeni bir alan.
  - Bu sürümden önce yapılmış kapamalarda liste denetim izinden bulunur: kapama isteğinin istek kimliğini taşıyan `Iptal`
    false→true olayları.
  - Liste bulunamazsa 409: "Bu kapamanın iptal ettiği taksitler bulunamadı; taksitleri tek tek düzeltin."
- **Geri alma:** Kapama taksiti silinir; kapamanın iptal ettiği taksitlerin iptali kaldırılır.
- **Üst üste kapama:** İkinci kapama birincinin kapama taksitini de iptal eder. Bu yüzden ikincisi geri alınınca birinci kapama yeniden
  etkin olur; o da sonra geri alınabilir.
- **Kasa etkisi (sahibinin kararı A):** Geri alma her zaman yapılabilir.
  - Kapama tarihi geçtiyse o günkü kapama ödemesi kasadan kalkar.
  - Geri gelen taksitlerden tarihi geçenler kendi günlerinde kasaya yeniden işlenir.
  - Geçmiş kasa rakamları değişir. Kapalı aya dokunan geri alma ay kilidiyle reddedilir (`AyKilidiKurallari.cs` ~108-109).
- **Bildirimler ve "Ödenecekler":** Bu ikisi türetilmiş görünümlerdir (`KrediOlaylari`, `HaftaAyrintisiServisi.Odenecekler`).
  Geri gelen taksitler bunlarda yeniden görünmelidir; kurucu doğrular.

**Arayüz:**

- `KrediTakipPage.cs` ~112-117'deki "Erken kapat" düğmesinin yanında, etkin kapama varken "Erken kapamayı geri al" düğmesi bulunur.
- Uyarı metni: "Kapama taksiti silinir ve iptal edilen {n} taksit geri gelir. Tarihi geçmiş olanlar kendi günlerinde kasaya işlenir." Ardından
  gerekçe istenir.

## 5. Silinmiş kaydın eski isteği yeniden gelince 500

`Change` tekrarı (`FinansTakipEndpoints.cs` ~684), varlık denetiminden (~688) önce `Kart(db, key)`/`Kredi(db, key)` çağırıyor; bunlar
`.Single` ile okuyor (`FinansTakipServisi.cs` ~760, ~902). Kart ya da kredi silinmişse bu `TakipHatasi` olmayan bir istisna fırlatır ve 500
döner. Bütün `Change` türleri bundan etkilenir.

**Yeni:** Tekrar geri çağrısı kaydı bulamazsa 409 "Bu kayıt silinmiş." döner (`AliciEndpoints.cs` ~209-211 deseni). Kasa kontrolündeki
iki tekrar (bölüm 2) de aynı biçimde düzeltilir.

## PR bölümü

Tek dal (`ozellik/kart-silme-geri-alma`) ve tek PR; dört parça sırayla, her biri kendi testleri ve commit'leriyle:

1. Kart silme (bölüm 1) ve 500 hatası (bölüm 5, kart ve kredi kısmı).
2. Kasa kontrolü silme (bölüm 2, kendi tekrar düzeltmeleriyle).
3. Alıcı silme (bölüm 3).
4. Erken kapamayı geri alma (bölüm 4).

Tek PR'ın nedeni: 1 ve 4 `FinansTakipEndpoints.cs`'i paylaşıyor ve hepsi uç envanteri altın dosyasında çakışıyor; ayrı PR'lar her
birleştirmede bu dosyanın yeniden üretilmesini gerektirirdi. (Önce dört PR düşünülmüştü; plan yazılırken bu karar verildi.)

## Kurucuya kalanlar

- Sınıf, uç ve DTO adları; kapama listesinin saklanacağı yer.
- Bu belgede verilmeyen iletilerin tam metni (sahibin üslubunda, kısa ve Türkçe).
- Ay kilidi reddinde iletinin önceden denetlenip denetlenmeyeceği.
- Test düzeni. Her bölüm için en az: kuralın kendisi, ay kilidi, sürüm 409, istek tekrarı, rakamların değişmediğinin (ya da bölüm 4'te
  tasarımdaki gibi değiştiğinin) gösterilmesi ve masaüstü görünüm modeli testleri.
