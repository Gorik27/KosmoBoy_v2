namespace KosmoBoy.Sim;

/// <summary>
/// Подсистема сенсоров: раз в свой квант считает, что каждая сторона видит своими каналами,
/// и обновляет треки. Наблюдение берётся из текущего состояния мира; задержка света, буфер
/// прошлых состояний, гистерезис потери и ложные треки — тикет 21.
/// </summary>
internal sealed class SensorSystem
{
    private readonly SensorSuite?[] _suites;
    private readonly ShipSignature[] _signatures;
    private readonly ShipModel[] _models;
    private readonly SideId[] _sides;
    private readonly SensorSideState[] _states;
    private readonly SimulationConfig _config;
    private readonly double _starLuminosityW;

    public SensorSystem(
        IReadOnlyList<ShipModel> models,
        IReadOnlyList<SideId> sides,
        SimulationConfig config,
        double starLuminosityW)
    {
        _models = [.. models];
        _suites = _models.Select(model => model.Sensor).ToArray();
        _signatures = _models.Select(model => model.Signature).ToArray();
        _sides = [.. sides];
        _config = config;
        _starLuminosityW = starLuminosityW;

        _states = new SensorSideState[_models.Length];
        for (var index = 0; index < _states.Length; index++)
        {
            _states[index] = new SensorSideState();
        }
    }

    public SensorSideState StateOf(int shipIndex) => _states[shipIndex];

    /// <summary>Состояния сенсоров по индексу корабля — для снимка мира и хеша состояния.</summary>
    public IReadOnlyList<SensorSideState> States => _states;

    public void SetRadarActive(int shipIndex, bool active) => _states[shipIndex].RadarActive = active;

    /// <summary>
    /// Квант сенсоров по правилу тикета 05: <c>max(0,25 с; R/(10c))</c> до ближайшей чужой цели.
    /// Пока он действует, шаг мира не больше него: сенсоры обновляются на границах шага, и без
    /// этого кванта обнаружение проскакивало бы между границами. null — смотреть не на что.
    /// </summary>
    public double? StepQuantumSec(IReadOnlyList<ShipState> ships)
    {
        double? quantum = null;

        for (var observer = 0; observer < ships.Count; observer++)
        {
            if (_suites[observer] is null)
            {
                continue;
            }

            var nearestRangeM = double.PositiveInfinity;
            for (var target = 0; target < ships.Count; target++)
            {
                if (target == observer || ships[target].Side == ships[observer].Side)
                {
                    continue;
                }

                nearestRangeM = Math.Min(
                    nearestRangeM,
                    ships[target].Motion.PositionM.DistanceTo(ships[observer].Motion.PositionM));
            }

            if (double.IsPositiveInfinity(nearestRangeM))
            {
                continue;
            }

            var value = Math.Max(
                _config.SensorQuantumSec,
                nearestRangeM / (10 * PhysicsConstants.SpeedOfLightMS));
            quantum = quantum is { } current ? Math.Min(current, value) : value;
        }

        return quantum;
    }

    /// <summary>
    /// Обновить треки всех сторон на шаге <paramref name="stepSec"/>. Возвращает истину, если
    /// картина изменилась: трек появился или потерян — это событие обнаружения для клиента.
    /// </summary>
    public bool Update(double timeSec, double stepSec, IReadOnlyList<ShipState> ships)
    {
        if (!(stepSec > 0))
        {
            return false;
        }

        var pictureChanged = false;

        for (var observer = 0; observer < ships.Count; observer++)
        {
            var state = _states[observer];
            var suite = _suites[observer];
            if (suite is null)
            {
                pictureChanged |= state.Tracks.Count > 0;
                state.Tracks.Clear();
                continue;
            }

            var detectedTargets = new List<int>();
            for (var target = 0; target < ships.Count; target++)
            {
                if (target == observer || ships[target].Side == ships[observer].Side)
                {
                    continue;
                }

                if (Measure(observer, target, ships, state.RadarActive) is not { } measurement)
                {
                    continue;
                }

                detectedTargets.Add(target);
                pictureChanged |= UpdateTrack(state, suite, measurement, target, timeSec, stepSec);
            }

            // Потеря контакта с гистерезисом и экстраполяцией — тикет 21. Здесь трек без
            // свежих измерений исчезает из картины стороны.
            pictureChanged |= state.Tracks.RemoveAll(track => !detectedTargets.Contains(track.TargetIndex)) > 0;
        }

        return pictureChanged;
    }

    /// <summary>Сенсорная картина стороны на текущий момент: треки с возрастом данных.</summary>
    public SensorSnapshot Snapshot(int shipIndex, double gameTimeSec)
    {
        var suite = _suites[shipIndex];
        var state = _states[shipIndex];
        var side = _sides[shipIndex];
        var tracks = state.Tracks
            .OrderBy(track => track.Id)
            .Select(track => ToSnapshot(track, side, suite, gameTimeSec))
            .ToArray();

        return new SensorSnapshot
        {
            Side = side,
            HasSensorModule = suite is not null,
            RadarActive = state.RadarActive,
            Tracks = Array.AsReadOnly(tracks),
        };
    }

    private static TrackSnapshot ToSnapshot(
        TrackState track,
        SideId side,
        SensorSuite? suite,
        double gameTimeSec) =>
        new()
        {
            Id = track.Id,
            Side = side,
            BearingRad = track.BearingRad,
            BearingSigmaRad = track.BearingSigmaRad,
            RangeM = track.RangeM,
            RangeSigmaM = track.RangeSigmaM,
            RadialVelocityMS = track.RadialVelocityMS,
            Source = track.Source,
            SourceType = track.SourceType,
            Class = track.Class,
            Confidence = suite is null
                ? 0
                : Math.Clamp(track.EvidenceSec / suite.Tracking.ConfidenceEvidence, 0, 1),
            Status = TrackStatus.Tracked,
            StateFlags = track.StateFlags,
            LastUpdateSec = track.LastUpdateSec,
            AgeSec = Math.Max(0, gameTimeSec - track.LastUpdateSec),
        };

    /// <summary>
    /// Обновить или завести трек по измерению. Улики копятся от измерения к измерению;
    /// первое измерение только заводит контакт, поэтому класс не появляется вместе с ним.
    /// Возвращает истину, если трек заведён впервые.
    /// </summary>
    private bool UpdateTrack(
        SensorSideState state,
        SensorSuite suite,
        ChannelMeasurement measurement,
        int targetIndex,
        double timeSec,
        double stepSec)
    {
        var existing = state.Tracks.FindIndex(track => track.TargetIndex == targetIndex);
        var previous = existing >= 0 ? state.Tracks[existing] : null;
        var evidenceSec = previous is null
            ? 0
            : previous.EvidenceSec + (measurement.EvidenceRatio * stepSec);

        var tracking = suite.Tracking;
        var identified = evidenceSec >= tracking.SourceEvidence;
        var trackClass = TrackClass.Unknown;
        if (identified)
        {
            trackClass = TrackClass.Source;
        }

        if (evidenceSec >= tracking.ClassEvidence)
        {
            trackClass = TrackClass.Ship;
        }

        // Состояние цели — следующая ступень лестницы: пока улик не хватило, трек его не знает.
        var stateFlags = evidenceSec >= tracking.StateEvidence ? measurement.Flags : TrackStateFlags.None;

        if (evidenceSec >= tracking.SilhouetteEvidence
            && measurement.RangeM is { } rangeM
            && rangeM * suite.BestAngularResolutionRad <= tracking.SilhouetteLengthM)
        {
            trackClass = TrackClass.Silhouette;
        }

        var track = new TrackState
        {
            Id = previous?.Id ?? state.NextTrackId++,
            TargetIndex = targetIndex,
            BearingRad = measurement.BearingRad,
            BearingSigmaRad = measurement.BearingSigmaRad,
            RangeM = measurement.RangeM,
            RangeSigmaM = measurement.RangeSigmaM,
            RadialVelocityMS = measurement.RadialVelocityMS,
            Source = measurement.Source,
            SourceType = identified ? measurement.SourceType : null,
            Class = trackClass,
            EvidenceSec = evidenceSec,
            LastUpdateSec = timeSec,
            StateFlags = stateFlags,
        };

        if (existing >= 0)
        {
            state.Tracks[existing] = track;
            return false;
        }

        state.Tracks.Add(track);
        return true;
    }

    /// <summary>
    /// Измерение на пару «наблюдатель — цель»: каждый канал решает, видит ли он цель, а трек
    /// берёт лучшую оценку — пеленг с наименьшей σ и радарную дальность. Источником помечается
    /// канал, давший дальность (радар), иначе канал с лучшим пеленгом.
    /// </summary>
    private ChannelMeasurement? Measure(
        int observer,
        int target,
        IReadOnlyList<ShipState> ships,
        bool radarActive)
    {
        var suite = _suites[observer]!;
        var observerShip = ships[observer];
        var targetShip = ships[target];
        var delta = targetShip.Motion.PositionM - observerShip.Motion.PositionM;
        var rangeM = delta.Length;
        if (!(rangeM > 0) || !double.IsFinite(rangeM))
        {
            return null;
        }

        var bearingRad = Math.Atan2(delta.Y, delta.X);
        var relativeVelocity = targetShip.Motion.VelocityMS - observerShip.Motion.VelocityMS;
        var radialVelocityMS = delta.Dot(relativeVelocity) / rangeM;
        var toObserver = new Vec2(-delta.X / rangeM, -delta.Y / rangeM);
        var nose = new Vec2(Math.Cos(targetShip.AngleRad), Math.Sin(targetShip.AngleRad));
        var aspectRad = Math.Acos(Math.Clamp(nose.Dot(toObserver), -1, 1));

        var signature = _signatures[target];
        var (thrustN, ispSec) = ActiveThrust(target, targetShip);
        var plumeIntensity = signature.PlumeIntensityWPerSr(thrustN, ispSec);
        var radiatorIntensity = signature.RadiatorIntensityWPerSr;
        var reflectedIntensity = ReflectedIntensity(signature, targetShip, toObserver, aspectRad);
        var totalIntensity = plumeIntensity + radiatorIntensity + reflectedIntensity;

        var detectionRatio = _config.SensorDetectionRatio;

        // Улики копятся по самому сильному принятому сигналу: яркость пассивного канала
        // говорит о цели, даже когда дальность даёт радар.
        var evidenceRatio = 0.0;

        // Состояние цели — не истина, а следствие принятых сигналов: каждая составляющая
        // яркости должна сама пройти порог, иначе трек её не различает.
        var stateFlags = TrackStateFlags.None;

        // Пассивный оптико-электронный канал: яркий источник даёт тонкий пеленг без дальности.
        var passiveChannel = suite.Channels.PassiveEo;
        var passiveRatio = SensorRadiometry.PassiveRatio(passiveChannel, totalIntensity, rangeM, detectionRatio);
        ChannelMeasurement? passive = null;
        if (passiveRatio >= 1)
        {
            if (ComponentRatio(passiveRatio, totalIntensity, plumeIntensity) >= 1)
            {
                stateFlags |= TrackStateFlags.Burning;
            }

            if (ComponentRatio(passiveRatio, totalIntensity, radiatorIntensity) >= 1)
            {
                stateFlags |= TrackStateFlags.RadiatorsHot;
            }

            evidenceRatio = Math.Max(evidenceRatio, passiveRatio);
            passive = new ChannelMeasurement
            {
                Source = TrackSource.PassiveEo,
                EvidenceRatio = passiveRatio,
                BearingRad = bearingRad,
                BearingSigmaRad = BearingSigmaRad(
                    passiveChannel.ApertureM,
                    passiveChannel.WavelengthM,
                    passiveChannel.AngularAccuracyK,
                    SensorRadiometry.PassiveAbsoluteSnr(passiveRatio, detectionRatio)),
                SourceType = DominantSourceType(plumeIntensity, radiatorIntensity, reflectedIntensity),
                Flags = stateFlags,
            };
        }

        // RWR — пассивный приёмник: пеленг на излучатель, без дальности.
        ChannelMeasurement? rwr = null;
        if (_states[target].RadarActive && _suites[target] is { } targetSuite)
        {
            var rwrChannel = suite.Channels.Rwr;
            var ratio = SensorRadiometry.RwrRatio(
                rwrChannel,
                targetSuite.Channels.Radar.TransmitPowerW,
                targetSuite.Channels.Radar.AntennaGain,
                rangeM,
                detectionRatio);

            if (ratio >= 1)
            {
                stateFlags |= TrackStateFlags.RadarActive;
                evidenceRatio = Math.Max(evidenceRatio, ratio);
                rwr = new ChannelMeasurement
                {
                    Source = TrackSource.Rwr,
                    EvidenceRatio = ratio,
                    BearingRad = bearingRad,
                    BearingSigmaRad = BearingSigmaRad(
                        rwrChannel.ApertureM,
                        rwrChannel.WavelengthM,
                        rwrChannel.AngularAccuracyK,
                        SensorRadiometry.PassiveAbsoluteSnr(ratio, detectionRatio)),
                    SourceType = TrackSourceType.Emitter,
                    Flags = stateFlags,
                };
            }
        }

        // Радар: дальность и радиальная скорость, но включённый радар видно издалека.
        ChannelMeasurement? radar = null;
        if (radarActive)
        {
            var radarChannel = suite.Channels.Radar;
            var ratio = SensorRadiometry.RadarRatio(
                radarChannel,
                signature.RcsM2(aspectRad),
                rangeM,
                detectionRatio);

            if (ratio >= 1)
            {
                evidenceRatio = Math.Max(evidenceRatio, ratio);
                var snr = SensorRadiometry.RadarAbsoluteSnr(ratio, radarChannel, detectionRatio);
                radar = new ChannelMeasurement
                {
                    Source = TrackSource.Radar,
                    EvidenceRatio = ratio,
                    BearingRad = bearingRad,
                    BearingSigmaRad = BearingSigmaRad(
                        radarChannel.ApertureM,
                        radarChannel.WavelengthM,
                        radarChannel.AngularAccuracyK,
                        snr),
                    RangeM = rangeM,
                    RangeSigmaM = SensorRadiometry.RangeSigmaM(radarChannel, snr),
                    RadialVelocityMS = radialVelocityMS,
                    SourceType = TrackSourceType.Reflection,
                    Flags = stateFlags,
                };
            }
        }

        var bearingSource = passive;
        if (rwr is { } rwrMeasurement
            && (bearingSource is null || rwrMeasurement.BearingSigmaRad < bearingSource.Value.BearingSigmaRad))
        {
            bearingSource = rwrMeasurement;
        }

        if (radar is { } radarMeasurement
            && (bearingSource is null || radarMeasurement.BearingSigmaRad < bearingSource.Value.BearingSigmaRad))
        {
            bearingSource = radarMeasurement;
        }

        if (bearingSource is null)
        {
            return null;
        }

        return new ChannelMeasurement
        {
            Source = radar is null ? bearingSource.Value.Source : TrackSource.Radar,
            EvidenceRatio = evidenceRatio,
            BearingRad = bearingSource.Value.BearingRad,
            BearingSigmaRad = bearingSource.Value.BearingSigmaRad,
            RangeM = radar?.RangeM,
            RangeSigmaM = radar?.RangeSigmaM,
            RadialVelocityMS = radar?.RadialVelocityMS,
            SourceType = passive?.SourceType
                         ?? (rwr is null ? TrackSourceType.Reflection : TrackSourceType.Emitter),
            Flags = stateFlags,
        };
    }

    /// <summary>Тяга и удельный импульс на текущем шаге: факел есть только в фазе прожига.</summary>
    private (double ThrustN, double IspSec) ActiveThrust(int targetIndex, ShipState state) =>
        state.Maneuver is { Phase: ManeuverPhase.Burning, Throttle: > 0 } maneuver
            ? (_models[targetIndex].MainThrustN * maneuver.Throttle, _models[targetIndex].IspEffectiveS)
            : (0, 0);

    /// <summary>
    /// Отражённый солнечный свет: <c>albedo·Φ·A_сеч·|cos θ|/π</c>, где Φ — облучённость цели
    /// звездой, а θ — угол между направлениями на звезду и на наблюдателя.
    /// </summary>
    private double ReflectedIntensity(
        ShipSignature signature,
        ShipState targetState,
        Vec2 toObserver,
        double aspectRad)
    {
        var position = targetState.Motion.PositionM;
        var distanceToStarM = position.Length;
        if (!(distanceToStarM > 0) || !double.IsFinite(distanceToStarM) || !(_starLuminosityW > 0))
        {
            return 0;
        }

        var solarFluxWPerM2 = _starLuminosityW / (4 * Math.PI * distanceToStarM * distanceToStarM);
        var toStar = new Vec2(-position.X / distanceToStarM, -position.Y / distanceToStarM);
        var cosPhase = Math.Abs(toStar.Dot(toObserver));

        return signature.Albedo(aspectRad)
               * solarFluxWPerM2
               * signature.OpticalCrossM2(aspectRad)
               * cosPhase
               / Math.PI;
    }

    /// <summary>
    /// Отношение сигнал/порог одной составляющей яркости: доля в суммарной силе излучения,
    /// умноженная на отношение по сумме. Нужно, чтобы «горит» и «радиаторы горячие» были
    /// выводами из сигнала, а не из истины.
    /// </summary>
    private static double ComponentRatio(double totalRatio, double totalIntensity, double componentIntensity) =>
        totalIntensity > 0 ? totalRatio * (componentIntensity / totalIntensity) : 0;

    private static double BearingSigmaRad(
        double apertureM,
        double wavelengthM,
        double angularAccuracyK,
        double absoluteSnr) =>
        SensorRadiometry.AngularSigmaRad(
            SensorRadiometry.AngularResolutionRad(wavelengthM, apertureM),
            angularAccuracyK,
            absoluteSnr);

    /// <summary>Тип источника по вкладу в яркость: факел, радиаторы или отражённый свет.</summary>
    private static TrackSourceType DominantSourceType(
        double plumeIntensity,
        double radiatorIntensity,
        double reflectedIntensity)
    {
        if (plumeIntensity > 0 && plumeIntensity >= radiatorIntensity && plumeIntensity >= reflectedIntensity)
        {
            return TrackSourceType.Plume;
        }

        return radiatorIntensity >= reflectedIntensity
            ? TrackSourceType.Radiator
            : TrackSourceType.Reflection;
    }
}
