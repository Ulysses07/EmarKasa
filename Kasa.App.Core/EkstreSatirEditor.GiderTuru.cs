using CommunityToolkit.Mvvm.ComponentModel;
using Kasa.ApiClient;
using Kasa.Core.Kodlar;

namespace Kasa.App.Core;

// Gider satırının gider türü (docs/specs/2026-12-02-gider-turleri.md "Masaüstü / iOS"): yalnız gider satırında seçilir, öneriden dolar ve
// önerinin dayanağı kısa yazılır. Tür yalnız sınıflandırmadır; satırın tutarını, kanalını ve kasa etkisini değiştirmez.
public partial class EkstreSatirEditor
{
    /// <summary>Satırın seçili gider türü; öneri yoksa "Türü belirlenmemiş".</summary>
    [ObservableProperty] private GiderTuruSecenegi _giderTuru = GiderTuruSecimi.Belirlenmemis;
    /// <summary>Kullanıcı türü kendisi seçti: sonradan gelen ya da değişen öneri seçimi ezmez.</summary>
    private bool _turElleSecildi, _turOneridenYaziliyor;

    public IReadOnlyList<GiderTuruSecenegi> GiderTuruSecenekleri => GiderTuruSecimi.Secenekler;

    /// <summary>Tür seçimi yalnız kaydedilebilir gider satırında görünür.</summary>
    public bool GiderTuruGorunur => Secilebilir && IslemTuru?.Kod == EkstreIslemTurleri.Gider;

    /// <summary>Seçili türün dayanağı ("kural", "hafıza", "yapay zekâ", "ekstre açıklaması"): yalnız seçim önerinin türüyle aynıysa ve kullanıcı
    /// kendisi seçmediyse; yoksa boş.</summary>
    public string GiderTuruKaynagiMetni => !_turElleSecildi && Oneri?.GiderTuru is { Length: > 0 } onerilen && onerilen == GiderTuru.Kod
        ? GiderTuruSecimi.KaynakMetni(Oneri.GiderTuruKaynagi) : "";

    partial void OnGiderTuruChanged(GiderTuruSecenegi value)
    {
        if (!_turOneridenYaziliyor)
            _turElleSecildi = true;
        OnPropertyChanged(nameof(GiderTuruKaynagiMetni));
    }

    /// <summary>Gelen öneriyi (kural, hafıza, yapay zekâ ya da açıklama kalıbı) seçime yazar; öneri tür söylemiyorsa seçim "Türü belirlenmemiş"e döner.
    /// Kullanıcının seçtiği tür ezilmez.</summary>
    private void TuruOneridenDoldur(EkstreKuralOnerisi? oneri)
    {
        OnPropertyChanged(nameof(GiderTuruKaynagiMetni));
        if (_turElleSecildi)
            return;
        _turOneridenYaziliyor = true;
        try
        { GiderTuru = oneri?.GiderTuru is { } tur && GiderTuruSecimi.SecilebilirMi(tur) ? GiderTuruSecimi.Bul(tur) : GiderTuruSecimi.Belirlenmemis; }
        finally { _turOneridenYaziliyor = false; }
    }

    /// <summary>Gönderilecek tür: gider satırında seçim (boş seçim boş dize: sunucu açıklama kalıbının varsayılanını yazmaz, kullanıcının gördüğü
    /// "Türü belirlenmemiş" kaydedilir); gider dışı satırda null (alan gönderilmez).</summary>
    private string? GonderilecekGiderTuru(string islemTuru) => islemTuru == EkstreIslemTurleri.Gider ? GiderTuru.Kod : null;

    /// <summary>Yenilenen modele taslak taşınırken seçilen tür ve elle seçilip seçilmediği de taşınır.</summary>
    private void GiderTuruTaslaginiAl(EkstreSatirEditor eski)
    {
        _turElleSecildi = eski._turElleSecildi;
        _turOneridenYaziliyor = true;
        try
        { GiderTuru = eski.GiderTuru; }
        finally { _turOneridenYaziliyor = false; }
    }
}
