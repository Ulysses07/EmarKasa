using Kasa.Core;

namespace Kasa.Api;

// Haftanın ayrıntısı (GET /api/rapor/hafta; docs/specs/2026-12-03-haftanin-ayrintisi.md "API"). Tutarlar ödeme yönündedir: gider artı,
// iade ve eksi gider eksi.

/// <summary>Bir kalemin ya da toplamın bir kanal sütunu.</summary>
public record HaftaKanalTutari(string Kanal, decimal Tutar);

/// <summary>Ödenen ya da ödenecek kalem. <paramref name="Kanallar"/>: yanıtın kanalları, yanıtın sırasıyla (sıfırlar dahil);
/// <paramref name="KanalDisi"/>: kanal devrine girmeyen kısım (Ortak, yalnız genel kasa, dağılım bekleyen, sabit gider, eski kartın ay sonu
/// düşümü, payı bilinmeyen ödenecek); <paramref name="Toplam"/> = kanal tutarları + kanal dışı. <paramref name="Tarih"/>: ödenende kasadan
/// çıktığı gün, ödenecekte vade. <paramref name="Kaynak"/>: ödenende döküm türü (<see cref="Kasa.Core.Kodlar.KasaHareketTurleri"/>), ödenecekte
/// <see cref="Kasa.Core.Kodlar.HaftaOdenecekTurleri"/>. <paramref name="GiderTuru"/>: gider türü kodu (null: türü belirlenmemiş).
/// <paramref name="Otomatik"/>: yazma olmadan tarihinde işlenen ya da işlenecek (kredi taksidi, eski kartın ay sonu düşümü).
/// <paramref name="Gecikmis"/> (vadesi bugünden önce geçmiş) ve <paramref name="Not"/> (ör. kesilmemiş ekstre) yalnız ödenecek kalemde dolar.</summary>
public record HaftaKalemiDto(DateOnly Tarih, string Aciklama, string Kaynak, string? GiderTuru, bool Otomatik, bool Gecikmis, string? Not,
    IReadOnlyList<HaftaKanalTutari> Kanallar, decimal KanalDisi, decimal Toplam);

/// <summary>Haftanın kanal özeti: haftalık rapordaki dönemin satırı (<see cref="HaftalikOzet"/>), bugünle sınırlı yüklemeden; içinde
/// bulunulan haftada bugüne kadar. <paramref name="Kanallar"/> raporun bütün kanallarıdır.</summary>
public record HaftaOzetiDto(IReadOnlyList<KanalHaftalik> Kanallar, decimal ToplamGelen, decimal ToplamGiden, decimal KasaSonucu, decimal KasaDevir);

/// <summary>Ödenen ve ödenecek kalemlerin kanal sütunu toplamları (yanıtın kanal sırasıyla) ve kanal dışı toplamları.</summary>
public record HaftaToplamlariDto(IReadOnlyList<HaftaKanalTutari> Odenen, decimal OdenenKanalDisi, IReadOnlyList<HaftaKanalTutari> Odenecek, decimal OdenecekKanalDisi);

/// <summary>İçinde bulunulan haftanın tahmini sonu: kanal başına devirden kalan ödeneceklerin payı düşülmüş tutar, kanal dışı
/// ödenecekler toplamı ve genel kasa.</summary>
public record HaftaTahminiDto(IReadOnlyList<HaftaKanalTutari> Kanallar, decimal KanalDisi, decimal GenelKasa);

/// <summary>GET /api/rapor/hafta yanıtı. <paramref name="Baslangic"/>–<paramref name="Bitis"/>: tarihi içeren dönem (pazartesi–pazar, ay
/// sonunda kesilir, takip başlangıcında açılır). <paramref name="Durum"/>: <see cref="Kasa.Core.Kodlar.HaftaDurumlari"/>.
/// <paramref name="Kanallar"/>: raporun kanal sırasıyla aktif kanallar ve o hafta tutarı olan pasif kanallar. <paramref name="Ozet"/>
/// gelecek haftada null; <paramref name="Odenenler"/> gelecek haftada, <paramref name="Odenecekler"/> geçmiş haftada boş (sıra: gecikmişler,
/// vade, tutar büyükten). <paramref name="Tahmin"/> yalnız içinde bulunulan haftada. <paramref name="Uyari"/>: ödeneceklerin bir kaynağı
/// okunamadıysa (bozuk kart, aylık gider ya da çek kaydı) neyin okunamadığını ve ödeneceklerin eksik olabileceğini söyleyen uyarı; yoksa null.</summary>
public record HaftaAyrintisiDto(DateOnly Baslangic, DateOnly Bitis, string Durum, IReadOnlyList<string> Kanallar, HaftaOzetiDto? Ozet,
    IReadOnlyList<HaftaKalemiDto> Odenenler, IReadOnlyList<HaftaKalemiDto> Odenecekler, HaftaToplamlariDto Toplamlar, HaftaTahminiDto? Tahmin,
    string? Uyari = null);
