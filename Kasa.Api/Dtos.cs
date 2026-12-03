using Kasa.Core;

namespace Kasa.Api;

public record LoginDto(string? Kullanici, string Sifre);
/// <param name="Surum">contract-6: istemcinin gördüğü satırın sürümü (satır yoksa 0). Uyuşmazsa 409; eski istemci göndermez (null),
/// denetlenmez ve son yazan kazanır, sürüm yine artar.</param>
/// <param name="Id">İstemcinin gördüğü satırın kimliği (satır yoksa null). Verilirse yalnız o satır güncellenir: satır silinip aynı dönem ve
/// kanala yeniden girildiyse (sürüm yine 1'den başlar) eski form yeni satırın üzerine yazamaz, 409 alır. Eski istemci göndermez.</param>
public record GelenUpsertDto(DateOnly DonemStart, string Kanal, decimal TutarTl, int? Surum = null, int? Id = null, decimal? WebPosTutarTl = null);
/// <summary>Bir ayın web POS ile gelen gelir toplamı kanal başına (yalnız &gt; 0 olanlar, kanal kimliğine göre sıralı); ekstre oranının dayanağı.</summary>
public record WebPosKanalDto(int KanalId, string Kanal, decimal WebPosTutarTl);
public record WebPosAyDto(int Yil, int Ay, decimal Toplam, int GirilenDonem, int DonemSayisi, IReadOnlyList<WebPosKanalDto> Kanallar);
/// <summary>Kanal geliri silme (docs/specs/2026-11-30-kanal-geliri-silme.md): <paramref name="Surum"/> satırın sürümü, <paramref name="Aciklama"/>
/// zorunlu gerekçe (denetim kaydına yazılır). <paramref name="EskiGrup"/>: silinen satır eski yinelenen gruptaysa istemcinin gördüğü
/// grubun bütün satır kimlikleri; grup bütün olarak silinir, sunucudaki grupla birebir aynı değilse 409. Normal satırda yok sayılır.</summary>
public record GelenSilYaz(Guid IstekId, int Surum, string Aciklama, IReadOnlyList<int>? EskiGrup = null);
public record IzleyiciSifreDto(string YeniSifre);

// Yazma istekleri veritabanı kimliklerini ve ilişki nesnelerini değiştiremez.
// Surum (contract-6): düzenlemede (PUT) istemcinin okuduğu kaydın sürümü; uyuşmazsa 409. Eski istemci göndermez (null): denetlenmez,
// son yazan kazanır, sürüm yine artar. Oluşturmada (POST) yok sayılır.
public record KanalYazDto(string Ad, bool Aktif = true, int Sira = 0, decimal AcilisDevri = 0, int? Surum = null);
public record CariYazDto(string Ad, bool Aktif = true);
/// <param name="IstekId">Yalnız oluşturmada (POST) tekrar anahtarı (appcore-5); eski istemci göndermez, düzenlemede yok sayılır.</param>
/// <param name="TaksitSayisi">Yalnız oluşturmada, yeni takipteki kartla girilen kart giderinde taksit sayısı (1–60); boşsa tek taksit
/// (gap-coklu-giris-cift-sayim-mutabakat-6). Eski istemci göndermez; düzenlemede gönderilmez.</param>
/// <param name="IlkKesimTarihi">Yalnız oluşturmada, isteğe bağlı ilk taksidin ekstre kesimi (<see cref="AlisOdemeYaz.IlkKesimTarihi"/>).</param>
/// <param name="Surum">Yalnız düzenlemede (PUT) istemcinin okuduğu giderin sürümü (contract-6; bkz. <see cref="KanalYazDto"/>).</param>
/// <param name="GiderTuru">Gider türü kodu (<see cref="Kasa.Core.GiderTuruListesi.Secilebilir"/>). Alan yoksa (eski istemci) kayıtlı tür korunur,
/// yeni kayıtta kaynağın varsayılanı yazılır; boş dize türü temizler (<see cref="GiderTuruGirdisi"/>).</param>
public record IslemYazDto(DateOnly Tarih, string Cari, decimal TutarTl, string Kanal,
    GiderTipi Tip, string? Not = null, int? KrediKartiId = null, Guid? IstekId = null, int? TaksitSayisi = null, DateOnly? IlkKesimTarihi = null,
    int? Surum = null, string? GiderTuru = null);
/// <summary>İşlemin yalnız gider türünü değiştirir (<c>PUT /api/islemler/{id}/gider-turu</c>); tutar, kanal ve tarih değişmez.
/// Boş dize türü temizler.</summary>
public record GiderTuruYazDto(string? GiderTuru, int Surum, Guid? IstekId = null);
public record KrediKartiYazDto(string Ad, DateOnly KesimTarihi, DateOnly SonOdemeTarihi,
    decimal Limit, decimal Borc);
public record KrediYazDto(string Ad, decimal CekilenTutar, DateOnly CekimTarihi,
    int TaksitSayisi, decimal AylikOdeme, int OdemeGunu, string Kanal);
public record KartOdemeYazDto(int KrediKartiId, DateOnly Tarih, decimal Tutar, string? Not = null);

public record KanalBakiye(string Kanal, decimal Bakiye, int? KanalId = null);
public record PanelDto(
    decimal GuncelKasa,
    IReadOnlyList<KanalBakiye> Kanallar,
    decimal BuHaftaSonucu,
    decimal BuAySonucu,
    decimal DagilimBekleyenTutar = 0m);

/// <summary>POS komisyonunun ayın brüt kart satışına oranı (docs/specs/2026-12-02-gider-turleri.md "Brüt kart satışı"). Brüt yalnız
/// bilgidir, gelir sayılmaz. <paramref name="Oran"/> = komisyon / brüt, 4 basamak; brüt 0 ise null.</summary>
public record PosKalemiDto(decimal BrutKartSatisi, decimal PosKomisyonu, decimal? Oran);
/// <summary>Toplam, web POS ve mağaza POS ayrı ayrı (üye işyeri numarası kuralı). Ekstreye bağlı olmayan (elle girilmiş) POS komisyonu
/// yalnız <paramref name="Toplam"/>'da sayılır.</summary>
public record PosOzetiDto(PosKalemiDto Toplam, PosKalemiDto Web, PosKalemiDto Magaza);
/// <summary><c>GET /api/rapor/gider-turleri</c>: ayın giderleri türe göre (<see cref="HesapMotoru.GiderTurleriHesapla"/>) ve POS komisyonu
/// oranı. Dondurulmuş aylık raporun parçası değildir, her açılışta kayıtlardan hesaplanır. <paramref name="Uyari"/>: kilitli ayda kanal
/// toplamları dondurulmuş raporla uyuşmuyorsa dolu (rakamlar uydurulmaz), değilse null.</summary>
public record GiderTuruRaporuDto(int Yil, int Ay, IReadOnlyList<GiderTuruSatiri> Satirlar, PosOzetiDto Pos, string? Uyari);

/// <param name="YeniTakip">Kart yeni takipte (TakipKartlar); eski (takipsiz) kartta false.</param>
/// <param name="Aktif">Takipli kart yeni kullanıma açık; eski kartta true (kendi başına seçilebilirlik göstermez).
/// Yeni kredi kartı gideri yalnız YeniTakip ve Aktif karta bağlanabilir (K3).</param>
public record KrediKartiTuretilmisDto(
    int Id, string Ad, DateOnly KesimTarihi, DateOnly SonOdemeTarihi, decimal Limit,
    decimal Borc, decimal GuncelBorc, decimal AcilisBorc, decimal HarcamaToplam, decimal OdemeToplam,
    decimal EkstreBorc, bool YeniTakip = false, bool Aktif = true);
