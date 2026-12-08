namespace KosmoBoy.Sim;

/// <summary>Вид кеплеровой орбиты: замкнутый эллипс или уходящая гипербола.</summary>
public enum NodeOrbitKind
{
    Ellipse,
    Hyperbola,
}

/// <summary>
/// Элементы кеплеровой орбиты из вектора состояния (тикет 81; перенос MATH-блока прототипа 49).
/// Направление обхода: <see cref="CounterClockwise"/> — против часовой стрелки; «прямая аномалия»
/// всегда отсчитывается вперёд по движению. У гиперболы <see cref="SemiMajorAxisM"/> отрицательна,
/// а истинная аномалия знаковая: до перицентра — отрицательная.
/// </summary>
/// <param name="SemiMajorAxisM">Большая полуось, м; у гиперболы отрицательна.</param>
/// <param name="Eccentricity">Эксцентриситет; 0 — круговая орбита.</param>
/// <param name="PeriapsisArgumentRad">Аргумент перицентра — направление на перицентр, рад.</param>
/// <param name="CounterClockwise">Обход против часовой стрелки (z-компонента момента ≥ 0).</param>
/// <param name="SemiLatusRectumM">Фокальный параметр p = a·(1 − e²), м.</param>
/// <param name="MeanMotionRadPerSec">Средняя угловая скорость n, рад/с (у гиперболы от |a|).</param>
/// <param name="PeriapsisTimeSec">Момент прохождения перицентра, с.</param>
public sealed record NodeOrbitElements(
    NodeOrbitKind Kind,
    double SemiMajorAxisM,
    double Eccentricity,
    double PeriapsisArgumentRad,
    bool CounterClockwise,
    double SemiLatusRectumM,
    double MeanMotionRadPerSec,
    double PeriapsisTimeSec)
{
    /// <summary>Период замкнутой орбиты, с; null — гипербола.</summary>
    public double? PeriodSec => Kind == NodeOrbitKind.Ellipse ? 2 * Math.PI / MeanMotionRadPerSec : null;

    /// <summary>Радиус перицентра, м.</summary>
    public double PeriapsisRadiusM => Kind == NodeOrbitKind.Ellipse
        ? SemiMajorAxisM * (1 - Eccentricity)
        : -SemiMajorAxisM * (Eccentricity - 1);

    /// <summary>Радиус апоцентра, м; null — гипербола.</summary>
    public double? ApoapsisRadiusM => Kind == NodeOrbitKind.Ellipse
        ? SemiMajorAxisM * (1 + Eccentricity)
        : null;
}

/// <summary>Состояние на орбите в заданный момент: положение, скорость, радиус, истинная аномалия.</summary>
public sealed record NodeStateAtTime(
    Vec2 PositionM,
    Vec2 VelocityMS,
    double RadiusM,
    double TrueAnomalyRad);

/// <summary>
/// Разложение приказа прожига по базису узла: чистое по/против движения даёт пресет,
/// иначе нужен инерциальный угол направления тяги.
/// </summary>
/// <param name="DeltaVMS">Модуль Δv, м/с (округлён до 0,1).</param>
/// <param name="IsPreset">true — пресет по/против скорости, false — фиксированный угол.</param>
/// <param name="PresetPrograde">Для пресета: true — по скорости (prograde), false — против (retrograde).</param>
/// <param name="DirectionRad">Инерциальный угол вектора Δv, рад (округлён до 1e-4).</param>
/// <param name="BurnAtGameTimeSec">Момент прожига, с (округлён до 0,1).</param>
/// <param name="AttitudeAtGameTimeSec">Момент начала доворота, с (округлён до 0,1).</param>
public sealed record NodeBurnPlan(
    double DeltaVMS,
    bool IsPreset,
    bool PresetPrograde,
    double DirectionRad,
    double BurnAtGameTimeSec,
    double AttitudeAtGameTimeSec);

/// <summary>
/// Математика узла манёвра (тикет 81): перенос чистого модуля KB прототипа 49. 2D, СИ;
/// один доминирующий источник гравитации — как «тело рамки» предрасчёта игры. Все методы
/// статические и не зависят от мира: используется и ядром, и отрисовкой карты.
/// </summary>
public static class ManeuverNodeMath
{
    /// <summary>Порог пресета узла: |Δv поперёк| ниже него — план по/против скорости (правило единое для <see cref="BuildOrders"/>, ручек узла и цели контура ориентации редактора).</summary>
    public const double PresetPerpThresholdMS = 0.5;

    /// <summary>Узел — пресет по/против скорости (правило то же, что в <see cref="BuildOrders"/>).</summary>
    public static bool NodeIsPreset(double dvPerpMS) => Math.Abs(dvPerpMS) < PresetPerpThresholdMS;

    /// <summary>Нормировка угла в [0; 2π).</summary>
    public static double Norm2Pi(double angleRad)
    {
        var a = angleRad % (2 * Math.PI);
        return a < 0 ? a + 2 * Math.PI : a;
    }

    /// <summary>Нормировка угла в (−π; π].</summary>
    public static double NormPi(double angleRad)
    {
        var a = Norm2Pi(angleRad);
        return a > Math.PI ? a - 2 * Math.PI : a;
    }

    /// <summary>
    /// Элементы орбиты из вектора состояния в момент <paramref name="gameTimeSec"/>.
    /// null — нулевой радиус (вырожденное состояние). Окружность (e ≤ 1e-9) получает
    /// аргумент перицентра по направлению радиуса.
    /// </summary>
    public static NodeOrbitElements? ElementsFromState(
        double mu, Vec2 positionM, Vec2 velocityMS, double gameTimeSec)
    {
        var r = positionM.Length;
        if (!(r > 0))
        {
            return null;
        }

        var v2 = velocityMS.LengthSquared;
        var a = 1 / (2 / r - v2 / mu);
        var h = (positionM.X * velocityMS.Y) - (positionM.Y * velocityMS.X);
        var ccw = h >= 0;
        var rv = (positionM.X * velocityMS.X) + (positionM.Y * velocityMS.Y);
        var ex = (((v2 - mu / r) * positionM.X) - (rv * velocityMS.X)) / mu;
        var ey = (((v2 - mu / r) * positionM.Y) - (rv * velocityMS.Y)) / mu;
        var e = Math.Sqrt((ex * ex) + (ey * ey));
        var th = Math.Atan2(positionM.Y, positionM.X);
        var argP = e > 1e-9 ? Math.Atan2(ey, ex) : th;
        if (e <= 1e-9)
        {
            e = 0;
        }

        var p = a * (1 - (e * e));
        if (a > 0)
        {
            // Эллипс: прямая аномалия вперёд по движению, без знака.
            var nuf0 = ccw ? Norm2Pi(th - argP) : Norm2Pi(argP - th);
            var eccentric = 2 * Math.Atan2(
                Math.Sqrt(1 - e) * Math.Sin(nuf0 / 2),
                Math.Sqrt(1 + e) * Math.Cos(nuf0 / 2));
            var mean = eccentric - (e * Math.Sin(eccentric));
            var n = Math.Sqrt(mu / (a * a * a));
            return new NodeOrbitElements(
                NodeOrbitKind.Ellipse, a, e, argP, ccw, p, n, gameTimeSec - (mean / n));
        }

        // Гипербола: аномалия знаковая, без нормализации в [0; 2π) — до перицентра отрицательна.
        var nufH = ccw ? NormPi(th - argP) : NormPi(argP - th);
        var tanHalf = Math.Tan(nufH / 2);
        var k = Math.Sqrt((e - 1) / (e + 1)) * tanHalf;
        var hyperbolic = 2 * Math.Atanh(Math.Clamp(k, -0.999999999, 0.999999999));
        var meanH = (e * Math.Sinh(hyperbolic)) - hyperbolic;
        var nH = Math.Sqrt(mu / Math.Pow(-a, 3));
        return new NodeOrbitElements(
            NodeOrbitKind.Hyperbola, a, e, argP, ccw, p, nH, gameTimeSec - (meanH / nH));
    }

    /// <summary>Истинная аномалия → эксцентрическая.</summary>
    public static double TrueToEccentric(double trueAnomalyRad, double e) => 2 * Math.Atan2(
        Math.Sqrt(1 - e) * Math.Sin(trueAnomalyRad / 2),
        Math.Sqrt(1 + e) * Math.Cos(trueAnomalyRad / 2));

    /// <summary>Эксцентрическая аномалия → истинная, вперёд по движению (нормировка в [0; 2π)).</summary>
    public static double EccentricToTrue(double eccentricAnomalyRad, double e) => Norm2Pi(Math.Atan2(
        Math.Sqrt(1 - (e * e)) * Math.Sin(eccentricAnomalyRad),
        Math.Cos(eccentricAnomalyRad) - e));

    /// <summary>Уравнение Кеплера эллипса: Ньютон от грубого приближения.</summary>
    public static double SolveEccentric(double meanAnomalyRad, double e)
    {
        var eccentric = e < 0.8
            ? meanAnomalyRad
            : meanAnomalyRad > Math.PI ? Math.PI : meanAnomalyRad;
        for (var i = 0; i < 60; i++)
        {
            var delta = (eccentric - (e * Math.Sin(eccentric)) - meanAnomalyRad)
                / (1 - (e * Math.Cos(eccentric)));
            eccentric -= delta;
            if (Math.Abs(delta) < 1e-13)
            {
                break;
            }
        }

        return eccentric;
    }

    /// <summary>Гиперболическая аномалия → истинная.</summary>
    public static double HyperbolicToTrue(double hyperbolicAnomalyRad, double e) => 2 * Math.Atan(
        Math.Sqrt((e + 1) / (e - 1)) * Math.Tanh(hyperbolicAnomalyRad / 2));

    /// <summary>Уравнение Кеплера гиперболы: Ньютон от asinh(M).</summary>
    public static double SolveHyperbolic(double meanAnomalyRad, double e)
    {
        var hyperbolic = Math.Asinh(meanAnomalyRad);
        for (var i = 0; i < 80; i++)
        {
            var delta = ((e * Math.Sinh(hyperbolic)) - hyperbolic - meanAnomalyRad)
                / ((e * Math.Cosh(hyperbolic)) - 1);
            hyperbolic -= delta;
            if (Math.Abs(delta) < 1e-12)
            {
                break;
            }
        }

        return hyperbolic;
    }

    /// <summary>Состояние на орбите в момент <paramref name="gameTimeSec"/>.</summary>
    public static NodeStateAtTime StateAtTime(NodeOrbitElements elements, double mu, double gameTimeSec)
    {
        double trueAnomaly;
        double r;
        if (elements.Kind == NodeOrbitKind.Ellipse)
        {
            var mean = Norm2Pi(elements.MeanMotionRadPerSec * (gameTimeSec - elements.PeriapsisTimeSec));
            var eccentric = SolveEccentric(mean, elements.Eccentricity);
            trueAnomaly = EccentricToTrue(eccentric, elements.Eccentricity);
            r = elements.SemiMajorAxisM
                * (1 - (elements.Eccentricity * Math.Cos(eccentric)));
        }
        else
        {
            var mean = elements.MeanMotionRadPerSec * (gameTimeSec - elements.PeriapsisTimeSec);
            var hyperbolic = SolveHyperbolic(mean, elements.Eccentricity);
            trueAnomaly = HyperbolicToTrue(hyperbolic, elements.Eccentricity);
            r = elements.SemiLatusRectumM
                / (1 + (elements.Eccentricity * Math.Cos(trueAnomaly)));
        }

        var s = elements.CounterClockwise ? 1 : -1;
        var th = elements.PeriapsisArgumentRad + (s * trueAnomaly);
        var hMag = Math.Sqrt(mu * elements.SemiLatusRectumM);
        var vpx = -mu / hMag * Math.Sin(trueAnomaly);
        var vpy = mu / hMag * (elements.Eccentricity + Math.Cos(trueAnomaly));
        var c = Math.Cos(elements.PeriapsisArgumentRad);
        var sn = Math.Sin(elements.PeriapsisArgumentRad);
        var qx = elements.CounterClockwise ? -sn : sn;
        var qy = elements.CounterClockwise ? c : -c;
        return new NodeStateAtTime(
            PositionM: new Vec2(r * Math.Cos(th), r * Math.Sin(th)),
            VelocityMS: new Vec2((vpx * c) + (vpy * qx), (vpx * sn) + (vpy * qy)),
            RadiusM: r,
            TrueAnomalyRad: trueAnomaly);
    }

    /// <summary>
    /// Истинная аномалия, при которой радиус достигает <paramref name="radiusM"/> (для обрезки
    /// дуги гиперболы на карте). Аномалия неотрицательна: дуга всегда уходит вперёд по движению.
    /// </summary>
    public static double TrueAnomalyAtRadius(NodeOrbitElements elements, double radiusM)
    {
        var cosNu = (elements.SemiLatusRectumM / radiusM - 1) / elements.Eccentricity;
        return Math.Acos(Math.Clamp(cosNu, (-1 / elements.Eccentricity) + 1e-9, 1));
    }

    /// <summary>
    /// Время полёта вперёд по движению между двумя аномалиями одной орбиты, с.
    /// Эллипс — через нормированную разность средних аномалий; гипербола — знаковая разность.
    /// </summary>
    public static double ForwardSec(
        NodeOrbitElements elements, double fromTrueAnomalyRad, double toTrueAnomalyRad)
    {
        if (elements.Kind == NodeOrbitKind.Ellipse)
        {
            var e1 = TrueToEccentric(fromTrueAnomalyRad, elements.Eccentricity);
            var e2 = TrueToEccentric(toTrueAnomalyRad, elements.Eccentricity);
            var dMean = Norm2Pi(
                (e2 - (elements.Eccentricity * Math.Sin(e2)))
                - (e1 - (elements.Eccentricity * Math.Sin(e1))));
            return dMean / elements.MeanMotionRadPerSec;
        }

        var k = Math.Sqrt((elements.Eccentricity - 1) / (elements.Eccentricity + 1));
        var h1 = 2 * Math.Atanh(Math.Clamp(
            k * Math.Tan(fromTrueAnomalyRad / 2), -0.999999999, 0.999999999));
        var h2 = 2 * Math.Atanh(Math.Clamp(
            k * Math.Tan(toTrueAnomalyRad / 2), -0.999999999, 0.999999999));
        return (((elements.Eccentricity * Math.Sinh(h2)) - h2)
            - ((elements.Eccentricity * Math.Sinh(h1)) - h1)) / elements.MeanMotionRadPerSec;
    }

    /// <summary>
    /// Знаковая аномалия точки на своей орбите, вперёд по движению. У гиперболы до перицентра
    /// отрицательная. Нужна, чтобы дуга после узла начиналась ровно в узле, а не в аномалии
    /// с чужой орбиты (регрессия прототипа 49).
    /// </summary>
    public static double AnomalyAtPoint(NodeOrbitElements elements, Vec2 pointM)
    {
        var ex = Math.Cos(elements.PeriapsisArgumentRad);
        var ey = Math.Sin(elements.PeriapsisArgumentRad);
        var cross = (ex * pointM.Y) - (ey * pointM.X);
        var dot = (ex * pointM.X) + (ey * pointM.Y);
        var dTh = Math.Atan2(cross, dot);
        return elements.CounterClockwise ? dTh : -dTh;
    }

    /// <summary>
    /// Базис Δv в точке узла (тикет 136): рамка Δv узла (node Δv frame; <see cref="NodeFrameInfo"/>) — единственный
    /// источник скорости и положения: вдоль — единичный вектор относительной скорости тела рамки,
    /// радиальный («поперёк») — перпендикуляр к скорости, направленный наружу — прочь от тела
    /// отсчёта (тикет 138): из двух перпендикуляров берётся тот, у которого скалярное произведение
    /// с относительным положением положительно; при нулевом произведении (скорость строго радиальна)
    /// — скорость, повёрнутая на +90°.
    /// </summary>
    public static (Vec2 Along, Vec2 Radial) DvBasis(NodeFrameInfo frame)
    {
        var u = frame.RelativeVelocityMS / frame.RelativeVelocityMS.Length;
        var radial = new Vec2(-u.Y, u.X);
        var outward = (radial.X * frame.RelativePositionM.X) + (radial.Y * frame.RelativePositionM.Y);
        if (outward < 0)
        {
            radial = new Vec2(-radial.X, -radial.Y);
        }

        return (u, radial);
    }

    /// <summary>Вектор Δv узла в инерциальной системе: вдоль скорости плюс радиальная компонента.</summary>
    public static Vec2 DvVector(NodeFrameInfo frame, double dvAlong, double dvPerp)
    {
        var (along, radial) = DvBasis(frame);
        return (along * dvAlong) + (radial * dvPerp);
    }

    /// <summary>Мировой вектор Δv → компоненты узла (обратно к <see cref="DvVector"/>).</summary>
    public static (double DvAlong, double DvPerp) ToAlongPerp(NodeFrameInfo frame, Vec2 dvWorldMS)
    {
        var (along, radial) = DvBasis(frame);
        return ((dvWorldMS.X * along.X) + (dvWorldMS.Y * along.Y),
            (dvWorldMS.X * radial.X) + (dvWorldMS.Y * radial.Y));
    }

    /// <summary>
    /// План приказов борткомпьютера из узла: attitude (доворот к моменту разворота) и burn
    /// (прожиг в момент узла). Чистое по/против движения даёт пресет prograde/retrograde,
    /// иначе — инерциальный угол. Округления: Δv и времена 0,1; угол 1e-4.
    /// null — нулевая Δv (планировать нечего).
    /// </summary>
    /// <param name="nodeTimeSec">Момент узла, с.</param>
    /// <param name="dvAlongMS">Компонента Δv вдоль скорости, м/с (плюс — по движению).</param>
    /// <param name="dvPerpMS">Радиальная компонента Δv, м/с (плюс — наружу от тела отсчёта, тикет 138).</param>
    /// <param name="frame">Рамка Δv узла (тикет 136): тело и скорость корабля относительно него в точке узла.</param>
    /// <param name="turnStartTimeSec">Момент начала доворота, с.</param>
    public static NodeBurnPlan? BuildOrders(
        double nodeTimeSec,
        double dvAlongMS,
        double dvPerpMS,
        NodeFrameInfo frame,
        double turnStartTimeSec)
    {
        var dv = DvVector(frame, dvAlongMS, dvPerpMS);
        var mag = dv.Length;
        if (!(mag > 0))
        {
            return null;
        }

        var dirRad = Math.Atan2(dv.Y, dv.X);
        var isPreset = NodeIsPreset(dvPerpMS);
        return new NodeBurnPlan(
            DeltaVMS: Math.Round(mag * 10) / 10,
            IsPreset: isPreset,
            PresetPrograde: dvAlongMS >= 0,
            DirectionRad: Math.Round(dirRad * 10000) / 10000,
            BurnAtGameTimeSec: Math.Round(nodeTimeSec * 10) / 10,
            AttitudeAtGameTimeSec: Math.Round(turnStartTimeSec * 10) / 10);
    }

    /// <summary>
    /// Пресет «круговая»: Δv до круговой орбиты радиусом текущего положения — в компонентах узла.
    /// Положение, скорость и μ берутся из рамки Δv узла (тикет 136).
    /// </summary>
    public static (double DvAlong, double DvPerp) PresetCircular(NodeFrameInfo frame)
    {
        var positionM = frame.RelativePositionM;
        var velocityMS = frame.RelativeVelocityMS;
        var mu = frame.GravitationalParameterM3PerS2;
        var r = positionM.Length;
        var rx = positionM.X / r;
        var ry = positionM.Y / r;
        var tx = -ry;
        var ty = rx; // тангенциальный, повёрнут на +90° от радиуса
        var vr = (velocityMS.X * rx) + (velocityMS.Y * ry);
        var vt = (velocityMS.X * tx) + (velocityMS.Y * ty);
        var vCirc = Math.Sqrt(mu / r);
        var dvx = ((vCirc - vt) * tx) - (vr * rx);
        var dvy = ((vCirc - vt) * ty) - (vr * ry);
        return ToAlongPerp(frame, new Vec2(dvx, dvy));
    }
}
