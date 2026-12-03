namespace Kasa.ApiClient;

// Haftanın ayrıntısı (GET api/rapor/hafta; docs/specs/2026-12-03-haftanin-ayrintisi.md "API"). Sunucudaki Kasa.Api/HaftaAyrintisiDtos.cs ile
// aynı alanlar ve sıra (DtoEslesmeTests denetler). Tutarlar ödeme yönündedir: gider artı, iade ve eksi gider eksi.

/// <summary>Bir kalemin ya da toplamın bir kanal sütunu.</summary>
public record HaftaKanalTutari(string Kanal, decimal Tutar);

/// <summary>Ödenen ya da ödenecek kalem. <paramref name="Kanallar"/> yanıtın kanal sırasıyla (sıfırlar dahil); <paramref name="KanalDisi"/>
/// kanal devrine girmeyen kısım; <paramref name="Toplam"/> = kanal tutarları + kanal dışı. <paramref name="Tarih"/>: ödenende kasadan çıktığı
/// gün, ödenecekte vade. <paramref name="Kaynak"/>: ödenende döküm türü, ödenecekte ödenecek türü. <paramref name="Gecikmis"/> ve
/// <paramref name="Not"/> yalnız ödenecek kalemde dolar.</summary>
public record HaftaKalemiDto(DateOnly Tarih, string Aciklama, string Kaynak, string? GiderTuru, bool Otomatik, bool Gecikmis, string? Not,
    IReadOnlyList<HaftaKanalTutari> Kanallar, decimal KanalDisi, decimal Toplam);

/// <summary>Haftanın kanal özeti (haftalık rapordaki dönem satırı, bugünle sınırlı).</summary>
public record HaftaOzetiDto(IReadOnlyList<KanalHaftalikDto> Kanallar, decimal ToplamGelen, decimal ToplamGiden, decimal KasaSonucu, decimal KasaDevir);

/// <summary>Ödenen ve ödenecek kalemlerin kanal sütunu toplamları ve kanal dışı toplamları.</summary>
public record HaftaToplamlariDto(IReadOnlyList<HaftaKanalTutari> Odenen, decimal OdenenKanalDisi, IReadOnlyList<HaftaKanalTutari> Odenecek, decimal OdenecekKanalDisi);

/// <summary>İçinde bulunulan haftanın tahmini sonu.</summary>
public record HaftaTahminiDto(IReadOnlyList<HaftaKanalTutari> Kanallar, decimal KanalDisi, decimal GenelKasa);

/// <summary>GET api/rapor/hafta yanıtı. <paramref name="Durum"/>: Gecmis, BuHafta ya da Gelecek. <paramref name="Ozet"/> gelecek haftada,
/// <paramref name="Tahmin"/> yalnız içinde bulunulan haftada dolar. <paramref name="Uyari"/>: ödeneceklerin bir kaynağı okunamadıysa
/// ödeneceklerin eksik olabileceğini söyleyen uyarı; yoksa null.</summary>
public record HaftaAyrintisiDto(DateOnly Baslangic, DateOnly Bitis, string Durum, IReadOnlyList<string> Kanallar, HaftaOzetiDto? Ozet,
    IReadOnlyList<HaftaKalemiDto> Odenenler, IReadOnlyList<HaftaKalemiDto> Odenecekler, HaftaToplamlariDto Toplamlar, HaftaTahminiDto? Tahmin,
    string? Uyari = null);
