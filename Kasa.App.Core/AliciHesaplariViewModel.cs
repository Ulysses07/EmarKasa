using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kasa.ApiClient;

namespace Kasa.App.Core;

/// <summary>Alıcı hesapları (Ayarlar > Kullanıcılar; D11, eskiden Alışlar sayfasında): yalnız editör okur ve yazar. Her alıcı yalnız
/// kendi alışlarını görür. Şifre boşsa değişmez; pasifleştirme ya da şifre değişimi eski oturumu kapatır (sunucu). Silme gerekçeyle
/// ve onay penceresinden sonra gelir (<see cref="AliciSilAsync"/>). Oturum değişince liste ve form kalkar.</summary>
public partial class AliciHesaplariViewModel : OturumluViewModel
{
    private readonly IAlisApi _api;
    /// <summary>Alıcı hesabı silmenin tekrar anahtarı: yanıtı kaybolan ya da reddedilen silme aynı hesap ve gerekçeyle yeniden
    /// denenince aynı kimliği taşır. Başarıda ve oturum değişince sıfırlanır.</summary>
    private readonly TekrarAnahtari _silAnahtari = new();

    public AliciHesaplariViewModel(IAlisApi api, AuthViewModel auth) : base(auth) => _api = api;

    public ObservableCollection<AliciDto> Alicilar { get; } = new();

    [ObservableProperty] private int _aliciId;
    [ObservableProperty] private string _aliciKullanici = "";
    [ObservableProperty] private string _aliciAd = "";
    [ObservableProperty] private string _aliciSifre = "";
    [ObservableProperty] private bool _aliciAktif = true;

    /// <summary>Editör olmayan rolde hesap okunmaz; hata son başarılı listeyi silmez, eski işaretler.</summary>
    public Task YukleAsync() => !EditorMu
        ? Task.CompletedTask
        : VeriYukleAsync(async nesil =>
        {
            var liste = await _api.AlicilarAsync();
            if (!Gecerli(nesil))
                return;
            Alicilar.Clear();
            foreach (var alici in liste)
                Alicilar.Add(alici);
            Tamamlandi();
        });

    protected override void OturumTemizle()
    {
        Alicilar.Clear();
        _silAnahtari.Temizle();
        YeniAlici();
    }

    [RelayCommand] private void YeniAlici() { AliciId = 0; AliciKullanici = ""; AliciAd = ""; AliciSifre = ""; AliciAktif = true; }

    [RelayCommand]
    private void AliciDuzenle(AliciDto alici)
    { if (EditorMu) { AliciId = alici.Id; AliciKullanici = alici.Kullanici; AliciAd = alici.Ad; AliciAktif = alici.Aktif; AliciSifre = ""; } }

    [RelayCommand]
    private Task AliciKaydetAsync() => YurutAsync(async nesil =>
    {
        if (!EditorMu)
            return;
        if (string.IsNullOrWhiteSpace(AliciKullanici) || string.IsNullOrWhiteSpace(AliciAd))
        { Hata = "Alıcının adını ve kullanıcı adını yazın."; return; }
        if ((AliciId == 0 || AliciSifre.Length > 0) && AliciSifre.Length < 8)
        { Hata = "Yeni şifre en az 8 karakter olmalıdır."; return; }
        var g = new AliciYaz(AliciKullanici.Trim(), AliciAd.Trim(), AliciSifre.Length == 0 ? null : AliciSifre, AliciAktif);
        var alici = AliciId == 0 ? await _api.AliciOlusturAsync(g) : await _api.AliciGuncelleAsync(AliciId, g);
        if (!Gecerli(nesil))
            return;
        var eski = Alicilar.FirstOrDefault(a => a.Id == alici.Id);
        if (eski is not null)
            Alicilar.Remove(eski);
        Alicilar.Add(alici);
        YeniAlici();
        Mesaj = "Alıcı hesabı kaydedildi. Pasifleştirme veya şifre değişimi eski oturumu kapatır.";
    });

    /// <summary>Onay penceresinde adı geçen alıcı hesabını siler: hesap pencere açılmadan yakalanır. Alışı olan hesabı sunucu reddeder
    /// (hesap kalır); yeniden deneme aynı istek kimliğini kullanır. Silinen hesap forma yüklüyse form boşalır.</summary>
    public Task AliciSilAsync(AliciDto alici, string gerekce, int onayOturumu) => YurutAsync(async nesil =>
    {
        if (!EditorMu || !Gecerli(onayOturumu))
            return;
        if (string.IsNullOrWhiteSpace(gerekce))
        { Hata = "Silme nedenini yazın."; return; }
        var g = new AliciSilYaz(Guid.Empty, alici.Kullanici, alici.Aktif, gerekce.Trim());
        g = g with { IstekId = _silAnahtari.Al(new { alici.Id, g }) };
        await _api.AliciSilAsync(alici.Id, g);
        if (!Gecerli(nesil))
            return;
        _silAnahtari.Temizle();
        if (Alicilar.FirstOrDefault(a => a.Id == alici.Id) is { } satir)
            Alicilar.Remove(satir);
        if (AliciId == alici.Id)
            YeniAlici();
        Mesaj = "Alıcı hesabı silindi.";
    });
}
