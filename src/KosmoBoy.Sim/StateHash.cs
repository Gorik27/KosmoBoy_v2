using System.Text.Json;

namespace KosmoBoy.Sim;

/// <summary>
/// Каноническая форма состояния мира и её короткий хеш. Состояние описывается только тем,
/// от чего зависит следующий шаг: время, состояние на границе полного шага (якорь расчёта),
/// состояние на запрошенное время, параметры шага, зерно и признаки мира.
/// Положения тел в хеш не входят: они однозначно следуют из времени и отпечатка карты.
/// Порядок полей фиксирован, культура и системное время не участвуют.
/// </summary>
internal static class StateHash
{
    public static string Compute(
        WorldDefinition world,
        StarSystemDefinition system,
        IReadOnlyList<SideId> sides,
        double gameTimeSec,
        ulong seed,
        bool ended,
        ProbeState? probe,
        double stepBoundaryTimeSec,
        ProbeState? stepBoundaryProbe,
        double stepSec,
        SimulationConfig config)
    {
        var canonical = JsonSerializer.Serialize(new
        {
            format_version = WorldSnapshot.CurrentFormatVersion,
            game_time_s = gameTimeSec,
            step_boundary_time_s = stepBoundaryTimeSec,
            step_s = stepSec,
            seed,
            scenario_id = world.Id,
            scenario_fingerprint = world.Fingerprint,
            system_id = system.Id,
            system_fingerprint = system.Fingerprint,
            sides = sides.Select(side => side.Value).ToArray(),
            probe = Canonical(probe),
            step_boundary_probe = Canonical(stepBoundaryProbe),
            physics = new
            {
                kappa = config.Kappa,
                max_step_s = config.MaxStepSec,
                acceleration_budget_m_s2 = config.AccelerationBudgetMPerS2,
            },
            ended,
        });

        return Hashing.Short(canonical);
    }

    private static object? Canonical(ProbeState? state) => state is { } value
        ? new
        {
            position_m = new[] { value.PositionM.X, value.PositionM.Y },
            velocity_m_s = new[] { value.VelocityMS.X, value.VelocityMS.Y },
        }
        : null;
}
