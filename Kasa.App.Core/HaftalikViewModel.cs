using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kasa.ApiClient;

namespace Kasa.App.Core;

public partial class HaftalikViewModel : RaporViewModel
{
    /// <summary>"Sonraki haftalar" listesindeki hafta sayısı; sunucu bugünden 56 gün (8 hafta) ötesini reddeder.</summary>
    public const int GelecekHaftaSayisi = 8;

    private readonly IKasaApi _api;
    private readonly TimeProvider _zaman;
    public HaftalikViewModel(IKasaApi api, BaglantiDurumu? baglanti = null, AuthViewModel? auth = null, TimeProvider? zaman = null) : base(baglanti, auth)
    {
        _api = api;
        _zaman = zaman ?? TimeProvider.System;
    }

    /// <summary>K-4: oturum değişince dönem listesi ve veri sağlığı uyarısı da temizlenir (başka kullanıcının haftalık verisi
    /// görünmesin).</summary>
    protected override void SonVeriyiSifirla()
    {
        base.SonVeriyiSifirla();
        Donemler.Clear();
        VeriSagligiUyarisi = null;
        SeciliHaftaTarihi = null;
    }

    /// <summary>Ayrıntısı açılmak istenen haftanın tarihi (haftanın ilk günü); gezinme sayfada (HaftaAyrintisiViewModel.YukleAsync bu tarihle çağrılır).</summary>
    [ObservableProperty] private DateOnly? _seciliHaftaTarihi;

    /// <summary>Haftalık listesindeki haftaya dokunmak: ayrıntı o haftanın tarihiyle açılır.</summary>
    [RelayCommand]
    private void HaftaSec(HaftalikSatir satir) => SeciliHaftaTarihi = satir.Donem.Start;

    /// <summary>"Sonraki haftalar" listesinden bir haftaya dokunmak (<see cref="GelecekHaftalar"/>).</summary>
    [RelayCommand]
    private void GelecekHaftaSec(DateOnly tarih) => SeciliHaftaTarihi = tarih;

    /// <summary>Bugünden ileri 8 haftanın ilk günleri (pazartesi): bu haftadan sonraki hafta, bugünden en çok 56 gün sonrasına kadar.
    /// Ay sonunda kesilen haftanın ikinci parçasına bu listeden değil ayrıntıdaki "Sonraki hafta"dan gidilir.</summary>
    public IReadOnlyList<DateOnly> GelecekHaftalar
    {
        get
        {
            var bugun = DateOnly.FromDateTime(_zaman.GetLocalNow().DateTime);
            var pazartesi = bugun.AddDays(-(((int)bugun.DayOfWeek + 6) % 7));
            return Enumerable.Range(1, GelecekHaftaSayisi).Select(i => pazartesi.AddDays(7 * i)).ToList();
        }
    }

    public ObservableCollection<HaftalikSatir> Donemler { get; } = new();
    /// <summary>Sunucunun veri sağlığı uyarısı (ör. rapor ufkunun ötesinde tarihli kayıt). Yalnız son dönemde gelir ama
    /// raporun tamamı için geçerlidir; son başarılı yüklemeden kalır.</summary>
    [ObservableProperty] private string? _veriSagligiUyarisi;

    public override Task YukleAsync()
    {
        return RaporYukleAsync("haftalik", ct => _api.HaftalikAsync(ct), liste =>
        {
            // HF-01: sunucu eskiden yeniye döner; içinde bulunulan hafta her seferinde sona kaydırmadan görünsün diye
            // istemci yeniden eskiye sıralar. Veri sağlığı uyarısı sunucunun döndürdüğü (eskiden yeniye) sırayla, yalnız
            // son dönemde aranır.
            Donemler.Clear();
            foreach (var d in liste.OrderByDescending(d => d.Donem.Start))
                Donemler.Add(new HaftalikSatir(d, _zaman.GetLocalNow().Year));
            VeriSagligiUyarisi = liste.LastOrDefault(d => !string.IsNullOrWhiteSpace(d.VeriSagligiUyarisi))?.VeriSagligiUyarisi;
        });
    }
}

/// <summary>Haftalık rapor satırı: dönem özeti ve görünüm metinleri. "Dağılım bekleyen" yalnız tutar sıfırdan farklıyken
/// görünür; tutar uygulamanın para biçimiyle (Bicim.Tl) yazılır.</summary>
public sealed record HaftalikSatir(HaftalikOzetDto Veri, int? SimdikiYil = null)
{
    private static readonly System.Globalization.CultureInfo Tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Dönem tek satırda (HF-02): "3–9 Ağustos"; iki ayı kapsarsa "29 Haziran – 5 Temmuz". Yıl yalnız içinde bulunulan yıldan
    /// farklıysa sona eklenir; dönem iki yıla yayılırsa her iki yıl da yazılır ("29 Aralık 2025 – 4 Ocak 2026").</summary>
    public string DonemMetni
    {
        get
        {
            DateOnly bas = Donem.Start, bit = Donem.End;
            string Ay(DateOnly t) => Tr.TextInfo.ToTitleCase(Tr.DateTimeFormat.GetMonthName(t.Month));
            if (bas.Year != bit.Year)
                return $"{bas.Day} {Ay(bas)} {bas.Year} – {bit.Day} {Ay(bit)} {bit.Year}";
            var yil = bas.Year != (SimdikiYil ?? DateTime.Now.Year) ? $" {bas.Year}" : "";
            if (bas == bit)
                return $"{bas.Day} {Ay(bas)}{yil}";
            return bas.Month == bit.Month
                ? $"{bas.Day}–{bit.Day} {Ay(bas)}{yil}"
                : $"{bas.Day} {Ay(bas)} – {bit.Day} {Ay(bit)}{yil}";
        }
    }

    /// <summary>Satırın ekran okuyucu adı (YB-01): dönem, sonuç ve varsa dağılım bekleyen tutar.</summary>
    public string ErisilebilirAd => $"{DonemMetni}, kasa sonucu {(KasaSonucu < 0 ? "-" : "")}{Bicim.Tl(Math.Abs(KasaSonucu))} ₺"
        + (DagilimBekliyor ? $", {DagilimBekleyenMetni}" : "");

    public DonemDto Donem => Veri.Donem;
    public decimal KasaSonucu => Veri.KasaSonucu;
    public bool DagilimBekliyor => Veri.DagilimBekleyenTutar != 0;
    public string DagilimBekleyenMetni => $"Dağılım bekleyen: {Bicim.Tl(Veri.DagilimBekleyenTutar)} ₺";
}
