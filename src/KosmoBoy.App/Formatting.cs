using System.Globalization;
using System.Text;

namespace KosmoBoy.App;

/// <summary>
/// Единицы и календарь интерфейса: три значащие цифры, автоматический выбор единицы
/// с явным суффиксом, календарь сценарного пояса. В ядре всё в СИ; перевод — дело показа.
/// Числа печатаются с запятой в дробной части и с разрядами через неразрывный пробел:
/// так панель читается по-русски и не разъезжается при изменении ширины.
/// </summary>
internal static class Formatting
{
    public const double AstronomicalUnitM = 149_597_870_700;

    private const char DecimalSeparator = ',';

    /// <summary>Неразрывный пробел между разрядами: число остаётся одним словом для глаза.</summary>
    private const char DigitGroupSeparator = '\u00A0';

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
        // Дрожание на уровне 10⁻⁶ м/с — не движение, а погрешность интегрирования: пишем 0.
        if (Math.Abs(metersPerSecond) < 1e-6)
        {
            return "0 м/с";
        }

        var magnitude = Math.Abs(metersPerSecond);
        return magnitude < 10_000
            ? $"{Sig(metersPerSecond)} м/с"
            : $"{Sig(metersPerSecond / 1_000)} км/с";
    }

    /// <summary>Скорость сближения: положительная, когда дистанция сокращается.</summary>
    public static string ClosingSpeed(double metersPerSecond)
    {
        if (Math.Abs(metersPerSecond) < 1e-6)
        {
            return "сближение 0 м/с";
        }

        return metersPerSecond < 0
            ? $"расходимся {Speed(-metersPerSecond)}"
            : $"сближение {Speed(metersPerSecond)}";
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

    /// <summary>Тяга: ньютоны до килоньютона, дальше килоньютоны и меганьютоны.</summary>
    public static string Thrust(double newtons)
    {
        var magnitude = Math.Abs(newtons);
        if (magnitude < 1_000)
        {
            return $"{Sig(newtons)} Н";
        }

        return magnitude < 1e6
            ? $"{Sig(newtons / 1_000)} кН"
            : $"{Sig(newtons / 1e6)} МН";
    }

    /// <summary>Ускорение в м/с².</summary>
    public static string Acceleration(double metersPerSecondSquared) =>
        $"{Sig(metersPerSecondSquared)} м/с²";

    /// <summary>Перегрузка в единицах g₀.</summary>
    public static string LoadFactor(double g) => $"{Sig(g)} g";

    /// <summary>Момент в Н·м.</summary>
    public static string Torque(double newtonMeters)
    {
        var magnitude = Math.Abs(newtonMeters);
        return magnitude < 1e6
            ? $"{Sig(newtonMeters)} Н·м"
            : $"{Sig(newtonMeters / 1e6)} МН·м";
    }

    /// <summary>Доля от целого в процентах; нулевое целое — прочерк, а не деление на ноль.</summary>
    public static string Share(double part, double whole) =>
        whole > 0 ? $"{Sig(100 * part / whole)} %" : "—";

    /// <summary>Угол: радианы в градусы, три значащие цифры.</summary>
    public static string Angle(double radians) => $"{Sig(radians * 180 / Math.PI)}°";

    /// <summary>Угол с погрешностью измерения: «12,3° ± 0,01°».</summary>
    public static string AngleWithSigma(double radians, double sigmaRad) =>
        $"{Sig(radians * 180 / Math.PI)}° ± {Sig(sigmaRad * 180 / Math.PI)}°";

    /// <summary>Безразмерное число: уверенность, эксцентриситет, кратность.</summary>
    public static string Number(double value) => Sig(value);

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

        return $"×{Sig(value)}";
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
        if (exponent is >= 15 or <= -7)
        {
            // Очень большие и очень малые величины читаются только степенью десятки.
            var mantissa = value / Math.Pow(10, exponent);
            return $"{RoundToDigits(mantissa, digits).ToString(CultureInfo.InvariantCulture).Replace('.', DecimalSeparator)}·10{Superscript(exponent)}";
        }

        var factor = Math.Pow(10, digits - 1 - exponent);
        var rounded = Math.Round(value * factor, MidpointRounding.AwayFromZero) / factor;
        var decimals = Math.Clamp(digits - 1 - exponent, 0, 9);
        var text = rounded.ToString("F" + decimals, CultureInfo.InvariantCulture);

        if (text.Contains('.', StringComparison.Ordinal))
        {
            text = text.TrimEnd('0').TrimEnd('.');
        }

        return AddDecimalSeparatorAndGroups(text);
    }

    /// <summary>Округление до значащих цифр без строки: мантисса степенной записи.</summary>
    private static double RoundToDigits(double value, int digits)
    {
        var exponent = (int)Math.Floor(Math.Log10(Math.Abs(value)));
        var factor = Math.Pow(10, digits - 1 - exponent);
        return Math.Round(value * factor, MidpointRounding.AwayFromZero) / factor;
    }

    /// <summary>Точка инвариантной культуры → запятая, разряды целой части — через неразрывный пробел.</summary>
    private static string AddDecimalSeparatorAndGroups(string invariantText)
    {
        var separatorIndex = invariantText.IndexOf('.', StringComparison.Ordinal);
        var sign = invariantText.StartsWith('-') ? "-" : string.Empty;
        var integerPart = separatorIndex < 0
            ? invariantText.TrimStart('-')
            : invariantText[..separatorIndex].TrimStart('-');
        var fractionPart = separatorIndex < 0 ? string.Empty : invariantText[(separatorIndex + 1)..];

        var builder = new StringBuilder(invariantText.Length + 4);
        builder.Append(sign);
        for (var index = 0; index < integerPart.Length; index++)
        {
            if (index > 0 && (integerPart.Length - index) % 3 == 0)
            {
                builder.Append(DigitGroupSeparator);
            }

            builder.Append(integerPart[index]);
        }

        if (fractionPart.Length > 0)
        {
            builder.Append(DecimalSeparator).Append(fractionPart);
        }

        return builder.ToString();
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
