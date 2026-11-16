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
        IReadOnlyList<ShipState> ships,
        IReadOnlyList<string> shipFingerprints,
        IReadOnlyList<ShipState> stepBoundaryShips,
        IReadOnlyList<SensorSideState> sensors,
        IReadOnlyList<PendingOrderSnapshot> pendingOrders,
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
            ships = CanonicalShips(ships, shipFingerprints),
            step_boundary_ships = CanonicalShips(stepBoundaryShips, shipFingerprints),
            sensors = sensors.Select(Canonical).ToArray(),
            pending_orders = pendingOrders.Select(order => new
            {
                kind = DataNames.Of(order.Kind),
                side = order.Side.Value,
                due_game_time_s = order.DueGameTimeSec,
                arguments = order.ArgumentsJson,
            }).ToArray(),
            physics = new
            {
                kappa = config.Kappa,
                max_step_s = config.MaxStepSec,
                acceleration_budget_m_s2 = config.AccelerationBudgetMPerS2,
                minimum_step_s = config.MinimumStepSec,
                attitude_quantum_s = config.AttitudeQuantumSec,
                sensor_quantum_s = config.SensorQuantumSec,
                sensor_detection_ratio = config.SensorDetectionRatio,
            },
            ended,
        });

        return Hashing.Short(canonical);
    }

    /// <summary>Состояние сенсоров стороны: режим радара и все треки с накопленными уликами.</summary>
    private static object Canonical(SensorSideState state) => new
    {
        radar_active = state.RadarActive,
        next_track_id = state.NextTrackId,
        tracks = state.Tracks
            .OrderBy(track => track.Id)
            .Select(track => new
            {
                id = track.Id,
                target = track.TargetIndex,
                bearing_rad = track.BearingRad,
                bearing_sigma_rad = track.BearingSigmaRad,
                range_m = track.RangeM,
                range_sigma_m = track.RangeSigmaM,
                radial_velocity_m_s = track.RadialVelocityMS,
                source = DataNames.Of(track.Source),
                source_type = track.SourceType is { } type ? DataNames.Of(type) : null,
                track_class = DataNames.Of(track.Class),
                evidence_s = track.EvidenceSec,
                last_update_s = track.LastUpdateSec,
                state_flags = (int)track.StateFlags,
            })
            .ToArray(),
    };

    private static object? Canonical(ProbeState? state) => state is { } value
        ? new
        {
            position_m = new[] { value.PositionM.X, value.PositionM.Y },
            velocity_m_s = new[] { value.VelocityMS.X, value.VelocityMS.Y },
        }
        : null;

    private static object[] CanonicalShips(
        IReadOnlyList<ShipState> ships,
        IReadOnlyList<string> fingerprints)
    {
        var result = new object[ships.Count];
        for (var index = 0; index < ships.Count; index++)
        {
            var state = ships[index];
            result[index] = new
            {
                side = state.Side.Value,
                definition = fingerprints[index],
                position_m = new[] { state.Motion.PositionM.X, state.Motion.PositionM.Y },
                velocity_m_s = new[] { state.Motion.VelocityMS.X, state.Motion.VelocityMS.Y },
                angle_rad = state.AngleRad,
                angular_velocity_rad_s = state.AngularVelocityRadPerSec,
                tanks = state.Tanks.Select(tank => new
                {
                    fill_kg = tank.FillKg,
                    jettisoned = tank.Jettisoned,
                }).ToArray(),
                tank_order = state.TankOrder.ToArray(),
                ammo_count = state.AmmoCount,
                maneuver = Canonical(state.Maneuver),
            };
        }

        return result;
    }

    private static object? Canonical(ShipManeuver? maneuver) => maneuver is { } value
        ? new
        {
            kind = DataNames.Of(value.Kind),
            preset = DataNames.Of(value.Preset),
            direction_rad = value.DirectionRad,
            delta_v_target_m_s = value.DeltaVTargetMS,
            delta_v_remaining_m_s = value.DeltaVRemainingMS,
            throttle = value.Throttle,
            order_time_s = value.OrderTimeSec,
            has_deadline = value.HasDeadline,
            turn_start_time_s = value.TurnStartTimeSec,
            start_time_s = value.StartTimeSec,
            phase = DataNames.Of(value.Phase),
            warned_late = value.WarnedLate,
        }
        : null;
}
