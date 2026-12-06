// Alan kodları: API sözleşmesinde ve veritabanında taşınan sabit dizeler; sunucu (Kasa.Api), hesap motoru ve masaüstü
// görünüm modelleri (Kasa.App.Core) aynı sabiti kullanır, dize elle kopyalanmaz. Değerler sözleşme ve veritabanı değeridir:
// değiştirmek veri dönüşümü ve istemci uyumu gerektirir.
//
// Ayrı isim alanındadır: Kasa.App.Core hem Kasa.Core'a hem Kasa.ApiClient'a başvurur ve iki derlemede de GiderTipi vardır
// (Kasa.Core.GiderTipi, Kasa.ApiClient.GiderTipi). "using Kasa.Core;" ile "using Kasa.ApiClient;" birlikteyken GiderTipi'yi
// kullanan dosya CS0104 (belirsiz başvuru) verir; "using Kasa.Core.Kodlar;" yalnız bu sabitleri getirir. Buradaki tür adları
// Kasa.ApiClient ve Kasa.App.Core türleriyle çakışmaz (Kasa.Sozlesme.Tests/MimariTests).
namespace Kasa.Core.Kodlar;

/// <summary>Gerçek kanal olmayan kanal etiketleri (<see cref="Islem.Kanal"/>, rapor ve döküm satırlarının kanal alanı). Gerçek
/// kanallar kullanıcı tanımlıdır (KanalEntity); bu etiketler kanal adı olarak kullanılamaz. Kredi çekiminin iç etiketi
/// <see cref="KrediTuretici.KrediKanal"/>'dır.</summary>
public static class KanalEtiketleri
{
    /// <summary>Belirli bir kanala ait olmayan ortak gider: aylık raporda o ayın Ortak kümesine dağıtılır.</summary>
    public const string Ortak = "Ortak";
    /// <summary>Gerçek giderin kanalı henüz kesinleşmedi; ortak paya dağıtılmaz, kasadan düşer.</summary>
    public const string DagilimBekliyor = "Dağılım bekliyor";
    /// <summary>Yalnız genel kasayı etkileyen kaydın etiketi (kanal payı olmayan gider ve gelir, genel kasa dökümü).</summary>
    public const string GenelKasa = "Genel kasa";
}

/// <summary>Alış kaydının iş akışı durumu (AlisEntity.Durum, AlisDto.Durum).</summary>
public static class AlisDurumlari
{
    public const string Taslak = "Taslak";
    public const string Incelemede = "Incelemede";
    public const string Onaylandi = "Onaylandi";
}

/// <summary>Kanal dağılımının biçimi (AylikGiderRevizyonEntity.DagilimTuru, EkstreKayitEntity.DagilimTuru; AylikGiderSablonYaz,
/// EkstreSatirYaz ve karşılık gelen DTO'ların DagilimTuru alanı). Aylık gider yalnız <see cref="Genel"/>, <see cref="Esit"/> ve
/// <see cref="Ozel"/> alır; <see cref="Otomatik"/> ve <see cref="Eslesme"/> yalnız ekstre satırındadır.</summary>
public static class DagilimBicimleri
{
    /// <summary>Kanal payı yok: tutar yalnız genel kasayı etkiler.</summary>
    public const string Genel = "Genel";
    /// <summary>Tutar seçilen kanallara eşit bölünür.</summary>
    public const string Esit = "Esit";
    /// <summary>Kanal tutarları elle girilir; toplamı kaydın tutarına eşittir.</summary>
    public const string Ozel = "Ozel";
    /// <summary>Kart ödemesi ya da iadesi: dağılım kaynak borçtan (kartın kayıtlı dağılımı) okunur, elle seçilmez.</summary>
    public const string Otomatik = "Otomatik";
    /// <summary>Mevcut kayıtla eşleştirilen satır (<see cref="EkstreIslemTurleri.Eslestir"/>): dağılım eşleşen kayıttadır.</summary>
    public const string Eslesme = "Eslesme";
    /// <summary>Banka gelir/gideri satır ayının web POS tutarları oranında kanallara bölünür; paylar sunucuda hesaplanıp sabitlenir.</summary>
    public const string WebPosOrani = "WebPosOrani";
}

/// <summary>Ekstre satırının işlem türü (EkstreKayitEntity.IslemTuru, EkstreSatirYaz.IslemTuru, EkstreOkunanSatir.OnerilenIslem).
/// Banka belgesinde <see cref="Gelir"/>, <see cref="Gider"/>, <see cref="KartOdemesi"/>; kart belgesinde <see cref="KartHarcama"/>,
/// <see cref="KartIade"/>, <see cref="KartOdemesi"/>; ikisinde de <see cref="Eslestir"/>.</summary>
public static class EkstreIslemTurleri
{
    public const string Gelir = "Gelir";
    public const string Gider = "Gider";
    public const string KartHarcama = "KartHarcama";
    public const string KartIade = "KartIade";
    public const string KartOdemesi = "KartOdemesi";
    /// <summary>Satır yeni kayıt üretmez, mevcut bir kayda bağlanır (<see cref="EslesmeTurleri"/>); kasa ve kart borcu değişmez.</summary>
    public const string Eslestir = "Eslestir";
    /// <summary>Yalnız okuyucunun önerisi (OnerilenIslem): satır kaydedilmez, seçilebilir işlem türü değildir.</summary>
    public const string Atla = "Atla";
}

/// <summary>İşlem hafızasının öneri durumu (EkstreKuralOnerisi.Durum; docs/specs/2026-11-25-islem-hafizasi.md).</summary>
public static class EkstreHafizaDurumlari
{
    /// <summary>Satır hafızadan doldurulur ve toplu işaretlemeye girer (yok sayma kararında "yok say" önerisidir).</summary>
    public const string Hazir = "Hafiza";
    /// <summary>Doldurulabilenler doldurulur ama toplu işaretlemeye girmez; nedeni iletidedir.</summary>
    public const string Kontrol = "HafizaKontrol";
}

/// <summary>Yapay zekâ önerisinin durumu (EkstreKuralOnerisi.Durum; docs/specs/2026-11-25-yapay-zeka-onerileri.md).</summary>
public static class YapayZekaDurumlari
{
    /// <summary>Kural ve hafızanın tanımadığı satıra gelen öneri: satırı doldurur, toplu işaretlemeye girmez.</summary>
    public const string Oneri = "YapayZekaOnerisi";
}

/// <summary>Yapay zekâ önerisinin güveni (YapayZekaOneriEntity.Guven, EkstreYapayZekaOnerisi.Guven).</summary>
public static class YapayZekaGuvenleri
{
    public const string Yuksek = "Yuksek";
    public const string Orta = "Orta";
    public const string Dusuk = "Dusuk";
}

/// <summary>Yapay zekâ çağrısının türü (YapayZekaCagriEntity.Tur).</summary>
public static class YapayZekaCagriTurleri
{
    public const string Satir = "SatirOnerisi";
    public const string Olcum = "GecmisOlcumu";
}

/// <summary>Yapay zekâ çağrısının durumu (YapayZekaCagriEntity.Durum).</summary>
public static class YapayZekaCagriDurumlari
{
    /// <summary>Maliyeti ayrıldı, yanıt bekleniyor (sunucu bu sırada kapandıysa ayrılan maliyet harcanmış sayılır).</summary>
    public const string Basladi = "CagriBasladi";
    public const string Tamam = "CagriTamam";
    /// <summary>İstek yapılamadı ya da reddedildi: ücret doğmadı.</summary>
    public const string Hata = "CagriHata";
    /// <summary>İstek gitmiş olabilir, yanıt gelmedi: ayrılan maliyet harcanmış sayılır.</summary>
    public const string Bilinmiyor = "CagriBilinmiyor";
}

/// <summary>Okunan ekstre satırının giriş/çıkış yönünün dayanağı (EkstreOkunanSatir.YonKaynagi; yön belirsizse, varsayımsa ya da satır bu
/// alandan önce okunduysa null).</summary>
public static class YonKaynaklari
{
    /// <summary>Borç/Alacak kolonu ya da tutarın B/A eki.</summary>
    public const string Sutun = "Sutun";
    /// <summary>Tutarın artı/eksi işareti.</summary>
    public const string Isaret = "Isaret";
    /// <summary>Komşu satırla bakiye farkı satırdaki tutara kuruşu kuruşuna eşit.</summary>
    public const string Bakiye = "Bakiye";
    /// <summary>Açıklamadaki tek anlamlı sözcükler (başka kanıt yokken).</summary>
    public const string Sozcuk = "Sozcuk";
}

/// <summary>Ekstre belgesinin kaynağı (EkstreBelgeEntity.Kaynak, ekstre yükleme formunun 'kaynak' alanı, EkstreBelgeDto.Kaynak).</summary>
public static class EkstreKaynaklari
{
    /// <summary>Kredi kartı ekstresi: belge bir karta bağlıdır.</summary>
    public const string Kart = "Kart";
    /// <summary>Banka hesap hareketleri.</summary>
    public const string Banka = "Banka";
    /// <summary>ERP12'den dışa aktarılan cari hareketleri (docs/specs/2026-11-25-erp12-aktarimi.md): banka ve kartı yoktur, tek başına kasayı etkilemez.</summary>
    public const string Erp = "Erp";
}

/// <summary>ERP12 satırının öneri durumu (EkstreKuralOnerisi.Durum).</summary>
public static class ErpOneriDurumlari
{
    /// <summary>Kasadaki karşılığı kesin: eşleştirme hazır.</summary>
    public const string Eslesme = "ErpEslesme";
    /// <summary>Olası karşılıklar var, kullanıcı seçer.</summary>
    public const string Secim = "ErpSecim";
    /// <summary>Nakit ve kasada karşılığı yok: kasaya yazılsın mı sorulur.</summary>
    public const string Nakit = "ErpNakit";
    /// <summary>Karşılığı yok; ekstresi ya da çeki girilince eşleşir.</summary>
    public const string Bekle = "ErpBekle";
}

/// <summary>Cari hareketinin kasadaki durumu (ErpCariHareketDto.Durum; saklanmaz, okurken hesaplanır).</summary>
public static class ErpHareketDurumlari
{
    /// <summary>Fatura, devir ya da düzeltme: kasa hareketi değildir.</summary>
    public const string KasaDisi = "ErpKasaDisi";
    public const string Bekliyor = "ErpBekliyor";
    public const string Eslesti = "ErpEslesti";
    public const string Kaydedildi = "ErpKaydedildi";
    public const string YokSayildi = "ErpYokSayildi";
}

/// <summary>Ekstre satırının bağlandığı mevcut kaydın türü (EkstreKayitEntity.EslesmeTuru, EkstreSatirYaz.EslesenKayitTuru,
/// EkstreEslesmeAdayiDto.Tur).</summary>
public static class EslesmeTurleri
{
    /// <summary>Kartsız gider (Islem).</summary>
    public const string Gider = "Gider";
    /// <summary>Kart harcaması (TakipHarcama).</summary>
    public const string KartHarcama = "KartHarcama";
    /// <summary>Kart harcamasının taksidi (TakipKartTaksit).</summary>
    public const string KartTaksidi = "KartTaksidi";
    /// <summary>Karta ödeme (TakipKartOdeme).</summary>
    public const string KartOdeme = "KartOdeme";
    /// <summary>Banka ekstresinden kaydedilmiş gelir (EkstreKayit); yalnız ERP12 satırının hedefidir.</summary>
    public const string EkstreGelir = "EkstreGelir";
    /// <summary>Çek ya da senet kaydı (Cek); yalnız ERP12 satırının hedefidir.</summary>
    public const string CekKaydi = "CekKaydi";
    /// <summary>Alınan çekin cirosu (CekHareket): çekin kendisinden ayrı bir ödemedir.</summary>
    public const string CekCirosu = "CekCirosu";
}

/// <summary>Ekstre satırının eşleşmesinin bugünkü durumu (EkstreKayitDto.EslesmeDurumu; saklanmaz, okurken hesaplanır).</summary>
public static class EslesmeDurumlari
{
    /// <summary>Eşleşen kayıt duruyor ve iptal edilmemiş.</summary>
    public const string Eslesti = "Eslesti";
    /// <summary>Eşleşen kayıt silinmiş ya da iptal edilmiş.</summary>
    public const string KayitYok = "KayitYok";
}

/// <summary>Kredi planı taksidinin durumu (KrediPlanTaksitDto.Durum; saklanmaz, taksidin iptali ve tarihinden hesaplanır).</summary>
public static class TaksitDurumlari
{
    /// <summary>Tarihi gelmemiş taksit: tarihinde kasadan kendiliğinden düşer.</summary>
    public const string Bekliyor = "Bekliyor";
    /// <summary>Tarihi gelmiş taksit kasaya işlendi (banka ödemesi doğrulaması değildir).</summary>
    public const string KasayaIslendi = "KasayaIslendi";
    /// <summary>Plan değişikliğiyle iptal edilen taksit.</summary>
    public const string Iptal = "Iptal";
}

/// <summary>Kredi taksidinin notunda sistemin yazdığı ön ekler.</summary>
public static class KrediNotlari
{
    /// <summary>Erken kapamanın kapama taksidine yazdığı not öneki (ardından kullanıcının açıklaması gelir).</summary>
    public const string ErkenKapama = "Erken kapama: ";
}

/// <summary>Aylık gider satırının o aydaki ödeme durumu (AylikGiderSatirDto.Durum; saklanmaz, ayın ödeme kaydından hesaplanır).</summary>
public static class AylikGiderDurumlari
{
    /// <summary>Ayın ödemesi kaydedilmedi.</summary>
    public const string Planlandi = "Planlandi";
    public const string Odendi = "Odendi";
    /// <summary>Ödeme iptal edildi; satır plan satırlarından ayrı listelenir, toplamlara girmez.</summary>
    public const string Iptal = "Iptal";
}

/// <summary>Kart ve kredi takibinin kaydı: hangi takip kaydından geldiği (TakipOlayDto.Kaynak, TakipsizKayitDto.Kaynak,
/// TakipGecisDto.Kaynak, bildirim kaynak hatası ve bildirim anahtarı).</summary>
public static class TakipKaynaklari
{
    public const string Kart = "Kart";
    public const string Kredi = "Kredi";
}

/// <summary>Benzer kayıt aramasının türü: yeni kaydın hangi yoldan girildiği (BenzerAramasi.Tur, benzerlik ucunun gövdesi
/// BenzerKayitSorgu.Tur ve istemcideki BenzerlikYaz.Tur). Aranan kaynak kümesini seçer (BenzerKayitServisi.Bul); bulunan kaydın
/// türü <see cref="BenzerKayitKaynaklari"/>'dır.</summary>
public static class BenzerAramaTurleri
{
    /// <summary>Gider (kartlı ya da kartsız); banka ekstresi satırı ve eşleşme adayı da bu türle aranır.</summary>
    public const string Gider = "Gider";
    /// <summary>Aylık gider ödemesi; kartla kaydedilmez.</summary>
    public const string AylikGider = "AylikGider";
    /// <summary>Alış ödemesi (kartlı ya da kartsız); aynı alışın ödemeleri kanal süzgecinden bağımsız listelenir.</summary>
    public const string AlisOdeme = "AlisOdeme";
    /// <summary>Kart harcaması; iade eksi tutarla aranır.</summary>
    public const string KartHarcama = "KartHarcama";
    /// <summary>Karta ödeme.</summary>
    public const string KartOdeme = "KartOdeme";
}

/// <summary>Benzer kaydın kaynağı: bulunan kaydın nereden geldiği (BenzerKayitDto.Kaynak). Aramanın türü
/// <see cref="BenzerAramaTurleri"/>'dır.</summary>
public static class BenzerKayitKaynaklari
{
    /// <summary>Gider kaydı: elle, Ortak, alış ödemesi, aylık gider ödemesi ya da banka ekstresi gideri.</summary>
    public const string Islem = "Islem";
    /// <summary>Giderden türememiş kart harcaması (TakipHarcama).</summary>
    public const string KartHarcama = "KartHarcama";
    /// <summary>Takipteki kartın ödemesi (TakipKartOdeme).</summary>
    public const string KartOdeme = "KartOdeme";
    /// <summary>Kart takibinden önceki eski kart ödemesi (KartOdeme kaydı).</summary>
    public const string EskiKartOdeme = "EskiKartOdeme";
    /// <summary>Takipli kredinin taksidi (TakipKrediTaksit); kimlik taksidindir.</summary>
    public const string KrediTaksidi = "KrediTaksidi";
    /// <summary>Hesap motorunun takipsiz krediden türettiği taksit gideri; kimlik kredinindir.</summary>
    public const string EskiKrediTaksidi = "EskiKrediTaksidi";
}

/// <summary>Kasa hareketi dökümünün satır türü (KasaHareketiDto.Tur; saklanmaz, KasaDokumu.Tur satırın kaynağından hesaplar).
/// Gelir satırları <see cref="Gelir"/>, <see cref="EkstreGeliri"/>, <see cref="EkGelir"/> ve <see cref="KrediCekimi"/>; kalanlar
/// gider satırıdır. <see cref="KrediTaksidi"/> ve <see cref="KartAySonu"/> yazma olmadan, tarihi gelince kendiliğinden işler.</summary>
public static class KasaHareketTurleri
{
    /// <summary>Dönem geliri.</summary>
    public const string Gelir = "Gelir";
    /// <summary>Banka ekstresinden kaydedilen gelir.</summary>
    public const string EkstreGeliri = "EkstreGeliri";
    /// <summary>Hesap hareketinden gelen ek gelir.</summary>
    public const string EkGelir = "EkGelir";
    public const string KrediCekimi = "KrediCekimi";
    public const string Gider = "Gider";
    public const string SabitGider = "SabitGider";
    public const string AylikGider = "AylikGider";
    /// <summary>Nakit kart ödemesi.</summary>
    public const string KartOdemesi = "KartOdemesi";
    /// <summary>Önceden sayılan kart borcunun kasaya dönüşü.</summary>
    public const string KartIadesi = "KartIadesi";
    public const string KrediTaksidi = "KrediTaksidi";
    /// <summary>Eski (ertelemeli) kartın etki ayı sonundaki kasa düşümü.</summary>
    public const string KartAySonu = "KartAySonu";
    /// <summary>Çek ya da senet hareketinin türetilmiş satırı (tahsil, ödeme, ciro, kırdırma, dönüş).</summary>
    public const string Cek = "Cek";
}

/// <summary>Haftanın ayrıntısında seçilen dönemin bugüne göre durumu (HaftaAyrintisiDto.Durum; docs/specs/2026-12-03-haftanin-ayrintisi.md).</summary>
public static class HaftaDurumlari
{
    /// <summary>Dönem bugünden önce bitti: özet ve ödenenler.</summary>
    public const string Gecmis = "Gecmis";
    /// <summary>Bugünü içeren dönem: özet ve ödenenler bugüne kadar.</summary>
    public const string BuHafta = "BuHafta";
    /// <summary>Dönem bugünden sonra başlıyor: özet yok, ödenenler boş.</summary>
    public const string Gelecek = "Gelecek";
}

/// <summary>Haftanın ayrıntısında ödenecek kalemin kaynağı (HaftaKalemiDto.Kaynak, yalnız ödenecekte; docs/specs/2026-12-03-haftanin-ayrintisi.md
/// "Ödenecekler"). Ödenince aynı kalem ödenenlerde döküm türüyle (<see cref="KasaHareketTurleri"/>) görünür: aynı anlamdaki kaynak o değeri
/// kullanır; yalnız ileri tarihli kayıtlı gider ayrı değerdir (ödenince türü kaydın kendisinden gelir: gider, sabit gider ya da aylık gider).</summary>
public static class HaftaOdenecekTurleri
{
    /// <summary>Verilen çek ya da senedin ödenmemiş kalanı (vadesinde).</summary>
    public const string Cek = KasaHareketTurleri.Cek;
    /// <summary>Takipli kredi kartı ekstresinin kalanı (son ödeme gününde); ödenince kart ödemesidir.</summary>
    public const string KartEkstresi = KasaHareketTurleri.KartOdemesi;
    /// <summary>Takipli kredinin bekleyen taksidi: tarihinde kendiliğinden işlenir.</summary>
    public const string KrediTaksidi = KasaHareketTurleri.KrediTaksidi;
    /// <summary>Aylık giderin ödenmemiş (planlanmış) satırı.</summary>
    public const string AylikGider = KasaHareketTurleri.AylikGider;
    /// <summary>Bugünden sonraya tarihli kayıtlı gider: kasadan tarihinde çıkar.</summary>
    public const string IleriTarihliGider = "IleriTarihliGider";
}

/// <summary>Kart ve kredi takibi olayının türü (TakipOlayDto.Tur; bildirimin türü ve anahtarı).</summary>
public static class TakipOlayTurleri
{
    /// <summary>Kartın hesap kesim günü.</summary>
    public const string Kesim = "Kesim";
    /// <summary>Kart ekstresinin son ödeme günü.</summary>
    public const string SonOdeme = "SonOdeme";
    /// <summary>Kredi taksidinin günü (tarihinde kasadan kendiliğinden düşer).</summary>
    public const string Taksit = "Taksit";
}

/// <summary>Çek kaydının türü (CekEntity.Tur, CekYaz.Tur, CekDto.Tur). Senet çekle aynı kurallara tabidir.</summary>
public static class CekTurleri
{
    public const string Cek = "Cek";
    public const string Senet = "Senet";
}

/// <summary>Çekin yönü (CekEntity.Yon, CekYaz.Yon, CekDto.Yon; liste süzgecinin 'yon' parametresi).</summary>
public static class CekYonleri
{
    /// <summary>Müşteriden alınan: tahsil edilir, ciro edilir ya da kırdırılır.</summary>
    public const string Alinan = "Alinan";
    /// <summary>Tedarikçiye verilen: çekin kasasından ödenir.</summary>
    public const string Verilen = "Verilen";
}

/// <summary>Portföydeki alınan çekin yeri (CekEntity.Konum). Kasayı etkilemez; değişikliği hareket değildir.</summary>
public static class CekKonumlari
{
    public const string Elde = "Elde";
    public const string BankadaTahsilde = "BankadaTahsilde";
    public const string Teminatta = "Teminatta";
    public const string Icrada = "Icrada";
}

/// <summary>Çek hareketinin türü (CekHareketEntity.Tur, CekHareketYaz.Tur, CekHareketDto.Tur, CekDto.IzinliHareketler).</summary>
public static class CekHareketTurleri
{
    /// <summary>Alınan çekin tahsili (kısmi olabilir).</summary>
    public const string Tahsilat = "Tahsilat";
    /// <summary>Verilen çekin ödenmesi (kısmi olabilir).</summary>
    public const string Odeme = "Odeme";
    /// <summary>Alınan çekin başkasına ciro edilmesi (kalanın tamamı).</summary>
    public const string Ciro = "Ciro";
    /// <summary>Alınan çekin bankaya ya da faktoringe kırdırılması (iskonto).</summary>
    public const string Kirdirma = "Kirdirma";
    /// <summary>Ciro edilen ya da kırdırılan çekin karşılıksız dönmesi.</summary>
    public const string Donus = "Donus";
    public const string Karsiliksiz = "Karsiliksiz";
    /// <summary>Çekin sahibine geri verilmesi.</summary>
    public const string Iade = "Iade";
}

/// <summary>Çekin durumu (CekDto.Durum; saklanmaz, hareketlerden hesaplanır: Kasa.Core.CekKurallari.Durum).</summary>
public static class CekDurumlari
{
    public const string Portfoyde = "Portfoyde";
    public const string KismenTahsilEdildi = "KismenTahsilEdildi";
    public const string TahsilEdildi = "TahsilEdildi";
    public const string KismenOdendi = "KismenOdendi";
    public const string Odendi = "Odendi";
    public const string CiroEdildi = "CiroEdildi";
    public const string Kirdirildi = "Kirdirildi";
    public const string Karsiliksiz = "Karsiliksiz";
    public const string IadeEdildi = "IadeEdildi";
}

/// <summary>Çek listesinin durum süzgeci (GET /api/takip/cekler 'durum' parametresi, masaüstü durum çipleri).</summary>
public static class CekSuzgecleri
{
    /// <summary>Portföyde ve kısmen tahsil edilmiş ya da ödenmiş.</summary>
    public const string Portfoyde = "Portfoyde";
    public const string Karsiliksiz = "Karsiliksiz";
    /// <summary>Tahsil edildi, ödendi, ciro edildi, kırdırıldı ya da iade edildi.</summary>
    public const string Kapanan = "Kapanan";
    public const string Hepsi = "Hepsi";
}

/// <summary>Gider türü (Islem.GiderTuru, IslemEntity.GiderTuru, EkstreKayitEntity.GiderTuru, EkstreKuralEntity.GiderTuru):
/// yalnız sınıflandırmadır, hiçbir tutarı, bakiyeyi ya da sonucu değiştirmez. Kodlar veritabanı ve API değeridir; görünen adlar
/// ve listeler <see cref="Kasa.Core.GiderTuruListesi"/> içindedir (docs/specs/2026-12-02-gider-turleri.md "Tür listesi"). Türü olmayan kayıt (null) "Türü
/// belirlenmemiş" görünür.</summary>
public static class GiderTurleri
{
    public const string Tedarikci = "Tedarikci";
    public const string PosKomisyonu = "PosKomisyonu";
    public const string BankaMasrafi = "BankaMasrafi";
    public const string KrediMasrafi = "KrediMasrafi";
    public const string KiraAidat = "KiraAidat";
    public const string VergiSgk = "VergiSgk";
    public const string Maas = "Maas";
    public const string KargoNakliye = "KargoNakliye";
    public const string Fatura = "Fatura";
    public const string OrtakOdemesi = "OrtakOdemesi";
    public const string Diger = "Diger";
    /// <summary>Yalnız takipten türetilen kart ödemesi ve iadesi satırında; kullanıcı seçemez.</summary>
    public const string KartOdemesi = "KartOdemesi";
    /// <summary>Yalnız kredi taksidi satırında (takipli ve eski kredi); kullanıcı seçemez.</summary>
    public const string KrediTaksidi = "KrediTaksidi";
    /// <summary>Yalnız verilen çekin ödeme satırında; kullanıcı seçemez.</summary>
    public const string CekOdemesi = "CekOdemesi";

    /// <summary>Liste süzgecinde türü olmayan (null) kayıtlar için değer.</summary>
    public const string BelirlenmemisSuzgeci = "Belirlenmemis";

}

/// <summary>Ekstre satırına önerilen gider türünün dayanağı (EkstreKuralOnerisi.GiderTuruKaynagi; docs/specs/2026-12-02-gider-turleri.md
/// "Tür nereden gelir" 3–6, öncelik bu sırayla).</summary>
public static class GiderTuruKaynaklari
{
    /// <summary>Eşleşen ekstre kuralının gider türü.</summary>
    public const string Kural = "Kural";
    /// <summary>Aynı açıklamalı son kararın gider türü (işlem hafızası).</summary>
    public const string Hafiza = "Hafiza";
    /// <summary>Yapay zekâ önerisinin listedeki tür kodu.</summary>
    public const string YapayZeka = "YapayZeka";
    /// <summary>Bankanın satır kalıbına göre açıklamadan varsayılan.</summary>
    public const string Aciklama = "Aciklama";
}
