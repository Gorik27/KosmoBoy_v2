namespace KosmoBoy.Sim;

/// <summary>
/// Подсистема сенсоров: раз в свой квант считает, что каждая сторона видит своими каналами,
/// и обновляет треки. Наблюдение берётся из буфера прошлых состояний в момент <c>t − R/c</c>:
/// трек указывает туда, где цель была, а возраст и задержка света говорят, насколько это давно.
///
/// Обнаружение — при отношении 10, потеря — при 5: трек, который уже ведётся, переживает
/// просадку сигнала до порога потери, поэтому цель не мигает на границе. Трек без обновлений
/// экстраполируется тем же интегратором и тем же полем, что и мир; эллипс неопределённости
/// растёт с возрастом и сужается от новых измерений.
///
/// РЭБ: шумовая помеха поднимает порог приёма чужого радара и забивает собственный приём,
/// обманная подбрасывает поддельные отметки без объекта на пеленге постановщика. Тепловая
/// ловушка — обычный объект мира со своей сигнатурой и сроком жизни.
/// </summary>
internal sealed class SensorSystem
{
    /// <summary>Сколько раз уточняется момент <c>t − R/c</c>: сходится за два-три прохода.</summary>
    private const int RetardationIterations = 3;

    /// <summary>Шаг пространства номеров поддельных отметок, чтобы они не совпали с объектами.</summary>
    private const int FalseTrackIdStride = 100;

    /// <summary>Минимальный интервал между измерениями для оценки скорости по разности положений, с.</summary>
    private const double MinimumVelocityBaselineSec = 1;

    private readonly SensorSuite?[] _suites;
    private readonly SideId[] _sides;
    private readonly SensorSideState[] _states;
    private readonly SimulationConfig _config;
    private readonly GravityField _field;
    private readonly double _starLuminosityW;

    public SensorSystem(
        IReadOnlyList<ShipModel> models,
        IReadOnlyList<SideId> sides,
        SimulationConfig config,
        double starLuminosityW,
        GravityField field)
    {
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(sides);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(field);

        _suites = models.Select(model => model.Sensor).ToArray();
        _sides = [.. sides];
        _config = config;
        _starLuminosityW = starLuminosityW;
        _field = field;

        _states = new SensorSideState[_suites.Length];
        for (var index = 0; index < _states.Length; index++)
        {
            _states[index] = new SensorSideState();
        }
    }

    public SensorSideState StateOf(int shipIndex) => _states[shipIndex];

    /// <summary>Состояния сенсоров по индексу корабля — для снимка мира и хеша состояния.</summary>
    public IReadOnlyList<SensorSideState> States => _states;

    public void SetRadarActive(int shipIndex, bool active) => _states[shipIndex].RadarActive = active;

    public void SetEcmMode(int shipIndex, EcmMode mode) => _states[shipIndex].EcmMode = mode;

    /// <summary>
    /// Квант сенсоров по правилу тикета 05: <c>max(0,25 с; R/(10c))</c> до ближайшего чужого
    /// объекта. Пока он действует, шаг мира не больше него: сенсоры обновляются на границах шага,
    /// а буфер задержки света получает узлы не реже десятой части светового времени.
    /// null — смотреть не на что.
    /// </summary>
    public double? StepQuantumSec(IReadOnlyList<SensorObject> objects)
    {
        double? quantum = null;

        for (var observer = 0; observer < _states.Length; observer++)
        {
            if (_suites[observer] is null)
            {
                continue;
            }

            var observerObject = FindShip(objects, _sides[observer]);
            if (observerObject is null)
            {
                continue;
            }

            var nearestRangeM = double.PositiveInfinity;
            foreach (var target in objects)
            {
                if (target.Side == observerObject.Side || target.Destroyed)
                {
                    continue;
                }

                nearestRangeM = Math.Min(
                    nearestRangeM,
                    target.Motion.PositionM.DistanceTo(observerObject.Motion.PositionM));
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
    /// Обновить треки всех сторон на шаге <paramref name="stepSec"/>. Возвращает события картины:
    /// трек заведён или потерян. Их клиент показывает остановкой продвижения времени.
    /// </summary>
    public IReadOnlyList<SensorPictureEvent> Update(
        double timeSec,
        double stepSec,
        IReadOnlyList<SensorObject> objects,
        WorldHistory history)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(history);

        var events = new List<SensorPictureEvent>();
        if (!(stepSec > 0))
        {
            return events;
        }

        var detectionThreshold = 1.0;
        var lossThreshold = _config.SensorLossRatio / _config.SensorDetectionRatio;

        for (var observer = 0; observer < _states.Length; observer++)
        {
            var state = _states[observer];
            var suite = _suites[observer];
            var side = _sides[observer];

            if (suite is null)
            {
                // Сенсор задаётся загрузкой и не снимается в бою, поэтому треков у такой
                // стороны быть не может; ветка остаётся защитой от будущих отказов подсистемы.
                continue;
            }

            var observerObject = FindShip(objects, side);
            if (observerObject is null || observerObject.Destroyed)
            {
                // Погибший корабль не наблюдает: его треки замирают и уходят в потерю сами.
                continue;
            }

            UpdateFalseTracks(state, suite, side, observerObject, objects, history, timeSec, stepSec, lossThreshold, events);

            var refreshed = new HashSet<int>();

            foreach (var target in objects)
            {
                if (target.Side == side || target.Destroyed)
                {
                    continue;
                }

                var existing = FindRealTrack(state.Tracks, target.Id);
                var measurement = Measure(
                    state,
                    suite,
                    observerObject,
                    target,
                    objects,
                    history,
                    timeSec,
                    lossThreshold,
                    detectionThreshold);

                if (existing is not null)
                {
                    if (measurement is { } value)
                    {
                        var updated = UpdateTrack(state, existing, observerObject, target, suite, value, stepSec);
                        Replace(state, updated);
                        refreshed.Add(updated.Id);
                    }

                    continue;
                }

                if (measurement is { } first && first.ExceedsDetection)
                {
                    var created = UpdateTrack(state, null, observerObject, target, suite, first, stepSec);
                    state.Tracks.Add(created);
                    refreshed.Add(created.Id);
                    events.Add(new SensorPictureEvent(
                        side,
                        created.Id,
                        Detected: true,
                        $"Обнаружен новый контакт: трек {created.Id}, задержка света {created.LightDelaySec:0.###} с."));
                }
            }

            // Треки без свежего измерения экстраполируются тем же интегратором и тем же полем.
            foreach (var track in state.Tracks.ToArray())
            {
                if (track.IsFalse || refreshed.Contains(track.Id))
                {
                    continue;
                }

                Replace(state, Coast(track, timeSec));
            }

            // Устаревший трек живёт ещё немного и затем удаляется: контакт потерян.
            foreach (var track in state.Tracks.ToArray())
            {
                var ageSec = Math.Max(0, timeSec - track.LastUpdateSec);
                if (track.Fresh || ageSec <= track.StaleAfterSec + _config.TrackLostAfterStaleSec)
                {
                    continue;
                }

                state.Tracks.Remove(track);
                events.Add(new SensorPictureEvent(
                    side,
                    track.Id,
                    Detected: false,
                    $"Трек {track.Id} потерян: обновлений не было {ageSec:0.###} с."));
            }
        }

        return events;
    }

    /// <summary>Сенсорная картина стороны на текущий момент: треки с возрастом и задержкой света.</summary>
    public SensorSnapshot Snapshot(
        int shipIndex,
        double gameTimeSec,
        IReadOnlyList<SensorObject> objects,
        bool modelView)
    {
        ArgumentNullException.ThrowIfNull(objects);

        var suite = _suites[shipIndex];
        var state = _states[shipIndex];
        var side = _sides[shipIndex];
        var observer = FindShip(objects, side);
        var tracks = state.Tracks
            .OrderBy(track => track.Id)
            .Select(track => ToSnapshot(track, side, suite, gameTimeSec, observer, modelView))
            .ToArray();

        return new SensorSnapshot
        {
            Side = side,
            HasSensorModule = suite is not null,
            RadarActive = state.RadarActive,
            EcmMode = state.EcmMode,
            Tracks = Array.AsReadOnly(tracks),
        };
    }

    private TrackSnapshot ToSnapshot(
        TrackState track,
        SideId side,
        SensorSuite? suite,
        double gameTimeSec,
        SensorObject? observer,
        bool modelView)
    {
        var ageSec = Math.Max(0, gameTimeSec - track.LastUpdateSec);
        var bearingRad = track.BearingRad;
        double? rangeM = null;

        if (track.Fresh)
        {
            // Пока трек обновляется, показываем само измерение: оно указывает туда, где цель
            // была R/c назад, а задержка света и возраст говорят, насколько это давно.
            rangeM = track.RangeM;
        }
        else if (track.Estimate is { } estimate && observer is not null)
        {
            var delta = estimate.PositionM - observer.Motion.PositionM;
            rangeM = delta.Length;
            if (rangeM > 0)
            {
                bearingRad = Math.Atan2(delta.Y, delta.X);
            }
        }

        var status = track.Fresh
            ? TrackStatus.Tracked
            : ageSec > track.StaleAfterSec
                ? TrackStatus.Stale
                : TrackStatus.Coasted;

        UncertaintyEllipse? ellipse = null;
        if (rangeM is { } measuredRangeM && track.RangeSigmaM is { } rangeSigmaM)
        {
            var growthM = 0.5 * _config.TrackAccelerationUncertaintyMPerS2 * ageSec * ageSec;
            var radialSigmaM = Math.Sqrt(
                (rangeSigmaM * rangeSigmaM)
                + Math.Pow((track.RadialVelocitySigmaMS ?? 0) * ageSec, 2))
                + growthM;
            var crossSigmaM = (track.BearingSigmaRad * measuredRangeM) + growthM;
            var majorM = Math.Max(radialSigmaM, crossSigmaM);
            var minorM = Math.Min(radialSigmaM, crossSigmaM);
            var angleRad = radialSigmaM >= crossSigmaM ? bearingRad : bearingRad + (Math.PI / 2);
            ellipse = new UncertaintyEllipse(majorM, minorM, angleRad);
        }

        return new TrackSnapshot
        {
            Id = track.Id,
            Side = side,
            BearingRad = bearingRad,
            BearingSigmaRad = track.BearingSigmaRad,
            RangeM = rangeM,
            RangeSigmaM = track.RangeSigmaM,
            RadialVelocityMS = track.RadialVelocityMS,
            Source = track.Source,
            SourceType = track.SourceType,
            Class = track.Class,
            Kind = track.Class is TrackClass.Ship or TrackClass.Silhouette
                ? track.DecoyEvidenceSec >= (suite?.Tracking.DecoyEvidenceThreshold ?? double.PositiveInfinity)
                    ? TrackKind.Decoy
                    : TrackKind.Ship
                : TrackKind.Unknown,
            Confidence = suite is null
                ? 0
                : Math.Clamp(track.EvidenceSec / suite.Tracking.ConfidenceEvidence, 0, 1),
            Status = status,
            StateFlags = track.StateFlags,
            LastUpdateSec = track.LastUpdateSec,
            AgeSec = ageSec,
            LightDelaySec = track.LightDelaySec,
            Ellipse = ellipse,
            IsFalse = modelView && track.IsFalse,
        };
    }

    /// <summary>
    /// Поддельные отметки обманной помехи. Живут, только пока жертва светит радаром и постановщик
    /// передаёт: выключилось любое из двух — отметки гаснут сразу, без экстраполяции. Объекта
    /// за ними нет, пеленг — пеленг постановщика, а дальность и радиальная скорость поддельные.
    /// </summary>
    private void UpdateFalseTracks(
        SensorSideState state,
        SensorSuite suite,
        SideId side,
        SensorObject observer,
        IReadOnlyList<SensorObject> objects,
        WorldHistory history,
        double timeSec,
        double stepSec,
        double lossThreshold,
        List<SensorPictureEvent> events)
    {
        var desired = new HashSet<int>();

        if (observer.RadarActive)
        {
            foreach (var deceiver in objects)
            {
                if (deceiver.Side == observer.Side
                    || deceiver.Kind != SensorObjectKind.Ship
                    || deceiver.EcmMode != EcmMode.Deceive)
                {
                    continue;
                }

                if (!TryRetarded(observer, deceiver, history, timeSec, out var retarded, out var measurementTimeSec, out var lightDelaySec))
                {
                    continue;
                }

                var delta = retarded.Motion.PositionM - observer.Motion.PositionM;
                var rangeM = delta.Length;
                if (!(rangeM > 0) || !double.IsFinite(rangeM))
                {
                    continue;
                }

                var toObserver = new Vec2(-delta.X / rangeM, -delta.Y / rangeM);
                var nose = new Vec2(Math.Cos(retarded.AngleRad), Math.Sin(retarded.AngleRad));
                var aspectRad = Math.Acos(Math.Clamp(nose.Dot(toObserver), -1, 1));
                var ratio = SensorRadiometry.RadarRatio(
                    suite.Channels.Radar,
                    deceiver.Signature.RcsM2(aspectRad),
                    rangeM,
                    _config.SensorDetectionRatio);

                if (ratio < lossThreshold)
                {
                    continue;
                }

                var bearingRad = Math.Atan2(delta.Y, delta.X);
                var bearingSigmaRad = BearingSigmaRad(
                    suite.Channels.Radar.ApertureM,
                    suite.Channels.Radar.WavelengthM,
                    suite.Channels.Radar.AngularAccuracyK,
                    SensorRadiometry.RadarAbsoluteSnr(ratio, suite.Channels.Radar, _config.SensorDetectionRatio));

                for (var index = 0; index < _config.FalseTracksPerDeceiver; index++)
                {
                    var targetId = FalseTrackTargetId(deceiver.Id, index);
                    desired.Add(targetId);

                    var fakeRangeM = rangeM + (_config.FalseTrackRangeOffsetM * (index + 1));
                    var fakeRadialVelocityMS = (index % 2 == 0 ? -1 : 1) * _config.FalseTrackRadialVelocityMS;
                    var position = observer.Motion.PositionM + new Vec2(
                        Math.Cos(bearingRad) * fakeRangeM,
                        Math.Sin(bearingRad) * fakeRangeM);

                    var existing = FindFalseTrack(state.Tracks, targetId);
                    var evidenceSec = (existing?.EvidenceSec ?? 0) + (ratio * stepSec);
                    var trackClass = existing?.Class ?? TrackClass.Unknown;
                    if (evidenceSec >= suite.Tracking.SourceEvidence)
                    {
                        trackClass = TrackClass.Source;
                    }

                    if (evidenceSec >= suite.Tracking.ClassEvidence)
                    {
                        // Поддельная отметка может дойти до класса «корабль», но силуэт
                        // и тепловые состояния ей недоступны: тепла за ней нет.
                        trackClass = TrackClass.Ship;
                    }

                    var updated = new TrackState
                    {
                        Id = existing?.Id ?? state.NextTrackId++,
                        TargetId = targetId,
                        TargetKind = SensorObjectKind.Ship,
                        IsFalse = true,
                        BearingRad = bearingRad,
                        BearingSigmaRad = bearingSigmaRad,
                        RangeM = fakeRangeM,
                        RangeSigmaM = SensorRadiometry.RangeSigmaM(
                            suite.Channels.Radar,
                            SensorRadiometry.RadarAbsoluteSnr(ratio, suite.Channels.Radar, _config.SensorDetectionRatio)),
                        RadialVelocityMS = fakeRadialVelocityMS,
                        RadialVelocitySigmaMS = SensorRadiometry.RadialVelocitySigmaMS(
                            suite.Channels.Radar,
                            SensorRadiometry.RadarAbsoluteSnr(ratio, suite.Channels.Radar, _config.SensorDetectionRatio)),
                        Source = TrackSource.Radar,
                        SourceType = TrackSourceType.Reflection,
                        Class = trackClass,
                        EvidenceSec = evidenceSec,
                        DecoyEvidenceSec = 0,
                        LastUpdateSec = measurementTimeSec,
                        LightDelaySec = lightDelaySec,
                        StateFlags = TrackStateFlags.None,
                        Fresh = true,
                        StaleAfterSec = (2 * lightDelaySec) + _config.TrackStaleExtraSec,
                        Estimate = new ProbeState(position, observer.Motion.VelocityMS),
                        EstimateTimeSec = measurementTimeSec,
                    };

                    if (existing is not null)
                    {
                        Replace(state, updated);
                    }
                    else
                    {
                        state.Tracks.Add(updated);
                    }
                }
            }
        }

        foreach (var track in state.Tracks.Where(track => track.IsFalse).ToArray())
        {
            if (desired.Contains(track.TargetId))
            {
                continue;
            }

            state.Tracks.Remove(track);
            events.Add(new SensorPictureEvent(
                side,
                track.Id,
                Detected: false,
                $"Поддельная отметка {track.Id} погасла: помеха или свой радар выключены."));
        }
    }

    /// <summary>
    /// Измерение на пару «наблюдатель — цель»: каждый канал решает, видит ли он цель, а трек
    /// берёт лучшую оценку — пеленг с наименьшей σ и радарную дальность. Источником помечается
    /// канал, давший дальность (радар), иначе канал с лучшим пеленгом.
    /// </summary>
    private ChannelMeasurement? Measure(
        SensorSideState observerState,
        SensorSuite suite,
        SensorObject observer,
        SensorObject target,
        IReadOnlyList<SensorObject> objects,
        WorldHistory history,
        double timeSec,
        double lossThreshold,
        double detectionThreshold)
    {
        if (!TryRetarded(observer, target, history, timeSec, out var retarded, out var measurementTimeSec, out var lightDelaySec))
        {
            return null;
        }

        var delta = retarded.Motion.PositionM - observer.Motion.PositionM;
        var rangeM = delta.Length;
        if (!(rangeM > 0) || !double.IsFinite(rangeM))
        {
            return null;
        }

        var bearingRad = Math.Atan2(delta.Y, delta.X);
        var toObserver = new Vec2(-delta.X / rangeM, -delta.Y / rangeM);
        var nose = new Vec2(Math.Cos(retarded.AngleRad), Math.Sin(retarded.AngleRad));
        var aspectRad = Math.Acos(Math.Clamp(nose.Dot(toObserver), -1, 1));

        var signature = target.Signature;
        var plumeIntensity = signature.PlumeIntensityWPerSr(retarded.ThrustN, target.IspSec);
        var radiatorIntensity = signature.RadiatorIntensityWPerSr;
        var reflectedIntensity = ReflectedIntensity(signature, retarded.Motion.PositionM, toObserver, aspectRad);
        var totalIntensity = plumeIntensity + radiatorIntensity + reflectedIntensity;
        var radialVelocityMS = delta.Dot(retarded.Motion.VelocityMS - observer.Motion.VelocityMS) / rangeM;

        var detectionRatio = _config.SensorDetectionRatio;
        var evidenceRatio = 0.0;
        var stateFlags = TrackStateFlags.None;

        // Пассивный оптико-электронный канал: яркий источник даёт тонкий пеленг без дальности.
        var passiveChannel = suite.Channels.PassiveEo;
        var passiveRatio = SensorRadiometry.PassiveRatio(passiveChannel, totalIntensity, rangeM, detectionRatio);
        ChannelMeasurement? passive = null;
        if (passiveRatio >= lossThreshold)
        {
            if (ComponentRatio(passiveRatio, totalIntensity, plumeIntensity) >= lossThreshold)
            {
                stateFlags |= TrackStateFlags.Burning;
            }

            if (ComponentRatio(passiveRatio, totalIntensity, radiatorIntensity) >= lossThreshold)
            {
                stateFlags |= TrackStateFlags.RadiatorsHot;
            }

            evidenceRatio = Math.Max(evidenceRatio, passiveRatio);
            passive = new ChannelMeasurement
            {
                Source = TrackSource.PassiveEo,
                EvidenceRatio = passiveRatio,
                ExceedsDetection = passiveRatio >= detectionThreshold,
                BearingRad = bearingRad,
                BearingSigmaRad = BearingSigmaRad(
                    passiveChannel.ApertureM,
                    passiveChannel.WavelengthM,
                    passiveChannel.AngularAccuracyK,
                    SensorRadiometry.PassiveAbsoluteSnr(passiveRatio, detectionRatio)),
                SourceType = DominantSourceType(plumeIntensity, radiatorIntensity, reflectedIntensity),
                Flags = stateFlags,
                MeasurementTimeSec = measurementTimeSec,
                LightDelaySec = lightDelaySec,
                TargetState = retarded.Motion,
            };
        }

        // RWR — пассивный приёмник: пеленг на излучатель, без дальности. Излучает и радар,
        // и помеха: «светить» и «глушить» — решение с ценой.
        ChannelMeasurement? rwr = null;
        if (retarded.RadarActive || retarded.EcmMode != EcmMode.Off)
        {
            var rwrChannel = suite.Channels.Rwr;
            var ratio = SensorRadiometry.RwrRatio(
                rwrChannel,
                target.RadarTransmitPowerW,
                target.RadarAntennaGain,
                rangeM,
                detectionRatio);

            if (ratio >= lossThreshold)
            {
                if (retarded.RadarActive)
                {
                    stateFlags |= TrackStateFlags.RadarActive;
                }

                if (retarded.EcmMode != EcmMode.Off)
                {
                    stateFlags |= TrackStateFlags.Jamming;
                }

                evidenceRatio = Math.Max(evidenceRatio, ratio);
                rwr = new ChannelMeasurement
                {
                    Source = TrackSource.Rwr,
                    EvidenceRatio = ratio,
                    ExceedsDetection = ratio >= detectionThreshold,
                    BearingRad = bearingRad,
                    BearingSigmaRad = BearingSigmaRad(
                        rwrChannel.ApertureM,
                        rwrChannel.WavelengthM,
                        rwrChannel.AngularAccuracyK,
                        SensorRadiometry.PassiveAbsoluteSnr(ratio, detectionRatio)),
                    SourceType = TrackSourceType.Emitter,
                    Flags = stateFlags,
                    MeasurementTimeSec = measurementTimeSec,
                    LightDelaySec = lightDelaySec,
                    TargetState = retarded.Motion,
                };
            }
        }

        // Радар: дальность и радиальная скорость. Шумовая помеха поднимает порог приёма,
        // а собственный передатчик в режиме шума забивает свой приём — глушишь и слепнешь.
        ChannelMeasurement? radar = null;
        if (observerState.RadarActive && observerState.EcmMode != EcmMode.Noise)
        {
            var radarChannel = suite.Channels.Radar;
            var jammingRatio = NoiseJammingRatio(observer, target, objects, rangeM, signature.RcsM2(aspectRad));
            var ratio = SensorRadiometry.RadarRatio(
                            radarChannel,
                            signature.RcsM2(aspectRad),
                            rangeM,
                            detectionRatio)
                        / (1 + jammingRatio);

            if (ratio >= lossThreshold)
            {
                evidenceRatio = Math.Max(evidenceRatio, ratio);
                var snr = SensorRadiometry.RadarAbsoluteSnr(ratio, radarChannel, detectionRatio);
                radar = new ChannelMeasurement
                {
                    Source = TrackSource.Radar,
                    EvidenceRatio = ratio,
                    ExceedsDetection = ratio >= detectionThreshold,
                    BearingRad = bearingRad,
                    BearingSigmaRad = BearingSigmaRad(
                        radarChannel.ApertureM,
                        radarChannel.WavelengthM,
                        radarChannel.AngularAccuracyK,
                        snr),
                    RangeM = rangeM,
                    RangeSigmaM = SensorRadiometry.RangeSigmaM(radarChannel, snr),
                    RadialVelocityMS = radialVelocityMS,
                    RadialVelocitySigmaMS = SensorRadiometry.RadialVelocitySigmaMS(radarChannel, snr),
                    SourceType = TrackSourceType.Reflection,
                    Flags = stateFlags,
                    MeasurementTimeSec = measurementTimeSec,
                    LightDelaySec = lightDelaySec,
                    TargetState = retarded.Motion,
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
            ExceedsDetection = evidenceRatio >= detectionThreshold,
            BearingRad = bearingSource.Value.BearingRad,
            BearingSigmaRad = bearingSource.Value.BearingSigmaRad,
            RangeM = radar?.RangeM,
            RangeSigmaM = radar?.RangeSigmaM,
            RadialVelocityMS = radar?.RadialVelocityMS,
            RadialVelocitySigmaMS = radar?.RadialVelocitySigmaMS,
            SourceType = passive?.SourceType
                         ?? (rwr is null ? TrackSourceType.Reflection : TrackSourceType.Emitter),
            Flags = stateFlags,
            MeasurementTimeSec = measurementTimeSec,
            LightDelaySec = lightDelaySec,
            TargetState = retarded.Motion,
        };
    }

    /// <summary>
    /// Суммарное <c>J/S</c> от всех работающих шумовых постановщиков, кроме самого наблюдателя.
    /// Второй и третий постановщики складываются по мощности: помеха — это мощность, а не флаг.
    /// </summary>
    private double NoiseJammingRatio(
        SensorObject observer,
        SensorObject target,
        IReadOnlyList<SensorObject> objects,
        double rangeToTargetM,
        double rcsM2)
    {
        var jamSum = 0.0;
        foreach (var jammer in objects)
        {
            if (jammer.Id == observer.Id || jammer.EcmMode != EcmMode.Noise)
            {
                continue;
            }

            jamSum += SensorRadiometry.NoiseJammingRatio(
                jammer.RadarTransmitPowerW,
                jammer.RadarAntennaGain,
                observer.RadarAntennaGain,
                observer.RadarTransmitPowerW,
                rcsM2,
                rangeToTargetM,
                jammer.Motion.PositionM.DistanceTo(observer.Motion.PositionM));
        }

        return jamSum;
    }

    /// <summary>Обновить или завести трек по измерению. Первое измерение только заводит контакт.</summary>
    private TrackState UpdateTrack(
        SensorSideState state,
        TrackState? previous,
        SensorObject observer,
        SensorObject target,
        SensorSuite suite,
        ChannelMeasurement measurement,
        double stepSec)
    {
        var tracking = suite.Tracking;
        var evidenceSec = previous is null
            ? 0
            : previous.EvidenceSec + (measurement.EvidenceRatio * stepSec);

        var rangeM = measurement.RangeM;
        var resolved = rangeM is { } measuredRangeM
                       && measuredRangeM * suite.BestAngularResolutionRad <= target.LengthM;

        var decoyEvidenceSec = previous?.DecoyEvidenceSec ?? 0;
        if (resolved && target.LengthM <= tracking.DecoyLengthThreshold)
        {
            decoyEvidenceSec += measurement.EvidenceRatio * stepSec;
        }

        var trackClass = TrackClass.Unknown;
        if (evidenceSec >= tracking.SourceEvidence)
        {
            trackClass = TrackClass.Source;
        }

        if (evidenceSec >= tracking.ClassEvidence)
        {
            trackClass = TrackClass.Ship;
        }

        if (evidenceSec >= tracking.SilhouetteEvidence && resolved)
        {
            trackClass = TrackClass.Silhouette;
        }

        var stateFlags = evidenceSec >= tracking.StateEvidence
            ? measurement.Flags
            : TrackStateFlags.None;

        ProbeState? estimate = null;
        if (measurement.RangeM is { } measured)
        {
            var direction = new Vec2(Math.Cos(measurement.BearingRad), Math.Sin(measurement.BearingRad));
            var position = observer.Motion.PositionM + new Vec2(direction.X * measured, direction.Y * measured);
            var velocity = observer.Motion.VelocityMS + new Vec2(
                direction.X * (measurement.RadialVelocityMS ?? 0),
                direction.Y * (measurement.RadialVelocityMS ?? 0));

            if (previous?.Estimate is { } previousEstimate
                && previous.EstimateTimeSec is { } previousTime
                && measurement.MeasurementTimeSec - previousTime > MinimumVelocityBaselineSec)
            {
                var span = measurement.MeasurementTimeSec - previousTime;
                velocity = new Vec2(
                    (position.X - previousEstimate.PositionM.X) / span,
                    (position.Y - previousEstimate.PositionM.Y) / span);
            }

            estimate = new ProbeState(position, velocity);
        }

        return new TrackState
        {
            Id = previous?.Id ?? state.NextTrackId++,
            TargetId = target.Id,
            TargetKind = target.Kind,
            IsFalse = false,
            BearingRad = measurement.BearingRad,
            BearingSigmaRad = measurement.BearingSigmaRad,
            RangeM = measurement.RangeM,
            RangeSigmaM = measurement.RangeSigmaM,
            RadialVelocityMS = measurement.RadialVelocityMS,
            RadialVelocitySigmaMS = measurement.RadialVelocitySigmaMS,
            Source = measurement.Source,
            SourceType = evidenceSec >= tracking.SourceEvidence ? measurement.SourceType : null,
            Class = trackClass,
            EvidenceSec = evidenceSec,
            DecoyEvidenceSec = decoyEvidenceSec,
            LastUpdateSec = measurement.MeasurementTimeSec,
            LightDelaySec = measurement.LightDelaySec,
            StateFlags = stateFlags,
            Fresh = true,
            StaleAfterSec = (2 * measurement.LightDelaySec) + _config.TrackStaleExtraSec,
            Estimate = estimate,
            EstimateTimeSec = estimate is null ? null : measurement.MeasurementTimeSec,
        };
    }

    /// <summary>Продвинуть оценку трека тем же интегратором и тем же полем, без новых измерений.</summary>
    private TrackState Coast(TrackState track, double timeSec)
    {
        if (track.Estimate is not { } estimate
            || track.EstimateTimeSec is not { } estimateTimeSec
            || timeSec <= estimateTimeSec + 1e-9)
        {
            return track with { Fresh = false };
        }

        var state = estimate;
        var cursor = estimateTimeSec;
        while (cursor < timeSec - 1e-9)
        {
            var chunkSec = Math.Min(_config.TrackExtrapolationStepSec, timeSec - cursor);
            state = OrbitPropagator.Step(state, cursor, chunkSec, _field);
            cursor += chunkSec;
        }

        return track with
        {
            Estimate = state,
            EstimateTimeSec = timeSec,
            Fresh = false,
        };
    }

    private static TrackState? FindRealTrack(IEnumerable<TrackState> tracks, int targetId) =>
        tracks.FirstOrDefault(track => !track.IsFalse && track.TargetId == targetId);

    private static TrackState? FindFalseTrack(IEnumerable<TrackState> tracks, int targetId) =>
        tracks.FirstOrDefault(track => track.IsFalse && track.TargetId == targetId);

    private static void Replace(SensorSideState state, TrackState track)
    {
        for (var index = 0; index < state.Tracks.Count; index++)
        {
            if (state.Tracks[index].Id == track.Id)
            {
                state.Tracks[index] = track;
                return;
            }
        }

        state.Tracks.Add(track);
    }

    /// <summary>Номер поддельной отметки: отрицательный, чтобы не совпасть с объектом мира.</summary>
    private static int FalseTrackTargetId(int deceiverId, int index) =>
        -((deceiverId * FalseTrackIdStride) + index + 1);

    private SensorObject? FindShip(IReadOnlyList<SensorObject> objects, SideId side) =>
        objects.FirstOrDefault(item => item.Kind == SensorObjectKind.Ship && item.Side == side);

    /// <summary>
    /// Состояние цели в момент, когда свет покинул её: <c>t − R/c</c> с уточнением дальности
    /// по уже найденному положению. Задержка света берётся по фактически взятому узлу буфера.
    /// </summary>
    private static bool TryRetarded(
        SensorObject observer,
        SensorObject target,
        WorldHistory history,
        double timeSec,
        out HistoryObject retarded,
        out double measurementTimeSec,
        out double lightDelaySec)
    {
        retarded = new HistoryObject(
            target.Id,
            target.Motion,
            target.AngleRad,
            target.ThrustN,
            target.RadarActive,
            target.EcmMode);
        measurementTimeSec = timeSec;
        lightDelaySec = 0;

        var rangeM = target.Motion.PositionM.DistanceTo(observer.Motion.PositionM);
        var delaySec = rangeM / PhysicsConstants.SpeedOfLightMS;

        for (var iteration = 0; iteration < RetardationIterations; iteration++)
        {
            if (!history.TrySample(target.Id, timeSec - delaySec, out var sample, out var sampledTimeSec))
            {
                return false;
            }

            retarded = sample;
            measurementTimeSec = sampledTimeSec;
            lightDelaySec = Math.Max(0, timeSec - sampledTimeSec);
            delaySec = sample.Motion.PositionM.DistanceTo(observer.Motion.PositionM)
                       / PhysicsConstants.SpeedOfLightMS;
        }

        return true;
    }

    /// <summary>
    /// Отражённый солнечный свет: <c>albedo·Φ·A_сеч·|cos θ|/π</c>, где Φ — облучённость цели
    /// звездой, а θ — угол между направлениями на звезду и на наблюдателя.
    /// </summary>
    private double ReflectedIntensity(
        ShipSignature signature,
        Vec2 positionM,
        Vec2 toObserver,
        double aspectRad)
    {
        var distanceToStarM = positionM.Length;
        if (!(distanceToStarM > 0) || !double.IsFinite(distanceToStarM) || !(_starLuminosityW > 0))
        {
            return 0;
        }

        var solarFluxWPerM2 = _starLuminosityW / (4 * Math.PI * distanceToStarM * distanceToStarM);
        var toStar = new Vec2(-positionM.X / distanceToStarM, -positionM.Y / distanceToStarM);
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
