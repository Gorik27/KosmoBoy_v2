using System.Globalization;

namespace KosmoBoy.App;

/// <summary>
/// Единицы и календарь интерфейса: три значащие цифры, автоматический выбор единицы
/// с явным суффиксом, календарь сценарного пояса. В ядре всё в СИ; перевод — дело показа.
/// </summary>
internal static class Formatting
{
    public const double AstronomicalUnitM = 149_597_870_700;

    /// <summary>Дистанция: метры до километра, километры до миллиона, дальше астрономические единицы.</summary>
    public static string Distance(double meters)
    {
        var magnitude = Math.Abs(meters);
        if (magnitude < 1_000)
        {
            return $"{Sig(meters)} м";
        }

        if (magnitude < 1e9)
        {
            return $"{Sig(meters / 1_000)} км";
        }

        return $"{Sig(meters / AstronomicalUnitM)} а.е.";
    }

    /// <summary>Скорость: метры в секунду до 10 км/с, дальше километры в секунду.</summary>
    public static string Speed(double metersPerSecond)
    {
        var magnitude = Math.Abs(metersPerSecond);
        return magnitude < 10_000
            ? $"{Sig(metersPerSecond)} м/с"
            : $"{Sig(metersPerSecond / 1_000)} км/с";
    }

    /// <summary>Длительность: секунды, минуты, часы или сутки.</summary>
    public static string Duration(double seconds)
    {
        var magnitude = Math.Abs(seconds);
        if (magnitude < 90)
        {
            return $"{Sig(seconds)} с";
        }

        if (magnitude < 3_600)
        {
            return $"{Sig(seconds / 60)} мин";
        }

        if (magnitude < 86_400)
        {
            return $"{Sig(seconds / 3_600)} ч";
        }

        return $"{Sig(seconds / 86_400)} сут";
    }

    public static string Mass(double kilograms) => $"{Sig(kilograms)} кг";

    /// <summary>Календарное время сценария: <c>ЧЧ:ММ ДД-ММ-ГГГГ</c>, без часовых поясов.</summary>
    public static string Calendar(double epochUnixSeconds, double gameTimeSec)
    {
        var unixSeconds = epochUnixSeconds + gameTimeSec;
        if (unixSeconds < DateTimeOffset.MinValue.ToUnixTimeSeconds()
            || unixSeconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return "вне календаря";
        }

        var moment = DateTimeOffset.FromUnixTimeSeconds((long)Math.Floor(unixSeconds)).UtcDateTime;
        return moment.ToString("HH:mm dd-MM-yyyy", CultureInfo.InvariantCulture);
    }

    /// <summary>Секунды текущей минуты для панели статуса.</summary>
    public static string CalendarSeconds(double epochUnixSeconds, double gameTimeSec)
    {
        var unixSeconds = epochUnixSeconds + gameTimeSec;
        if (unixSeconds < DateTimeOffset.MinValue.ToUnixTimeSeconds()
            || unixSeconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return "--";
        }

        var moment = DateTimeOffset.FromUnixTimeSeconds((long)Math.Floor(unixSeconds)).UtcDateTime;
        return moment.ToString("ss", CultureInfo.InvariantCulture);
    }

    /// <summary>Множитель ускорения времени в человекочитаемом виде: ×0,1, ×10³, ×10⁵.</summary>
    public static string Multiplier(double value)
    {
        if (value is >= 1 and < 10_000 && Math.Abs(value - Math.Round(value)) < 1e-9)
        {
            return $"×{Math.Round(value).ToString("0", CultureInfo.InvariantCulture)}";
        }

        if (value >= 10)
        {
            var exponent = Math.Log10(value);
            if (Math.Abs(exponent - Math.Round(exponent)) < 1e-9)
            {
                return "×10" + Superscript((int)Math.Round(exponent));
            }
        }

        return $"×{Sig(value).Replace('.', ',')}";
    }

    /// <summary>Три значащие цифры без экспоненты там, где она не нужна.</summary>
    public static string Sig(double value, int digits = 3)
    {
        if (double.IsNaN(value))
        {
            return "—";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "∞" : "−∞";
        }

        if (value == 0)
        {
            return "0";
        }

        var exponent = (int)Math.Floor(Math.Log10(Math.Abs(value)));
        var factor = Math.Pow(10, digits - 1 - exponent);
        var rounded = Math.Round(value * factor, MidpointRounding.AwayFromZero) / factor;
        var decimals = Math.Clamp(digits - 1 - exponent, 0, 9);
        var text = rounded.ToString("F" + decimals, CultureInfo.InvariantCulture);

        if (text.Contains('.', StringComparison.Ordinal))
        {
            text = text.TrimEnd('0').TrimEnd('.');
        }

        return text;
    }

    private static string Superscript(int exponent) => exponent switch
    {
        < 0 => "⁻" + Superscript(-exponent),
        _ => string.Concat(exponent.ToString(CultureInfo.InvariantCulture)
            .Select(digit => digit switch
            {
                '0' => "⁰",
                '1' => "¹",
                '2' => "²",
                '3' => "³",
                '4' => "⁴",
                '5' => "⁵",
                '6' => "⁶",
                '7' => "⁷",
                '8' => "⁸",
                '9' => "⁹",
                _ => string.Empty,
            })),
    };
}
