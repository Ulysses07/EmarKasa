namespace Kasa.ApiClient;

/// <summary>İşlemin yalnız gider türünü değiştirir (<c>PUT /api/islemler/{id}/gider-turu</c>). <paramref name="GiderTuru"/>: boş dize türü
/// temizler (yeni istemci türü her zaman açıkça gönderir); <paramref name="Surum"/> okunan işlemin sürümü, arada değiştiyse sunucu 409 verir.</summary>
public record GiderTuruYaz(string? GiderTuru, int Surum, Guid? IstekId = null);

/// <summary>POS komisyonunun ayın brüt kart satışına oranı; brüt 0 ise <paramref name="Oran"/> yoktur.</summary>
public record PosKalemiDto(decimal BrutKartSatisi, decimal PosKomisyonu, decimal? Oran);
public record PosOzetiDto(PosKalemiDto Toplam, PosKalemiDto Web, PosKalemiDto Magaza);
public record GiderTuruKanalTutari(string Kanal, decimal Tutar);
/// <summary><paramref name="Tur"/> türün kodu (türü belirlenmemişte null), <paramref name="Ad"/> görünen adı. Kanallar dondurulmuş aylık raporla sırayla
/// eşleşir; kilitli ayda yeniden adlandırılmış kanalın adı farklı olabilir, bu raporun kendi adları gösterilir.</summary>
public record GiderTuruSatiri(string? Tur, string Ad, IReadOnlyList<GiderTuruKanalTutari> Kanallar, decimal Ortak, decimal Genel, decimal DagilimBekleyen, decimal Toplam);
/// <summary>Ayın giderleri türe göre (<c>GET /api/rapor/gider-turleri</c>). <paramref name="Uyari"/>: kilitli ayda kanal toplamları dondurulmuş
/// raporla uyuşmuyorsa dolu (sunucu rakam uydurmaz), değilse null.</summary>
public record GiderTuruRaporuDto(int Yil, int Ay, IReadOnlyList<GiderTuruSatiri> Satirlar, PosOzetiDto Pos, string? Uyari);
