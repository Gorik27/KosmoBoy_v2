namespace KosmoBoy.Sim;

/// <summary>
/// Радиометрические формулы каналов (тикет 05). Всё в СИ, никаких имён тел и «магических»
/// дальностей: на вход идут параметры из данных, на выходе — отношение сигнал/порог.
/// </summary>
internal static class SensorRadiometry
{
    /// <summary>Шумовая мощность приёмника на входе, Вт: <c>k·T_s·F·SNR_th/τ</c>.</summary>
    public static double NoisePowerW(RadarChannelDefinition radar) =>
        PhysicsConstants.BoltzmannConstantJPerK
        * radar.NoiseTemperatureK
        * radar.NoiseFigure
        * radar.DetectionSnr
        / radar.AccumulationS;

    /// <summary>Дифракционный предел разрешения, рад: <c>θ_res = 1,22·λ/D</c>.</summary>
    public static double AngularResolutionRad(double wavelengthM, double apertureM) =>
        1.22 * wavelengthM / apertureM;

    /// <summary>
    /// Отношение сигнал/порог радара: уравнение радиолокации с шумовой мощностью приёмника.
    /// Единица — порог обнаружения; порог уже включает запас <see cref="SimulationConfig.SensorDetectionRatio"/>.
    /// </summary>
    public static double RadarRatio(RadarChannelDefinition radar, double rcsM2, double rangeM, double detectionRatio)
    {
        var numerator = radar.TransmitPowerW
                        * radar.AntennaGain
                        * radar.AntennaGain
                        * radar.WavelengthM
                        * radar.WavelengthM
                        * rcsM2;
        var denominator = Math.Pow(4 * Math.PI, 3)
                          * Math.Pow(rangeM, 4)
                          * NoisePowerW(radar)
                          * detectionRatio;

        return numerator / denominator;
    }

    /// <summary>Отношение сигнал/порог пассивного канала: <c>E·√τ/S₀</c> в единицах порога.</summary>
    public static double PassiveRatio(
        PassiveChannelDefinition channel,
        double intensityWPerSr,
        double rangeM,
        double detectionRatio)
    {
        var irradiance = intensityWPerSr / (rangeM * rangeM);
        return irradiance * Math.Sqrt(channel.AccumulationS)
               / (channel.ThresholdIrradianceWPerM2 * detectionRatio);
    }

    /// <summary>
    /// Отношение сигнал/порог приёмника облучения: <c>E = P_t·G_t/(4πR²)</c>, обнаружение при
    /// <c>E·√τ ≥ S₀_esm</c> в единицах порога.
    /// </summary>
    public static double RwrRatio(
        PassiveChannelDefinition channel,
        double emitterPowerW,
        double emitterGain,
        double rangeM,
        double detectionRatio)
    {
        var irradiance = emitterPowerW * emitterGain / (4 * Math.PI * rangeM * rangeM);
        return irradiance * Math.Sqrt(channel.AccumulationS)
               / (channel.ThresholdIrradianceWPerM2 * detectionRatio);
    }

    /// <summary>
    /// Отношение мощности шумовой помехи к мощности эха на входе приёмника, <c>J/S</c>.
    /// Постановщик светит в приёмник жертвы: <c>J = P_j·G_j·G·λ²/((4π)²·R_j²)</c>, эхо —
    /// <c>S = P_t·G²·λ²·σ/((4π)³·R⁴)</c>, поэтому <c>J/S = P_j·G_j·4π·R⁴/(P_t·G·σ·R_j²)</c>.
    /// Дальность при этом падает как <c>(1 + J/S)^(−1/4)</c>.
    /// </summary>
    public static double NoiseJammingRatio(
        double jammerPowerW,
        double jammerGain,
        double victimRadarGain,
        double victimRadarPowerW,
        double targetRcsM2,
        double rangeToTargetM,
        double rangeToJammerM)
    {
        var safeRcsM2 = Math.Max(targetRcsM2, 1e-9);
        var safeJammerRangeM = Math.Max(rangeToJammerM, 1);
        var rangeSquared = rangeToTargetM * rangeToTargetM;

        return jammerPowerW
               * jammerGain
               * 4
               * Math.PI
               * rangeSquared
               * rangeSquared
               / (victimRadarPowerW * victimRadarGain * safeRcsM2 * safeJammerRangeM * safeJammerRangeM);
    }

    /// <summary>Абсолютное отношение сигнал/шум пассивного канала по отношению к порогу.</summary>
    public static double PassiveAbsoluteSnr(double ratio, double detectionRatio) => ratio * detectionRatio;

    /// <summary>Абсолютное отношение сигнал/шум радара: порог уже включает <c>detection_snr</c>.</summary>
    public static double RadarAbsoluteSnr(double ratio, RadarChannelDefinition radar, double detectionRatio) =>
        ratio * detectionRatio * radar.DetectionSnr;

    /// <summary>Угловая ошибка измерения: <c>σ_θ = k_θ·θ_res/√SNR</c>.</summary>
    public static double AngularSigmaRad(double resolutionRad, double angularAccuracyK, double absoluteSnr) =>
        angularAccuracyK * resolutionRad / Math.Sqrt(Math.Max(absoluteSnr, 1e-12));

    /// <summary>Ошибка дальности: <c>σ_R = c/(2B)/√SNR</c>.</summary>
    public static double RangeSigmaM(RadarChannelDefinition radar, double absoluteSnr) =>
        PhysicsConstants.SpeedOfLightMS / (2 * radar.BandwidthHz) / Math.Sqrt(Math.Max(absoluteSnr, 1e-12));

    /// <summary>Ошибка радиальной скорости: <c>σ_v = λ/(2τ)/√SNR</c>.</summary>
    public static double RadialVelocitySigmaMS(RadarChannelDefinition radar, double absoluteSnr) =>
        radar.WavelengthM / (2 * radar.AccumulationS) / Math.Sqrt(Math.Max(absoluteSnr, 1e-12));
}
