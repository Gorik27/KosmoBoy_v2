namespace KosmoBoy.Sim;

/// <summary>
/// Один шаг интегратора: единственное место, где пробное тело продвигается по времени.
/// Мир и предрасчёт зовут его, поэтому один закон движения работает на всю игру.
/// </summary>
internal static class OrbitPropagator
{
    /// <summary>Продвинуть состояние на <paramref name="stepSec"/> с момента <paramref name="startTimeSec"/>.</summary>
    public static ProbeState Step(ProbeState state, double startTimeSec, double stepSec, GravityField field)
    {
        var position = state.PositionM;
        var velocity = state.VelocityMS;

        SymplecticIntegrator.Step(ref position, ref velocity, startTimeSec, stepSec, field);

        return new ProbeState(position, velocity);
    }
}
