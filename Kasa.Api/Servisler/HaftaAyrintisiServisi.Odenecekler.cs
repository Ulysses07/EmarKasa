using Kasa.Api.Data;
using Kasa.Core;
using Kasa.Core.Kodlar;
using Microsoft.EntityFrameworkCore;

namespace Kasa.Api.Servisler;

/// <summary>
/// Haftanın ödenecekleri ve tahmini hafta sonu (docs/specs/2026-12-03-haftanin-ayrintisi.md "Ödenecekler", "Gecikmiş", "Tahmini hafta sonu").
/// Ödenecek: vadesi dönemde olan ve ödenmemiş kalem; içinde bulunulan haftada vadesi bugünden önce geçmiş olan da (gecikmiş, bir kez). Kaynaklar
/// (her biri kendi kaydının bugünkü durumundan; ödenen kısım ödenenlerdedir, kalem iki yerde sayılmaz):
/// - verilen çek ve senet: teminat değil, açık ya da karşılıksız, kalanı (<see cref="CekServisi.Oku"/>); kanalı çekin kasası;
/// - takipli kart ekstresi: kalanı, son ödeme gününde (<see cref="FinansTakipServisi.Kart"/>); kanal payları o ekstrenin kalan taksitlerinin
///   harcama payları (<see cref="FinansTakipServisi.EkstreKanalPaylari"/>); henüz kesilmemiş ekstre notla;
/// - takipli kredi taksidi: bekleyen (tarihi bugünden sonra; tarihi gelen kendiliğinden işlenip ödenenlere düşer), saklanan dağılımıyla;
/// - aylık gider: planlanmış satır (<see cref="AylikGiderEndpoints.AySatirlari"/>); gecikmiş yalnız kapatılmamış aylarda;
/// - ileri tarihli kayıtlı gider: tam yükün (<see cref="HesapServisi.TamDokum"/>) bugünden sonraki genel gider satırları, döküm kuralıyla.
/// Kanal payı uydurulmaz: payı bilinmeyen (kasası seçilmemiş, dağılımı okunamayan ya da tutarı karşılamayan, silinmiş kanala bağlı) tutar kanal
/// dışıdır. Eski (takipsiz) kart ve kredi kayıtları ödeneceklere girmez (vade ve ödeme bilgisi takipte yok).
/// </summary>
public sealed partial class HaftaAyrintisiServisi
{
    /// <summary>Kesim tarihi bugünden sonra olan ekstrenin ödenecek notu: kalan o anki tutardır.</summary>
    public const string KesilmemisEkstreNotu = "Ekstre henüz kesilmedi, tutar artabilir.";

    /// <summary>Dönemin ödenecekleri. <paramref name="buHafta"/>: içinde bulunulan hafta (gecikmişler de). Sıra: gecikmişler önce, sonra vade,
    /// sonra toplam büyükten küçüğe.</summary>
    private List<HamKalem> Odenecekler(TakipHesapBaglami takip, Donem donem, DateOnly takipBaslangici, bool buHafta)
    {
        var bugun = takip.Bugun;
        // Vadesi dönemde ya da (bu haftada) bugünden önce geçmiş: ikisine birden uyan kalem bir kez alınır.
        bool Kapsar(DateOnly vade) => vade <= donem.End && (vade >= donem.Start || buHafta && vade < bugun);
        HamKalem Kalem(DateOnly vade, string aciklama, string kaynak, string? giderTuru, bool otomatik, string? not, IReadOnlyDictionary<string, decimal> paylar,
            decimal toplam) => new(vade, aciklama, kaynak, giderTuru, otomatik, Gecikmis: vade < bugun, not, paylar, toplam);
        var kalemler = new List<HamKalem>();

        foreach (var k in CekServisi.Oku(db))
        {
            var c = k.Cek;
            if (c.Yon != CekYonleri.Verilen || c.Teminat || k.Durum.Kalan <= 0 || !(k.Durum.Acik || k.Durum.Durum == CekDurumlari.Karsiliksiz) || !Kapsar(c.VadeTarihi))
                continue;
            var ad = c.Tur switch { CekTurleri.Senet => "Senet", _ => "Çek" };
            kalemler.Add(Kalem(c.VadeTarihi, $"{ad} / {c.Kisi} / {c.No}", HaftaOdenecekTurleri.Cek, GiderTurleri.CekOdemesi, false, null,
                Paylar(takip, [(c.KanalId, k.Durum.Kalan)], k.Durum.Kalan), k.Durum.Kalan));
        }

        foreach (var kartId in db.TakipKartlar.AsNoTracking().OrderBy(t => t.KrediKartiId).Select(t => t.KrediKartiId).ToList())
        {
            var kart = FinansTakipServisi.Kart(takip, kartId);
            // Tarihten türetilen boş ekstre (Id 0) kalansızdır; kalanı olan her ekstre kayıtlıdır. Gecikmiş yalnız kesilmiş ekstrede olur: son
            // ödeme kesimden önce olamaz, kesilmemiş ekstrenin vadesi bugünden sonradır.
            foreach (var e in kart.Ekstreler.Where(e => e.Kalan > 0 && Kapsar(e.SonOdemeTarihi)))
                kalemler.Add(Kalem(e.SonOdemeTarihi, $"{kart.Ad} ekstresi", HaftaOdenecekTurleri.KartEkstresi, GiderTurleri.KartOdemesi, false,
                    e.KesimTarihi > bugun ? KesilmemisEkstreNotu : null,
                    Paylar(takip, FinansTakipServisi.EkstreKanalPaylari(takip, kartId, e.Id).Select(p => (p.KanalId, p.Tutar)), e.Kalan), e.Kalan));
        }

        // Takipli kredinin bekleyen taksidi (TaksitDurumlari.Bekliyor: iptal edilmemiş, tarihi bugünden sonra); gecikmiş olamaz.
        var krediler = db.Krediler.AsNoTracking().Where(k => db.TakipKrediler.Any(t => t.KrediId == k.Id)).ToDictionary(k => k.Id, k => k.Ad);
        var krediIdleri = krediler.Keys.ToArray();
        foreach (var t in db.TakipKrediTaksitler.AsNoTracking()
            .Where(t => krediIdleri.Contains(t.KrediId) && !t.Iptal && t.Tarih > bugun && t.Tarih >= donem.Start && t.Tarih <= donem.End)
            .OrderBy(t => t.Tarih).ThenBy(t => t.Id).ToList())
            kalemler.Add(Kalem(t.Tarih, krediler[t.KrediId] + " / " + t.No + ". taksit", HaftaOdenecekTurleri.KrediTaksidi, GiderTurleri.KrediTaksidi, true, null,
                Paylar(takip, VeriKarantinasi.Oku<KanalPayYaz>(t.DagilimJson)?.Select(p => ((int?)p.KanalId, p.Tutar)), t.Tutar), t.Tutar));

        // Aylık gider: dönemin ayı; bu haftada gecikmişler için takip başlangıcı ayından beri. Kapatılmış ayın planı ödenemez, sayılmaz.
        var kilitSonu = db.AyKilidi.AsNoTracking().Select(k => k.KilitliSonTarih).SingleOrDefault();
        var donemAyi = new DateOnly(donem.Start.Year, donem.Start.Month, 1);
        for (var ay = buHafta ? new DateOnly(takipBaslangici.Year, takipBaslangici.Month, 1) : donemAyi; ay <= donemAyi; ay = ay.AddMonths(1))
        {
            if (kilitSonu is { } son && ay <= son)
                continue;
            foreach (var s in AylikGiderEndpoints.AySatirlari(db, ay.Year, ay.Month).Where(s => s.Durum == AylikGiderDurumlari.Planlandi && Kapsar(s.PlanlananTarih)))
                kalemler.Add(Kalem(s.PlanlananTarih, s.Ad, HaftaOdenecekTurleri.AylikGider, AylikGiderEndpoints.SablonGiderTuru(s.Tur), false, null,
                    s.DagilimTuru == DagilimBicimleri.Genel ? Paylar(takip, null, s.Tutar) : Paylar(takip, s.Dagilimlar.Select(p => (p.KanalId, p.Tutar)), s.Tutar), s.Tutar));
        }

        kalemler.AddRange(IleriTarihliGiderler(takip, donem));
        return kalemler.OrderByDescending(k => k.Gecikmis).ThenBy(k => k.Tarih).ThenByDescending(k => k.Toplam).ToList();
    }

    /// <summary>Bugünden sonraya tarihli kayıtlı (genel) giderler: tam yükün dökümünde dönemdeki ve bugünden sonraki satırları, ödenenlerle aynı
    /// döküm kuralıyla (aynı kaynak tek satır; kanal devrine girmeyen kısım kanal dışı). Eski kartın ay sonu düşümü eski kart kaydıdır, sayılmaz.
    /// Dönemde ileri tarihli kayıt yoksa tam yük hiç okunmaz.</summary>
    private List<HamKalem> IleriTarihliGiderler(TakipHesapBaglami takip, Donem donem)
    {
        var bugun = takip.Bugun;
        var ilk = donem.Start > bugun ? donem.Start : bugun.AddDays(1);
        if (!db.Islemler.AsNoTracking().Any(i => i.Tarih >= ilk && i.Tarih <= donem.End))
            return [];
        var dokum = hesap.TamDokum(takip);
        return dokum.Hareketler
            .Where(h => h.Islem is not null && !h.KartAySonu && h.EtkiTarihi > bugun && donem.Icerir(h.EtkiTarihi) && KasaDokumu.IslemId(h) is not null)
            .GroupBy(h => h.KaynakAnahtari)
            .Select(g => DokumKalemi(dokum, g.ToList()) with { Kaynak = HaftaOdenecekTurleri.IleriTarihliGider, Otomatik = false })
            .ToList();
    }

    /// <summary>Kanal payları adla: kimliği bugünkü bir kanala çözülen sıfırdan farklı pay o kanala; kimliksiz ya da silinmiş kanala bağlı pay
    /// yazılmaz (kanal dışı kalır). Paylar okunamadıysa (null) ya da toplamı kalemin tutarını aşıyorsa paylara güvenilmez: hepsi kanal dışı.</summary>
    private static IReadOnlyDictionary<string, decimal> Paylar(TakipHesapBaglami takip, IEnumerable<(int? KanalId, decimal Tutar)>? paylar, decimal toplam)
    {
        var liste = paylar?.ToList();
        if (liste is null || liste.Sum(p => p.Tutar) > toplam)
            return new Dictionary<string, decimal>();
        return liste.Where(p => p.Tutar != 0 && p.KanalId is { } id && takip.KanalAdlari.ContainsKey(id))
            .GroupBy(p => takip.KanalAdlari[p.KanalId!.Value]).ToDictionary(g => g.Key, g => g.Sum(p => p.Tutar));
    }

    /// <summary>Tahmini hafta sonu: kanal başına özetteki devir − o kanalın kalan ödenecekleri (gecikmişler dahil); kanal dışı ödenecekler ayrı
    /// toplam; genel kasa: özetteki kasa devri − bütün ödenecekler. Gelir tahmini yoktur (yalnız girilmiş gelir).</summary>
    private static HaftaTahminiDto Tahmin(HaftaOzetiDto ozet, IReadOnlyList<string> kanallar, IReadOnlyList<HaftaKalemiDto> odenecekler) => new(
        kanallar.Select((k, i) => new HaftaKanalTutari(k, (ozet.Kanallar.FirstOrDefault(s => s.Kanal == k)?.Devir ?? 0m) - odenecekler.Sum(s => s.Kanallar[i].Tutar))).ToList(),
        odenecekler.Sum(s => s.KanalDisi), ozet.KasaDevir - odenecekler.Sum(s => s.Toplam));
}
