# Haftanın ayrıntısı: ödenenler ve ödenecekler, kanal kanal

Tarih: 3 Aralık 2026. Sahibinin kararları sohbette alındı: içerik "B" (yapılanlar ve bu hafta ödenecekler), yol "1"
(Haftalık'taki haftanın ayrıntısını genişletmek).

## Neden

Ortaklar (izleyici girişi, çoğunlukla telefondan) eskiden sahibinin Excel'deki "HAFTALIK PLAN"ına bakıyordu: her hafta
için o hafta yapılan ödemeler (kime, ne kadar, MEZAT / PERAKENDE / TOPTAN payı), tarihsiz düzenli ödemeler (kira,
kredi kartları, krediler, çekler, vergi) ve en altta kanal başına gelen, haftalık giden, hafta sonucu ve devir. Sahibi bunu
uygulamada "biraz daha ayrıntılı" istiyor: ortaklar kart ve çek ödemelerini de takip edebilsin. Sahibinin seçimi: hem o hafta
yapılan ödemeler hem de o haftaya vadesi düşen, henüz ödenmemiş ödemeler görünsün; ortaklar hafta başında hangi kanalın
açık vereceğini önceden görsün.

Bugün Haftalık sayfası (masaüstü, web, telefon) yalnız kanal özetini gösterir (gelen, giden, sonuç, devir); ödemelerin
listesi ayrı sayfadadır (İşlemler) ve orada kart ödemesi, kredi taksidi ve çek ödemesi gibi takipten türeyen satırlar yoktur.

## Hedefler

- Haftalık'ta bir haftayı seçince açılan **haftanın ayrıntısı**:
  1. **Özet**: kanal özeti (gelen, giden, sonuç, devir). Geçmiş haftada haftalık rapordaki satırın aynısı; içinde
     bulunulan haftada **bugüne kadar** (bkz. "İleri tarihli kayıtlar").
  2. **Ödenenler**: o hafta kasadan çıkan her ödeme, tek satırda: tarih, açıklama, gider türü, kanal sütunlarında kanal
     payları ve "Kanal dışı" sütunu (Ortak, yalnız genel kasa, dağılım bekleyen ve kanal devrine girmeyen giderler).
  3. **Ödenecekler**: o haftaya vadesi düşen ve henüz ödenmemiş verilen çek, kredi kartı ekstre son ödemesi, kredi taksidi
     ve aylık gider; aynı sütunlarla. Bu haftanın ayrıntısında, vadesi geçmiş ama ödenmemiş olanlar da "gecikmiş" işaretiyle
     görünür.
  4. **Tahmini hafta sonu** (yalnız içinde bulunulan hafta): her kanalın şu anki devrinden kalan ödeneceklerinin kanal
     payı düşülmüş hâli; kanal dışı ödenecekler ayrıca toplam olarak.
- Gelecek haftalar da seçilebilir (bugünden en çok 8 hafta ileri); orada ödenenler boş, ödenecekler ve haftanın ödenecek
  toplamları görünür.
- Masaüstü (Windows/iOS), web ve telefon arayüzü (`wwwroot/m`) aynı kapsamda. İzleyici görür, hiçbir şeyi değiştiremez.

## Hedef olmayanlar (bu işte yok)

- Bu ekrandan ödeme yapmak, kaydı düzenlemek ya da silmek (mevcut sayfalarda kalır).
- Gelecek gelir tahmini (haftalık kanal geliri hafta içinde ya da sonunda elle girilir; tahmin yalnız girilmiş gelirle yapılır).
- Ortak giderlerin haftalık olarak kanallara bölünmesi (bugünkü kural: Ortak yalnız aylıkta bölünür; haftada "Kanal dışı").
- Bildirim, hatırlatma, Excel'e aktarma, yeni veri girişi; haftalık rapor rakamlarının değişmesi.

## Olmaması gerekenler

- Haftanın ayrıntısındaki rakamlar haftalık raporla çelişmez: bir kanalın "Ödenenler" sütun toplamı, aynı haftanın
  haftalık raporundaki o kanalın Giden'ine birebir eşittir. İkinci bir hesap kuralı yazılmaz.
- Bir kalem hem ödenen hem ödenecek sayılmaz; ödendiği anda ödeneceklerden düşer.
- Kanal payı uydurulmaz: bilinmiyorsa "Kanal dışı" sütununda görünür.
- Hiçbir tutar, devir ya da mevcut rapor değişmez; veri modeli değişmez (göç yok).

## Yaklaşımlar

1. **Haftanın ayrıntısını genişletmek (seçilen).** Haftalık listesinde/seçicisinde bir hafta seçilince ayrıntı açılır:
   telefonda mevcut "Dönem ayrıntısı" ekranı büyür; webde mevcut dönem seçicisinin altındaki kanal tablosunun altına iki
   bölüm gelir; masaüstünde haftaya dokununca ayrıntı açılır. Ortaklar zaten Haftalık'a bakıyor.
2. Ayrı "Haftalık plan" sayfası (Excel'in bir sayfası gibi): menüye sayfa ekler, aynı haftayı iki yerde gösterir.
3. Ana sayfada "Bu hafta" kartı: geçmiş yok, tek başına yetmez (ileride 1'e ek olabilir).

## Kurallar

### İleri tarihli kayıtlar (inceleyicinin sorusu; benim kararım)

Haftalık rapor bugünden sonrasına tarihlenmiş bir kayıt varsa dönemleri o tarihe kadar uzatır ve vadesi gelmemiş takipli
kredi taksitlerini de o aralıkta gidere sayar; Kasa kontrolü dökümü ise hep bugünde durur. Bu yüzden:
- Ödenenler yalnız bugüne kadar (dahil) kasadan çıkanlardır (döküm ile aynı sınır).
- Bugünden sonrasına tarihlenmiş kayıtlı giderler (elle ileri tarihli girilmiş gider) ve vadesi gelmemiş takipli kredi
  taksitleri **ödenecek** sayılır; iki kez düşülmez.
- İçinde bulunulan haftanın özeti bugüne kadarki hareketlerle hesaplanır (Kasa kontrolü dökümüyle aynı sınır). İleri
  tarihli kayıt yoksa haftalık rapordaki satırla aynıdır; varsa ekranda "bugüne kadar" notu görünür.

### Ödenenler

- Kaynak: Kasa kontrolündeki hareket dökümünün aynısı (`HesapMotoru.KasaHareketleri`, `HesapServisi.Dokum`). Haftalık
  raporun kanal Gider'i bu dökümdeki `KanalEtkisi` ile aynı kuraldan çıkar; liste buradan kurulursa toplamlar zorunlu tutar.
- Yalnız gider hareketleri (`Islem` kaynaklı, genel kasa etkisi eksi) listelenir; gelirler özetteki Gelen'de kalır.
- Aynı kaynaktan gelen kanal payları (aynı `KaynakAnahtari`) tek satırda birleşir; her kanalın payı kendi sütununda.
- "Kanal dışı" sütunu: satırın genel kasa etkisinden kanal etkileri toplamı çıkınca kalan (Ortak, yalnız genel kasa,
  dağılım bekleyen, kanal devrine girmeyen sabit gider, eski ertelemeli kart harcamasının ay sonu etkisi).
- Satırda gider türü (`GiderTuruListesi.Ad`) ve kaynak (elle girilen gider, kart ödemesi, kredi taksidi, çek ödemesi, aylık
  gider) görünür. Kredi taksidi kendiliğinden işlendiyse "otomatik" diye belirtilir.
- Sıra: tarihe göre, aynı günde tutar büyükten küçüğe (uygulayıcının kararı).

### Ödenecekler

Haftanın tarih aralığına (pazartesi–pazar, ay sonunda kesilen dönem; `DonemUretici`) vadesi düşen ve ödenmemiş kalemler:

| Kaynak | Vade | Ödenmemiş | Kanal payı |
|---|---|---|---|
| Verilen çek ve senet | `VadeTarihi` | kalanı > 0 ve durumu açık (`Portfoyde`, `KismenOdendi`) ya da karşılıksız; teminat çekleri sayılmaz (panel toplamı gibi) | çekin kanalı; kanalsız çek "Kanal dışı" (bugün Ortak sayılıyor) |
| Takipli kredi kartı | ekstrenin `SonOdemeTarihi` | ekstre kalanı > 0; tutar = ekstre kalanı. **Henüz kesilmemiş ekstre de** (sahibinin kararı: "görünsün") o anki kalanıyla, "ekstre henüz kesilmedi, tutar artabilir" notuyla | o ekstrenin taksitlerinin harcama payları (bugünkü `KalanKartBorcPaylari` ile aynı yöntem, yalnız o ekstrenin taksitleriyle); payı yoksa "Kanal dışı" |
| İleri tarihli kayıtlı gider | kaydın tarihi (bugünden sonra) | kayıt var, tarihi gelmedi | kaydın kanal payları (döküm kuralıyla; kanal devrine girmeyen kısım "Kanal dışı") |
| Takipli kredi taksidi | taksit tarihi | durumu `Bekliyor` (tarihi bugünden sonra; tarihi gelen taksit kendiliğinden işlenir ve ödenenlere düşer) | taksidin saklanan dağılımı; yoksa "Kanal dışı" |
| Aylık gider | `PlanlananTarih` | durumu `Planlandi` | şablon sürümünün dağılımı; `Genel` ise "Kanal dışı" |

- **Gecikmiş**: vadesi bugünden önce geçmiş ve ödenmemiş kalem (bu haftanın önceki bir günü de dahil). İçinde bulunulan
  haftanın ayrıntısı, vadesi bu haftadan önce olup hâlâ ödenmemiş kalemleri de "gecikmiş" işaretiyle gösterir (sahibinin "hangi kanal açık verecek" sorusu için). Sınır (benim kararım): açık ya da
  karşılıksız verilen çek ve kalanı olan kesilmiş kart ekstresi gerçek borç olduğu için ödenene kadar; aylık gider yalnız
  **kapatılmamış** aylarda (kapatılmış ayın planı zaten ödenemez). Ekstreden ya da elle ödenmiş ama plana bağlanmamış
  aylık gider gecikmiş görünür; sahibi ödemeyi plana bağlayarak kapatır. Geçmiş haftaların
  ayrıntısında ödenecekler bölümü gösterilmez (o haftanın kalemi ya ödendi ya da bugünün haftasında gecikmiş görünür).
- Eski (takipsiz) kredi ve kart kayıtları ödeneceklere girmez (vade ve ödeme bilgisi takipte yok); bilinen sınır.
- Kart ödemesinin gerçek kasa etkisi, daha önce sayılmış aktarım düzeltmesi yüzünden ekstre kalanından düşük olabilir
  (`OdemeEtkisi`); ödenecek tutarı ekstre kalanıdır, ödenince ödenenlerde gerçek etki görünür (bilinen fark).

### Tahmini hafta sonu (yalnız içinde bulunulan hafta)

- Kanal başına: o haftanın şu ana kadarki devri (özetteki Devir) − o kanalın kalan ödenecekleri (gecikmişler dahil).
- Kanal dışı ödenecekler toplam olarak ayrı satırda; genel kasa için de devir − bütün kalan ödenecekler.
- Gelir tahmini yok; ekranda "girilmiş gelirle" diye kısa not.

## Değişecek yerler

### API

- Yeni uç: `GET /api/rapor/hafta?tarih=YYYY-MM-DD` (verilen günü içeren dönem). Yetki `/api/rapor/haftalik` ile aynı
  (izleyici okur). Tarih bugünden 8 haftadan ileri ya da takip başlangıcından önceyse 400 (uygulayıcı mevcut tarih
  doğrulama iletileri biçimini izler).
- Yanıt (adlar uygulayıcının kararı, biçim bu):
  - `donem` (başlangıç, bitiş), `kanallar` (kanal adları, raporun sırası), `durum` (`Gecmis` | `BuHafta` | `Gelecek`),
  - `ozet`: haftalık rapordaki o dönemin satırı (gelecek haftada boş),
  - `odenenler`: satırlar `{ tarih, aciklama, kaynak, giderTuru, otomatik, kanallar[{kanal, tutar}], kanalDisi, toplam }`,
  - `odenecekler`: satırlar `{ tarih, aciklama, kaynak, giderTuru, gecikmis, kanallar[...], kanalDisi, toplam }`,
  - `toplamlar`: kanal başına ödenen ve ödenecek toplamları ve kanal dışı toplamlar,
  - `tahmin`: yalnız `BuHafta`'da; kanal başına tahmini hafta sonu, kanal dışı ve genel kasa,
  - `uyari` (string | null): bir ödenecek kaynağı (bozuk kart, aylık gider ya da çek kaydı) okunamadıysa yanıtın geri
    kalanı yine döner ve `uyari` "Ödenecekler eksik olabilir: …" diye neyin atlandığını söyler; tek bozuk kayıt raporu
    düşürmez. Üç istemci de ödenecekler listesinin üstünde gösterir.
  - Kalem tarihi iki listede de `tarih`tir (ödenende kasadan çıktığı gün, ödenecekte vade).
- **Değişmez (testle)**: geçmiş haftada her kanalın ödenen sütun toplamı = `/api/rapor/haftalik`'taki aynı dönemin
  Giden'i; ödenenler kanal + kanal dışı toplamı = o dönemin ToplamGiden'i. İçinde bulunulan haftada aynı eşitlik
  bugüne kadarki özetle (ileri tarihli kayıt yokken haftalık raporla da) kurulur.
- Kart ekstresinin kanal payı için yardımcı: bugünkü `KalanKartBorcPaylari` yönteminin tek ekstreye sınırlanmış hâli
  (aynı ağırlıklar, kuruş dağıtımı mevcut `AlisDagitici`/`FinansTakipServisi.Oranla` ile).
- Uç envanteri altın dosyası yenilenir. Hiçbir mevcut uç ve rapor değişmez.

### Masaüstü / iOS (Kasa.App.Core + Kasa.App)

- Ekranda içinde bulunulan haftanın özeti, ayrıntı yüklenince ayrıntının `ozet`inden (bugüne kadarki) çizilir; bu haftada
  "Bugüne kadar girilmiş gelir ve giderle." notu özetin ve tahminin altında her zaman görünür. Gelecek haftada hiçbir
  istemci özet göstermez.
- Haftalık sayfasında bir haftaya dokunmak haftanın ayrıntısını açar (yeni sayfa ya da aynı sayfada açılan bölüm;
  uygulayıcının kararı, mevcut gezinme desenine uygun). İleriye en çok 8 hafta gidilebilir ("Sonraki hafta").
- Ayrıntı: özet, Ödenenler ve Ödenecekler tabloları (kanal sütunları + Kanal dışı + Toplam), gecikmiş satırlar belirgin,
  tahmini hafta sonu (bu haftada). Boş bölüm "Bu hafta ödeme yok." / "Bu haftaya vadesi düşen ödeme yok.".
- Yükleme hatası ayrıntıda kendi iletisiyle görünür; Haftalık listesi bozulmaz.

### Web (Kasa.Api/wwwroot/app.js) ve telefon (Kasa.Api/wwwroot/m)

- Web: mevcut dönem seçicisi gelecek 8 haftayı da sunar; kanal tablosunun altına Ödenenler, Ödenecekler ve (bu haftada)
  Tahmini hafta sonu bölümleri.
- Telefon: mevcut "Dönem ayrıntısı" ekranı yeni uçtan yükler; Ödenenler ve Ödenecekler telefon düzeninde (kalem başına
  kutu, altında sıfırdan farklı kanal payları), gecikmişler işaretli; Haftalık listesinden gelecek haftalara geçiş.
- İkisinde de `replaceChildren`'a dizi ya da boş değer verilmez (gider türleri işinde yakalanan hata).

## Kabul

- Uydurma veriyle: bir haftada elle girilmiş tek kanallı ve çok kanallı gider, Ortak gider, aylık gider ödemesi, takipli
  kart ödemesi, işlenmiş kredi taksidi ve çek ödemesi → ödenenler satırları ve sütun toplamları haftalık raporla eşit.
- Aynı haftaya vadesi düşen açık verilen çek, kalanı olan kart ekstresi, bekleyen kredi taksidi ve planlanmış aylık gider →
  ödenecekler, doğru kanal paylarıyla; kalem ödenince ödeneceklerden düşer, ödenenlerde görünür.
- Vadesi geçmiş açık çek ve ödenmemiş aylık gider bugünün haftasında "gecikmiş" görünür, geçmiş haftada görünmez.
- Tahmini hafta sonu = devir − kalan ödenecekler (kanal başına).
- Gelecek hafta: ödenenler boş, ödenecekler dolu; 8 haftadan ileri 400.
- İzleyici okur; hiçbir yazma düğmesi görünmez. Masaüstü, web ve telefon aynı rakamları gösterir.
- Mevcut rapor altın dosyası (`rapor-altin.json`) değişmez.
