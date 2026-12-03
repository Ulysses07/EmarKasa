using System.Globalization;
using Kasa.ApiClient;
using Kasa.App.Core;

namespace Kasa.App.Converters;

/// <summary>İşlem satırı → görünen gider türü adı ("Türü belirlenmemiş" dahil). Ad görünüm modelinden gelir (Kasa.Core'daki tek liste);
/// görünümde kod ya da ad yazılmaz.</summary>
public sealed class GiderTuruAdiConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is IslemDto islem ? IslemlerViewModel.GiderTuruAdi(islem) : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
