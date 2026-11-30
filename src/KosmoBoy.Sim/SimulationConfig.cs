namespace KosmoBoy.Sim;

/// <summary>
/// Параметры расчёта: конфиг мира и замеров. Значения по умолчанию — из спеки;
/// клиент может их переопределить, но не подменить правило шага состоянием интерфейса.
/// Параметры предрасчёта не входят в состояние мира: прогноз считается заново и на бой не влияет.
/// </summary>
public sealed record SimulationConfig
{
    /// <summary>
    /// Значения по умолчанию: κ = 0,02, предел шага 6 ч, бюджет ускорения 10⁻⁸ м/с²,
    /// точность события 0,1 с (с запасом к 1 с из спеки), предел предрасчёта 200 000 шагов,
    /// нижняя граница шага 1 мс и квант автопилота 0,1 с.
    /// </summary>
    public static SimulationConfig Default { get; } = new();

    /// <summary>
    /// κ — доля локального динамического времени: шаг равен κ, делённому на наибольшую
    /// угловую скорость круговой орбиты у ближайшего тела.
    /// </summary>
    public double Kappa { get; init; } = 0.02;

    /// <summary>Глобальный предел шага, с; по умолчанию 6 ч.</summary>
    public double MaxStepSec { get; init; } = 21600;

    /// <summary>Бюджет ускорения ε_a, м/с²: за ним вклад тела гасится.</summary>
    public double AccelerationBudgetMPerS2 { get; init; } = 1e-8;

    /// <summary>
    /// Точность события, с: деление пополам останавливается, когда границы корня сблизились
    /// до этой величины. По спеке требуется не хуже 1 с, поэтому по умолчанию взят запас.
    /// </summary>
    public double EventToleranceSec { get; init; } = 0.1;

    /// <summary>
    /// Предел числа шагов предрасчёта. За ним прогноз обрывается и сообщает, что он обрезан:
    /// горизонт бывает больше, чем игра готова считать за один раз. При шаге не больше 6 ч
    /// это ~68 лет дуги — хватает на любой зум вплоть до «показать систему».
    /// </summary>
    public int PredictionMaxStepCount { get; init; } = 200_000;

    /// <summary>
    /// Потолок шагов продления прогноза корабля за один вызов, шагов. До тикета 50 его передавал
    /// интерфейс; теперь интерфейс тратит секунды реального времени
    /// (<see cref="ShipPredictionWallClockBudgetSec"/>). Детерминированным вызывающим остаётся
    /// параметр stepBudget вызова PredictShip (тесты подают его литералом); консоль считает
    /// прогнозы целиком через Simulation.Predict и этого потолка не читает.
    /// </summary>
    public int ShipPredictionStepBudget { get; init; } = 100;

    /// <summary>
    /// Бюджет секунд реального времени на продление прогноза корабля за один вызов (тикет 50).
    /// Интерфейс вызывает прогноз каждый кадр, поэтому хвост доращивается кусочками, тратя
    /// на каждый вызов не больше этого бюджета реального (машинного) времени: замыкание линии
    /// зависит только от свободного процессорного времени, а не от ускорения игрового времени —
    /// на любом ускорении, включая «до события», хвост растёт с одинаковой скоростью.
    /// </summary>
    public double ShipPredictionWallClockBudgetSec { get; init; } = 0.008;

    /// <summary>
    /// Запас-множитель оценки выхода из сферы доминирования тела для горизонта гиперболического
    /// участка (тикет 52): оцененное время выхода умножается на него, покрывая не-радиальное
    /// движение и замедление о притяжение тела. Должен быть больше единицы — иначе линия
    /// обрезалась бы до сферы.
    /// </summary>
    public double ShipPredictionEscapeMarginMultiplier { get; init; } = 1.5;

    /// <summary>
    /// Глобальный потолок горизонта прогноза на гиперболическом участке, с (тикеты 52, 101).
    /// Гиперболическая линия обязана дойти до края экрана при любом зуме, поэтому потолок —
    /// только предохранитель расчёта: по умолчанию двадцать лет (~190 а.е. пути при
    /// межпланетных скоростях) — дольше линия ухода не информативна.
    /// </summary>
    public double ShipPredictionHyperbolicHorizonMaxSec { get; init; } = 20 * 3.1556952e7;

    /// <summary>
    /// Нижняя граница шага интегрирования, с. Шаг меньше неё не дробится: она же задаёт
    /// минимальный импульс отсечки по Δv и минимальную длительность последнего прожига.
    /// </summary>
    public double MinimumStepSec { get; init; } = 1e-3;

    /// <summary>
    /// Квант автопилота разворота, с: пока корпус доворачивается, шаг мира не больше этой величины.
    /// Иначе за шаг в часы автопилот прокрутил бы корпус много раз.
    /// </summary>
    public double AttitudeQuantumSec { get; init; } = 0.1;

    /// <summary>
    /// Скорость ручного дросселя, доля полной тяги в секунду: 0.5 — весь диапазон 0…1
    /// проходится клавишами W/S за 2 секунды (спека §7, тикет 48).
    /// </summary>
    public double ManualThrottleRatePerSec { get; init; } = 0.5;

    /// <summary>
    /// Множитель инерции поворота k (тикет 69): эффективный момент инерции
    /// <c>I_eff = I/k</c>. Обычный прогон — 100 (аркадный отзывчивый поворот), Ironman — 1
    /// (честная физика). Значение — часть прогона: до манифестов сохранений живёт в конфиге.
    /// </summary>
    public double AttitudeInertiaDivisor { get; init; } = 100;

    /// <summary>
    /// Квант сенсоров в ближнем бою, с; на дистанции он растёт до <c>R/(10c)</c> (тикет 05).
    /// Пока есть на что смотреть, шаг мира не больше этого кванта.
    /// </summary>
    public double SensorQuantumSec { get; init; } = 0.25;

    /// <summary>
    /// Порог обнаружения в единицах порога канала: канал видит цель при отношении сигнал/порог
    /// не ниже этого числа (тикет 05, «обнаружение при 10»). Дальность обнаружения из формулы
    /// канала отсчитывается от этого порога.
    /// </summary>
    public double SensorDetectionRatio { get; init; } = 10;

    /// <summary>
    /// Порог потери в тех же единицах: трек, который уже ведётся, переживает просадку сигнала
    /// до этого отношения, иначе цель мигала бы на границе обнаружения. По тикету 05 — 5.
    /// </summary>
    public double SensorLossRatio { get; init; } = 5;

    /// <summary>Добавка к <c>2R/c</c>: после неё трек без обновлений считается устаревшим, с.</summary>
    public double TrackStaleExtraSec { get; init; } = 60;

    /// <summary>Сколько устаревший трек живёт до удаления (статус «потерян»), с.</summary>
    public double TrackLostAfterStaleSec { get; init; } = 60;

    /// <summary>
    /// Неопределённость ускорения цели, м/с²: по ней растёт эллипс без обновлений. Это честное
    /// «не знаю, будет ли он маневрировать», а не подгонка: 0,005 м/с² за минуту даёт ≈ 9 м.
    /// </summary>
    public double TrackAccelerationUncertaintyMPerS2 { get; init; } = 0.005;

    /// <summary>Шаг экстраполяции трека, с: тем же интегратором, но без шага в часы.</summary>
    public double TrackExtrapolationStepSec { get; init; } = 60;

    /// <summary>
    /// Ёмкость буфера прошлых состояний для задержки света, узлов. При кванте сенсоров
    /// <c>R/(10c)</c> одного светового времени хватает десяти узлов, поэтому 64 — с запасом.
    /// </summary>
    public int LightDelayBufferNodes { get; init; } = 64;

    /// <summary>Сколько поддельных отметок подбрасывает один постановщик обманной помехи.</summary>
    public int FalseTracksPerDeceiver { get; init; } = 2;

    /// <summary>Сдвиг поддельной дальности на первую отметку, м: повтор импульса даёт ложную дальность.</summary>
    public double FalseTrackRangeOffsetM { get; init; } = 5_000;

    /// <summary>Поддельная радиальная скорость обманной отметки, м/с: знак чередуется между отметками.</summary>
    public double FalseTrackRadialVelocityMS { get; init; } = 300;

    /// <summary>
    /// Потолок ускорения времени при контакте без оружия в полёте: с треком нельзя разгонять
    /// время так же сильно, как в пустом перелёте.
    /// </summary>
    public double WarpCeilingContact { get; init; } = 1e3;

    /// <summary>
    /// Бюджет инструкций на один вызов хука программы скриптов (тикет 31): порядок 10⁶ по спеке.
    /// Счёт детерминированный — через <c>sys.monitoring</c> (Python 3.12+) либо трассировку
    /// опкодов и C-вызовов (3.11); C-вызов стоит фиксированные 1000 инструкций.
    /// </summary>
    public long ScriptHookBudgetInstructions { get; init; } = 1_000_000;

    /// <summary>
    /// Потолок ускорения времени в перелёте, когда контакта нет. Числа потолков — игровое
    /// ограничение, а не физическое; по спеке перелёт даёт ×10⁵, для перелётов настраивается
    /// до ×10⁷ (тикет 70).
    /// </summary>
    public double WarpCeilingTransit { get; init; } = 1e7;

    internal void Validate()
    {
        if (!double.IsFinite(Kappa) || Kappa <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(Kappa), Kappa, "κ (Kappa) должна быть положительным конечным числом.");
        }

        if (!double.IsFinite(MaxStepSec) || MaxStepSec <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxStepSec), MaxStepSec, "Предел шага (MaxStepSec) должен быть положительным конечным числом.");
        }

        if (!double.IsFinite(AccelerationBudgetMPerS2) || AccelerationBudgetMPerS2 <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AccelerationBudgetMPerS2),
                AccelerationBudgetMPerS2,
                "Бюджет ускорения (AccelerationBudgetMPerS2) должен быть положительным конечным числом.");
        }

        if (!double.IsFinite(EventToleranceSec) || EventToleranceSec <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(EventToleranceSec),
                EventToleranceSec,
                "Точность события (EventToleranceSec) должна быть положительным конечным числом.");
        }

        if (PredictionMaxStepCount <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(PredictionMaxStepCount),
                PredictionMaxStepCount,
                "Предел шагов предрасчёта (PredictionMaxStepCount) должен быть положительным целым числом.");
        }

        if (ShipPredictionStepBudget <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ShipPredictionStepBudget),
                ShipPredictionStepBudget,
                "Бюджет шагов продления прогноза (ShipPredictionStepBudget) должен быть положительным целым числом.");
        }

        if (!double.IsFinite(ShipPredictionWallClockBudgetSec) || ShipPredictionWallClockBudgetSec <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ShipPredictionWallClockBudgetSec),
                ShipPredictionWallClockBudgetSec,
                "ShipPredictionWallClockBudgetSec must be a positive finite number.");
        }

        if (!double.IsFinite(ShipPredictionEscapeMarginMultiplier) || ShipPredictionEscapeMarginMultiplier <= 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ShipPredictionEscapeMarginMultiplier),
                ShipPredictionEscapeMarginMultiplier,
                "ShipPredictionEscapeMarginMultiplier must be a finite number greater than 1.");
        }

        if (!double.IsFinite(ShipPredictionHyperbolicHorizonMaxSec) || ShipPredictionHyperbolicHorizonMaxSec <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ShipPredictionHyperbolicHorizonMaxSec),
                ShipPredictionHyperbolicHorizonMaxSec,
                "ShipPredictionHyperbolicHorizonMaxSec must be a positive finite number.");
        }

        if (!double.IsFinite(MinimumStepSec) || MinimumStepSec <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MinimumStepSec),
                MinimumStepSec,
                "Нижняя граница шага (MinimumStepSec) должна быть положительным конечным числом.");
        }

        if (!double.IsFinite(AttitudeQuantumSec) || AttitudeQuantumSec <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AttitudeQuantumSec),
                AttitudeQuantumSec,
                "Квант автопилота (AttitudeQuantumSec) должен быть положительным конечным числом.");
        }

        if (!double.IsFinite(AttitudeInertiaDivisor) || AttitudeInertiaDivisor < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AttitudeInertiaDivisor),
                AttitudeInertiaDivisor,
                "Множитель инерции поворота (AttitudeInertiaDivisor) должен быть конечным числом не меньше 1.");
        }

        if (!double.IsFinite(ManualThrottleRatePerSec) || ManualThrottleRatePerSec <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ManualThrottleRatePerSec),
                ManualThrottleRatePerSec,
                "Скорость ручного дросселя (ManualThrottleRatePerSec) должна быть положительным конечным числом.");
        }

        if (!double.IsFinite(WarpCeilingTransit) || WarpCeilingTransit < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(WarpCeilingTransit),
                WarpCeilingTransit,
                "Потолок ускорения в перелёте (WarpCeilingTransit) должен быть конечным числом не меньше 1.");
        }

        if (!double.IsFinite(SensorQuantumSec) || SensorQuantumSec <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SensorQuantumSec),
                SensorQuantumSec,
                "Квант сенсоров (SensorQuantumSec) должен быть положительным конечным числом.");
        }

        if (!double.IsFinite(SensorDetectionRatio) || SensorDetectionRatio <= 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SensorDetectionRatio),
                SensorDetectionRatio,
                "Порог обнаружения (SensorDetectionRatio) должен быть конечным числом больше единицы.");
        }

        if (!double.IsFinite(SensorLossRatio) || SensorLossRatio <= 0 || SensorLossRatio >= SensorDetectionRatio)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SensorLossRatio),
                SensorLossRatio,
                "Порог потери (SensorLossRatio) должен быть положительным и меньше порога обнаружения.");
        }

        if (!double.IsFinite(TrackStaleExtraSec) || TrackStaleExtraSec < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TrackStaleExtraSec),
                TrackStaleExtraSec,
                "Добавка к устареванию трека (TrackStaleExtraSec) должна быть неотрицательным конечным числом.");
        }

        if (!double.IsFinite(TrackLostAfterStaleSec) || TrackLostAfterStaleSec < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TrackLostAfterStaleSec),
                TrackLostAfterStaleSec,
                "Жизнь устаревшего трека (TrackLostAfterStaleSec) должна быть неотрицательным конечным числом.");
        }

        if (!double.IsFinite(TrackAccelerationUncertaintyMPerS2) || TrackAccelerationUncertaintyMPerS2 < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TrackAccelerationUncertaintyMPerS2),
                TrackAccelerationUncertaintyMPerS2,
                "Неопределённость ускорения цели (TrackAccelerationUncertaintyMPerS2) должна быть неотрицательным конечным числом.");
        }

        if (!double.IsFinite(TrackExtrapolationStepSec) || TrackExtrapolationStepSec <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TrackExtrapolationStepSec),
                TrackExtrapolationStepSec,
                "Шаг экстраполяции трека (TrackExtrapolationStepSec) должен быть положительным конечным числом.");
        }

        if (LightDelayBufferNodes < 4)
        {
            throw new ArgumentOutOfRangeException(
                nameof(LightDelayBufferNodes),
                LightDelayBufferNodes,
                "Буфер задержки света (LightDelayBufferNodes) должен содержать не меньше четырёх узлов.");
        }

        if (FalseTracksPerDeceiver < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(FalseTracksPerDeceiver),
                FalseTracksPerDeceiver,
                "Число поддельных отметок (FalseTracksPerDeceiver) не может быть отрицательным.");
        }

        if (!double.IsFinite(FalseTrackRangeOffsetM) || FalseTrackRangeOffsetM < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(FalseTrackRangeOffsetM),
                FalseTrackRangeOffsetM,
                "Сдвиг поддельной дальности (FalseTrackRangeOffsetM) должен быть неотрицательным конечным числом.");
        }

        if (!double.IsFinite(FalseTrackRadialVelocityMS) || FalseTrackRadialVelocityMS < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(FalseTrackRadialVelocityMS),
                FalseTrackRadialVelocityMS,
                "Поддельная радиальная скорость (FalseTrackRadialVelocityMS) должна быть неотрицательным конечным числом.");
        }

        if (!double.IsFinite(WarpCeilingContact) || WarpCeilingContact < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(WarpCeilingContact),
                WarpCeilingContact,
                "Потолок ускорения при контакте (WarpCeilingContact) должен быть конечным числом не меньше 1.");
        }

        if (ScriptHookBudgetInstructions <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ScriptHookBudgetInstructions),
                ScriptHookBudgetInstructions,
                "Бюджет инструкций хука (ScriptHookBudgetInstructions) должен быть положительным целым числом.");
        }
    }
}
