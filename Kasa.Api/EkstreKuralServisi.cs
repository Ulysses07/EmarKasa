using Kasa.Core;
using System.Globalization;
using System.Text;
using Kasa.Api.Data;
using Kasa.Core.Kodlar;
using Microsoft.EntityFrameworkCore;
using static Kasa.Api.FinansTakipServisi;

namespace Kasa.Api;

public static class EkstreKuralServisi
{
    // Noktalama sözcük ayırır; Türkçe/Latin harf varyantları eşleşir, sözcüklerin içi başka ada uymaz.
    internal static string Normalize(string text)
    {
        var result = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsLetterOrDigit(c))
                result.Append(c is 'ı' or 'İ' ? 'I' : char.ToUpperInvariant(c));
            else if (result.Length > 0 && result[^1] != ' ')
                result.Append(' ');
        }
        return result.ToString().Trim();
    }

    internal static EkstreKuralDto Dto(EkstreKuralEntity k) => new(k.Id, k.Surum, k.Ad, k.Kaynak, k.Banka,
        k.AciklamaIcerir, k.Yon, k.IslemTuru, k.DagilimTuru, Read<int>(k.KanalIdsJson), k.Aktif, k.GiderTuru);

    public static IReadOnlyList<EkstreKuralOnerisi> Oneriler(KasaDbContext db, EkstreBelgeEntity belge)
    {
        if (belge.Kaynak == EkstreKaynaklari.Erp)
            return ErpEslestirme.Oneriler(db, belge, EkstreAktarmaEndpoints.EslesmisHedefler(db, EkstreKaynaklari.Erp));
        var kurallar = db.EkstreKurallar.AsNoTracking().Where(k => k.Aktif && k.Kaynak == belge.Kaynak && (k.Banka == null || k.Banka == belge.Banka))
            .OrderBy(k => k.Id).ToList().Select(k => (Kural: Dto(k), Kosul: " " + Normalize(k.AciklamaIcerir) + " ")).ToArray();
        var aktifKanallar = db.Kanallar.AsNoTracking().Where(k => k.Aktif).Select(k => k.Id).ToHashSet();
        var kayitli = db.EkstreKayitlar.AsNoTracking().Where(k => k.BelgeId == belge.Id && !k.Iptal).Select(k => k.SatirNo).ToHashSet();
        var yokSayilan = db.EkstreYokSayilanlar.AsNoTracking().Where(y => y.BelgeId == belge.Id).Select(y => y.SatirNo).ToHashSet();
        var hafiza = new EkstreHafizaServisi.Okuma(db, belge);
        var yapayZeka = db.YapayZekaOneriler.AsNoTracking().Where(o => o.BelgeId == belge.Id).ToDictionary(o => o.SatirNo);
        return Read<EkstreOkunanSatir>(belge.SatirlarJson).Select(row =>
        {
            var (oneri, kuralTuru) = Oneri(row);
            // Gider türü (docs/specs/2026-12-02-gider-turleri.md "Tür nereden gelir" 3–6): yalnız banka belgesinin gider olabilecek bekleyen satırına;
            // giriş satırına ve başka işlem türü önerilen satıra tür önerilmez. Öncelik kural, hafıza, yapay zekâ, açıklama kalıbı.
            if (belge.Kaynak != EkstreKaynaklari.Banka || oneri.Durum is "Kayitli" or "YokSayildi" || row.Yon == "Giris"
                || oneri.IslemTuru is { } islem && islem != EkstreIslemTurleri.Gider)
                return oneri;
            // Öneri kuraldansa (KuralAdlari dolu) hafıza ayrıca okunur: türsüz ya da çelişen kural türü sıradaki adıma bırakır.
            var hafizaTuru = oneri.Hafiza is { } h ? h.GiderTuru : kuralTuru is null && oneri.KuralAdlari.Count > 0 ? hafiza.Oneri(row)?.Hafiza?.GiderTuru : null;
            var yapayZekaTuru = yapayZeka.TryGetValue(row.No, out var yz) && yz.IslemTuru == EkstreIslemTurleri.Gider && GiderTuruListesi.SecilebilirMi(yz.Kategori) ? yz.Kategori : null;
            var (tur, kaynak) = GiderTuruOnerisi.Sec(kuralTuru, hafizaTuru, yapayZekaTuru, () => GiderTuruOnerisi.Aciklamadan(row.Aciklama, row.Yon == "Giris" ? row.Tutar : -row.Tutar));
            return oneri with { GiderTuru = tur, GiderTuruKaynagi = kaynak };
        }).ToList();

        // Satırın işlem önerisi ve eşleşen (çelişmeyen) gider kuralının türü.
        (EkstreKuralOnerisi Oneri, string? KuralTuru) Oneri(EkstreOkunanSatir row)
        {
            EkstreKuralOnerisi Durum(string durum, string ileti, string[]? adlar = null) => new(row.No, durum, adlar ?? [], null, null, [], ileti);
            if (kayitli.Contains(row.No))
                return (Durum("Kayitli", "Bu satır zaten kaydedildi."), null);
            if (yokSayilan.Contains(row.No))
                return (Durum("YokSayildi", "Bu satır yok sayıldı."), null);
            var text = " " + Normalize(row.Aciklama) + " ";
            var matched = kurallar.Where(k => (k.Kural.Yon == null || k.Kural.Yon == row.Yon) && text.Contains(k.Kosul, StringComparison.Ordinal)).Select(k => k.Kural).ToArray();
            // Kullanıcının açıkça yazdığı kural önceliklidir; eşleşen kural yoksa işlem hafızası, o da yoksa yapay zekâ önerisi.
            if (matched.Length == 0)
                return (hafiza.Oneri(row) ?? YapayZeka.YapayZekaServisi.SatirOnerisi(row, yapayZeka, aktifKanallar, hafiza) ?? Durum("Yok", "Eşleşen kişisel kural ya da hafıza yok; PDF önerisini kontrol edin."), null);
            var names = matched.Select(k => k.Ad).ToArray();
            var targets = matched.Select(k => $"{k.IslemTuru}|{k.DagilimTuru}|{string.Join(',', k.KanalIds.Order())}").Distinct().ToArray();
            // Türsüz kural türü söylemez; iki kural farklı tür söylüyorsa çelişirler.
            var turler = matched.Select(k => k.GiderTuru).OfType<string>().Distinct().ToArray();
            if (targets.Length != 1 || turler.Length > 1)
                return (Durum("Celiski", "Birden fazla kural farklı sonuç öneriyor. Kuralları veya bu satırı elle düzenleyin.", names), null);
            var k = matched[0];
            var kuralTuru = k.IslemTuru == EkstreIslemTurleri.Gider ? turler.SingleOrDefault() : null;
            if (k.KanalIds.Any(id => !aktifKanallar.Contains(id)))
                return (Durum("Kontrol", "Kuralın kanalı silinmiş veya pasif; kuralı güncelleyin.", names), kuralTuru);
            if (k.IslemTuru != EkstreIslemTurleri.Atla)
            {
                if (row.ParaBirimi is not ("TRY" or "TL") || row.Tarih is not { } tarih || !GirdiDogrulama.GecerliKayitTarihi(tarih, db.Bugunu())
                    || row.Tutar is not > 0 or > 999_999_999_999.99m || decimal.Round(row.Tutar.Value, 2) != row.Tutar)
                    return (Durum("Kontrol", "Tarih, tutar veya TL bilgisi kesin/geçerli değil; PDF ile karşılaştırın.", names), kuralTuru);
                var yon = k.IslemTuru == EkstreIslemTurleri.Gelir ? "Giris" : "Cikis";
                if (row.Yon != yon || row.OnerilenIslem == EkstreIslemTurleri.Atla || row.Uyarilar.Count > 0
                    || row.OnerilenIslem is EkstreIslemTurleri.KartIade or EkstreIslemTurleri.KartOdemesi)
                    return (Durum("Kontrol", "PDF yönü veya uyarısı otomatik öneriye uygun değil; mevcut uyarıları kontrol edin.", names), kuralTuru);
            }
            return (new EkstreKuralOnerisi(row.No, "Oneri", names, k.IslemTuru, k.DagilimTuru, k.KanalIds,
                k.IslemTuru == EkstreIslemTurleri.Atla ? "Bu hareketi seçmeden bırakın; yeni gelir/gider oluşturmayın." : "Kişisel kural önerisi; uyguladıktan sonra tür ve kanal paylarını onaylayın."), kuralTuru);
        }
    }
}
