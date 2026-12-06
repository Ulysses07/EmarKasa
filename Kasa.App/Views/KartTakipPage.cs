using System.Diagnostics;
using System.Globalization;
using Kasa.App.Controls;
using Kasa.App.Core;
using Microsoft.Maui.Layouts;
using static Kasa.App.Views.TakipUi;

namespace Kasa.App.Views;

/// <summary>
/// Kredi kartları (docs/specs/2026-09-30-masaustu-menu-ve-kartlar.md §2): kartlar banka rengindeki kutulardır (KartKutusu);
/// kutuya tıklanınca kartın ayrıntısı kutunun satırının hemen altında tam genişlikte açılır (KartIzgarasi). Ayrıntı yukarıdan
/// aşağıya: özet, düğmeler (editör), tek form alanı (editör) ve Ekstreler / Harcamalar / Ödemeler sekmeleri. Açık kart, açık form
/// ve seçili sekme modeldedir (KartTakipViewModel.AcikKartId, AcikForm, SeciliSekme). Formların alanları, önizlemeleri, benzer
/// kayıt uyarıları, onay kutuları ve iletileri önceki tek sayfalık düzendekiyle aynıdır; yalnız yerleri değişti. Önceki sayfada
/// ayrı kartlar olan "Kullanım durumu" ve "Eski borç devri" Kartı düzenle formundadır. Izgara ve ayrıntı Govde'nin içindedir:
/// model meşgulken (kayıt sürerken) kutular, düğmeler ve form kapalıdır, açık kart değiştirilemez.
/// </summary>
public sealed class KartTakipPage : TakipSayfasi<KartTakipViewModel>, IQueryAttributable
{
    private const string KasaNotu = "Kart borcu kasadan, ödemeyi kaydedince düşer.";
    private const string AcilisNotu = "Bilinen kanal paylarını girin.";
    private const string GecisNotu = "Bankanızdaki kalan borcu girin. Kasada önceden sayılan kısım, sistemin eski kuralla kasadan düştüğü/düşeceği borçtur; "
        + "siz değiştirmedikçe alan kalan borç ile sistem kart borcunun küçüğünü izler. Önizleme farklı bir tutar önerirse "
        + "\"Önerilen tutarla yeniden önizle\" ile uygulayabilirsiniz. Önerilenin altı yalnız açılış borcu kasadan ayrıca ödenecekse girilebilir. "
        + "Girdiler değişirse geçiş, yeni önizleme alınmadan onaylanamaz. Bu işlem yeni harcama oluşturmaz.";
    private const string EkstreNotu = "Tutar ve tarihleri bankanın ekstresinden girin.";
    private const string MasrafNotu = "Bankanın bildirdiği tutarı girin. Seçilen kesilmiş ekstre ve önceki ekstrelerin kalan borcuna göre kanallara dağıtılır; "
        + "ileri taksitler ağırlığa katılmaz. Bilinmeyen kanal payı varsa kaydetmeden önce düzeltilmelidir.";
    private const string HarcamaNotu = "Alışlar ya da İşlemler'de girilen harcamayı tekrar girmeyin. İade için eksi tutar yazın.";
    private const string HarcamaPayNotu = "Bilinen kanal paylarını girin.";
    private const string DevirNotu = "Devrin ödemesi kasada önceden sayılan kısım kadar kasadan ikinci kez düşmez; devre yapılan iadenin önceden sayılmış kısmı "
        + "iade tarihinde kasaya döner. Hatalı devir iptal edilmez: düzeltme etkin devri iptal edip aynı tarihle yeni tutarı yazar, gerekçe denetim izine kaydedilir.";

    private readonly SorguSecimi _secim = new("KartId");
    private int? _gosterilenKartId;
    private readonly View _ayrinti;
    private readonly View _formAlani;
    /// <summary>Formun tepesindeki hata satırı (FormHatasi): uzun formun altındaki düğmeden gelen hata görünür yere kaydırılır.</summary>
    private readonly Label _formHataSatiri;
    /// <summary>Kart bilgileri ve ödeme formlarının genel hata kutuları (KartHatalari.Genel, OdemeHatalari.Genel; tasarım 2026-10-02 §1).</summary>
    private readonly View _kartHataKutusu, _odemeHataKutusu;
    /// <summary>Ödeme önizlemesi ve "Onayla ve kaydet" düğmesi: önizleme belirince bu blok bütün olarak görünür yere kaydırılır (G-2).</summary>
    private readonly View _odemeOnayBlogu;

    /// <summary>Kart bildirimine tıklanınca //kartlar?KartId={id}: sayfa zaten açıkken istek hemen, değilse sayfa belirirken uygulanır
    /// (SorguSecimi).</summary>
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

    /// <summary>Bekleyen kart seçimi; yükleme hatası günlüğe yazılır, sayfa yine açılır (OnAppearing async void'dir, yakalanmayan
    /// istisna WinUI sürecini çökertir).</summary>
    private async Task SecimiUygulaAsync()
    {
        try
        {
            await _secim.UygulaAsync(Vm.YukleAsync, () => Vm.VeriHazir && Vm.Hata is null, Vm.IdIleSec);
        }
        catch (Exception ex) { Debug.WriteLine($"Kart bildirimi seçimi başarısız: {ex}"); }
    }

    public KartTakipPage(KartTakipViewModel vm) : base(vm, "Kartlar", vm.YukleAsync, nameof(vm.SayfaHatasi))
    {
        _formHataSatiri = BagliHata(nameof(vm.FormHatasi));
        _kartHataKutusu = FormHatasi(nameof(vm.KartHatalari) + ".Genel");
        _odemeHataKutusu = FormHatasi(nameof(vm.OdemeHatalari) + ".Genel");
        _odemeOnayBlogu = new VerticalStackLayout
        {
            Spacing = 12,
            Children =
            {
                Bagli(nameof(vm.OdemeOnizleme)),
                Goster(Birincil(Dugme("Onayla ve kaydet", nameof(vm.OdemeKaydetCommand))), nameof(vm.OdemeOnizlemeGuncel)),
            },
        };
        _formAlani = FormAlani(vm);
        _ayrinti = new Border
        {
            Style = (Style)Application.Current!.Resources["CardForm"],
            Content = new VerticalStackLayout
            {
                Spacing = 18,
                Children =
                {
                    Goster(Ozet(vm), nameof(vm.KartSecili)),
                    Editor(Dugmeler(vm), nameof(vm.KartSecili)),
                    Editor(_formAlani, nameof(vm.FormAcik)),
                    Goster(Sekmeler(vm), nameof(vm.KartSecili)),
                },
            },
        };
        // Ayrıntının görünürlüğünü ızgara yönetir (açık kutu varken); burada ayrıca bağlanmaz.
        var izgara = new KartIzgarasi { Ayrinti = _ayrinti };
        izgara.SetBinding(KartIzgarasi.ItemsSourceProperty, nameof(vm.Kartlar));
        izgara.SetBinding(KartIzgarasi.SecCommandProperty, nameof(vm.KutuSecCommand));
        izgara.SetBinding(KartIzgarasi.YeniCommandProperty, nameof(vm.YeniKartAcCommand));
        izgara.SetBinding(KartIzgarasi.YeniGorunurProperty, nameof(vm.EditorMu));
        izgara.SetBinding(KartIzgarasi.AcikKartIdProperty, nameof(vm.AcikKartId));
        izgara.SetBinding(KartIzgarasi.YeniAcikProperty, nameof(vm.YeniKartFormuAcik));
        // Önceki "Kartlar" listesinin boş durum iletisi: kart yokken (izleyicide ızgara tamamen boş kalır) gösterilir.
        var bos = Metin("Gösterilecek kayıt yok.");
        bos.SetBinding(IsVisibleProperty, $"{nameof(vm.Kartlar)}.{nameof(vm.Kartlar.Count)}", converter: new SifirIse());
        Govde.Add(bos);
        Govde.Add(izgara);
        // Başka bir kart açılınca (kutu ya da sayfa belirirken IdIleSec) ayrıntısı, form açılınca form; form hatası yazılınca
        // formun tepesindeki hata satırı, sayfa hatası ya da ileti (başarılı kayıt) yazılınca sayfa başındaki satırı görünür yere
        // kaydırılır (yalnız görünmüyorsa). Aynı kartın kayıttan sonra güncellenmesi (AcikKartId yine bildirilir) ve kartın
        // kapanması kaydırmaz; yeni kart formu AcikForm üzerinden kaydırılır. Yalnız son istek kaydırır.
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.AcikKartId) && vm.AcikKartId != _gosterilenKartId)
            {
                _gosterilenKartId = vm.AcikKartId;
                if (vm.AcikKartId is not null)
                    Gorunur.Yap(_ayrinti, AyrintiKaydirmasi);
            }
            else if (e.PropertyName == nameof(vm.AcikForm) && vm.FormAcik)
            {
                Gorunur.Yap(_formAlani, KaydirmaHesabi.FormKaydirmasi);
            }
            else if (e.PropertyName == nameof(vm.FormHatasi) && !string.IsNullOrWhiteSpace(vm.FormHatasi))
            {
                Gorunur.Yap(_formHataSatiri, KaydirmaHesabi.FormKaydirmasi);
            }
            else if (e.PropertyName == nameof(vm.SayfaHatasi) && !string.IsNullOrWhiteSpace(vm.SayfaHatasi))
            {
                Gorunur.Yap(HataSatiri, KaydirmaHesabi.FormKaydirmasi);
            }
            else if (e.PropertyName == nameof(vm.Mesaj) && !string.IsNullOrWhiteSpace(vm.Mesaj))
            {
                Gorunur.Yap(MesajSatiri, KaydirmaHesabi.FormKaydirmasi);
            }
            else if (e.PropertyName == nameof(vm.OdemeOnizlemeGuncel) && vm.OdemeOnizlemeGuncel)
            {
                Gorunur.Yap(_odemeOnayBlogu, KaydirmaHesabi.FormKaydirmasi);
            }
        };
        // Kaydetme başarısız olunca ilk hatalı alana (yoksa formun genel hata kutusuna) kaydırılır ve odaklanılır (tasarım §1).
        vm.KartHatalari.GosterIstendi += (_, _) => Gorunur.HatayaGit(_formAlani, vm.KartHatalari, _kartHataKutusu);
        vm.OdemeHatalari.GosterIstendi += (_, _) => Gorunur.HatayaGit(_formAlani, vm.OdemeHatalari, _odemeHataKutusu);
    }

    /// <summary>Ayrıntı: üstü görünür alandaysa kaydırılmaz (kutular görünür kalır), değilse üstü görünür alanın başına gelir.</summary>
    private static double? AyrintiKaydirmasi(double ust, double yukseklik, double kaydirmaY, double gorunurYukseklik)
        => KaydirmaHesabi.BasaKaydirilmali(ust, kaydirmaY, gorunurYukseklik) ? ust : null;

    // ---- Özet ----

    private static View Ozet(KartTakipViewModel vm)
    {
        // İlk sürüm geçiş kalıntısı (web'deki notice): tahmini kasa farkı varsa koyu kırmızı, yalnız düşüş tarihi farklıysa bilgi.
        var gecisUyarisi = Bagli(nameof(vm.GecisUyarisi));
        gecisUyarisi.FontAttributes = FontAttributes.Bold;
        gecisUyarisi.Triggers.Add(new DataTrigger(typeof(Label))
        {
            Binding = new Binding(nameof(vm.GecisUyarisiTehlikeli)),
            Value = true,
            Setters = { new Setter { Property = Label.TextColorProperty, Value = (Color)Application.Current!.Resources["Neg"] } }
        });
        return new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                Baslik("Kart ayrıntısı"),
                BagliBuyuk(nameof(vm.KartOzeti)),
                Goster(AltBolum("Geçiş uyarısı", gecisUyarisi), nameof(vm.GecisUyarisi), true),
                AltBolum("Kanalların kalan kart borcu", Bagli(nameof(vm.KanalBorcOzeti)), Metin(KasaNotu)),
                Goster(AltBolum("Eski karttan geçiş", Bagli(nameof(vm.GecisKaydi))), nameof(vm.GecisKaydi), true),
            },
        };
    }

    // ---- Düğmeler ----

    private static View Dugmeler(KartTakipViewModel vm) => new VerticalStackLayout
    {
        Children =
        {
            Goster(DugmeSirasi(FormDugmesi("Ödeme kaydet", KartFormu.Odeme), FormDugmesi("Harcama ekle", KartFormu.Harcama),
                FormDugmesi("Faiz ve masraf", KartFormu.Masraf), FormDugmesi("Kartı düzenle", KartFormu.KartBilgisi)), nameof(vm.YeniTakip)),
            Goster(DugmeSirasi(FormDugmesi("Yeni takibe al", KartFormu.Gecis), FormDugmesi("Kartı düzenle", KartFormu.KartBilgisi)),
                nameof(vm.EskiTakip)),
        },
    };

    /// <summary>Formu açan düğme (TakipUi.FormDugmesi): açık formun düğmesi vurgulanır, genişliği değişmez.</summary>
    private static Button FormDugmesi(string metin, KartFormu form, bool birincil = false)
        => TakipUi.FormDugmesi(metin, nameof(KartTakipViewModel.FormAcCommand), form, nameof(KartTakipViewModel.AcikForm), birincil);

    private static FlexLayout DugmeSirasi(params Button[] dugmeler)
    {
        var sira = new FlexLayout { Wrap = FlexWrap.Wrap };
        foreach (var dugme in dugmeler)
        {
            dugme.Margin = new Thickness(0, 0, 10, 10);
            sira.Add(dugme);
        }
        return sira;
    }

    // ---- Form alanı: aynı anda tek form (AcikForm); hata formun içinde (FormHatasi) ----

    private View FormAlani(KartTakipViewModel vm)
    {
        var vazgec = Dugme("Vazgeç", nameof(vm.VazgecCommand));
        vazgec.Style = (Style)Application.Current!.Resources["BtnSecondary"];
        return new VerticalStackLayout
        {
            Spacing = 14,
            Children =
            {
                new BoxView { Style = (Style)Application.Current!.Resources["TakipAyirici"] },
                Goster(_formHataSatiri, nameof(vm.FormHatasi), true),
                Durumda(KartBilgileri(vm), nameof(vm.AcikForm), KartFormu.KartBilgisi),
                Durumda(Odeme(vm, _odemeHataKutusu, _odemeOnayBlogu), nameof(vm.AcikForm), KartFormu.Odeme),
                Durumda(Harcama(vm), nameof(vm.AcikForm), KartFormu.Harcama),
                Durumda(Masraf(vm), nameof(vm.AcikForm), KartFormu.Masraf),
                Durumda(Ekstre(vm), nameof(vm.AcikForm), KartFormu.Ekstre),
                Durumda(Gecis(vm), nameof(vm.AcikForm), KartFormu.Gecis),
                vazgec,
            },
        };
    }

    /// <summary>Kart bilgileri formu (yeni kart ve "Kartı düzenle"): başlık modu söyler ("Yeni kart" / "Düzenleniyor: Bonus"); genel
    /// hata formun en üstünde, alan hataları alanın altında (tasarım 2026-10-02 §1-2; KR-04).</summary>
    private View KartBilgileri(KartTakipViewModel vm)
    {
        const string h = nameof(vm.KartHatalari);
        var acilis = new VerticalStackLayout
        {
            Spacing = 12,
            Children =
            {
                Alan("Açılış tarihi", Tarih(nameof(vm.AcilisTarihi))), Alan("Açılış borcu", Girdi(nameof(vm.AcilisBorc), true), h, nameof(vm.AcilisBorc)),
                Metin(AcilisNotu), Paylar(vm.AcilisPaylari, () => vm.PayEkle(vm.AcilisPaylari)),
            },
        };
        // Yanlış girilen takipteki kart silinir (docs/specs/2026-11-30-kredi-karti-silme.md): tek pencere hem uyarır hem gerekçe ister.
        // Kart pencere açılmadan yakalanır: pencere açıkken bildirim başka kartı seçerse uyarıda adı geçmeyen kart silinmez.
        var sil = Tehlikeli(new Button { Text = "Kartı sil" });
        sil.Clicked += async (_, _) =>
        {
            if (vm.Secili is not { } kart)
                return;
            sil.IsEnabled = false;
            try
            {
                await vm.GerekceyleAsync(() => DisplayPromptAsync("Kartı sil",
                    $"{kart.Ad}: kart, açılış borcu, ekstreleri ve iptal edilmiş hareketleri silinecek. " +
                    "PDF İçe Aktarma'daki ekstreleri ve satırları da silinecek. Bu işlem geri alınamaz. Silme nedenini yazın.",
                    "Sil", "Vazgeç", maxLength: 2000), (gerekce, oturum) => vm.SilAsync(kart, gerekce, oturum));
            }
            finally { sil.IsEnabled = true; }
        };
        var durum = AltBolum("Kullanım durumu", DugmeSatiri(Tikla("Durumu değiştir",
            () => GerekceyleAsync("Kartın kullanım durumunu değiştir", (gerekce, _) =>
            {
                vm.Gerekce = gerekce;
                return vm.DurumDegistirAsync();
            })), Goster(sil, nameof(vm.YeniTakip))));
        var baslik = Bagli(nameof(vm.KartFormuBasligi));
        baslik.Style = (Style)Application.Current!.Resources["LblTakipKartBaslik"];
        var kaydet = Birincil(Dugme("Kartı kaydet", nameof(vm.KaydetCommand)));
        kaydet.SetBinding(Button.TextProperty, nameof(vm.KartKaydetMetni));
        return new VerticalStackLayout
        {
            Spacing = 12,
            Children =
            {
                baslik, _kartHataKutusu,
                Alan("Kart adı", Girdi(nameof(vm.Ad)), h, nameof(vm.Ad)), Alan("Limit", Girdi(nameof(vm.Limit), true), h, nameof(vm.Limit)),
                Alan("Hesap kesim günü", Girdi(nameof(vm.KesimGunu), sayi: true), h, nameof(vm.KesimGunu)),
                Alan("Son ödeme günü", Girdi(nameof(vm.SonOdemeGunu), sayi: true), h, nameof(vm.SonOdemeGunu)),
                Goster(acilis, nameof(vm.YeniKart)), kaydet,
                Goster(durum, nameof(vm.KartSecili)), Goster(Devir(vm), nameof(vm.GecisKaydi), true),
            },
        };
    }

    private static View Devir(KartTakipViewModel vm)
    {
        // Geçişli kartın eski borç devri (web'deki "Eski borç devri" bölümü): okunur, engeli yoksa gerekçeyle düzeltilir.
        var devirFormu = new VerticalStackLayout
        {
            Spacing = 12,
            Children =
            {
                Alan("Doğru kalan borç", Girdi(nameof(vm.DevirKalanBorc), true)),
                Alan("Bu borcun kasada önceden sayılmış kısmı", Girdi(nameof(vm.DevirOncedenSayilan), true)),
                Paylar(vm.DevirPaylari, () => vm.PayEkle(vm.DevirPaylari)), Alan("Düzeltme gerekçesi", Girdi(nameof(vm.DevirAciklama))),
                Dugme("Devri düzelt", nameof(vm.DevirDuzeltCommand)),
            },
        };
        return AltBolum("Eski borç devri", Yardim(DevirNotu), Dugme("Devir bilgisini göster", nameof(vm.DevirYukleCommand)),
            Bagli(nameof(vm.DevirOzeti)), Goster(devirFormu, nameof(vm.DevirDuzeltilebilir)));
    }

    /// <summary>Kart ödemesi (KR-01): tek "Ödemeyi kontrol et" düğmesi önce eksik alanı söyler, alanlar tamsa kanal paylarını gösterir
    /// ve "Onayla ve kaydet" belirir; önizlemeden sonra tutar, tarih, ekstre ya da not değişirse "Onayla ve kaydet" kalkar.
    /// <paramref name="onayBlogu"/> önizleme metni ve "Onayla ve kaydet" düğmesidir.</summary>
    private static View Odeme(KartTakipViewModel vm, View hataKutusu, View onayBlogu)
    {
        const string h = nameof(vm.OdemeHatalari);
        return Form("Kart ödemesi kaydet", hataKutusu,
            Alan("Tarih", Tarih(nameof(vm.OdemeTarihi)), h, nameof(vm.OdemeTarihi)),
            Alan("Tutar", Girdi(nameof(vm.OdemeTutari), true), h, nameof(vm.OdemeTutari)),
            KalanBorcSatiri(vm),
            Alan("Ekstre", Secim(nameof(vm.OdemeEkstreSecenekleri), nameof(vm.OdemeSecimi))),
            Alan("Not", Girdi(nameof(vm.OdemeNotu)), h, nameof(vm.OdemeNotu)),
            Dugme("Ödemeyi kontrol et", nameof(vm.OdemeOnizleCommand)), onayBlogu,
            Benzerlik(nameof(vm.OdemeBenzerlik), nameof(vm.OdemeyiAyriKaydetCommand)));
    }

    /// <summary>Tutar alanının altında "Kalan borç 700,00 ₺ · doldur": seçilen ekstrenin (ya da en eski açık ekstrelerin) kalan borcu;
    /// "doldur" tutarı o borca eşitler (D8). Açık ekstre yokken satır görünmez.</summary>
    private static View KalanBorcSatiri(KartTakipViewModel vm)
    {
        var doldur = new Button { Text = "doldur", HorizontalOptions = LayoutOptions.Start, Style = (Style)Application.Current!.Resources["BtnLink"] };
        doldur.SetBinding(Button.CommandProperty, nameof(vm.OdemeKalaniDoldurCommand));
        SemanticProperties.SetDescription(doldur, "Tutarı kalan borca doldur");
        var satir = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center, Children = { BagliMetin(nameof(vm.OdemeKalanMetni)), Metin("·"), doldur } };
        return Goster(satir, nameof(vm.OdemeKalanVar));
    }

    private static View Harcama(KartTakipViewModel vm) => Form("Harcama ekle",
        Metin(HarcamaNotu),
        Alan("Tarih", Tarih(nameof(vm.HarcamaTarihi))), Alan("Açıklama", Girdi(nameof(vm.HarcamaAciklama))),
        Alan("Tutar", Girdi(nameof(vm.HarcamaTutari), true)), Alan("Taksit sayısı", Girdi(nameof(vm.TaksitSayisi), sayi: true)),
        Onay("İlk hesap kesim tarihini belirle", nameof(vm.IlkKesimVar)), Goster(Alan("İlk kesim tarihi", Tarih(nameof(vm.IlkKesimTarihi))), nameof(vm.IlkKesimVar)),
        Goster(Alan("İade edilen harcama", Secim(nameof(vm.IadeKaynaklari), nameof(vm.IadeKaynagi), "Baslik")), nameof(vm.IadeGirisi)),
        Goster(new VerticalStackLayout
        {
            Spacing = 10,
            Children = { Metin(HarcamaPayNotu), Paylar(vm.HarcamaPaylari, () => vm.PayEkle(vm.HarcamaPaylari)) }
        }, nameof(vm.HarcamaGirisi)),
        Birincil(Dugme("Kart hareketini kaydet", nameof(vm.HarcamaKaydetCommand))),
        Benzerlik(nameof(vm.HarcamaBenzerlik), nameof(vm.HarcamayiAyriKaydetCommand)));

    private static View Masraf(KartTakipViewModel vm) => Form("Faiz ve masrafı kalan borca dağıt",
        Yardim(MasrafNotu),
        Alan("Kesilmiş açık ekstre", Secim(nameof(vm.MasrafEkstreleri), nameof(vm.MasrafEkstresi))),
        Alan("Tarih", Tarih(nameof(vm.MasrafTarihi))), Alan("Faiz ve masraf tutarı", Girdi(nameof(vm.MasrafTutari), true)),
        Alan("Açıklama", Girdi(nameof(vm.MasrafAciklama))),
        Dugme("Kanal dağılımını göster", nameof(vm.MasrafOnizleCommand)), Bagli(nameof(vm.MasrafOnizleme)),
        Birincil(Dugme("Gösterilen masrafı kaydet", nameof(vm.MasrafKaydetCommand))));

    private static View Ekstre(KartTakipViewModel vm) => Form("Ekstre bilgisi",
        Metin(EkstreNotu),
        Alan("Son ödeme tarihi", Tarih(nameof(vm.EkstreSonOdeme))),
        Onay("Banka asgari ödeme tutarı girildi", nameof(vm.AsgariVar)), Alan("Asgari ödeme", Girdi(nameof(vm.AsgariTutar), true)),
        Alan("Açıklama", Girdi(nameof(vm.Gerekce))), Birincil(Dugme("Ekstreyi kaydet", nameof(vm.EkstreKaydetCommand))));

    private static View Gecis(KartTakipViewModel vm)
    {
        // Kabul edilemez önizlemede (KabulEdilebilir=false) onay kutusu ve düğme kapalıdır; neden kırmızı yazılır.
        var gecisEngeli = BagliHata(nameof(vm.GecisEngeli));
        var gecisOnayi = Onay("Gösterilen kasa ve kanal etkisini inceledim; geçişi onaylıyorum.", nameof(vm.GecisOnay));
        gecisOnayi.SetBinding(VisualElement.IsEnabledProperty, nameof(vm.GecisOnaylanabilir));
        // Sunucu farklı bir tutar önerirse alana kendiliğinden yazılmaz; web'deki gibi açık eylemle uygulanıp yeniden önizlenir.
        var gecisOnerisi = new Button { HorizontalOptions = LayoutOptions.Start, Style = (Style)Application.Current!.Resources["BtnSecondary"] };
        gecisOnerisi.SetBinding(Button.TextProperty, nameof(vm.GecisOneriMetni));
        gecisOnerisi.SetBinding(Button.CommandProperty, nameof(vm.OnerilenleGecisOnizleCommand));
        return Form("Eski kartı yeni takibe al",
            Metin("Bankadaki kalan borcu girin."), Yardim(GecisNotu),
            Alan("Geçiş tarihi", Tarih(nameof(vm.GecisTarihi))), Alan("Kalan kart borcu", Girdi(nameof(vm.GecisKalanBorc), true)),
            Alan("Bu borcun kasada önceden sayılmış kısmı", Girdi(nameof(vm.OncedenSayilan), true)),
            Paylar(vm.GecisPaylari, () => vm.PayEkle(vm.GecisPaylari)), Alan("Geçiş açıklaması", Girdi(nameof(vm.GecisAciklama))),
            Dugme("Geçiş farkını göster", nameof(vm.GecisOnizleCommand)), Bagli(nameof(vm.GecisOnizleme)),
            Goster(gecisEngeli, nameof(vm.GecisEngeli), true), Goster(gecisOnerisi, nameof(vm.GecisOneriVar)), gecisOnayi,
            Birincil(Dugme("Yeni takibi aç", nameof(vm.GecisiOnaylaCommand))));
    }

    // ---- Sekmeler ----

    private View Sekmeler(KartTakipViewModel vm)
    {
        var sekmeler = new CipGrubu();
        sekmeler.SetBinding(BindableLayout.ItemsSourceProperty, nameof(vm.Sekmeler));
        sekmeler.SetBinding(CipGrubu.SecCommandProperty, nameof(vm.SekmeSecCommand));
        var ekstreler = Liste<EkstreSatiri>(nameof(vm.Ekstreler), s =>
        {
            vm.EkstreSecCommand.Execute(s);
            return Task.CompletedTask;
        }, "Ekstreyi düzenle", _ => vm.EditorMu && vm.YeniTakip, olumsuz: s => s.Gecikti);
        // Eski borç devri iptal edilmez ("Eski borç devri" bölümünden düzeltilir); kilitli avans dağıtımı da ayrıca iptal edilmez.
        var harcamalar = Liste<HarcamaSatiri>(nameof(vm.Harcamalar), s => HarcamayiAcAsync(vm, s), "Hareketi iptal et",
            s => vm.EditorMu && vm.YeniTakip && !vm.DevirSatiri(s) && (!s.Veri.Iptal || s.Veri.EkstreKayitId is not null),
            s => s.Veri.EkstreKayitId is not null ? "Kaynak PDF" : "Hareketi iptal et");
        var odemeler = Liste<KartOdemeSatiri>(nameof(vm.Odemeler), s => OdemeyiAcAsync(vm, s), "Ödemeyi iptal et",
            s => vm.EditorMu && vm.YeniTakip && !s.AvansDagitimi && (!s.Veri.Iptal || s.Veri.EkstreKayitId is not null),
            s => s.Veri.EkstreKayitId is not null ? "Kaynak PDF" : "Ödemeyi iptal et");
        return new VerticalStackLayout
        {
            Spacing = 12,
            Children =
            {
                new BoxView { Style = (Style)Application.Current!.Resources["TakipAyirici"] },
                sekmeler,
                Durumda(ekstreler, nameof(vm.SeciliSekme), KartSekmesi.Ekstreler),
                Durumda(harcamalar, nameof(vm.SeciliSekme), KartSekmesi.Harcamalar),
                Durumda(odemeler, nameof(vm.SeciliSekme), KartSekmesi.Odemeler),
            },
        };
    }

    private async Task HarcamayiAcAsync(KartTakipViewModel vm, HarcamaSatiri s)
    {
        if (!vm.EditorMu)
            return;
        if (s.Veri.EkstreKayitId is { } id)
        {
            await Shell.Current.GoToAsync($"//ekstreaktar?KayitId={id}");
            return;
        }
        await GerekceyleAsync("Kart hareketini iptal et", (gerekce, _) =>
        {
            vm.Gerekce = gerekce;
            return vm.HarcamaIptalAsync(s);
        });
    }

    private async Task OdemeyiAcAsync(KartTakipViewModel vm, KartOdemeSatiri s)
    {
        if (!vm.EditorMu)
            return;
        if (s.Veri.EkstreKayitId is { } id)
        {
            await Shell.Current.GoToAsync($"//ekstreaktar?KayitId={id}");
            return;
        }
        await GerekceyleAsync("Kart ödemesini iptal et", (gerekce, _) =>
        {
            vm.Gerekce = gerekce;
            return vm.OdemeIptalAsync(s);
        });
    }

    // ---- Yapı taşları ----

    private static Label Baslik(string metin) => new() { Text = metin, Style = (Style)Application.Current!.Resources["LblTakipKartBaslik"] };

    /// <summary>Form: kart başlığı stilinde başlık ve alanlar (önceki sayfadaki kartın içeriği).</summary>
    private static VerticalStackLayout Form(string baslik, params View[] icerik)
    {
        var form = new VerticalStackLayout { Spacing = 12 };
        form.Add(Baslik(baslik));
        foreach (var v in icerik)
            form.Add(v);
        return form;
    }

    /// <summary>Özet ya da form içindeki alt bölüm: kalın küçük başlık ve içerik.</summary>
    private static VerticalStackLayout AltBolum(string baslik, params View[] icerik)
    {
        var bolum = new VerticalStackLayout { Spacing = 8 };
        bolum.Add(new Label { Text = baslik, FontAttributes = FontAttributes.Bold, Style = (Style)Application.Current!.Resources["LblTakipKucuk"] });
        foreach (var v in icerik)
            bolum.Add(v);
        return bolum;
    }

    /// <summary>Görünüm yalnız bağlı durum <paramref name="deger"/> iken görünür (açık form, seçili sekme).</summary>
    private static View Durumda<TDurum>(View gorunum, string yol, TDurum deger) where TDurum : struct, Enum
    {
        gorunum.SetBinding(IsVisibleProperty, yol, converter: new AcikIseConverter(deger, true, false));
        return gorunum;
    }

    /// <summary>Sayı 0 ise true (boş liste iletisi).</summary>
    private sealed class SifirIse : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is 0;
        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
