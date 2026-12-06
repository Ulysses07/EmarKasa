using System.Diagnostics;
using Kasa.App.Core;
using static Kasa.App.Views.TakipUi;

namespace Kasa.App.Views;

/// <summary>Krediler. Kredi bildirimine tıklanınca //krediler?KrediId={id} ile açılır: liste yüklenir, kredi seçilir ve ayrıntısı
/// görünür yere kaydırılır. Sayfa zaten açıkken gelen istek hemen, değilse sayfa belirirken uygulanır (SorguSecimi; KartTakipPage
/// ile aynı desen).</summary>
public sealed class KrediTakipPage : TakipSayfasi<KrediTakipViewModel>, IQueryAttributable, Controls.IKisayolHedefi
{
    /// <summary>Ctrl+N "Kredi ekle", Ctrl+S yalnız yeni kredi formu açıkken kaydeder.</summary>
    public System.Windows.Input.ICommand? KisayolKomutu(Controls.Kisayol kisayol) => kisayol switch
    {
        Controls.Kisayol.Yeni => Vm.YeniCommand,
        Controls.Kisayol.Kaydet when Vm.YeniKredi => Vm.KaydetCommand,
        _ => null,
    };

    private readonly View _ozet;
    /// <summary>Yeni kredi formu ve genel hata kutusu: kaydetme başarısız olunca ilk hatalı alana kaydırılır (tasarım 2026-10-02 §1).</summary>
    private readonly View _yeniKredi, _hataKutusu;
    private readonly SorguSecimi _secim = new("KrediId");

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (_secim.Iste(query))
            _ = SecimiUygulaAsync();
    }

    protected override async void OnAppearing()
    {
        _secim.Gorunuyor = true;
        await SecimiUygulaAsync();
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        _secim.Gorunuyor = false;
        base.OnDisappearing();
    }

    /// <summary>Bekleyen kredi seçimi; yükleme hatası günlüğe yazılır, sayfa yine açılır (OnAppearing async void'dir,
    /// yakalanmayan istisna WinUI sürecini çökertir).</summary>
    private async Task SecimiUygulaAsync()
    {
        try
        {
            if (await _secim.UygulaAsync(Vm.YukleAsync, () => Vm.VeriHazir && Vm.Hata is null, Vm.IdIleSec))
                Gorunur.Yap(_ozet, KaydirmaHesabi.FormKaydirmasi);
        }
        catch (Exception ex) { Debug.WriteLine($"Kredi bildirimi seçimi başarısız: {ex}"); }
    }

    /// <summary>"İşlenen N taksit" satırı (KD-01): işlenmiş taksitleri katlar; tıklama ya da Enter listeyi açıp kapatır. İşlenen taksit
    /// yoksa görünmez. Açık/kapalı durum metinde ("· göster" / "· gizle") ve ekran okuyucu adında yazılıdır.</summary>
    private static View IslenenSatiri(KrediTakipViewModel vm)
    {
        var dugme = new Button { HorizontalOptions = LayoutOptions.Start, Style = (Style)Application.Current!.Resources["BtnLink"] };
        dugme.SetBinding(Button.TextProperty, nameof(vm.IslenenDugmeMetni));
        dugme.SetBinding(Button.CommandProperty, nameof(vm.IslenenleriGosterCommand));
        dugme.SetBinding(SemanticProperties.DescriptionProperty, nameof(vm.IslenenDugmeMetni));
        return Goster(dugme, nameof(vm.IslenenVar));
    }

    public KrediTakipPage(KrediTakipViewModel vm) : base(vm, "Krediler", vm.YukleAsync)
    {
        var ozet = Kart("Kredi ayrıntısı", BagliBuyuk(nameof(vm.KrediOzeti)));
        _ozet = ozet;
        // Kart başlığı seçili kredinin adıdır (KD-02); kart yalnız kredi seçiliyken görünür.
        ((Label)((VerticalStackLayout)ozet.Content!).Children[0]).SetBinding(Label.TextProperty, nameof(vm.KrediAyrintiBasligi));
        Govde.Add(Kart("Krediler",
            Liste<KrediTakipSatiri>(nameof(vm.Krediler), async s =>
            {
                await vm.SecCommand.ExecuteAsync(s);
                // "Forma dön" ile seçim değişmediyse kaydırma yapılmaz (görev 14-19 incelemesi). Ayrıntı kartı kredi seçilince
                // belirir: ortak GorunurYapici yerleşimi bekler, kart zaten görünüyorsa kaydırmaz (İZ-03).
                if (vm.Secili?.Id == s.Veri.Id)
                    Gorunur.Yap(ozet, KaydirmaHesabi.FormKaydirmasi);
            }, "Ayrıntı"),
            Editor(Dugme("Kredi ekle", nameof(vm.YeniCommand)))));
        // Ayrıntı kartı yalnız kredi seçiliyken görünür (form kapalıyken boş "yeni kredi" kartı kalmaz).
        Govde.Add(Goster(ozet, nameof(vm.KrediSecili)));
        const string h = nameof(vm.Hatalar);
        _hataKutusu = FormHatasi(h + ".Genel");
        _yeniKredi = Kart("Yeni kredi", _hataKutusu,
            Alan("Kredi adı", Girdi(nameof(vm.Ad)), h, nameof(vm.Ad)), Onay("Önceden çekilmiş kredi, kasaya girmesin", nameof(vm.MevcutKredi)),
            Alan("Çekilen tutar", Girdi(nameof(vm.CekilenTutar), true), h, nameof(vm.CekilenTutar)), Alan("Çekim tarihi", Tarih(nameof(vm.CekimTarihi))),
            Alan("İlk taksit tarihi", Tarih(nameof(vm.IlkTaksitTarihi))),
            Alan("Taksit sayısı", Girdi(nameof(vm.TaksitSayisi), sayi: true), h, nameof(vm.TaksitSayisi)),
            Alan("Aylık taksit tutarı", Girdi(nameof(vm.AylikOdeme), true), h, nameof(vm.AylikOdeme)),
            Yardim("Tek kanal seçerseniz tutarın tamamı o kanala gider. Birden fazla kanalda kredi girişi ve her taksit eşit, kuruşları korunarak "
                + "bölünür; seçili kanallar sonradan değişmez. Yeni kredi genel kasaya bir kez girer."),
            Alan("Kanallar", KanalSecimleri(nameof(vm.Kanallar)), h, nameof(vm.Kanallar)), Dugme("Tüm aktif kanalları seç", nameof(vm.TumKanallariSecCommand)),
            DugmeSatiri(Birincil(Dugme("Krediyi kaydet", nameof(vm.KaydetCommand))), Dugme("Vazgeç", nameof(vm.YeniKapatCommand))));
        vm.Hatalar.GosterIstendi += (_, _) => Gorunur.HatayaGit(_yeniKredi, vm.Hatalar, _hataKutusu);
        Govde.Add(Editor(_yeniKredi, nameof(vm.YeniKredi)));
        // Açılan yeni kredi formu görünür yere kaydırılır.
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.YeniKredi) && vm.YeniKredi)
                Gorunur.Yap(_yeniKredi, KaydirmaHesabi.FormKaydirmasi);
        };
        Govde.Add(Editor(Kart("Eski krediyi yeni takibe al",
            Yardim("Eski kredi çekimi ikinci kez genel kasaya girmez. Geçmiş kanal bakiyeleri değişmez; ileri taksitler seçtiğiniz kanallara bölünür."),
            Alan("Geçiş tarihi", Tarih(nameof(vm.GecisTarihi))), KanalSecimleri(nameof(vm.Kanallar)),
            Dugme("Tüm aktif kanalları seç", nameof(vm.TumKanallariSecCommand)), Alan("Geçiş açıklaması", Girdi(nameof(vm.GecisAciklama))),
            Dugme("Geçiş farkını göster", nameof(vm.GecisOnizleCommand)), Bagli(nameof(vm.GecisOnizleme)),
            Onay("Farkı inceledim, geçişi onaylıyorum.", nameof(vm.GecisOnay)),
            Birincil(Dugme("Yeni takibi aç", nameof(vm.GecisiOnaylaCommand)))),
            nameof(vm.EskiTakip)));
        Govde.Add(Goster(Kart("Taksit planı", Yardim("Kalan planlı ödeme kalan anapara değildir: bankadan anapara ve faiz ayrımı girilmediği için anapara tahmin edilmez."),
            IslenenSatiri(vm),
            Liste<TaksitSatiri>(nameof(vm.GorunenTaksitler), s => { vm.TaksitSecCommand.Execute(s); return Task.CompletedTask; }, "Düzenle", _ => vm.EditorMu && vm.YeniTakip,
                vurgu: (vm, nameof(vm.SiradakiTaksitId)))),
            nameof(vm.KrediSecili)));
        var tarihTutar = new VerticalStackLayout
        {
            Spacing = 12,
            Children = { Alan("Tarih", Tarih(nameof(vm.TaksitTarihi))), Alan("Tutar", Girdi(nameof(vm.TaksitTutari), true)),
            Onay("Bu taksidi plan değişikliğiyle iptal et", nameof(vm.TaksitIptal)) }
        };
        tarihTutar.SetBinding(IsEnabledProperty, nameof(vm.TaksitDuzenlenebilir));
        Govde.Add(Editor(Kart("Taksit bilgisi", Metin("İşlenmiş taksidin tarihi ve tutarı değiştirilemez."), tarihTutar,
            Alan("Not", Girdi(nameof(vm.TaksitNotu))), Alan("Değişiklik açıklaması", Girdi(nameof(vm.Gerekce))), Birincil(Dugme("Taksiti kaydet", nameof(vm.TaksitKaydetCommand)))),
            nameof(vm.DuzenlenenTaksit), nesne: true));
        Govde.Add(Editor(Kart("Erken kapama", Alan("Kapama tarihi", Tarih(nameof(vm.KapatmaTarihi))), Alan("Bankanın kapama tutarı", Girdi(nameof(vm.KapatmaTutari), true)),
            Alan("Kapama açıklaması", Girdi(nameof(vm.Gerekce))), Bagli(nameof(vm.KapatmaOzeti)),
            Onay("Kapama tutarını ve kalan taksitlerin iptalini onaylıyorum.", nameof(vm.KapatmaOnay)),
            DugmeSatiri(Birincil(Dugme("Erken kapamayı kaydet", nameof(vm.KapatCommand))), Dugme("Vazgeç", nameof(vm.KapamaKapatCommand)))),
            nameof(vm.KapamaGorunur)));
        // Erken kapama yanlışsa geri alınır (docs/specs/2026-12-05-kart-silme-geri-alma.md §4): önce sunucudan kaç taksidin döneceği
        // sorulur, sonra tek pencere hem uyarır hem gerekçe ister. Kredi pencere açılmadan yakalanır.
        var geriAl = Tehlikeli(new Button { Text = "Erken kapamayı geri al" });
        geriAl.Clicked += async (_, _) =>
        {
            if (vm.Secili is not { } kredi)
                return;
            geriAl.IsEnabled = false;
            try
            {
                if (await vm.KapamaGeriAlmaOnizleAsync(kredi) is not { } onizleme)
                    return;
                await vm.GerekceyleAsync(() => DisplayPromptAsync("Erken kapamayı geri al",
                    KrediTakipViewModel.KapamaGeriAlmaUyarisi(kredi.Ad, onizleme.GeriGelenSayisi), "Geri al", "Vazgeç", maxLength: 2000),
                    (gerekce, oturum) => vm.KapamaGeriAlAsync(kredi, gerekce, oturum), bosGerekceGecerli: true);
            }
            finally { geriAl.IsEnabled = true; }
        };
        Govde.Add(Editor(DugmeSatiri(Goster(Dugme("Erken kapama", nameof(vm.KapamaAcCommand)), nameof(vm.KapamaAcilabilir)),
            Goster(geriAl, nameof(vm.KapamaGeriAlinabilir))), nameof(vm.KapamaDugmeleriGorunur)));
        // Yanlış girilen kredi silinir (docs/specs/2026-11-30-kredi-silme.md): tek pencere hem uyarır hem gerekçe ister. Kredi pencere
        // açılmadan yakalanır: pencere açıkken bildirim başka krediyi seçerse uyarıda adı geçmeyen kredi silinmez.
        var sil = Tehlikeli(new Button { Text = "Krediyi sil" });
        sil.Clicked += async (_, _) =>
        {
            if (vm.Secili is not { } kredi)
                return;
            sil.IsEnabled = false;
            try
            {
                await vm.GerekceyleAsync(() => DisplayPromptAsync("Krediyi sil",
                    $"{kredi.Ad}: kredi, taksit planı ve kasaya etkisi silinecek. Bu işlem geri alınamaz. Silme nedenini yazın.",
                    "Sil", "Vazgeç", maxLength: 1000), (gerekce, oturum) => vm.SilAsync(kredi, gerekce, oturum));
            }
            finally { sil.IsEnabled = true; }
        };
        Govde.Add(Editor(Kart("Arşiv",
            DugmeSatiri(Tikla("Arşiv durumunu değiştir", () => GerekceyleAsync("Kredi arşiv durumunu değiştir", (gerekce, _) => { vm.Gerekce = gerekce; return vm.DurumDegistirAsync(); })),
                sil)),
            nameof(vm.KrediSecili)));
    }
}
