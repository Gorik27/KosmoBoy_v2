using System;
using KosmoBoy.App;

namespace KosmoBoy.App;

/// <summary>
/// Момент узла манёвра (тикет 128): единственное место, где абсолютный момент узла
/// раскладывается на номер витка и долю внутри витка и собирается обратно. Замкнутая орбита:
/// <c>TimeSec = now + Revolutions·period + fraction</c>, доля зажата в
/// <c>[MinLeadSec; period − MinLeadSec]</c>; незамкнутая (гипербола) — витков нет, момент
/// абсолютный. Арифметика — в точности прежние формулы GameView (постановка, перетаскивание,
/// зажим к диапазону, сдвиг витков, ползунок в обе стороны); поведение не меняется.
/// </summary>
internal static class NodeMoment
{
    /// <summary>Минимальное упреждение: узел не ставится ближе минуты к текущему моменту
    /// и не попадает в последний минутный отрезок витка.</summary>
    internal const double MinLeadSec = 60;

    /// <summary>Разложение абсолютного момента: номер витка от текущего момента и доля
    /// внутри витка, зажатая в <c>[упреждение; period − упреждение]</c>.</summary>
    internal readonly record struct Decomposition(int Revolutions, double FractionSec);

    /// <summary>Результат квантования постановки: абсолютный момент узла и номер его витка.</summary>
    internal readonly record struct Placement(double TimeSec, int Revolutions);

    /// <summary>Доля внутри витка с указанным номером: зажим
    /// <c>timeSec − (nowSec + revolutions·periodSec)</c> в
    /// <c>[упреждение; period − упреждение]</c>. Номер витка может быть как выведенным
    /// из момента, так и хранящимся в плане узла.</summary>
    public static double FractionWithin(double timeSec, double nowSec, double periodSec, int revolutions)
    {
        return Math.Clamp(timeSec - (nowSec + (revolutions * periodSec)), MinLeadSec, periodSec - MinLeadSec);
    }

    /// <summary>Разложить момент узла на виток и долю. Момент раньше «сейчас» — виток 0
    /// и доля упреждения; доля зажимается в <c>[упреждение; period − упреждение]</c>
    /// с сохранением номера витка.</summary>
    public static Decomposition Decompose(double timeSec, double nowSec, double periodSec)
    {
        var revolutions = Math.Max(0, (int)Math.Floor((timeSec - nowSec) / periodSec));
        var fraction = FractionWithin(timeSec, nowSec, periodSec, revolutions);
        return new Decomposition(revolutions, fraction);
    }

    /// <summary>Собрать абсолютный момент из номера витка и доли — операция, обратная
    /// разложению: <c>now + revolutions·period + fractionSec</c>.</summary>
    public static double Compose(double nowSec, double periodSec, int revolutions, double fractionSec)
    {
        return nowSec + (revolutions * periodSec) + fractionSec;
    }

    /// <summary>Сдвиг номера витка кнопками «+», «+1 виток», «−»: номер не меньше нуля,
    /// доля сохраняется.</summary>
    public static int ShiftRevolutions(int revolutions, int delta)
    {
        return Math.Max(0, revolutions + delta);
    }

    /// <summary>Доля внутри витка → положение ползунка «момент в витке» в <c>[0; 1]</c>:
    /// упреждение → 0, <c>period − упреждение</c> → 1, линейно между ними.</summary>
    public static double FractionToSlider(double fractionSec, double periodSec)
    {
        return Math.Clamp(
            (fractionSec - MinLeadSec) / (periodSec - (2 * MinLeadSec)),
            0,
            1);
    }

    /// <summary>Положение ползунка <c>[0; 1]</c> → доля внутри витка: линейно по витку,
    /// без снапа к сетке (тикет 96 — ползунок линеен по витку).</summary>
    public static double SliderToFraction(double slider, double periodSec)
    {
        return MinLeadSec + (slider * (periodSec - (2 * MinLeadSec)));
    }

    /// <summary>Квантуем момент постановки кликом (и призрака): снап к сетке времени узла
    /// от якоря линии, затем разложение на виток и долю. Незамкнутая орбита (periodSec ≤ 0) —
    /// витков нет: <c>now + max(упреждение, t − now)</c>, номер витка 0.</summary>
    public static Placement QuantizePlacement(
        double rawTimeSec,
        double nowSec,
        double periodSec,
        double gridStepSec,
        double gridAnchorSec)
    {
        var timeSec = NodeTimeGrid.SnapSec(rawTimeSec, gridAnchorSec, gridStepSec);
        if (periodSec > 0)
        {
            var decomposition = Decompose(timeSec, nowSec, periodSec);
            return new Placement(
                Compose(nowSec, periodSec, decomposition.Revolutions, decomposition.FractionSec),
                decomposition.Revolutions);
        }

        return new Placement(nowSec + Math.Max(MinLeadSec, timeSec - nowSec), 0);
    }

    /// <summary>Момент узла при перетаскивании по линии: сырой момент внутри текущего витка
    /// узла — снап к сетке от начала витка (проекция не прыгает на соседний виток), доля
    /// зажимается, номер витка сохраняется.</summary>
    public static double DragMoment(
        double rawTimeSec,
        double nowSec,
        double periodSec,
        int revolutions,
        double gridStepSec)
    {
        var revolutionStart = nowSec + (revolutions * periodSec);
        var snapped = NodeTimeGrid.SnapSec(rawTimeSec, revolutionStart, gridStepSec);
        var fraction = Math.Clamp(snapped - revolutionStart, MinLeadSec, periodSec - MinLeadSec);
        return revolutionStart + fraction;
    }

    /// <summary>Зажим момента к отображаемому диапазону линии: не дальше «последний
    /// рисуемый узел − упреждение», не раньше нуля. Нет рисуемых узлов — передайте
    /// <c>double.PositiveInfinity</c>, останется только зажим к нулю.</summary>
    public static double ClampToDrawable(double timeSec, double lastDrawableMomentSec)
    {
        if (lastDrawableMomentSec != double.PositiveInfinity)
        {
            timeSec = Math.Min(timeSec, lastDrawableMomentSec - MinLeadSec);
        }

        return Math.Max(timeSec, 0);
    }
}
