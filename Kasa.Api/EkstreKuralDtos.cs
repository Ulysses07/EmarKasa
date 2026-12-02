namespace Kasa.Api;

/// <param name="GiderTuru">Yalnız gider kuralında: eşleşen satıra önerilecek gider türü (Kasa.Core.Kodlar.GiderTurleri.Secilebilir). Alan yoksa (eski
/// istemci) kayıtlı tür korunur, boş dize türü kaldırır (<see cref="GiderTuruGirdisi"/>).</param>
public record EkstreKuralYaz(Guid IstekId, int Surum, string Ad, string Kaynak, string? Banka, string AciklamaIcerir,
    string? Yon, string IslemTuru, string DagilimTuru, IReadOnlyList<int> KanalIds, bool Aktif = true, string? GiderTuru = null);
public record EkstreKuralDto(int Id, int Surum, string Ad, string Kaynak, string? Banka, string AciklamaIcerir,
    string? Yon, string IslemTuru, string DagilimTuru, IReadOnlyList<int> KanalIds, bool Aktif, string? GiderTuru = null);
/// <summary>Durum: Oneri, Yok, Celiski, Kontrol, Kayitli, YokSayildi (kişisel kural) ya da EkstreHafizaDurumlari (işlem hafızası; o zaman
/// <paramref name="Hafiza"/> doludur) ya da ErpOneriDurumlari (ERP12 satırı; olası karşılıklar <paramref name="Adaylar"/>, kesinse ilki) ya da
/// YapayZekaDurumlari (<paramref name="YapayZeka"/> doludur; IslemTuru 'Atla' kasa hareketi olmayabileceğini söyler). Hiçbir durum mali
/// kayıt üretmez. Hafızada IslemTuru 'Atla' satırın daha önce yok sayıldığını söyler. <paramref name="GiderTuru"/>: banka belgesinin gider olabilecek
/// (girişi olmayan, önerisi başka işlem türü olmayan) bekleyen satırına önerilen gider türü; <paramref name="GiderTuruKaynagi"/> dayanağı
/// (Kasa.Core.Kodlar.GiderTuruKaynaklari: kural, hafıza, yapay zekâ, açıklama kalıbı; öncelik bu sırayla). Tür yoksa ikisi de null.</summary>
public record EkstreKuralOnerisi(int SatirNo, string Durum, IReadOnlyList<string> KuralAdlari, string? IslemTuru,
    string? DagilimTuru, IReadOnlyList<int> KanalIds, string Aciklama, EkstreHafizaOnerisi? Hafiza = null, IReadOnlyList<EkstreEslesmeAdayiDto>? Adaylar = null,
    EkstreYapayZekaOnerisi? YapayZeka = null, string? GiderTuru = null, string? GiderTuruKaynagi = null);
/// <summary>Yapay zekâ önerisinin güveni, kategorisi ve düzenlenmiş açıklaması (yoksa null). <paramref name="Kategori"/> seçilebilir gider türü kodudur
/// (Kasa.Core.Kodlar.GiderTurleri.Secilebilir) ya da boştur.</summary>
public record EkstreYapayZekaOnerisi(string Guven, string Kategori, string? Aciklama, bool Hazir = false, string? KontrolNedeni = null);
/// <summary>Hafıza önerisinin dayanağı: anahtar, son kararın art arda kaç kez aynı verildiği ve tarihi; karta ödemede kart;
/// <paramref name="Aciklama"/> yeniden kullanılabilir düzeltilmiş açıklama (yoksa null); <paramref name="GiderTuru"/> son kararın gider türü (yoksa null).
/// Son iki karar farklıysa (doldurulmayan kontrol önerisi) kart, açıklama ve tür boştur.</summary>
public record EkstreHafizaOnerisi(string Anahtar, int Adet, DateOnly SonTarih, int? KrediKartiId, string? Aciklama, string? GiderTuru = null);
/// <summary>Hafıza listesinin öğesi (GET /api/ekstre-aktar/hafiza): anahtar ve yönün son kararı; <paramref name="Adet"/> bütün kararların sayısı,
/// <paramref name="Celiskili"/> son iki karar farklı.</summary>
public record EkstreHafizaDto(string Kaynak, string Anahtar, string Yon, string IslemTuru, string DagilimTuru, IReadOnlyList<int> KanalIds,
    int? KrediKartiId, string? Aciklama, int Adet, DateOnly SonTarih, bool Celiskili);
/// <summary>POST /api/ekstre-aktar/hafiza/unut gövdesi.</summary>
public record EkstreHafizaUnutYaz(Guid IstekId, string Kaynak, string Anahtar, string Yon);
