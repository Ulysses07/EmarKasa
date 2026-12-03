using Kasa.ApiClient;

namespace Kasa.App.Core.Tests;

/// <summary>Elle IKasaApi sahtesi — VM testleri için canned yanıt + çağrı kaydı.</summary>
public sealed class SahteApi : IKasaApi, IIslemSayfalamaApi, IOturumBildirimleri
{
    public event EventHandler? OturumSonlandi;
    public void OturumuSonlandir() => OturumSonlandi?.Invoke(this, EventArgs.Empty);
    public void OturumuSonlandir(OturumSonuNedeni neden) => OturumSonlandi?.Invoke(this, new OturumSonlandiEventArgs(neden));
    public Func<int, int, Task<AylikRaporDto>>? AylikGetir;
    public Func<Task<PanelDto>>? PanelGetir;
    public LoginYanit? LoginYaniti;
    public Exception? LoginHatasi;
    public string? MeRol;
    public Exception? MeHatasi;
    public bool CikisCagrildi;

    /// <summary>Ayarlanırsa tüm okuma metotları bu istisnayı fırlatır (hata yüzeyi testi).</summary>
    public Exception? YuklemeHatasi;

    public AyarlarDto? AyarlarSonuc;
    public IReadOnlyList<KanalDto> KanallarListe = new List<KanalDto>();
    public IReadOnlyList<DonemDto> DonemlerListe = new List<DonemDto>();
    // Gelir formu: dönem gelirleri listesi / gecikmeli yanıt kancası / hata ve istenen dönemler.
    public IReadOnlyList<GelenDto> GelenlerListe = new List<GelenDto>();
    public Func<DateOnly?, Task<IReadOnlyList<GelenDto>>>? GelenlerGetir;
    public Exception? GelenlerHatasi;
    public List<DateOnly?> GelenlerIstekleri = new();
    public DateOnly? SonGelenlerDonem => GelenlerIstekleri.LastOrDefault();

    public PanelDto? Panel;
    public IReadOnlyList<KrediKartiDto> KrediKartlariListe = new List<KrediKartiDto>();
    public IReadOnlyList<IslemDto> IslemlerListe = new List<IslemDto>();
    public IReadOnlyList<HaftalikOzetDto> HaftalikListe = new List<HaftalikOzetDto>();
    public AylikRaporDto? AylikRapor;
    public int SonAylikYil, SonAylikAy;

    public Task<LoginYanit> LoginAsync(string? kullanici, string sifre)
        => LoginHatasi is not null ? Task.FromException<LoginYanit>(LoginHatasi)
                                   : Task.FromResult(LoginYaniti!);
    public Task<string?> BenKimAsync()
        => MeHatasi is not null ? Task.FromException<string?>(MeHatasi) : Task.FromResult(MeRol);
    public Task CikisAsync() { CikisCagrildi = true; return Task.CompletedTask; }

    public Task<AylikRaporDto> AylikAsync(int yil, int ay) { SonAylikYil = yil; SonAylikAy = ay; return AylikGetir?.Invoke(yil, ay) ?? (YuklemeHatasi is not null ? Task.FromException<AylikRaporDto>(YuklemeHatasi) : Task.FromResult(AylikRapor!)); }
    public Task<IReadOnlyList<DonemDto>> DonemlerAsync() => YuklemeHatasi is not null ? Task.FromException<IReadOnlyList<DonemDto>>(YuklemeHatasi) : Task.FromResult(DonemlerListe);
    public Task<IReadOnlyList<KanalDto>> KanallarAsync() => KanallarGetir?.Invoke() ?? (YuklemeHatasi is not null ? Task.FromException<IReadOnlyList<KanalDto>>(YuklemeHatasi) : Task.FromResult(KanallarListe));
    // İşlem listesi filtre çağrısının son argümanları (filtre testleri için).
    public DateOnly? SonFiltreBaslangic;
    public DateOnly? SonFiltreBitis;
    public string? SonFiltreKanal;
    public string? SonFiltreGiderTuru;
    /// <summary>Ayarlanırsa işlem listesi yanıtını verir (baslangic, bitis, kanal): gecikmeli/sırasız yanıt testleri için.</summary>
    public Func<DateOnly?, DateOnly?, string?, Task<IReadOnlyList<IslemDto>>>? IslemlerGetir;
    /// <summary>Sayfalama testi verilmezse eski liste sahtesini tek tam sayfa olarak kullanır.</summary>
    public Func<string?, Task<IslemSayfasiDto>>? IslemSayfasiGetir;
    public List<string?> IslemSayfaImlecleri = new();
    public int IslemlerCagri;
    public Task<IReadOnlyList<IslemDto>> IslemlerAsync(DateOnly? baslangic = null, DateOnly? bitis = null, string? kanal = null, string? cari = null, string? giderTuru = null)
    {
        IslemlerCagri++;
        SonFiltreBaslangic = baslangic;
        SonFiltreBitis = bitis;
        SonFiltreKanal = kanal;
        SonFiltreGiderTuru = giderTuru;
        if (IslemlerGetir is not null)
            return IslemlerGetir(baslangic, bitis, kanal);
        return YuklemeHatasi is not null ? Task.FromException<IReadOnlyList<IslemDto>>(YuklemeHatasi) : Task.FromResult(IslemlerListe);
    }
    public async Task<IslemSayfasiDto> IslemlerSayfasiAsync(DateOnly? baslangic = null, DateOnly? bitis = null,
        string? kanal = null, string? cari = null, string? imlec = null, int limit = 100, CancellationToken ct = default, string? giderTuru = null)
    {
        IslemSayfaImlecleri.Add(imlec);
        if (IslemSayfasiGetir is not null)
            return await IslemSayfasiGetir(imlec);
        return new(await IslemlerAsync(baslangic, bitis, kanal, cari, giderTuru), null, false);
    }
    public Task<IReadOnlyList<KrediKartiDto>> KrediKartlariAsync() => YuklemeHatasi is not null ? Task.FromException<IReadOnlyList<KrediKartiDto>>(YuklemeHatasi) : Task.FromResult(KrediKartlariListe);
    public Task<IReadOnlyList<GelenDto>> GelenlerAsync(DateOnly? donemStart = null)
    {
        GelenlerIstekleri.Add(donemStart);
        if ((YuklemeHatasi ?? GelenlerHatasi) is { } hata)
            return Task.FromException<IReadOnlyList<GelenDto>>(hata);
        return GelenlerGetir?.Invoke(donemStart) ?? Task.FromResult(GelenlerListe);
    }
    // Mutasyon çağrı kayıtları (son çağrıyı tutar)
    public KanalYaz? SonKanalOlustur;
    public (int Id, KanalYaz G)? SonKanalGuncelle;
    public int? SonKanalSil;
    public IslemYaz? SonIslemOlustur;
    public Task<IslemDto>? IslemKayitYaniti;
    public int IslemOlusturCagri;
    public (int Id, IslemYaz G)? SonIslemGuncelle;
    public int? SonIslemSil;
    public int? SonIslemSilSurum;
    public GelenYaz? SonGelen;
    public WebPosAyDto? WebPosAyi;
    public List<(int Yil, int Ay)> WebPosIstekleri = new();
    public Task<WebPosAyDto> WebPosAyAsync(int yil, int ay)
    {
        WebPosIstekleri.Add((yil, ay));
        if (YuklemeHatasi is { } hata)
            return Task.FromException<WebPosAyDto>(hata);
        return Task.FromResult(WebPosAyi ?? new WebPosAyDto(yil, ay, 0m, 0, 0, []));
    }
    public int GelenKaydetCagri;
    public Exception? GelenKaydetHatasi;
    public AyarYaz? SonAyar;
    public string? SonIzleyiciSifre;

    public Task<KanalDto> KanalOlusturAsync(KanalYaz g) { SonKanalOlustur = g; return Task.FromResult(new KanalDto(0, g.Ad, g.Aktif, g.Sira, g.AcilisDevri)); }
    /// <summary>Ayarlanırsa kanal düzenlemesi, gider düzenlemesi ve ayar kaydı bu hatayla biter (ör. contract-6 sürüm çakışması 409).</summary>
    public Exception? KanalGuncelleHatasi, IslemGuncelleHatasi, AyarGuncelleHatasi;
    public Task<KanalDto> KanalGuncelleAsync(int id, KanalYaz g)
    {
        SonKanalGuncelle = (id, g);
        return KanalGuncelleHatasi is { } hata ? Task.FromException<KanalDto>(hata) : Task.FromResult(new KanalDto(id, g.Ad, g.Aktif, g.Sira, g.AcilisDevri, g.Surum + 1));
    }
    public Task KanalSilAsync(int id) { SonKanalSil = id; return Task.CompletedTask; }
    public List<IslemYaz> IslemOlusturmalari = new();
    /// <summary>Ayarlanırsa bir sonraki gider oluşturma bu hatayla biter (bir kez): zaman aşımı sonrası tekrar testleri için.</summary>
    public Exception? IslemOlusturHatasi;
    public Task<IslemDto> IslemOlusturAsync(IslemYaz g)
    {
        SonIslemOlustur = g;
        IslemOlusturCagri++;
        IslemOlusturmalari.Add(g);
        if (IslemOlusturHatasi is { } hata)
        { IslemOlusturHatasi = null; return Task.FromException<IslemDto>(hata); }
        return IslemKayitYaniti ?? Task.FromResult(new IslemDto(0, g.Tarih, g.Cari, g.TutarTl, g.Kanal, g.Tip, g.Not));
    }
    public Task<IslemDto> IslemGuncelleAsync(int id, IslemYaz g)
    {
        SonIslemGuncelle = (id, g);
        return IslemGuncelleHatasi is { } hata ? Task.FromException<IslemDto>(hata) : Task.FromResult(new IslemDto(id, g.Tarih, g.Cari, g.TutarTl, g.Kanal, g.Tip, g.Not, Surum: g.Surum + 1));
    }
    // Gider türü: son değiştirme çağrısı, hata kancası ve tür dağılımı raporu.
    public (int Id, GiderTuruYaz Govde)? SonGiderTuruDegistir;
    public int GiderTuruDegistirCagri;
    public Exception? GiderTuruDegistirHatasi;
    /// <summary>Gerçek sunucu gibi: boş dize türü temizler (null saklanır), sürüm artar ve sonraki liste okuması bunu görür.</summary>
    public Task<IslemDto> GiderTuruDegistirAsync(int id, GiderTuruYaz yaz, CancellationToken ct = default)
    {
        SonGiderTuruDegistir = (id, yaz);
        GiderTuruDegistirCagri++;
        if (GiderTuruDegistirHatasi is { } hata)
            return Task.FromException<IslemDto>(hata);
        var satir = IslemlerListe.First(i => i.Id == id) with { GiderTuru = string.IsNullOrEmpty(yaz.GiderTuru) ? null : yaz.GiderTuru, Surum = yaz.Surum + 1 };
        IslemlerListe = [.. IslemlerListe.Select(i => i.Id == id ? satir : i)];
        return Task.FromResult(satir);
    }
    public GiderTuruRaporuDto? GiderTuruRaporu;
    public Exception? GiderTurleriHatasi;
    public Func<int, int, CancellationToken, Task<GiderTuruRaporuDto>>? GiderTurleriGetir;
    public List<(int Yil, int Ay)> GiderTurleriIstekleri = new();
    public Task<GiderTuruRaporuDto> GiderTurleriAsync(int yil, int ay, CancellationToken ct = default)
    {
        GiderTurleriIstekleri.Add((yil, ay));
        if (GiderTurleriGetir is not null)
            return GiderTurleriGetir(yil, ay, ct);
        if (GiderTurleriHatasi is { } hata)
            return Task.FromException<GiderTuruRaporuDto>(hata);
        var bos = new PosKalemiDto(0m, 0m, null);
        return Task.FromResult(GiderTuruRaporu ?? new GiderTuruRaporuDto(yil, ay, [], new PosOzetiDto(bos, bos, bos), null));
    }
    public Task IslemSilAsync(int id, int surum) { SonIslemSil = id; SonIslemSilSurum = surum; return Task.CompletedTask; }
    public Task<GelenDto> GelenKaydetAsync(GelenYaz g) { SonGelen = g; GelenKaydetCagri++; return GelenKaydetHatasi is { } hata ? Task.FromException<GelenDto>(hata) : Task.FromResult(new GelenDto(0, g.DonemStart, g.Kanal, g.TutarTl)); }
    public List<(int Id, GelenSilYaz Govde)> GelenSilmeleri { get; } = [];
    public Exception? GelenSilmeHatasi;
    public Task GelenSilAsync(int id, GelenSilYaz g)
    {
        GelenSilmeleri.Add((id, g));
        if (GelenSilmeHatasi is { } hata)
            return Task.FromException(hata);
        GelenlerListe = [.. GelenlerListe.Where(x => x.Id != id)];
        return Task.CompletedTask;
    }
    /// <summary>Ayarlanırsa ayar kaydı ve izleyici şifre kaydı bu görevlerle biter (bekleyen kayıt testleri için).</summary>
    public Task? AyarGuncelleYaniti, IzleyiciSifreYaniti;
    /// <summary>Gerçek sunucu gibi kayıt, sonraki ayar okumasına yansır ve sürümü artırır (masaüstü kayıttan sonra ayarları yeniden okur).</summary>
    public Task AyarGuncelleAsync(AyarYaz g)
    {
        SonAyar = g;
        if (AyarGuncelleHatasi is { } hata)
            return Task.FromException(hata);
        if (AyarlarSonuc is { } a)
            AyarlarSonuc = a with { TakipBaslangic = g.TakipBaslangic, KasaAcilisDevri = g.KasaAcilisDevri, Surum = a.Surum + 1 };
        return AyarGuncelleYaniti ?? Task.CompletedTask;
    }
    public Task IzleyiciSifreAsync(string yeniSifre) { SonIzleyiciSifre = yeniSifre; return IzleyiciSifreYaniti ?? Task.CompletedTask; }

    public Task<AyarlarDto> AyarlarAsync() => YuklemeHatasi is not null ? Task.FromException<AyarlarDto>(YuklemeHatasi) : Task.FromResult(AyarlarSonuc!);

    /// <summary>Ayarlanırsa kanal listesi yanıtını verir (eski tam yüklemenin geç kaynakları testleri için).</summary>
    public Func<Task<IReadOnlyList<KanalDto>>>? KanallarGetir;

    // Ana sayfa özeti: kanca yoksa yalnız panel (Panel / PanelGetir / YuklemeHatasi) dolu döner; eşik ve takip özeti boştur.
    public Func<int, CancellationToken, Task<AnaSayfaDto>>? AnaSayfaGetir;
    public List<int> AnaSayfaIstekleri = new();
    public async Task<AnaSayfaDto> AnaSayfaAsync(int gun = 30, CancellationToken ct = default)
    {
        AnaSayfaIstekleri.Add(gun);
        if (AnaSayfaGetir is not null)
            return await AnaSayfaGetir(gun, ct);
        var panel = await (PanelGetir?.Invoke() ?? (YuklemeHatasi is not null ? Task.FromException<PanelDto>(YuklemeHatasi) : Task.FromResult(Panel!)));
        return new(panel, null, null);
    }

    /// <summary>Ayarlanırsa iptal edilebilir haftalık rapor yanıtını verir; yoksa <see cref="HaftalikListe"/>.</summary>
    public Func<CancellationToken, Task<IReadOnlyList<HaftalikOzetDto>>>? HaftalikGetir;
    public Task<IReadOnlyList<HaftalikOzetDto>> HaftalikAsync(CancellationToken ct = default) => HaftalikGetir?.Invoke(ct)
        ?? (YuklemeHatasi is not null ? Task.FromException<IReadOnlyList<HaftalikOzetDto>>(YuklemeHatasi) : Task.FromResult(HaftalikListe));

    /// <summary>Haftanın ayrıntısı: istenen tarihler <see cref="HaftaAyrintisiIstekleri"/>'ne yazılır; <see cref="HaftaAyrintisiGetir"/> verilirse yanıtı o üretir,
    /// yoksa <see cref="HaftaAyrintisi"/> (ya da <see cref="YuklemeHatasi"/>).</summary>
    public HaftaAyrintisiDto? HaftaAyrintisi;
    public Func<DateOnly, CancellationToken, Task<HaftaAyrintisiDto>>? HaftaAyrintisiGetir;
    public List<DateOnly> HaftaAyrintisiIstekleri = new();
    public Task<HaftaAyrintisiDto> HaftaAyrintisiAsync(DateOnly tarih, CancellationToken ct = default)
    {
        HaftaAyrintisiIstekleri.Add(tarih);
        return HaftaAyrintisiGetir?.Invoke(tarih, ct)
            ?? (YuklemeHatasi is not null ? Task.FromException<HaftaAyrintisiDto>(YuklemeHatasi) : Task.FromResult(HaftaAyrintisi!));
    }
}
