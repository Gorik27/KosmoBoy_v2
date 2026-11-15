using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>
/// Стартовое состояние объекта в сценарии: пробного тела или корабля стороны. Задаётся одним
/// из двух способов — векторами в гелиоцентрических координатах или орбитальными элементами
/// вокруг тела карты (по умолчанию — вокруг звезды). Угол корпуса нужен только кораблю.
/// </summary>
public sealed record StartStateDefinition
{
    /// <summary>Положение, м: ровно два числа. Вместе с <c>velocity_m_s</c> — векторный способ.</summary>
    [JsonPropertyName("position_m")]
    public IReadOnlyList<double>? PositionM { get; init; }

    /// <summary>Скорость, м/с: ровно два числа. Вместе с <c>position_m</c> — векторный способ.</summary>
    [JsonPropertyName("velocity_m_s")]
    public IReadOnlyList<double>? VelocityMS { get; init; }

    /// <summary>Идентификатор тела карты, вокруг которого задана орбита; по умолчанию — звезда.</summary>
    [JsonPropertyName("around")]
    public string? AroundBodyId { get; init; }

    /// <summary>Орбитальные элементы вокруг тела <c>around</c> — элементный способ.</summary>
    [JsonPropertyName("orbit")]
    public OrbitElements? Orbit { get; init; }

    /// <summary>Начальный угол корпуса в инерциальной системе, рад; у пробного тела не используется.</summary>
    [JsonPropertyName("angle_rad")]
    public double AngleRad { get; init; }

    internal void Validate(string what)
    {
        var hasPosition = PositionM is not null;
        var hasVelocity = VelocityMS is not null;
        var hasOrbit = Orbit is not null;

        if (hasOrbit && (hasPosition || hasVelocity))
        {
            throw new ContentFormatException(
                $"У {what} заданы и векторы, и орбита: нужен ровно один способ стартового состояния.");
        }

        if (!hasOrbit && !hasPosition)
        {
            throw new ContentFormatException(
                $"У {what} не задано стартовое состояние: нужны векторы (position_m, velocity_m_s) или орбита (orbit).");
        }

        if (!double.IsFinite(AngleRad))
        {
            throw new ContentFormatException($"У {what} угол корпуса (angle_rad) должен быть конечным числом.");
        }

        if (hasOrbit)
        {
            Orbit!.Validate(what);
            return;
        }

        if (!hasVelocity)
        {
            throw new ContentFormatException(
                $"У {what} задано положение без скорости: нужны оба вектора (position_m, velocity_m_s).");
        }

        if (AroundBodyId is not null)
        {
            throw new ContentFormatException(
                $"У {what} поле around задаётся только вместе с орбитой (orbit).");
        }

        _ = ToVector(PositionM, "position_m", what);
        _ = ToVector(VelocityMS, "velocity_m_s", what);
    }

    /// <summary>Проверить, что элементный способ ссылается на тело, которое есть в карте.</summary>
    internal void ValidateAgainst(StarSystemDefinition system, string what)
    {
        ArgumentNullException.ThrowIfNull(system);

        if (Orbit is null)
        {
            return;
        }

        var parentId = AroundBodyId ?? system.Star.Id;
        if (string.Equals(parentId, system.Star.Id, StringComparison.Ordinal))
        {
            return;
        }

        if (FindBodyIndex(system, parentId) < 0)
        {
            throw UnknownBody(system, parentId, what);
        }
    }

    internal ProbeState Resolve(
        StarSystemDefinition system,
        IEphemeris ephemeris,
        double ephemerisTimeAtStartSec,
        string what)
    {
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(ephemeris);

        if (Orbit is null)
        {
            return new ProbeState(
                ToVector(PositionM, "position_m", what),
                ToVector(VelocityMS, "velocity_m_s", what));
        }

        var parentId = AroundBodyId ?? system.Star.Id;
        if (string.Equals(parentId, system.Star.Id, StringComparison.Ordinal))
        {
            return RelativeState(Orbit, PhysicsConstants.GravitationalConstant * system.Star.MassKg);
        }

        var index = FindBodyIndex(system, parentId);
        if (index < 0)
        {
            throw UnknownBody(system, parentId, what);
        }

        var body = system.Bodies[index];
        var relative = RelativeState(Orbit, PhysicsConstants.GravitationalConstant * body.MassKg);
        var parent = ephemeris.StateAt(index, ephemerisTimeAtStartSec);

        return new ProbeState(
            parent.PositionM + relative.PositionM,
            parent.VelocityMS + relative.VelocityMS);
    }

    /// <summary>
    /// Каноническая форма для отпечатка сценария: порядок полей фиксирован, а угол корпуса
    /// добавляется только когда он задан. Так отпечатки сценариев без нового поля не меняются.
    /// </summary>
    internal object Canonical() => AngleRad == 0
        ? new
        {
            position_m = PositionM,
            velocity_m_s = VelocityMS,
            around = AroundBodyId,
            orbit = Orbit?.Canonical(),
        }
        : new
        {
            position_m = PositionM,
            velocity_m_s = VelocityMS,
            around = AroundBodyId,
            orbit = Orbit?.Canonical(),
            angle_rad = AngleRad,
        };

    private static ProbeState RelativeState(OrbitElements orbit, double gravitationalParameterMPerS2)
    {
        var state = orbit.StateAt(gravitationalParameterMPerS2, 0);

        return new ProbeState(state.PositionM, state.VelocityMS);
    }

    private static int FindBodyIndex(StarSystemDefinition system, string bodyId)
    {
        for (var index = 0; index < system.Bodies.Count; index++)
        {
            if (string.Equals(system.Bodies[index].Id, bodyId, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private static ContentFormatException UnknownBody(StarSystemDefinition system, string parentId, string what) =>
        new($"У {what} поле around ссылается на тело «{parentId}», которого нет в карте «{system.Id}».");

    private static Vec2 ToVector(IReadOnlyList<double>? values, string field, string what)
    {
        if (values is null || values.Count != 2)
        {
            throw new ContentFormatException($"У {what} поле {field} должно содержать ровно два числа.");
        }

        if (!double.IsFinite(values[0]) || !double.IsFinite(values[1]))
        {
            throw new ContentFormatException($"У {what} поле {field} должно содержать конечные числа.");
        }

        return new Vec2(values[0], values[1]);
    }
}
