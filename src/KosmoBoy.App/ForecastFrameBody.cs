using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Модуль «тело рамки прогноза» (тикет 122): один объект владеет правилом уровня
/// (<see cref="LevelFitMath.ForecastFrameBodyId"/>, тикет 121) и моментом фиксации.
/// Состояния:
/// <list type="bullet">
/// <item>якорное правило — ни один уровень вида не включён (headless без <c>--view</c>,
/// промежуток от создания до входа в уровень): ядро получает <c>null</c> и само берёт
/// доминирующее тело на момент якоря;</item>
/// <item>вход в уровень отложен — уровень включён, но правило ещё не называет тела
/// (нет своего корабля): запросы дают значение якорного правила, а при следующем
/// запросе правило применяется снова и, назвав тело, фиксирует его;</item>
/// <item>тело зафиксировано — идентификатор тела рамки, выбранного правилом уровня
/// в момент включения; в полёте рамка не пересчитывается — смена доминирования и
/// ближайшего тела её не двигают (тикеты 59, 93).</item>
/// </list>
/// Без типов Avalonia: работает только со снимками ядра, тестируется без интерфейса.
/// </summary>
internal sealed class ForecastFrameBody
{
    private enum StateKind
    {
        AnchorRule,
        LevelPending,
        Fixed,
    }

    private StateKind _state = StateKind.AnchorRule;
    private string? _bodyId;
    private ViewLevel? _pendingLevel;

    /// <summary>
    /// Войти в уровень вида: тело рамки пересчитывается правилом уровня — и при ручной
    /// смене, и при повторном входе в тот же уровень (тикет 93). Правило, не назвавшее
    /// тела (нет своего корабля), откладывает вход и не ломает прежнее состояние.
    /// </summary>
    public void EnterLevel(ViewLevel level, IReadOnlyList<BodySnapshot> bodies, ShipSnapshot? ship)
    {
        // Семантика previousBodyId чистой функции (тикет 121): корабельный уровень без
        // своего корабля сохраняет прежнее тело.
        var bodyId = LevelFitMath.ForecastFrameBodyId(level, bodies, ship, _bodyId);
        if (bodyId is not null)
        {
            _state = StateKind.Fixed;
            _bodyId = bodyId;
            _pendingLevel = null;
        }
        else
        {
            _state = StateKind.LevelPending;
            _bodyId = null;
            _pendingLevel = level;
        }
    }

    /// <summary>
    /// Идентификатор для запроса к ядру: зафиксированное тело; в состояниях
    /// «якорное правило» и «вход отложен» — null (якорное правило ядра). Отложенный вход
    /// при каждом запросе применяет правило уровня снова: назвав тело, запрос фиксирует
    /// его (замена прежней ленивой фиксации в <c>GameView.Tick</c>, тикет 122), не назвав —
    /// возвращает значение якорного правила.
    /// </summary>
    public string? CoreFrameBodyId(IReadOnlyList<BodySnapshot> bodies, ShipSnapshot? ship)
    {
        if (_state == StateKind.LevelPending && _pendingLevel is { } level)
        {
            var bodyId = LevelFitMath.ForecastFrameBodyId(level, bodies, ship, previousBodyId: null);
            if (bodyId is not null)
            {
                _state = StateKind.Fixed;
                _bodyId = bodyId;
                _pendingLevel = null;
            }
        }

        return _state == StateKind.Fixed ? _bodyId : null;
    }

    /// <summary>
    /// Тело рамки для стрелки скорости: тот же путь, что и для ядра, — зафиксированное
    /// тело; без него — доминирующее тело корабля (прежняя молчаливая подстраховка
    /// <c>RelativeVelocity</c>, тикет 93). Совпадает с телом для ядра: в зафиксированном
    /// состоянии это одно и то же тело.
    /// </summary>
    public BodySnapshot? VelocityFrameBody(IReadOnlyList<BodySnapshot> bodies, ShipSnapshot? ship)
    {
        var frameBodyId = CoreFrameBodyId(bodies, ship);
        if (frameBodyId is not null)
        {
            var fixedBody = FindBody(bodies, frameBodyId);
            if (fixedBody is not null)
            {
                return fixedBody;
            }
        }

        return ship?.DominantBodyId is { } dominantId ? FindBody(bodies, dominantId) : null;
    }

    /// <summary>
    /// Единственный в приложении поиск «идентификатор тела → снимок тела в текущем мире»
    /// (тикет 123): и рамка линии прогноза, и доминирующее тело для стрелки скорости
    /// берутся отсюда.
    /// </summary>
    public static BodySnapshot? FindBody(IReadOnlyList<BodySnapshot> bodies, string? bodyId)
    {
        if (bodyId is null)
        {
            return null;
        }

        foreach (var body in bodies)
        {
            if (string.Equals(body.Id, bodyId, StringComparison.Ordinal))
            {
                return body;
            }
        }

        return null;
    }
}
