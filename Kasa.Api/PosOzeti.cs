using System.Globalization;
using System.Text.RegularExpressions;
using Kasa.Api.Data;
using Kasa.Api.Servisler;
using Kasa.Core.Kodlar;
using Microsoft.EntityFrameworkCore;

namespace Kasa.Api;

/// <summary>
/// Aylık tür dağılımının POS komisyonu oranı (docs/specs/2026-12-02-gider-turleri.md "Brüt kart satışı", "Bankanın satır kalıpları").
/// - Brüt kart satışı: banka belgelerinin saklanan okunmuş satırlarından (<see cref="EkstreBelgeEntity.SatirlarJson"/>) tarihi ayın içinde
///   olan, giriş yönlü, "Kart İşlemleri" ile başlayan, üye işyeri numarası taşıyan ve ücret/komisyon/BSMV/iade satırı olmayan kart
///   satışları. Tekilleştirme anahtarı (tarih, tutar, kaynak satır); Excel okuyucusunun kaynak satırın başına yazdığı "Excel satır N: "
///   öneki anahtardan çıkarılır (aynı hareket iki dışa aktarımda farklı satırdadır). Bir belgenin içindeki aynı hareketler tekrar sayısıyla
///   sayılır (ör. bakiye sütunu olmayan Excel'de aynı gün, aynı açıklama ve tutarlı iki satış); belgeler arasında anahtar başına en büyük
///   tekrar sayısı alınır, böylece aynı dönemi kapsayan aynı biçimli belgeler (iki PDF ya da iki Excel) brütü bir kez sayar. Bilinen sınır:
///   aynı dönemin bir PDF'i ile bir Excel'i birbirine karşı tekilleştirilmez (kaynak satırları farklı biçimdedir). Yalnız bilgidir, gelir
///   sayılmaz.
/// - Web/mağaza ayrımı: üye işyeri numarası belirler. Bir numaranın banka belgelerindeki satırlarından herhangi birinde "WebPOS" ya da
///   "VPOS" geçiyorsa o numaranın bütün satırları web POS'tur; öteki numaralar mağaza POS'u.
/// - Komisyon: toplam, tür dağılımındaki POS komisyonu satırının toplamıdır (elle girilenler dahil). Web ve mağaza payı iptal edilmemiş,
///   türü POS komisyonu olan ekstre gider kayıtlarından, kaydın (yoksa kaynak satırının) açıklamasındaki üye işyeri numarasıyla; numarası
///   olmayan ve ekstreye bağlı olmayan (elle girilmiş) komisyon yalnız toplamda sayılır.
/// Açıklamalar <see cref="EkstreKuralServisi.Normalize"/> ile karşılaştırılır. Okunamayan belge satırları atlanır ve loglanır (rapor düşmez).
/// </summary>
internal static class PosOzeti
{
    // Normalize sonrası "İşyeri:700100200" → "ISYERI 700100200".
    private static readonly Regex UyeIsyeriRx = new(@"(?:^| )ISYERI (\d+)(?= |$)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    // Excel okuyucusunun kaynak satır öneki (EkstreExcelOkuyucu: "Excel satır {No}: {Metin}").
    private static readonly Regex ExcelSatirOnekiRx = new(@"^Excel satır \d+: ", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly HashSet<string> BrutDisi = new(["UCRET", "UCRETI", "KOMISYON", "KOMISYONU", "BSMV", "IADE", "IADESI"], StringComparer.Ordinal);
    private const string KartIslemleri = "KART ISLEMLERI ";
    private const string Giris = "Giris";

    /// <summary>Açıklamadaki üye işyeri numarası ("İşyeri:&lt;numara&gt;"); yoksa null.</summary>
    internal static string? UyeIsyeriNumarasi(string aciklama) => Numara(EkstreKuralServisi.Normalize(aciklama));

    /// <summary>Web POS üye işyeri numaraları: satırında "WebPOS" ya da "VPOS" sözcüğü geçen numaralar.</summary>
    internal static IReadOnlySet<string> WebNumaralari(IEnumerable<string> aciklamalar)
    {
        var web = new HashSet<string>(StringComparer.Ordinal);
        foreach (var aciklama in aciklamalar)
        {
            var normal = EkstreKuralServisi.Normalize(aciklama);
            if (Numara(normal) is { } numara && normal.Split(' ').Any(s => s is "WEBPOS" or "VPOS"))
                web.Add(numara);
        }
        return web;
    }

    /// <summary>Ayın POS özeti. <paramref name="toplamPosKomisyonu"/>: tür dağılımındaki POS komisyonu satırının toplamı.</summary>
    internal static PosOzetiDto Ay(KasaDbContext db, int yil, int ay, decimal toplamPosKomisyonu)
    {
        var ayBasi = new DateOnly(yil, ay, 1);
        var aySonu = AyRaporAnlikGoruntusu.AySonu(yil, ay);
        var belgeler = new Dictionary<int, List<EkstreOkunanSatir>>();
        foreach (var belge in db.EkstreBelgeler.AsNoTracking().Where(b => b.Kaynak == EkstreKaynaklari.Banka).Select(b => new { b.Id, b.SatirlarJson }).ToList())
            if (VeriKarantinasi.Oku<EkstreOkunanSatir>(belge.SatirlarJson) is { } satirlar)
                belgeler[belge.Id] = satirlar;
            else
                VeriKarantinasi.Logla(db, "EkstreBelgesi:" + belge.Id.ToString(CultureInfo.InvariantCulture),
                    $"Ekstre belgesi #{belge.Id}: okunmuş satırları okunamadı; POS özetinin brüt kart satışına alınmadı");
        var web = WebNumaralari(belgeler.Values.SelectMany(s => s).Select(s => s.Aciklama));

        // Brüt satış anahtarı başına üye işyeri numarası ve belgeler arasında en büyük tekrar sayısı: belgenin içindeki aynı hareketler
        // tekrar sayısıyla, aynı dönemi kapsayan öteki belgede yeniden gelen hareketler bir kez sayılır.
        var brut = new Dictionary<(DateOnly Tarih, decimal Tutar, string Kaynak), (string Numara, int Adet)>();
        foreach (var satirlar in belgeler.Values)
        {
            var belgede = new Dictionary<(DateOnly Tarih, decimal Tutar, string Kaynak), (string Numara, int Adet)>();
            foreach (var satir in satirlar)
            {
                if (satir.Tarih is not { } tarih || tarih < ayBasi || tarih > aySonu || satir.Yon != Giris || satir.Tutar is not { } tutar)
                    continue;
                var normal = EkstreKuralServisi.Normalize(satir.Aciklama);
                if (!(normal + " ").StartsWith(KartIslemleri, StringComparison.Ordinal) || normal.Split(' ').Any(BrutDisi.Contains) || Numara(normal) is not { } numara)
                    continue;
                var anahtar = (tarih, tutar, ExcelSatirOnekiRx.Replace(satir.KaynakSatir, ""));
                belgede[anahtar] = (numara, belgede.GetValueOrDefault(anahtar).Adet + 1);
            }
            foreach (var (anahtar, sayim) in belgede)
                if (sayim.Adet > brut.GetValueOrDefault(anahtar).Adet)
                    brut[anahtar] = sayim;
        }
        decimal brutWeb = 0m, brutMagaza = 0m;
        foreach (var (anahtar, (numara, adet)) in brut)
            if (web.Contains(numara))
                brutWeb += anahtar.Tutar * adet;
            else
                brutMagaza += anahtar.Tutar * adet;

        decimal komisyonWeb = 0m, komisyonMagaza = 0m;
        var kayitlar = db.EkstreKayitlar.AsNoTracking()
            .Where(k => !k.Iptal && k.IslemTuru == EkstreIslemTurleri.Gider && k.GiderTuru == GiderTurleri.PosKomisyonu && k.Tarih >= ayBasi && k.Tarih <= aySonu)
            .Select(k => new { k.BelgeId, k.SatirNo, k.Aciklama, k.Tutar }).ToList();
        foreach (var kayit in kayitlar)
        {
            var kaynak = belgeler.GetValueOrDefault(kayit.BelgeId)?.Find(s => s.No == kayit.SatirNo);
            if ((UyeIsyeriNumarasi(kayit.Aciklama) ?? (kaynak is null ? null : UyeIsyeriNumarasi(kaynak.Aciklama))) is not { } numara)
                continue;
            if (web.Contains(numara))
                komisyonWeb += kayit.Tutar;
            else
                komisyonMagaza += kayit.Tutar;
        }
        return new(Kalem(brutWeb + brutMagaza, toplamPosKomisyonu), Kalem(brutWeb, komisyonWeb), Kalem(brutMagaza, komisyonMagaza));
    }

    private static PosKalemiDto Kalem(decimal brut, decimal komisyon) =>
        new(brut, komisyon, brut == 0m ? null : decimal.Round(komisyon / brut, 4, MidpointRounding.AwayFromZero));

    private static string? Numara(string normal) => UyeIsyeriRx.Match(normal) is { Success: true } m ? m.Groups[1].Value : null;
}
