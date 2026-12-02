namespace Kasa.Api;

/// <summary>Ekstre yüklemede seçilebilen banka: <paramref name="Kod"/> yükleme formundaki 'banka' alanının ve belgenin Banka
/// değeri, <paramref name="Ad"/> görünen adı. GET /api/ekstre-aktar/bankalar'ın öğesi (web ve masaüstü listeyi yalnız buradan alır).</summary>
public record EkstreBankaDto(string Kod, string Ad);
public record EkstreBelgeOzetDto(int Id, int Surum, string Kaynak, string Banka, string HesapAdi, int? KartId, string DosyaAdi, DateTimeOffset Yuklendi, int SatirSayisi, int KayitSayisi, int YokSayilanSayisi = 0);
/// <summary><paramref name="YokSayilanlar"/>: kaydetmeden kapatılan satır numaraları. <paramref name="Atlananlar"/>: tutar içerdiği hâlde
/// harekete alınmayan satırlar. <paramref name="YenidenOkunabilir"/>: hiç kaydı ve yok sayılan satırı yok, saklanan PDF yeniden okunabilir.</summary>
public record EkstreBelgeDto(int Id, int Surum, string Kaynak, string Banka, string HesapAdi, int? KartId, string DosyaAdi, DateTimeOffset Yuklendi, IReadOnlyList<string> Uyarilar, IReadOnlyList<EkstreOkunanSatir> Satirlar, IReadOnlyList<EkstreKayitDto> Kayitlar,
    IReadOnlyList<int> YokSayilanlar, IReadOnlyList<EkstreAtlananSatir> Atlananlar, bool YenidenOkunabilir);
/// <summary>POST /api/ekstre-aktar/{id}/yok-say gövdesi: satırları kaydetmeden kapatır (<paramref name="YokSay"/> true) ya da geri açar.</summary>
public record EkstreYokSayYaz(Guid IstekId, int Surum, IReadOnlyList<int> SatirNolar, bool YokSay);
/// <summary>POST /api/ekstre-aktar/{id}/yeniden-oku gövdesi.</summary>
public record EkstreYenidenOkuYaz(Guid IstekId, int Surum);
/// <summary><paramref name="YonKaynagi"/>: yönün dayanağı (Kasa.Core.Kodlar.YonKaynaklari); yön belirsizse, kart harcaması varsayımıysa ya da satır bu
/// alandan önce okunduysa null. <paramref name="EkBilgi"/>: açıklamanın altında gösterilen ek metin (ERP12: işlem türü, belge no).</summary>
public record EkstreOkunanSatir(int No, int Sayfa, string KaynakSatir, DateOnly? Tarih, string Aciklama, decimal? Tutar, string Yon, string OnerilenIslem, string Sinif, string ParaBirimi, IReadOnlyList<string> Uyarilar, string? YonKaynagi = null,
    string? EkBilgi = null);
/// <summary>PDF'de tutar içerdiği hâlde harekete alınmayan satır ve nedeni.</summary>
public record EkstreAtlananSatir(int Sayfa, string Metin, string Neden);
/// <summary><paramref name="IptalAciklamasi"/> ve <paramref name="IptalZamani"/> yalnız iptal edilmiş satırda doludur; iptal anı denetim izinden
/// okunur, sürüm öncesi iptalde bilinmez (null). <paramref name="EslesmeTuru"/>/<paramref name="EslesmeId"/>: satırın bağlı olduğu mevcut
/// kayıt ('Gider', 'KartHarcama', 'KartTaksidi', 'KartOdeme'). İşlem türü 'Eslestir' olan satır yalnız bağdır; kendi kaydını üretip
/// sonradan alış ödemesine bağlanan Gider/KartHarcama satırında sahiplik (IslemId/KartHarcamaId) boşalır ve eşleşme dolar.
/// <paramref name="EslesmeDurumu"/> iptal edilmemiş eşleşmede 'Eslesti', hedef kayıt silinmiş ya da iptal edilmişse 'KayitYok'.
/// Eski sunucu bu alanları göndermez (null). <paramref name="ErpCari"/>: kayda eşleşen ERP12 satırının carisi.</summary>
public record EkstreKayitDto(int Id, int SatirNo, DateOnly Tarih, string Aciklama, decimal Tutar, string IslemTuru, string DagilimTuru, IReadOnlyList<TakipKanalPayi> Dagilimlar, int? KrediKartiId, int? IslemId, int? KartHarcamaId, int? KartOdemeId, bool Iptal, string? IptalAciklamasi = null, DateTimeOffset? IptalZamani = null,
    string? EslesmeTuru = null, int? EslesmeId = null, string? EslesmeDurumu = null, string? ErpCari = null);
/// <summary><paramref name="IslemTuru"/> 'Eslestir' ise satır <paramref name="EslesenKayitTuru"/>/<paramref name="EslesenKayitId"/> ile
/// gösterilen mevcut kayda bağlanır (DagilimTuru 'Eslesme', dağılım boş): yeni kayıt üretmez, kasa ve kart borcu değişmez.
/// Eski istemci göndermez (null). <paramref name="GiderTuru"/> yalnız gider satırında seçilir (Kasa.Core.Kodlar.GiderTurleri.Secilebilir): alan yoksa (eski
/// istemci) açıklama kalıbının varsayılanı (<see cref="GiderTuruOnerisi.Aciklamadan"/>) yazılır, boş dize türsüz kaydeder.</summary>
public record EkstreSatirYaz(int SatirNo, DateOnly Tarih, string Aciklama, decimal Tutar, string IslemTuru, string DagilimTuru, IReadOnlyList<KanalPayYaz> Dagilimlar, int? KrediKartiId = null, int? KaynakHarcamaId = null,
    string? EslesenKayitTuru = null, int? EslesenKayitId = null, string? GiderTuru = null);
/// <summary>POST /api/ekstre-aktar/{id}/eslesme-adaylari gövdesi: satırın tarih ve tutarı; ERP12 belgesinde satır numarası da (yön ve nakit oradan).</summary>
public record EkstreEslesmeAdayiSorgu(DateOnly Tarih, decimal Tutar, int? SatirNo = null);
/// <summary>Ekstre satırının eşleştirilebileceği mevcut kayıt. <paramref name="Tur"/> EkstreSatirYaz.EslesenKayitTuru değeridir ('Gider',
/// 'KartHarcama', 'KartTaksidi', 'KartOdeme'); taksitte <paramref name="Id"/> taksidin, <paramref name="HarcamaId"/> harcamanın kimliğidir.
/// <paramref name="KanalEtiketi"/> kaydın kasadan düştüğü kanal(lar) ya da "Genel kasa"/"Dağılım bekliyor"; <paramref name="EkstreKayitId"/>
/// kaydı üreten ekstre satırı; <paramref name="AlisId"/> kaydın bağlı olduğu alış.</summary>
public record EkstreEslesmeAdayiDto(string Tur, int Id, DateOnly Tarih, decimal Tutar, string Aciklama, int? KrediKartiId, string? KanalEtiketi = null, int? AlisId = null, int? EkstreKayitId = null,
    int? HarcamaId = null, int? TaksitNo = null, int? TaksitSayisi = null);
public record EkstreKaydetYaz(Guid IstekId, int Surum, IReadOnlyList<EkstreSatirYaz> Satirlar, string? OnizlemeOzeti = null, bool TekrarOnay = false);
public record EkstreSatirOnizleme(int SatirNo, DateOnly Tarih, string Aciklama, decimal Tutar, string IslemTuru, decimal KasaEtkisi, IReadOnlyList<TakipKanalPayi> Dagilimlar, IReadOnlyList<string> Uyarilar);
public record EkstreOnizlemeDto(string OnizlemeOzeti, decimal KasaEtkisi, IReadOnlyList<EkstreSatirOnizleme> Satirlar, IReadOnlyList<string> Uyarilar, bool TekrarOnayGerekli);
public record EkstreIptalYaz(Guid IstekId, string Aciklama);
public record EkstreOkumaSonucu(IReadOnlyList<EkstreOkunanSatir> Satirlar, IReadOnlyList<string> Uyarilar, IReadOnlyList<EkstreAtlananSatir> Atlananlar);
