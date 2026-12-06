using System.Diagnostics;
using System.Globalization;
using Kasa.App.Controls;
using Kasa.App.Core;
using static Kasa.App.Views.TakipUi;

namespace Kasa.App.Views;

/// <summary>
/// Çekler ve senetler (docs/specs/2026-10-01-cekler.md "Masaüstü ekranı"). Üst şerit hazır süzgeçlerdir (önce verilen); altında yön ve durum
/// çipleri ile arama. Liste vadeye göre sıralıdır; açılan çekin ayrıntısı satırının hemen altında görünür (OncekiSatirlar, ayrıntı,
/// SonrakiSatirlar). Hareket düğmeleri sunucunun izin verdiği türlerdir. Bildirimden //cekler?CekId={id}, panel kutusundan
/// //cekler?Suzgec={CekHazirSuzgec} ile açılır; sayfa açıkken gelen istek hemen, değilse sayfa belirirken uygulanır (SorguSecimi).
/// </summary>
public sealed partial class CekTakipPage : TakipSayfasi<CekTakipViewModel>, IQueryAttributable, Controls.IKisayolHedefi
{
    /// <summary>Ctrl+N "Yeni çek", Ctrl+S yalnız çek formu açıkken kaydeder.</summary>
    public System.Windows.Input.ICommand? KisayolKomutu(Controls.Kisayol kisayol) => kisayol switch
    {
        Controls.Kisayol.Yeni => Vm.YeniCekCommand,
        Controls.Kisayol.Kaydet when Vm.FormAcik => Vm.KaydetCommand,
        _ => null,
    };

    private readonly SorguSecimi _secim = new("CekId");
    private CekHazirSuzgec? _bekleyenSuzgec;
    private int? _gosterilenCekId;
    private readonly View _ayrinti;
    /// <summary>Çek formu ve hareket formu ile genel hata kutuları: kaydetme başarısız olunca ilk hatalı alana kaydırılır (ÇK-01).</summary>
    private readonly View _form, _formHataKutusu, _hareketFormu, _hareketHataKutusu, _topluForm, _topluHataKutusu;

    /// <summary>Sorgudaki süzgeç adı ("Alinan30" gibi). Yalnız tanımlı ad kabul edilir: Enum.TryParse "1" ya da "7" gibi sayıları da
    /// çözer, bunlar yok sayılır.</summary>
    private static CekHazirSuzgec? SuzgecCoz(IDictionary<string, object> query)
        => query.TryGetValue("Suzgec", out var deger) && Convert.ToString(deger, CultureInfo.InvariantCulture) is { } ad
            && Enum.IsDefined(typeof(CekHazirSuzgec), ad) ? Enum.Parse<CekHazirSuzgec>(ad) : null;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (SuzgecCoz(query) is { } suzgec)
        {
            _bekleyenSuzgec = suzgec;
            if (_secim.Gorunuyor)
                _ = SuzgeciUygulaAsync();
        }
        if (_secim.Iste(query))
            _ = SecimiUygulaAsync();
    }

    protected override async void OnAppearing()
    {
        _secim.Gorunuyor = true;
        await SuzgeciUygulaAsync();
        await SecimiUygulaAsync();
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        _secim.Gorunuyor = false;
        base.OnDisappearing();
    }

    /// <summary>Panel kutusundan gelen hazır süzgeç; hata günlüğe yazılır (OnAppearing async void'dir).</summary>
    private async Task SuzgeciUygulaAsync()
    {
        try
        {
            if (_bekleyenSuzgec is not { } suzgec)
                return;
            _bekleyenSuzgec = null;
            await Vm.HazirSuzgecAsync(suzgec);
        }
        catch (Exception ex) { Debug.WriteLine($"Çek süzgeci uygulanamadı: {ex}"); }
    }

    /// <summary>Bildirimden gelen çek: çekin yönü ve "Hepsi" süzgeciyle yüklenir, seçilir ve ayrıntısı görünür yere kaydırılır.</summary>
    private async Task SecimiUygulaAsync()
    {
        try
        {
            if (_secim.Istenen is not { } id)
                return;
            if (await _secim.UygulaAsync(() => Vm.CekIcinYukleAsync(id), () => Vm.VeriHazir && Vm.Hata is null, Vm.IdIleSec))
                await Kaydirici.ScrollToAsync(_ayrinti, ScrollToPosition.Start, true);
        }
        catch (Exception ex) { Debug.WriteLine($"Çek bildirimi seçimi başarısız: {ex}"); }
    }

    public CekTakipPage(CekTakipViewModel vm) : base(vm, "Çekler", vm.YukleAsync)
    {
        _formHataKutusu = FormHatasi(nameof(vm.Hatalar) + ".Genel");
        _hareketHataKutusu = FormHatasi(nameof(vm.HareketHatalari) + ".Genel");
        _hareketFormu = HareketFormu(vm, _hareketHataKutusu);
        _ayrinti = Ayrinti(vm, _hareketFormu);
        _form = Form(vm, _formHataKutusu);
        _topluHataKutusu = FormHatasi(nameof(vm.TopluHatalari) + ".Genel");
        _topluForm = TopluForm(vm, _topluHataKutusu);
        vm.Hatalar.GosterIstendi += (_, _) => Gorunur.HatayaGit(_form, vm.Hatalar, _formHataKutusu);
        vm.HareketHatalari.GosterIstendi += (_, _) => Gorunur.HatayaGit(_hareketFormu, vm.HareketHatalari, _hareketHataKutusu);
        vm.TopluHatalari.GosterIstendi += (_, _) => Gorunur.HatayaGit(_topluForm, vm.TopluHatalari, _topluHataKutusu);
        // ÇK-03: "Yeni çek" ve "Çeki düzelt" formu açılınca form görünür yere kaydırılır (liste altında kalıp yeni satırı itmez).
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.FormAcik) && vm.FormAcik)
                Gorunur.Yap(_form, KaydirmaHesabi.FormKaydirmasi);
        };
        Govde.Add(Serit(vm));
        // DP-02: yön çipleri, durum çipleri ve arama tek satırda (sığmazsa UyumluSatir alt satıra sarar); arama Enter'la ve yazma
        // durunca kendiliğinden çalışır (CekTakipViewModel.AramaBekleme), "Ara" düğmesi bu yüzden yoktur (ÇK-05).
        var ara = Girdi(nameof(vm.Ara));
        ara.ReturnCommand = vm.AraCommand;
        var araAlani = Alan("Kişi, banka ya da numara", ara);
        araAlani.WidthRequest = 280;
        Govde.Add(Kart("Süzgeçler",
            new Controls.UyumluSatir
            {
                Spacing = 16,
                Children = { Cipler(nameof(vm.YonCipleri), nameof(vm.SecYonCommand)), Cipler(nameof(vm.DurumCipleri), nameof(vm.SecDurumCommand)), araAlani },
            },
            Goster(new VerticalStackLayout { Spacing = 6, Children = { Bagli(nameof(vm.VadeSuzgeci)), Dugme("Vade süzgecini kaldır", nameof(vm.VadeSuzgeciniKaldirCommand)) } },
                nameof(vm.VadeSuzgeciVar))));
        Govde.Add(Editor(new Controls.UyumluSatir
        {
            Spacing = 12,
            Children = { Dugme("Yeni çek", nameof(vm.YeniCekCommand)), IkincilDugme("Toplu çek gir", nameof(vm.TopluAcCommand)) },
        }));
        Govde.Add(Editor(_form, nameof(vm.FormAcik)));
        Govde.Add(Editor(_topluForm, nameof(vm.TopluAcik)));
        Govde.Add(Kart("Liste", SatirListesi(vm, nameof(vm.OncekiSatirlar), true), _ayrinti,
            SatirListesi(vm, nameof(vm.SonrakiSatirlar), false)));
        // ÇK-03: başka bir çekin ayrıntısı açılınca (satır, bildirim ya da kutu) ayrıntı görünür yere kaydırılır; kapanış kaydırmaz.
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.Acik) && vm.Acik is { } acik && acik.Id != _gosterilenCekId)
                Gorunur.Yap(_ayrinti, KaydirmaHesabi.FormKaydirmasi);
            if (e.PropertyName == nameof(vm.Acik))
                _gosterilenCekId = vm.Acik?.Id;
        };
    }

    private static View Serit(CekTakipViewModel vm)
    {
        var serit = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        foreach (var (yol, suzgec) in new[]
        {
            (nameof(vm.Verilen30Metni), CekHazirSuzgec.Verilen30), (nameof(vm.VerilenGecmisMetni), CekHazirSuzgec.VerilenVadesiGecmis),
            (nameof(vm.VerilenPortfoyMetni), CekHazirSuzgec.VerilenPortfoy), (nameof(vm.PortfoyMetni), CekHazirSuzgec.Portfoy),
            (nameof(vm.Alinan30Metni), CekHazirSuzgec.Alinan30), (nameof(vm.GecmisMetni), CekHazirSuzgec.VadesiGecmis),
        })
        {
            var kutu = new Button { Style = (Style)Application.Current!.Resources["BtnSecondary"], Margin = new Thickness(0, 0, 8, 8) };
            kutu.SetBinding(Button.TextProperty, yol);
            kutu.SetBinding(IsVisibleProperty, yol, converter: new Converters.DoluIseConverter());
            kutu.Clicked += async (_, _) => await vm.HazirSuzgecAsync(suzgec);
            serit.Add(kutu);
        }
        return serit;
    }

    private static CipGrubu Cipler(string kaynak, string komut)
    {
        var grup = new CipGrubu();
        grup.SetBinding(BindableLayout.ItemsSourceProperty, kaynak);
        grup.SetBinding(CipGrubu.SecCommandProperty, komut);
        return grup;
    }

    /// <summary>Çek satırları. Liste açık çekin ayrıntısıyla iki parçaya bölünür; "Gösterilecek kayıt yok." yalnız ilk parçada
    /// (<paramref name="bosMetin"/>) yazılır; gösterilen sorgu yüklenmediyse (başka süzgecin hatası) yazılmaz. Düğmenin ekran
    /// okuyucu adı çekin başlığı ve açık/kapalı durumudur: açık çek değişince iki parça yeniden doldurulur (SatirlariBol), ad da
    /// yenilenir.
    /// Düzeltme formunda düzenlenen çekin satırı vurgulanır (DuzenlenenCekId).</summary>
    private static View SatirListesi(CekTakipViewModel vm, string yol, bool bosMetin) => Liste<CekSatiri>(yol, s => vm.SecCommand.ExecuteAsync(s),
        "Ayrıntı", bosMetin: bosMetin, aciklama: s => $"{s.Baslik}, {(vm.Acik?.Id == s.Veri.Id ? "açık" : "kapalı")}",
        vurgu: (vm, nameof(vm.DuzenlenenCekId)), bosMetinGizleYolu: nameof(vm.SorguYuklenmedi));

    /// <summary>Hareket formu: genel hata formun en üstünde, alan hataları alanın altında (tasarım 2026-10-02 §1).</summary>
    private static View HareketFormu(CekTakipViewModel vm, View hataKutusu)
    {
        const string h = nameof(vm.HareketHatalari);
        return Goster(new VerticalStackLayout
        {
            Spacing = 12,
            Children =
            {
                hataKutusu,
                Alan("Tarih", Tarih(nameof(vm.HareketTarihi)), h, nameof(vm.HareketTarihi)),
                Alan("Tutar", Girdi(nameof(vm.HareketTutari), para: true), h, nameof(vm.HareketTutari)),
                Goster(Alan("Kasa", Secim(nameof(vm.KasaSecenekleri), nameof(vm.HareketKasasi), "."), h, nameof(vm.HareketKasasi)), nameof(vm.KasaGerekli)),
                Goster(Alan("Ciro edilen", Girdi(nameof(vm.Karsi)), h, nameof(vm.Karsi)), nameof(vm.KarsiGerekli)),
                Goster(Alan("Hesaba geçen tutar", Girdi(nameof(vm.NetTutar), para: true), h, nameof(vm.NetTutar)), nameof(vm.NetGerekli)),
                Bagli(nameof(vm.MasrafMetni)), Birincil(Dugme("Hareketi kaydet", nameof(vm.HareketKaydetCommand))),
            },
        }, nameof(vm.HareketFormuAcik));
    }

    private View Ayrinti(CekTakipViewModel vm, View hareketFormu)
    {
        var duzenleme = new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                Cipler(nameof(vm.HareketCipleri), nameof(vm.SecHareketCommand)), hareketFormu,
                Goster(Tehlikeli(Tikla("Son hareketi geri al", () => OnayliAsync("Son hareketi geri al", "Çekin son hareketi silinir; kasa etkisi de kalkar.", vm.GeriAlAsync))),
                    nameof(vm.GeriAlinabilir)),
                Dugme("Çeki düzelt", nameof(vm.DuzeltCommand)),
            },
        };
        var sil = Tehlikeli(new Button { Text = "Çeki sil", HorizontalOptions = LayoutOptions.Start });
        sil.Clicked += async (_, _) => await SilmeOnayi.GosterAsync(this, sil, vm.AcikOzet, vm.SilAsync);
        duzenleme.Add(sil);
        return Goster(new Border
        {
            Style = (Style)Application.Current!.Resources["CardForm"],
            Content = new VerticalStackLayout
            {
                Spacing = 14,
                Children = { BagliBuyuk(nameof(vm.AcikOzet)), Liste<CekHareketSatiri>(nameof(vm.Hareketler)), Editor(duzenleme) },
            },
        }, nameof(vm.CekAcik));
    }

    private async Task OnayliAsync(string baslik, string metin, Func<Task> islem)
    {
        if (await DisplayAlertAsync(baslik, metin, "Devam", "Vazgeç"))
            await islem();
    }

    /// <summary>Çek / senet formu: başlık düzenleme modunu söyler; genel hata formun en üstünde, alan hataları alanın altında
    /// (tasarım 2026-10-02 §1-2; ÇK-01).</summary>
    private static View Form(CekTakipViewModel vm, View hataKutusu)
    {
        const string h = nameof(vm.Hatalar);
        var konum = Alan("Konum", Secim(nameof(vm.KonumSecenekleri), nameof(vm.Konum)));
        konum.SetBinding(IsVisibleProperty, nameof(vm.FormVerilen), converter: new Converters.TersIseConverter());
        var ayni = Goster(new VerticalStackLayout
        {
            Spacing = 8,
            Children = { BagliHata(nameof(vm.AyniCekUyarisi)), Dugme("Yine de kaydet", nameof(vm.YineDeKaydetCommand)) },
        }, nameof(vm.AyniCekVar));
        var baslik = Bagli(nameof(vm.FormBasligi));
        baslik.FontAttributes = FontAttributes.Bold;
        var kaydet = Birincil(Dugme("Kaydet", nameof(vm.KaydetCommand)));
        kaydet.SetBinding(Button.TextProperty, nameof(vm.KaydetMetni));
        var kart = Kart("Çek bilgileri",
            baslik, hataKutusu,
            Alan("Tür", Secim(nameof(vm.TurSecenekleri), nameof(vm.FormTur))), Alan("Yön", Secim(nameof(vm.YonSecenekleri), nameof(vm.FormYon))),
            Alan("Numara", Girdi(nameof(vm.No)), h, nameof(vm.No)),
            Alan("Banka", Girdi(nameof(vm.Banka)), h, nameof(vm.Banka)),
            Alan("Kişi", Girdi(nameof(vm.Kisi)), h, nameof(vm.Kisi)),
            Alan("Tutar", Girdi(nameof(vm.Tutar), para: true), h, nameof(vm.Tutar)),
            Alan("Vade", Tarih(nameof(vm.Vade)), h, nameof(vm.Vade)),
            Goster(Alan("Ödeneceği kasa", Secim(nameof(vm.CekKasaSecenekleri), nameof(vm.CekKasasi), "."), h, nameof(vm.CekKasasi)), nameof(vm.FormVerilen)),
            konum, Onay("Teminat çeki", nameof(vm.Teminat)), Alan("Not", Girdi(nameof(vm.Not)), h, nameof(vm.Not)),
            ayni, DugmeSatiri(kaydet, Dugme("Vazgeç", nameof(vm.FormuKapatCommand))));
        return kart;
    }
}
