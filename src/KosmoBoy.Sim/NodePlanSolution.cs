namespace KosmoBoy.Sim;

/// <summary>
/// Готовый план узла манёвра, решённый ядром (тикет 133): рамка узла, мировой вектор Δv,
/// импульсная орбита после узла, длительность разворота корпуса и план приказов.
/// </summary>
/// <param name="Frame">Система отсчёта узла: доминирующее тело в точке узла и его параметры.</param>
/// <param name="DvWorldMS">Мировой вектор Δv узла, м/с.</param>
/// <param name="PostElements">Импульсная орбита после узла (скорость с прибавленной Δv).</param>
/// <param name="TurnDurationSec">Оценка длительности разворота корпуса к цели узла, с; при нулевой Δv — 0.</param>
/// <param name="Plan">План приказов борткомпьютера; null — нулевая Δv (планировать нечего).</param>
public sealed record NodePlanSolution(
    NodeFrameInfo Frame,
    Vec2 DvWorldMS,
    NodeOrbitElements PostElements,
    double TurnDurationSec,
    NodeBurnPlan? Plan);
