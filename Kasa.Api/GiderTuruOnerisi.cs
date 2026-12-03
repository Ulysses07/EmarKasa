using Kasa.Core.Kodlar;

namespace Kasa.Api;

/// <summary>
/// Ekstre satırının gider türü önerisi (docs/specs/2026-12-02-gider-turleri.md "Tür nereden gelir" 3–6 ve "Bankanın satır kalıpları").
/// Öneri paraya dokunmaz; yalnız sınıflandırmadır.
/// </summary>
internal static class GiderTuruOnerisi
{
    /// <summary>
    /// Açıklamaya göre varsayılan tür (madde 6): bankanın satır kalıpları yukarıdan aşağı denenir, ilk eşleşen döner; karşılaştırma
    /// <see cref="EkstreKuralServisi.Normalize"/> biçimindeki sözcük başlarıyladır ("UCRET" "ÜCRETİ"ni de tutar). Okuyucunun satır sınıfı
    /// (<see cref="EkstreMetinOkuyucu.Classify"/>) BSMV, KKDF ve vergiyi tek sınıfta topladığı için kullanılmaz: her BSMV satırı kendi kaynağını
    /// açıklamasında taşır ve vergi kalıbından önce yakalanır, bu yüzden BSMV hiçbir zaman <see cref="GiderTurleri.VergiSgk"/> olmaz.
    /// Kart ödemesi satırı ("... nolu kart ödemesi") gider değildir, kalıplara uymaz. "-sız/-suz" ile biten sözcük olumsuzdur ("Ücretsiz FAST",
    /// "Komisyonsuz", "Faizsiz", "Masrafsız") ve hiçbir kalıba sayılmaz. Taksit ya da anapara geçen faiz satırı kredi taksidinin tamamıdır
    /// (faiz ayrılmaz, spec "Hedef olmayanlar"): faiz kalıbı ona uygulanmaz.
    /// </summary>
    /// <param name="tutar">Kasaya yönlü tutar: giriş artı, çıkış eksi, yönü bilinmiyorsa null. Giriş gider türü almaz.</param>
    internal static string? Aciklamadan(string aciklama, decimal? tutar)
    {
        if (tutar > 0)
            return null;
        // Olumsuz sözcük kalıba uymayan bir yer tutucuyla değişir: sözcük başı eşleşmez, komşu sözcükler de birleşmez.
        var metin = " " + string.Join(' ', EkstreKuralServisi.Normalize(aciklama).Split(' ')
            .Select(s => s.EndsWith("SIZ", StringComparison.Ordinal) || s.EndsWith("SUZ", StringComparison.Ordinal) ? "-" : s)) + " ";
        bool Var(string sozcukBasi) => metin.Contains(" " + sozcukBasi, StringComparison.Ordinal);
        // "Banka ve Sigorta Muameleleri Vergisi" BSMV'nin açık yazılışıdır.
        var bsmv = Var("BSMV") || Var("MUAMELE") && Var("VERGI");
        if (metin.StartsWith(" KART ISLEMLERI ", StringComparison.Ordinal) && (Var("UYE ISYERI UCRET") || bsmv))
            return GiderTurleri.PosKomisyonu;
        var faiz = Var("FAIZ") && !Var("TAKSIT") && !Var("ANAPARA");
        if (Var("NAKDI KREDI") && (Var("KOMISYON") || bsmv || Var("MASRAF")) || faiz || Var("KKDF"))
            return GiderTurleri.KrediMasrafi;
        if (Var("UCRET") || Var("KOMISYON") || bsmv)
            return GiderTurleri.BankaMasrafi;
        if (Var("SGK") || Var("BAGKUR") || Var("BAG KUR") || Var("VERGI"))
            return GiderTurleri.VergiSgk;
        if (Var("MAAS") || Var("HUZUR HAKKI"))
            return GiderTurleri.Maas;
        return null;
    }

    /// <summary>
    /// Öncelik sırasıyla ilk dolu tür ve dayanağı (<see cref="GiderTuruKaynaklari"/>): kuralın türü, hafızanın son kararının türü, yapay zekânın
    /// listedeki kodu, açıklama kalıbı. Türsüz kaynak sıradakine bırakır; açıklama yalnız gerekirse hesaplanır.
    /// </summary>
    internal static (string? Tur, string? Kaynak) Sec(string? kural, string? hafiza, string? yapayZeka, Func<string?> aciklama) =>
        kural is not null ? (kural, GiderTuruKaynaklari.Kural)
        : hafiza is not null ? (hafiza, GiderTuruKaynaklari.Hafiza)
        : yapayZeka is not null ? (yapayZeka, GiderTuruKaynaklari.YapayZeka)
        : aciklama() is { } tur ? (tur, GiderTuruKaynaklari.Aciklama) : (null, null);
}
