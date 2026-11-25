using System.Text.Json.Nodes;

namespace KosmoBoy.Sim;

/// <summary>
/// Картина для программы скриптов — JSON-проекция Observation (тикет 31). Единственный источник
/// данных — <see cref="Simulation.Observe"/>, поэтому истинных положений чужих объектов в картине
/// нет по построению: треки несут пеленг, дальность и σ, тела карты — эфемериды, свои данные — точно.
/// </summary>
internal static class ScriptPictureJson
{
    /// <summary>Версия API программ: растёт при расширении картины и приказов (тикет 09 § 12).</summary>
    public const int ApiVersion = 1;

    public static string From(Observation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);

        var picture = new JsonObject
        {
            ["api_version"] = ApiVersion,
            ["now"] = observation.GameTimeSec,
            ["ship"] = BuildShip(observation.OwnShip),
            ["bodies"] = BuildBodies(observation.Bodies),
            ["sensors"] = new JsonObject
            {
                ["has_module"] = observation.Sensors.HasSensorModule,
                ["radar_active"] = observation.Sensors.RadarActive,
                ["ecm_mode"] = DataNames.Of(observation.Sensors.EcmMode),
                ["tracks"] = BuildTracks(observation.Sensors.Tracks),
            },
            ["nav"] = BuildNav(observation.OwnShip),
        };

        return picture.ToJsonString();
    }

    private static JsonNode? BuildShip(ShipSnapshot? ship)
    {
        if (ship is null)
        {
            return null;
        }

        var performance = ship.Performance;
        var tanks = new JsonArray();
        foreach (var tank in ship.Tanks)
        {
            tanks.Add(new JsonObject
            {
                ["index"] = tank.Index,
                ["module_id"] = tank.ModuleId,
                ["name"] = tank.Name,
                ["propellant"] = tank.Propellant,
                ["fill_kg"] = tank.FillKg,
                ["capacity_kg"] = tank.CapacityKg,
                ["dry_mass_kg"] = tank.DryMassKg,
                ["jettisonable"] = tank.Jettisonable,
                ["jettisoned"] = tank.Jettisoned,
            });
        }

        return new JsonObject
        {
            ["id"] = ship.ShipId,
            ["name"] = ship.ShipName,
            ["position_m"] = BuildVector(ship.State.Motion.PositionM),
            ["velocity_m_s"] = BuildVector(ship.State.Motion.VelocityMS),
            ["angle_rad"] = ship.State.AngleRad,
            ["angular_velocity_rad_s"] = ship.State.AngularVelocityRadPerSec,
            ["mass_kg"] = performance.WetMassKg,
            ["dry_mass_kg"] = performance.DryMassKg,
            ["main_propellant_kg"] = performance.MainPropellantKg,
            ["main_propellant_capacity_kg"] = performance.MainPropellantCapacityKg,
            ["rcs_propellant_kg"] = performance.RcsPropellantKg,
            ["rcs_propellant_capacity_kg"] = performance.RcsPropellantCapacityKg,
            ["delta_v_m_s"] = performance.DeltaVWithoutJettisonMS,
            ["delta_v_with_jettison_m_s"] = performance.DeltaVWithJettisonMS,
            ["full_thrust_time_sec"] = performance.FullThrustTimeSec,
            ["full_thrust_acceleration_m_s2"] = performance.FullThrustAccelerationMPerS2,
            ["thrust_n"] = performance.ThrustN,
            ["current_thrust_n"] = performance.CurrentThrustN,
            ["current_acceleration_m_s2"] = performance.CurrentAccelerationMPerS2,
            ["ammo_count"] = ship.State.AmmoCount,
            ["decoy_count"] = ship.State.DecoyCount,
            ["rcs_enabled"] = ship.State.RcsEnabled,
            ["gyro_torque_nm"] = performance.GyroTorqueNm,
            ["rcs_torque_nm"] = performance.RcsTorqueNm,
            ["tanks"] = tanks,
        };
    }

    private static JsonNode? BuildNav(ShipSnapshot? ship)
    {
        if (ship is null)
        {
            return null;
        }

        return new JsonObject
        {
            ["dominant_body_id"] = ship.DominantBodyId,
            ["relative_state"] = BuildProbe(ship.RelativeState),
            ["orbit"] = BuildOrbit(ship.Orbit),
            ["solar_orbit"] = BuildOrbit(ship.SolarOrbit),
        };
    }

    private static JsonNode BuildProbe(ProbeState state) => new JsonObject
    {
        ["position_m"] = BuildVector(state.PositionM),
        ["velocity_m_s"] = BuildVector(state.VelocityMS),
    };

    private static JsonObject? BuildOrbit(ShipOrbit? orbit)
    {
        if (orbit is null)
        {
            return null;
        }

        return new JsonObject
        {
            ["body_id"] = orbit.BodyId,
            ["body_name"] = orbit.BodyName,
            ["is_closed"] = orbit.IsClosed,
            ["semi_major_axis_m"] = orbit.SemiMajorAxisM,
            ["eccentricity"] = orbit.Eccentricity,
            ["periapsis_radius_m"] = orbit.PeriapsisRadiusM,
            ["apoapsis_radius_m"] = orbit.ApoapsisRadiusM is { } apoapsis ? apoapsis : null,
            ["periapsis_longitude_rad"] = orbit.PeriapsisLongitudeRad,
            ["mean_anomaly_rad"] = orbit.MeanAnomalyRad,
            ["period_sec"] = orbit.PeriodSec is { } period ? period : null,
        };
    }

    private static JsonArray BuildBodies(IReadOnlyList<BodySnapshot> bodies)
    {
        var array = new JsonArray();
        foreach (var body in bodies)
        {
            JsonObject? orbit = null;
            if (body.Orbit is { } orbitElements)
            {
                orbit = new JsonObject
                {
                    ["semi_major_axis_m"] = orbitElements.SemiMajorAxisM,
                    ["eccentricity"] = orbitElements.Eccentricity,
                    ["periapsis_longitude_rad"] = orbitElements.PeriapsisLongitudeRad,
                    ["mean_anomaly_rad"] = orbitElements.MeanAnomalyRad,
                };
            }

            array.Add(new JsonObject
            {
                ["id"] = body.Id,
                ["name"] = body.Name,
                ["mass_kg"] = body.MassKg,
                ["radius_m"] = body.RadiusM,
                ["is_star"] = body.IsStar,
                ["position_m"] = BuildVector(body.PositionM),
                ["velocity_m_s"] = BuildVector(body.VelocityMS),
                ["orbit"] = orbit,
            });
        }

        return array;
    }

    private static JsonArray BuildTracks(IReadOnlyList<TrackSnapshot> tracks)
    {
        var array = new JsonArray();
        foreach (var track in tracks)
        {
            var item = new JsonObject
            {
                ["id"] = track.Id,
                ["bearing_rad"] = track.BearingRad,
                ["bearing_sigma_rad"] = track.BearingSigmaRad,
                ["range_m"] = track.RangeM is { } rangeM ? rangeM : null,
                ["range_sigma_m"] = track.RangeSigmaM is { } rangeSigma ? rangeSigma : null,
                ["radial_velocity_m_s"] = track.RadialVelocityMS is { } radial ? radial : null,
                ["closing_speed_m_s"] = track.ClosingSpeedMS is { } closing ? closing : null,
                ["time_to_closest_approach_sec"] =
                    track.TimeToClosestApproachSec is { } tca ? tca : null,
                ["source"] = track.SourceName,
                ["source_type"] = track.SourceTypeName,
                ["class"] = track.ClassName,
                ["kind"] = track.KindName,
                ["confidence"] = track.Confidence,
                ["status"] = track.StatusName,
                ["state"] = track.StateName,
                ["last_update_sec"] = track.LastUpdateSec,
                ["age_sec"] = track.AgeSec,
                ["light_delay_sec"] = track.LightDelaySec,
            };

            if (track.Ellipse is { } ellipse)
            {
                item["ellipse"] = new JsonObject
                {
                    ["semi_major_m"] = ellipse.SemiMajorM,
                    ["semi_minor_m"] = ellipse.SemiMinorM,
                    ["angle_rad"] = ellipse.AngleRad,
                };
            }

            array.Add(item);
        }

        return array;
    }

    private static JsonObject BuildVector(Vec2 vector) => new()
    {
        ["x"] = vector.X,
        ["y"] = vector.Y,
    };
}
