namespace KosmoBoy.Sim;

/// <summary>
/// Орбита корабля вокруг доминирующего тела — то, что видит игрок в панели «Навигация».
/// Замкнутая орбита описывается большой полуосью, эксцентриситетом и апосидами; незамкнутая
/// (после сильного разгона) — только перицентром и эксцентриситетом. Это производная величина:
/// в состояние мира и в хеш она не входит.
/// </summary>
public sealed record ShipOrbit
{
    public required string BodyId { get; init; }

    public required string BodyName { get; init; }

    /// <summary>Замкнута ли орбита: эллипс (истина) или гипербола/парабола (ложь).</summary>
    public required bool IsClosed { get; init; }

    /// <summary>Большая полуось, м; у незамкнутой орбиты — отрицательная или бесконечная.</summary>
    public required double SemiMajorAxisM { get; init; }

    public required double Eccentricity { get; init; }

    /// <summary>Радиус перицентра от центра тела, м.</summary>
    public required double PeriapsisRadiusM { get; init; }

    /// <summary>Радиус апоцентра, м; у незамкнутой орбиты отсутствует.</summary>
    public double? ApoapsisRadiusM { get; init; }

    /// <summary>Долгота перицентра в инерциальной системе, рад.</summary>
    public required double PeriapsisLongitudeRad { get; init; }

    /// <summary>Средняя аномалия на момент снимка, рад; у незамкнутой орбиты не считается.</summary>
    public required double MeanAnomalyRad { get; init; }

    /// <summary>
    /// Период обращения, с; у незамкнутой орбиты отсутствует. Интерфейс берёт его как естественный
    /// горизонт прогноза своей траектории: за один виток линия замыкается.
    /// </summary>
    public double? PeriodSec { get; init; }

    /// <summary>Построить орбиту по вектору состояния относительно тела.</summary>
    public static ShipOrbit FromState(
        string bodyId,
        string bodyName,
        ProbeState relativeState,
        double gravitationalParameterMPerS2)
    {
        ArgumentNullException.ThrowIfNull(bodyId);
        ArgumentNullException.ThrowIfNull(bodyName);

        var position = relativeState.PositionM;
        var velocity = relativeState.VelocityMS;
        var distance = position.Length;
        if (!(distance > 0) || !(gravitationalParameterMPerS2 > 0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(relativeState),
                "Орбита не определяется: нулевое расстояние до тела или нулевой параметр притяжения.");
        }

        var squaredSpeed = velocity.LengthSquared;
        var energy = (squaredSpeed / 2) - (gravitationalParameterMPerS2 / distance);
        var angularMomentum = position.Cross(velocity);

        // В плоскости h — скаляр вдоль z, поэтому v × h = (v_y·h; −v_x·h).
        var velocityCrossMomentum = new Vec2(velocity.Y * angularMomentum, -velocity.X * angularMomentum);
        var periapsisVector = (velocityCrossMomentum / gravitationalParameterMPerS2) - (position / distance);
        var eccentricity = periapsisVector.Length;
        var semiLatusRectum = (angularMomentum * angularMomentum) / gravitationalParameterMPerS2;
        var periapsisRadius = semiLatusRectum / (1 + eccentricity);
        var isClosed = eccentricity < 1 && energy < 0;

        var semiMajorAxis = energy switch
        {
            < 0 => -gravitationalParameterMPerS2 / (2 * energy),
            0 => double.PositiveInfinity,
            _ => -gravitationalParameterMPerS2 / (2 * energy),
        };

        var periapsisLongitude = eccentricity > 1e-9
            ? Math.Atan2(periapsisVector.Y, periapsisVector.X)
            : 0;

        double meanAnomaly = 0;
        if (isClosed && eccentricity > 1e-9)
        {
            var trueAnomaly = Math.Atan2(periapsisVector.Cross(position), periapsisVector.Dot(position));
            var halfSqrt = Math.Sqrt((1 - eccentricity) / (1 + eccentricity)) * Math.Tan(trueAnomaly / 2);
            var eccentricAnomaly = 2 * Math.Atan(halfSqrt);
            meanAnomaly = eccentricAnomaly - (eccentricity * Math.Sin(eccentricAnomaly));
        }
        else if (eccentricity <= 1e-9)
        {
            // Почти круговая орбита: перицентр не определён, фазой служит угол от оси +X.
            meanAnomaly = Math.Atan2(position.Y, position.X);
        }

        return new ShipOrbit
        {
            BodyId = bodyId,
            BodyName = bodyName,
            IsClosed = isClosed,
            SemiMajorAxisM = semiMajorAxis,
            Eccentricity = eccentricity,
            PeriapsisRadiusM = periapsisRadius,
            ApoapsisRadiusM = isClosed ? semiLatusRectum / (1 - eccentricity) : null,
            PeriapsisLongitudeRad = periapsisLongitude,
            MeanAnomalyRad = meanAnomaly,
            PeriodSec = isClosed && semiMajorAxis > 0
                ? 2 * Math.PI * Math.Sqrt(
                    semiMajorAxis * semiMajorAxis * semiMajorAxis / gravitationalParameterMPerS2)
                : null,
        };
    }
}
