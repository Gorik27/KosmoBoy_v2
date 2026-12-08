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
        IReadOnlyList<DecoyState> decoys,
        IReadOnlyList<DecoyState> stepBoundaryDecoys,
        IReadOnlyList<SensorSideState> sensors,
        WorldHistory history,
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
            decoys = decoys.Select(Canonical).ToArray(),
            step_boundary_decoys = stepBoundaryDecoys.Select(Canonical).ToArray(),
            sensors = sensors.Select(Canonical).ToArray(),
            history = history.Nodes.Select(node => new
            {
                time_s = node.TimeSec,
                objects = node.Objects
                    .OrderBy(item => item.Id)
                    .Select(item => new
                    {
                        id = item.Id,
                        position_m = new[] { item.Motion.PositionM.X, item.Motion.PositionM.Y },
                        velocity_m_s = new[] { item.Motion.VelocityMS.X, item.Motion.VelocityMS.Y },
                        angle_rad = item.AngleRad,
                        thrust_n = item.ThrustN,
                        radar_active = item.RadarActive,
                        ecm = DataNames.Of(item.EcmMode),
                    })
                    .ToArray(),
            }).ToArray(),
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
                sensor_loss_ratio = config.SensorLossRatio,
                track_stale_extra_s = config.TrackStaleExtraSec,
                track_lost_after_stale_s = config.TrackLostAfterStaleSec,
                track_acceleration_uncertainty_m_s2 = config.TrackAccelerationUncertaintyMPerS2,
                track_extrapolation_step_s = config.TrackExtrapolationStepSec,
                light_delay_buffer_nodes = config.LightDelayBufferNodes,
                false_tracks_per_deceiver = config.FalseTracksPerDeceiver,
                false_track_range_offset_m = config.FalseTrackRangeOffsetM,
                false_track_radial_velocity_m_s = config.FalseTrackRadialVelocityMS,
                warp_ceiling_transit = config.WarpCeilingTransit,
                warp_ceiling_contact = config.WarpCeilingContact,
                attitude_inertia_divisor = config.AttitudeInertiaDivisor,
            },
            ended,
        });

        return Hashing.Short(canonical);
    }

    private static object Canonical(DecoyState decoy) => new
    {
        id = decoy.Id,
        type = decoy.Definition.Type,
        side = decoy.Side.Value,
        position_m = new[] { decoy.Motion.PositionM.X, decoy.Motion.PositionM.Y },
        velocity_m_s = new[] { decoy.Motion.VelocityMS.X, decoy.Motion.VelocityMS.Y },
        launch_time_s = decoy.LaunchTimeSec,
        expires_at_s = decoy.ExpiresAtSec,
    };

    /// <summary>Состояние сенсоров стороны: режимы, треки с уликами, оценкой и статусом.</summary>
    private static object Canonical(SensorSideState state) => new
    {
        radar_active = state.RadarActive,
        ecm = DataNames.Of(state.EcmMode),
        next_track_id = state.NextTrackId,
        tracks = state.Tracks
            .OrderBy(track => track.Id)
            .Select(track => new
            {
                id = track.Id,
                target = track.TargetId,
                target_kind = DataNames.Of(track.TargetKind),
                is_false = track.IsFalse,
                bearing_rad = track.BearingRad,
                bearing_sigma_rad = track.BearingSigmaRad,
                range_m = track.RangeM,
                range_sigma_m = track.RangeSigmaM,
                radial_velocity_m_s = track.RadialVelocityMS,
                radial_velocity_sigma_m_s = track.RadialVelocitySigmaMS,
                source = DataNames.Of(track.Source),
                source_type = track.SourceType is { } type ? DataNames.Of(type) : null,
                track_class = DataNames.Of(track.Class),
                evidence_s = track.EvidenceSec,
                decoy_evidence_s = track.DecoyEvidenceSec,
                last_update_s = track.LastUpdateSec,
                light_delay_s = track.LightDelaySec,
                state_flags = (int)track.StateFlags,
                fresh = track.Fresh,
                stale_after_s = track.StaleAfterSec,
                estimate = Canonical(track.Estimate),
                estimate_time_s = track.EstimateTimeSec,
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
                rcs_enabled = state.RcsEnabled,
                destroyed = state.Destroyed,
                destroyed_by_body_id = state.DestroyedByBodyId,
                maneuver = Canonical(state.Maneuver),
                manual = Canonical(state.Manual),
            };
        }

        return result;
    }

    private static object? Canonical(ShipManualControl? manual) => manual is { } value
        ? new
        {
            torque_command = value.TorqueCommand,
            damping = value.Damping,
            throttle = value.Throttle,
            throttle_target = value.ThrottleTarget,
            engine_on = value.EngineOn,
        }
        : null;

    private static object? Canonical(ShipManeuver? maneuver)
    {
        if (maneuver is not { } value)
        {
            return null;
        }

        // Тело отсчёта пресета (тикет 137) попадает в каноническую форму только когда задано:
        // манёвр без тела хешируется как раньше — прежние записи боя воспроизводятся.
        var fields = new Dictionary<string, object?>
        {
            ["kind"] = DataNames.Of(value.Kind),
            ["preset"] = DataNames.Of(value.Preset),
            ["direction_rad"] = value.DirectionRad,
            ["delta_v_target_m_s"] = value.DeltaVTargetMS,
            ["delta_v_remaining_m_s"] = value.DeltaVRemainingMS,
            ["throttle"] = value.Throttle,
            ["order_time_s"] = value.OrderTimeSec,
            ["has_deadline"] = value.HasDeadline,
            ["turn_start_time_s"] = value.TurnStartTimeSec,
            ["start_time_s"] = value.StartTimeSec,
            ["phase"] = DataNames.Of(value.Phase),
            ["warned_late"] = value.WarnedLate,
        };
        if (value.FrameBodyId is { } frameBodyId)
        {
            fields["frame_body_id"] = frameBodyId;
        }

        return fields;
    }
}
