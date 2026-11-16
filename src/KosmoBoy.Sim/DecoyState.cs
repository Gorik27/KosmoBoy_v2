namespace KosmoBoy.Sim;

/// <summary>
/// Приманка в снимке мира: физический объект с положением, скоростью, массой и сроком жизни.
/// У неё нет двигателя, поэтому она не ускоряется и не маневрирует: движение — только поле тяготения.
/// </summary>
public sealed record DecoySnapshot
{
    public required int Id { get; init; }

    /// <summary>Тип приманки из данных, например <c>thermal</c>.</summary>
    public required string Type { get; init; }

    /// <summary>Сторона, отстрелившая приманку.</summary>
    public required SideId Side { get; init; }

    public required Vec2 PositionM { get; init; }

    public required Vec2 VelocityMS { get; init; }

    public required double LaunchTimeSec { get; init; }

    /// <summary>Момент, когда приманка сгорает и исчезает из мира.</summary>
    public required double ExpiresAtSec { get; init; }

    public required double MassKg { get; init; }

    public required double LengthM { get; init; }

    public required double RadiatedPowerW { get; init; }
}

/// <summary>
/// Состояние приманки в мире: определение из данных, движение и срок жизни. Масса и сигнатура
/// неизменны, поэтому хранится только движение.
/// </summary>
internal sealed class DecoyState
{
    public required int Id { get; init; }

    public required DecoyLauncherDefinition Definition { get; init; }

    public required SideId Side { get; init; }

    public required ProbeState Motion { get; set; }

    public required double LaunchTimeSec { get; init; }

    public required double ExpiresAtSec { get; init; }

    /// <summary>Сигнатура приманки для сенсоров: считается один раз при отстреле.</summary>
    public required ShipSignature Signature { get; init; }

    public bool IsExpired(double timeSec) => timeSec >= ExpiresAtSec;

    public DecoySnapshot ToSnapshot() => new()
    {
        Id = Id,
        Type = Definition.Type,
        Side = Side,
        PositionM = Motion.PositionM,
        VelocityMS = Motion.VelocityMS,
        LaunchTimeSec = LaunchTimeSec,
        ExpiresAtSec = ExpiresAtSec,
        MassKg = Definition.MassKg,
        LengthM = Definition.LengthM,
        RadiatedPowerW = Definition.RadiatedPowerW,
    };
}

/// <summary>
/// Отстрел, движение и срок жизни приманок. Двигателя у приманки нет: единственная сила —
/// то же поле тяготения, что и у остальных объектов, поэтому движение считается тем же
/// интегратором и той же функцией шага.
/// </summary>
internal static class DecoySystem
{
    /// <summary>Первый номер приманки; номера кораблей занимают начало пространства идентификаторов.</summary>
    public const int FirstDecoyId = 1000;

    public static DecoyState Launch(
        int id,
        DecoyLauncherDefinition definition,
        SideId side,
        ProbeState shipMotion,
        double shipAngleRad,
        double timeSec)
    {
        var nose = new Vec2(Math.Cos(shipAngleRad), Math.Sin(shipAngleRad));
        var velocity = new Vec2(
            shipMotion.VelocityMS.X - (nose.X * definition.EjectSpeedMS),
            shipMotion.VelocityMS.Y - (nose.Y * definition.EjectSpeedMS));

        return new DecoyState
        {
            Id = id,
            Definition = definition,
            Side = side,
            Motion = new ProbeState(shipMotion.PositionM, velocity),
            LaunchTimeSec = timeSec,
            ExpiresAtSec = timeSec + definition.LifetimeS,
            Signature = new ShipSignature(definition.Signature, definition.RadiatedPowerW),
        };
    }

    /// <summary>Продвинуть приманку на шаг тем же интегратором, что и корабли.</summary>
    public static DecoyState Step(DecoyState decoy, double startTimeSec, double stepSec, GravityField field) =>
        new()
        {
            Id = decoy.Id,
            Definition = decoy.Definition,
            Side = decoy.Side,
            Motion = OrbitPropagator.Step(decoy.Motion, startTimeSec, stepSec, field),
            LaunchTimeSec = decoy.LaunchTimeSec,
            ExpiresAtSec = decoy.ExpiresAtSec,
            Signature = decoy.Signature,
        };

    public static DecoyState[] StepAll(
        IReadOnlyList<DecoyState> decoys,
        double startTimeSec,
        double stepSec,
        GravityField field)
    {
        var result = new DecoyState[decoys.Count];
        for (var index = 0; index < decoys.Count; index++)
        {
            result[index] = Step(decoys[index], startTimeSec, stepSec, field);
        }

        return result;
    }
}
