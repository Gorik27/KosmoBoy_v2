using System.Text.Json.Nodes;

namespace KosmoBoy.Sim;

/// <summary>
/// Готовый план узла манёвра, решённый ядром (тикет 133): рамка узла, мировой вектор Δv,
/// импульсная орбита после узла, тело этой орбиты, длительность разворота корпуса и план
/// приказов.
/// </summary>
/// <param name="Frame">Система отсчёта узла: тело рамки баллистической линии и его параметры.</param>
/// <param name="DvWorldMS">Мировой вектор Δv узла, м/с.</param>
/// <param name="PostElements">Импульсная орбита после узла (скорость с прибавленной Δv).</param>
/// <param name="ElementsBodyId">Тело орбиты после узла (тикет 140): доминирующее тело в точке
/// узла при замкнутой орбите вокруг него, иначе звезда. Не зависит от тела рамки.</param>
/// <param name="TurnDurationSec">Оценка длительности разворота корпуса к цели узла, с; при нулевой Δv — 0.</param>
/// <param name="Plan">План приказов борткомпьютера; null — нулевая Δv (планировать нечего).</param>
public sealed record NodePlanSolution(
    NodeFrameInfo Frame,
    Vec2 DvWorldMS,
    NodeOrbitElements PostElements,
    string ElementsBodyId,
    double TurnDurationSec,
    NodeBurnPlan? Plan);

/// <summary>
/// Приказ, поданный пресетом командного слоя «план узла» (тикет 134): вид приказа
/// и время подачи — для списка собственных приказов окна; аргументы — для проверки
/// характеризации. Аргументы — тот же экземпляр, что у поданного приказа: не мутировать.
/// </summary>
public sealed record NodePlanSubmittedOrder(
    OrderKind Kind,
    double TimeSec,
    JsonObject? Arguments);
