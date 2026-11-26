namespace KosmoBoy.Sim;

/// <summary>
/// Цель контура ориентации на границе шага (тикет 89): угол и угловая скорость направления
/// тяги. У скоростных пресетов (<see cref="DirectionPreset.Prograde"/>/<see cref="DirectionPreset.Retrograde"/>)
/// цель живая — угол планетоцентрической скорости относительно тела наведения, и корпус
/// сопровождает и угол, и угловую скорость направления; у <see cref="DirectionPreset.Fixed"/> —
/// заданный мировой угол без вращения (активное удержание тем же контуром).
///
/// Тело наведения выбирает вызывающий своей существующей логикой: мир — доминирующее тело
/// корабля (<c>Simulation.DominantBody</c>), прогноз — доминирующее тело по общему правилу
/// <see cref="DominantBodySearch"/> (без правила ухода на звезду: рамка рисования — забота
/// <c>ChooseFrameBody</c>, а цель наведения обязана совпадать с миром, иначе прогноз разойдётся
/// с исполнением на отлётном прожиге). Контекст подаётся одинаково из всех мест вызова шага
/// корабля: мир (<c>Simulation.StepWorld</c>), прогноз (<c>ShipForecastBuilder.Extend</c>),
/// частичный шаг отображения (тот же <c>StepWorld</c>).
/// </summary>
internal readonly record struct BurnGuidance(double TargetAngleRad, double TargetAngularVelocityRadPerSec)
{
    /// <summary>Порог вырождения, м/с: медленнее относительная скорость — живой цели нет.</summary>
    private const double DegenerateSpeedMS = 1e-3;

    /// <summary>
    /// Живая цель по состоянию тела наведения на границе шага: угол планетоцентрической
    /// скорости (+π у ретроградного) и угловая скорость поворота этого направления
    /// <c>ω = [r×v]/|r|²</c> — та же, что в упреждении <c>Simulation.PredictDirection</c>.
    /// Вырожденный случай (относительная скорость почти нуля — живой угол не определён):
    /// держать последнюю цель — направление из плана маневра без вращения.
    /// </summary>
    public static BurnGuidance Live(ShipManeuver maneuver, ProbeState shipMotion, BodyState guidanceBody)
    {
        var relativeVelocity = shipMotion.VelocityMS - guidanceBody.VelocityMS;
        if (relativeVelocity.LengthSquared < DegenerateSpeedMS * DegenerateSpeedMS)
        {
            return new BurnGuidance(maneuver.DirectionRad, 0);
        }

        var angleRad = Math.Atan2(relativeVelocity.Y, relativeVelocity.X);
        if (maneuver.Preset == DirectionPreset.Retrograde)
        {
            angleRad += Math.PI;
        }

        var relativePosition = shipMotion.PositionM - guidanceBody.PositionM;
        var radiusSquared = relativePosition.LengthSquared;
        var angularRateRadPerSec = radiusSquared > 0
            ? relativePosition.Cross(relativeVelocity) / radiusSquared
            : 0;

        return new BurnGuidance(ShipDynamics.NormalizeAngle(angleRad), angularRateRadPerSec);
    }

    /// <summary>Застывшая цель: угол из плана маневра, вращения нет (Fixed, довороты).</summary>
    public static BurnGuidance Frozen(ShipManeuver maneuver) => new(maneuver.DirectionRad, 0);

    /// <summary>
    /// Общий шов наведения (тикет 89): мир и прогноз обязаны строить цель одной функцией,
    /// иначе прогноз разошёлся бы с исполнением. Тело наведения вызывающий находит своей
    /// существующей логикой и подаёт сюда состоянием; решается только «живая или застывшая».
    /// </summary>
    public static BurnGuidance Resolve(ShipManeuver? maneuver, ProbeState shipMotion, BodyState guidanceBody)
    {
        if (maneuver is null
            || !NeedsLiveTarget(maneuver)
            || maneuver.Phase is ManeuverPhase.Completed)
        {
            return maneuver is { } frozen ? Frozen(frozen) : default;
        }

        return Live(maneuver, shipMotion, guidanceBody);
    }

    /// <summary>
    /// Живая цель нужна скоростному прожигу в активной фазе: контур сопровождает направление
    /// с начала разворота и до отсечки. Довороты (<see cref="ManeuverKind.Attitude"/>) и Fixed
    /// держат застывший угол — прежняя семантика; в фазах Waiting и Completed контур молчит.
    /// </summary>
    public static bool NeedsLiveTarget(ShipManeuver maneuver) =>
        maneuver.Kind == ManeuverKind.Burn
        && maneuver.Preset != DirectionPreset.Fixed
        && maneuver.Phase is ManeuverPhase.Turning or ManeuverPhase.Holding or ManeuverPhase.Burning;

    /// <summary>
    /// Общий предикат «корпус выровнен к цели маневра» (тикет 89, п. 5): обе машины фаз —
    /// мира (<c>Simulation.HandleManeuverBoundaries</c>) и прогноза
    /// (<c>ShipForecastBuilder.AdvanceManeuverBoundary</c>) — обязаны спрашивать выравнивание
    /// только через него, расхождение копий недопустимо. Живая цель проверяет и угол, и
    /// угловую скорость относительно направления; застывшая — те же проверки, что до тикета 89.
    /// </summary>
    public static bool IsAlignedToManeuver(ShipManeuver maneuver, ShipState state, BurnGuidance liveTarget)
    {
        var target = NeedsLiveTarget(maneuver) ? liveTarget : Frozen(maneuver);
        return ShipDynamics.IsAligned(
            target.TargetAngleRad,
            state.AngleRad,
            state.AngularVelocityRadPerSec - target.TargetAngularVelocityRadPerSec);
    }
}
