using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Готовый запрос предпросмотра узла (тикет 135): всё, что обе ветки — голова расчёта
/// (headless) и живая — передают ядру для пунктирной линии «что будет после манёвра».
/// План приказов «нет» (<c>solution.Plan</c> — null при нулевой Δv) — предпросмотр
/// не нужен, запрос не собирается.
/// </summary>
/// <param name="GoalSec">Цель горизонта предпросмотра: цель ветки с запасом
/// к отображаемому горизонту узла.</param>
/// <param name="Maneuver">Виртуальный манёвр узла.</param>
/// <param name="RebuildKey">Ключ пересборки кэша предпросмотра.</param>
/// <param name="FrameBodyId">Тело рамки предпросмотра — то, что дало правило тела рамки
/// (тикет 122), не тело из плана узла. Тело отсчёта самого виртуального манёвра — тело
/// рамки решённого плана (тикет 137): пунктир исполняет узел относительно него.</param>
internal sealed record NodePreviewRequest(
    double GoalSec,
    ShipManeuver Maneuver,
    string RebuildKey,
    string? FrameBodyId);

/// <summary>
/// Фабрика параметров предпросмотра узла (тикет 135): одна точка сборки запроса пунктира.
/// Раньше цель с запасом, виртуальный манёвр, ключ пересборки и тело рамки собирала каждая
/// ветка сама — headless и живая — и совпадали они только потому, что формулы скопированы.
/// Функция без состояния окна: по контексту узла (момент, решённый план), текущему времени,
/// целям ветки и отображаемому горизонту, ключу пересборки и правилу тела рамки возвращает
/// весь запрос; ветки остаются только с тем, что различается (живая добавляет хеш якоря и
/// поколение). Поведение игры не меняется.
/// </summary>
internal static class NodePreviewParameters
{
    /// <summary>Запас цели предпросмотра к отображаемому горизонту узла: предрасчёт считаем
    /// не короче горизонта, иначе финала пунктира нет и маркеры откатываются к импульсной
    /// оценке (тикет 91). Одна запись на обе ветки.</summary>
    internal const double GoalMarginFactor = 1.05;

    /// <summary>Собрать запрос предпросмотра узла. План приказов «нет»
    /// (<c>solution.Plan</c> — null при нулевой Δv) — предпросмотр не нужен, null. Момент доворота виртуального манёвра равен моменту
    /// доворота плана приказов (<c>plan.AttitudeAtGameTimeSec</c>), а не пересчитывается:
    /// зажим «+1 с» записан один раз — в операции ядра <see cref="Simulation.ResolveNodePlan"/>
    /// (тикет 133).</summary>
    /// <param name="nowSec">Текущее игровое время (время снимка интерфейса), с.</param>
    /// <param name="nodeTimeSec">Момент узла, с.</param>
    /// <param name="solution">Решённый план узла — результат <see cref="Simulation.ResolveNodePlan"/>.</param>
    /// <param name="goalSec">Цель горизонта ветки (уровень вида), с.</param>
    /// <param name="displayHorizonSec">Отображаемый горизонт узла, с.</param>
    /// <param name="rebuildKey">Ключ пересборки кэша предпросмотра.</param>
    /// <param name="frameBodyId">Тело рамки — результат правила тела рамки.</param>
    public static NodePreviewRequest? Build(
        double nowSec,
        double nodeTimeSec,
        NodePlanSolution solution,
        double goalSec,
        double displayHorizonSec,
        string rebuildKey,
        string? frameBodyId)
    {
        ArgumentNullException.ThrowIfNull(solution);
        if (solution.Plan is not { } plan)
        {
            return null;
        }

        return new NodePreviewRequest(
            GoalSec: Math.Max(goalSec, displayHorizonSec * GoalMarginFactor),
            Maneuver: Simulation.BuildNodePreviewManeuver(
                nowSec, plan.AttitudeAtGameTimeSec, nodeTimeSec, plan,
                frameBodyId: solution.Frame.BodyId),
            RebuildKey: rebuildKey,
            FrameBodyId: frameBodyId);
    }
}
