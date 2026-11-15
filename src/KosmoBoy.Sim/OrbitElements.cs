using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>
/// Орбитальные элементы: размер, форма, ориентация и фаза кеплеровой орбиты.
/// В 2D элементов четыре — наклонение и узел отброшены вместе с третьим измерением.
/// </summary>
public sealed record OrbitElements
{
    /// <summary>Большая полуось, м.</summary>
    [JsonPropertyName("semi_major_axis_m")]
    public required double SemiMajorAxisM { get; init; }

    /// <summary>Эксцентриситет, 0 ≤ e &lt; 1: поддерживаются только замкнутые орбиты.</summary>
    [JsonPropertyName("eccentricity")]
    public required double Eccentricity { get; init; }

    /// <summary>Долгота перицентра, рад, от оси +X.</summary>
    [JsonPropertyName("periapsis_longitude_rad")]
    public required double PeriapsisLongitudeRad { get; init; }

    /// <summary>Средняя аномалия на эпоху элементов, рад.</summary>
    [JsonPropertyName("mean_anomaly_rad")]
    public required double MeanAnomalyRad { get; init; }

    /// <summary>Вектор состояния относительно притягивающего центра через t секунд от эпохи элементов.</summary>
    internal BodyState StateAt(double gravitationalParameterMPerS2, double secondsFromEpoch)
    {
        var meanMotion = OrbitMath.MeanMotion(gravitationalParameterMPerS2, SemiMajorAxisM);
        var meanAnomaly = MeanAnomalyRad + (meanMotion * secondsFromEpoch);
        var (sine, cosine) = Math.SinCos(PeriapsisLongitudeRad);

        return OrbitMath.RelativeState(
            SemiMajorAxisM,
            Eccentricity,
            cosine,
            sine,
            meanMotion,
            meanAnomaly);
    }

    /// <summary>Каноническая форма для отпечатков контента: порядок полей фиксирован.</summary>
    internal object Canonical() => new
    {
        semi_major_axis_m = SemiMajorAxisM,
        eccentricity = Eccentricity,
        periapsis_longitude_rad = PeriapsisLongitudeRad,
        mean_anomaly_rad = MeanAnomalyRad,
    };

    internal void Validate(string context)
    {
        if (!double.IsFinite(SemiMajorAxisM) || SemiMajorAxisM <= 0)
        {
            throw new ContentFormatException(
                $"У орбиты ({context}) большая полуось (semi_major_axis_m) должна быть положительным конечным числом.");
        }

        if (!double.IsFinite(Eccentricity) || Eccentricity < 0 || Eccentricity >= 1)
        {
            throw new ContentFormatException(
                $"У орбиты ({context}) эксцентриситет (eccentricity) должен быть в пределах [0, 1): поддерживаются только замкнутые орбиты.");
        }

        if (!double.IsFinite(PeriapsisLongitudeRad))
        {
            throw new ContentFormatException(
                $"У орбиты ({context}) долгота перицентра (periapsis_longitude_rad) должна быть конечным числом.");
        }

        if (!double.IsFinite(MeanAnomalyRad))
        {
            throw new ContentFormatException(
                $"У орбиты ({context}) средняя аномалия (mean_anomaly_rad) должна быть конечным числом.");
        }
    }
}
