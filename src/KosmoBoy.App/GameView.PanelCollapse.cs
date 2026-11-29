// ПРОТОТИП (тикет 97) — выбросить после решения
using Avalonia;
using Avalonia.Media;
using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// ПРОТОТИП (тикет 97) — выбросить после решения. Итерация 3 по вердикту пользователя:
/// только полоски у левого/правого края фиксированной длины; статус — фиксированная полоса
/// поверх окна. Весь файл удаляется вместе с хуками в GameView.cs / GameView.Panels.cs /
/// GameView.Node.cs после решения.
/// </summary>
internal sealed partial class GameView
{
    // ПРОТОТИП (тикет 97) — выбросить после решения
    private readonly HashSet<string> _collapsedPanels = new(StringComparer.Ordinal);
    private readonly List<string> _collapseOrder = new();
    private readonly Dictionary<string, Rect> _lastStripRects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _stripManualY = new(StringComparer.Ordinal);
    private string? _draggingStripName;
    private Point _draggingStripStartPoint;
    private bool _draggingStripMoved;
    private double _draggingStripStartY;
    private bool _statusExpanded;
    private static readonly IPen CollapsePrototypePen = new Pen(Brushes.OrangeRed, 1.5);

    // Итерация 6: полоски расталкивают развёрнутые панели; словарь хранит исходные места
    // панелей до первого сдвига — панель возвращается туда, когда полоски уезжают.
    private readonly Dictionary<string, PanelPlacement> _prePushPlacement = new(StringComparer.Ordinal);

    // Итерация 6: двигался ли заголовок за нажатие — отделяет перетаскивание от клика-сворачивания.
    private bool _panelDragMoved;

    // Итерация 6: сворачиваемые панели — только у них заголовок-полоска и клик-сворачивание.
    private static readonly string[] CollapsiblePanelNames = ["ship", "navigation", "target", "events", "maneuver", "node"];

    /// <summary>Посев состояния из окружения — только для headless-проверки скриншотами.</summary>
    private void SeedCollapsePrototypeFromEnvironment()
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        var pre = Environment.GetEnvironmentVariable("KOSMOBOY_PROTOTYPE_COLLAPSED");
        if (!string.IsNullOrWhiteSpace(pre))
        {
            foreach (var n in pre.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (_collapsedPanels.Add(n))
                {
                    _collapseOrder.Add(n);
                }
            }
        }
    }

    private void ToggleCollapse(string name)
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        if (!_collapsedPanels.Remove(name))
        {
            _collapsedPanels.Add(name);
            if (!_collapseOrder.Contains(name))
            {
                _collapseOrder.Add(name);
            }
        }
        else
        {
            _collapseOrder.Remove(name);
            // Итерация 12: полоска и панель запоминают последнее видимое положение.
            // Ручную Y полоски НЕ стираем — при следующем сворачивании полоска встаёт
            // туда, куда её последний раз поставили драгом (нетронутая остаётся проекцией).
            // Панели фиксируем её последнее видимое место (с учётом сдвига полосками):
            // иначе при развороте restore вернёт панель на исходное место до сдвига.
            _prePushPlacement[name] = CurrentPlacement(name);
        }
    }

    /// <summary>
    /// Заголовок развёрнутой сворачиваемой панели в стилистике полоски (тикет 97, итерация 6):
    /// та же заливка PanelBrush и оранжево-красная рамка CollapsePrototypePen, что у полоски
    /// у края; заголовок горизонтальный, слева, с отступом 8px. Кнопки «—» больше нет: клик
    /// по полосе без движения сворачивает панель (EndPanelDrag), перетаскивание за полосу
    /// двигает панель (зона TryBeginPanelDrag — верхние PanelHeaderHeight пикселей).
    /// </summary>
    private void DrawExpandedStripHeader(DrawingContext context, Rect rect, string title, string name)
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        var header = new Rect(rect.X, rect.Y, rect.Width, Math.Min(PanelHeaderHeight, rect.Height));
        context.FillRectangle(PanelBrush, header, 4);
        context.DrawRectangle(CollapsePrototypePen, header, 4f);
        Text(context, title, header.X + 8, header.Y + 5, TextBrush, 11);
    }

    /// <summary>Рисует панель либо её свёрнутую полоску (тикет 97, вариант A).</summary>
    private void DrawCollapsiblePanel(DrawingContext context, string name, string title, Action<DrawingContext> draw)
    {
        // Панель узла существует только при NodePanelVisible (тикет 81): вне этого состояния
        // свёрнутая заглушка не рисуется.
        if (_collapsedPanels.Contains(name) && (name != "node" || NodePanelVisible))
        {
            DrawCollapsedStrip(context, name, title);
            return;
        }

        draw(context);
    }

    // ==== Статус: фиксированная полоса поверх окна (итерация 2) ====

    private const double StatusPrototypeBarHeight = 28;

    // Итерация 6: высота раскрытой части статуса — она же резерв под полосками.
    private const double StatusPrototypeExpandedHeight = 190;

    /// <summary>Нижняя граница зарезервированной зоны статуса: полоса плюс раскрытая часть.</summary>
    private double StatusPrototypeReservedBottom =>
        StatusPrototypeBarHeight + (_statusExpanded ? StatusPrototypeExpandedHeight : 0);

    /// <summary>Статус прототипа: фиксированная полоса поверх окна + раскрытая часть.</summary>
    private void DrawStatusPanelPrototype(DrawingContext context)
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        if (Bounds.Width < 50 || Bounds.Height < 50)
        {
            return;
        }

        var bar = new Rect(0, 0, Bounds.Width, StatusPrototypeBarHeight);
        // Без рамки и без скругления: заливка до самого угла, без щелей.
        context.FillRectangle(PanelBrush, bar, 0);

        // Ширино-стабильные форматы (итерация 3): значения не «ездят» при смене чисел.
        // Множитель: всегда один знак после запятой; >= 1000 — разряды «N0» + «,0».
        string MultiplierStable(double m) => m >= 1000 ? m.ToString("N0") + ",0" : m.ToString("0.0");
        var multiplier = _time.Paused ? "пауза" : MultiplierStable(_time.EffectiveMultiplier);
        var calendar = _snapshot is null
            ? "—"
            : $"{CalendarAt(_snapshot.GameTimeSec)} " +
              $"[{Formatting.CalendarSeconds(_world?.EpochUnixSeconds ?? 0, _snapshot.GameTimeSec)} с]";
        var timeText = $"Время: {calendar}   t = {(_snapshot?.GameTimeSec ?? 0):0.0} с";


        context.DrawText(FormatText(timeText, 11, TextBrush), new Point(10, 7));

        // Кнопки времени — на фиксированных отступах от правого края: положения не зависят
        // от длины текста. Хиты регистрируются раньше перетаскивания панелей.
        var w = Bounds.Width;
        DrawButton(context, new Rect(w - 370, 3, 28, 22), "−", () => _time.Slower());
        DrawButton(context, new Rect(w - 334, 3, 28, 22), "+", () => _time.Faster());
        Text(context, multiplier, w - 300, 7, AccentBrush, 11, bold: true);
        DrawButton(context, new Rect(w - 240, 3, 92, 22), _time.Paused ? "продолжить" : "пауза", () => _time.TogglePause());
        DrawButton(context, new Rect(w - 140, 3, 100, 22), "до события", () => _time.RunUntilEvent());

        // «▾/▸»: раскрытие остальной части статуса.
        DrawButton(
            context,
            new Rect(w - 32, 3, 24, 22),
            _statusExpanded ? "▾" : "▸",
            () => _statusExpanded = !_statusExpanded);

        if (!_statusExpanded)
        {
            return;
        }

        // Раскрытая часть: во всю ширину, сразу под полосой, тем же стилем.
        var rest = new Rect(0, StatusPrototypeBarHeight, Bounds.Width, StatusPrototypeExpandedHeight);
        FillPanel(context, rest);
        using (context.PushClip(rest))
        {
            var cursor = new PanelCursor(new Rect(rest.X + 10, rest.Y + 4, rest.Width - 20, rest.Height - 8));
            cursor.Skip(2);

            // «Потолок/запрошено» — хвост множителя; само время и множитель в полосе не дублируются.
            var ceiling = _time.Ceiling is { } warp
                ? $"{MultiplierStable(warp.Ceiling)} ({warp.ReasonText})"
                : "—";
            var requested = _time.Multiplier > _time.EffectiveMultiplier
                ? $"   запрошено {MultiplierStable(_time.Multiplier)}"
                : string.Empty;
            PanelLine(context, cursor, $"Потолок: {ceiling}{requested}", TextBrush);

            var orientation = _level == ViewLevel.Ship
                ? _orientation.Russian()
                : "свободное вращение";
            PanelLine(context, cursor, $"Уровень: {_level.Russian()}   ориентация: {orientation}", TextBrush);

            if (_showTruth)
            {
                PanelLine(context, cursor, "Всевидящее око: истинные положения пунктиром", TruthBrush);
            }

            var dominant = _dominantBody?.Name ?? "—";
            var target = TargetTrack() is { } track
                ? $"трек {track.Id} ({track.KindName})"
                : TargetBody()?.Name ?? "—";
            PanelLine(context, cursor, $"Доминирующее тело: {dominant}   цель: {target}", TextBrush);

            var step = _snapshot is null ? "—" : Formatting.Duration(_snapshot.StepSec);
            var prediction = _shipPrediction is null
                ? (_predictionError ?? "нет")
                : $"{Formatting.Duration(DisplayedPredictionEndSec() - _shipPrediction.AnchorGameTimeSec)}" +
                  (_shipPrediction.IsTruncated ? ", обрезан" : string.Empty);
            PanelLine(context, cursor, $"Шаг: {step}   прогноз: {prediction}", TextBrush);

            if (_time.StopMessage is { } stop)
            {
                PanelLine(context, cursor, Truncate(stop, 120), WarningBrush);
            }

            var recent = _warnings
                .Where(warning => warning.Level >= WarningLevel.Attention)
                .Where(warning => RealTimeSec - warning.RealTimeSec < Warning.LifetimeSec)
                .TakeLast(2)
                .ToArray();
            foreach (var warning in recent)
            {
                var brush = warning.Level == WarningLevel.Danger ? DangerBrush : WarningBrush;
                var text =
                    $"{WarningRules.LevelMark(warning.Level)} {CalendarAt(warning.GameTimeSec)} {warning.Text}";
                if (!PanelLine(context, cursor, Truncate(text, 120), brush, 10))
                {
                    break;
                }
            }

            if (_settingsWarnings.Count > 0)
            {
                PanelLine(
                    context,
                    cursor,
                    $"Настройки: {_settingsWarnings.Count} предупреждений; F1 — помощь.",
                    MutedBrush,
                    10);
            }
        }
    }

    // ==== Полоска у левого/правого края, фиксированная длина (итерация 3) ====

    private const double StripPrototypeLength = 150;

    private const double StripPrototypeThickness = 28;

    /// <summary>
    /// Зажим начального Y полоски (итерация 7): место под разворачиваемый статус резервируется
    /// ПОСТОЯННО — нижняя граница всегда 28 (полоса) + 190 (раскрытая часть) + 2, независимо
    /// от того, раскрыт статус сейчас или нет. Разворот и сворот статуса никогда не двигают
    /// полоски. Окно важнее резерва: за нижний край полоска не выходит ни при каких размерах
    /// окна.
    /// </summary>
    private double ClampStripStartY(double y)
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        var upper = Math.Max(2, Bounds.Height - StripPrototypeLength - 2);
        var lower = Math.Min(StatusPrototypeBarHeight + StatusPrototypeExpandedHeight + 2, upper);
        return Math.Clamp(y, lower, upper);
    }

    private void DrawCollapsedStrip(DrawingContext context, string name, string title)
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        if (Bounds.Width < 50 || Bounds.Height < 50)
        {
            return;
        }
        // Итоговый прямоугольник берётся из монотонной раскладки (итерация 8): полоски
        // сдвигаются только при реальном пересечении, вверх не двигаются. Пересчёт
        // детерминирован и дёшев, поэтому выполняется на каждой полоске заново.
        var stripRects = ResolveCollapsedStripRects();
        if (!stripRects.TryGetValue(name, out var resolved))
        {
            return;
        }

        var edge = resolved.X <= Bounds.Width / 2 ? "left" : "right";
        var angle = edge == "left" ? 270.0 : 90.0;
        DrawCollapsedStripRotated(context, resolved, title, name, angle);
    }

    /// <summary>
    /// Раскладка полосок (итерация 11, модель блокировки): полоски друг друга не двигают.
    /// Позиция полоски — закреплённая ручная (запомненная при драге), иначе проекция центра
    /// панели; зажим — окно и постоянный резерв статуса. Блокировка соседом работает при
    /// драге (ContinueStripDrag): драгаемая полоска не проходит сквозь соседей. Пересечение
    /// возможно только у нетронутых проекций; визуальный порядок задаёт рисование,
    /// клик забирает полоску, нарисованную последней.
    /// </summary>
    private Dictionary<string, Rect> ResolveCollapsedStripRects()
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        var result = new Dictionary<string, Rect>(StringComparer.Ordinal);
        foreach (var edge in new[] { "left", "right" })
        {
            foreach (var name in _collapseOrder)
            {
                if (!_collapsedPanels.Contains(name) || (name == "node" && !NodePanelVisible))
                {
                    continue;
                }

                var center = PanelRect(name).Center;
                var thisEdge = center.X <= Bounds.Width - center.X ? "left" : "right";
                if (thisEdge != edge)
                {
                    continue;
                }

                // Позиция полоски: ручная (запомненная при драге), иначе проекция центра
                // панели; зажим — окно и резерв статуса. Соседей полоска не учитывает.
                var start = _stripManualY.TryGetValue(name, out var manualY)
                    ? ClampStripStartY(manualY)
                    : ClampStripStartY(center.Y - (StripPrototypeLength / 2));
                var x = edge == "left" ? 2 : Bounds.Width - (StripPrototypeThickness + 2);
                result[name] = new Rect(x, start, StripPrototypeThickness, StripPrototypeLength);
            }
        }

        _lastStripRects.Clear();
        foreach (var kv in result)
        {
            _lastStripRects[kv.Key] = kv.Value;
        }

        return result;
    }

    // ==== Полоски расталкивают развёрнутые панели (итерация 6) ====

    /// <summary>
    /// Развёрнутая сворачиваемая панель не должна перекрывать полоски: пересекаемая полоска
    /// сдвигает панель перпендикулярно от ребра (левое ребро — вправо, правое — влево).
    /// Реализовано мутацией _panelPlacements[name] каждый кадр по схеме «восстановить исходное
    /// место, затем применить сдвиг заново» — попадание указателем (PanelRect) всегда
    /// совпадает с нарисованным. Панель в момент перетаскивания не сдвигается: ручная позиция
    /// главнее, а запись исходного места снята при старте драга (TryBeginPanelDrag).
    /// </summary>
    private void PushExpandedPanelsFromStrips()
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        var stripRects = ResolveCollapsedStripRects();

        foreach (var name in CollapsiblePanelNames)
        {
            // Свёрнутая панель — это полоска, узел существует не всегда.
            if (_collapsedPanels.Contains(name) || (name == "node" && !NodePanelVisible))
            {
                continue;
            }

            // Панель под указателем (драг за заголовок) не трогается.
            if (name == _draggingPanel)
            {
                continue;
            }

            // Восстановление: панель была сдвинута, а полоски у неё больше нет — вернуть
            // исходное место. Дальше либо сдвиг применяется заново, либо панель остаётся
            // на исходном месте.
            var hasSaved = _prePushPlacement.TryGetValue(name, out var savedPlacement);
            if (savedPlacement is not null)
            {
                _panelPlacements[name] = savedPlacement;
            }

            var rect = PanelRect(name);
            double? requiredLeft = null;
            double? requiredRight = null;
            foreach (var kv in stripRects)
            {
                var stripRect = kv.Value;
                var intersects = rect.X < stripRect.Right
                    && stripRect.X < rect.Right
                    && rect.Y < stripRect.Bottom
                    && stripRect.Y < rect.Bottom;
                if (!intersects)
                {
                    continue;
                }

                if (stripRect.X <= Bounds.Width / 2)
                {
                    requiredLeft = Math.Max(requiredLeft ?? double.NegativeInfinity, stripRect.Right + 4);
                }
                else
                {
                    requiredRight = Math.Min(requiredRight ?? double.PositiveInfinity, stripRect.X - 4);
                }
            }

            if (requiredLeft is null && requiredRight is null)
            {
                continue;
            }

            // Первый сдвиг: запомнить исходное место панели — к нему вернёмся, когда полоска уйдёт.
            if (!hasSaved)
            {
                _prePushPlacement[name] = CurrentPlacement(name);
            }

            // Rect — read-only структура: новый X считается в локальной переменной,
            // панель пересобирается через placement with { X = ... }.
            var pushedX = rect.X;
            if (requiredLeft is { } left)
            {
                pushedX = left;
            }

            if (requiredRight is { } right)
            {
                pushedX = right - rect.Width;
            }

            // Зажим в окно: панель не покидает пределов окна, даже если полоска у самого края.
            pushedX = Math.Clamp(pushedX, 0, Math.Max(0, Bounds.Width - rect.Width));
            _panelPlacements[name] = CurrentPlacement(name) with
            {
                X = pushedX / Math.Max(1, Bounds.Width),
            };
        }
    }

    /// <summary>Полоска с полным заголовком; текст повёрнут на заданный угол вокруг центра.</summary>
    private void DrawCollapsedStripRotated(DrawingContext context, Rect stripRect, string title, string name, double angleDeg)
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        context.FillRectangle(PanelBrush, stripRect, 4);
        context.DrawRectangle(CollapsePrototypePen, stripRect, 4f);
        var formatted = FormatText(title, 11, TextBrush);
        if (angleDeg == 0)
        {
            context.DrawText(formatted, new Point(stripRect.Center.X - (formatted.Width / 2), stripRect.Center.Y - (formatted.Height / 2)));
        }
        else
        {
            // Вращение вокруг центра полоски: сначала перенос к началу координат, поворот, возврат.
            // Порядок умножения — как в рабочем образце DrawTrackEllipse (GameView.cs): T(-c)·R·T(+c).
            var center = stripRect.Center;
            var angle = angleDeg * Math.PI / 180.0;
            var transform =
                Matrix.CreateTranslation(-center.X, -center.Y)
                * Matrix.CreateRotation(angle)
                * Matrix.CreateTranslation(center.X, center.Y);
            using (context.PushTransform(transform))
            {
                context.DrawText(formatted, new Point(center.X - (formatted.Width / 2), center.Y - (formatted.Height / 2)));
            }
        }

        // Итерация 5: клики/драги полосок обрабатываются в OnPointerPressed/Moved/Released —
        // зона _hitAreas больше не регистрируется.
    }

    // ==== Драг полоски вдоль ребра и клик-разворот (итерация 5) ====

    /// <summary>Нажатие по полоске: начинает драг; разворот произойдёт при отпускании без движения.</summary>
    private bool TryBeginStripDrag(Point point)
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        string? hitName = null;
        Rect hitRect = default;
        foreach (var kv in _lastStripRects)
        {
            if (!kv.Value.Contains(point))
            {
                continue;
            }

            // Итерация 8: при перекрытии полосок клик забирает ту, что нарисована последней
            // (визуально сверху). Порядок рисования — последовательность DrawCollapsiblePanel
            // в DrawPanels: ship, navigation, target, events, maneuver, node — он же
            // CollapsiblePanelNames, поэтому сравниваем индексы в нём.
            if (hitName is null
                || Array.IndexOf(CollapsiblePanelNames, kv.Key)
                    > Array.IndexOf(CollapsiblePanelNames, hitName))
            {
                hitName = kv.Key;
                hitRect = kv.Value;
            }
        }

        if (hitName is null)
        {
            return false;
        }

        _draggingStripName = hitName;
        _draggingStripStartPoint = point;
        _draggingStripStartY = hitRect.Y;
        _draggingStripMoved = false;
        return true;
    }

    /// <summary>Движение с захваченной полоской (итерация 11, модель блокировки): ручная Y
    /// следует за указателем, но сосед-полоска того же ребра БЛОКИРУЕТ драгаемую — она
    /// останавливается на нём и дальше не проходит; соседи при этом неподвижны. Сверху
    /// действует обычный зажим: окно и постоянный резерв статуса.</summary>
    private void ContinueStripDrag(Point point)
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        if (_draggingStripName is not { } name)
        {
            return;
        }

        var dy = point.Y - _draggingStripStartPoint.Y;
        if (Math.Abs(dy) > 3)
        {
            _draggingStripMoved = true;
        }

        // Соседи того же ребра (текущие позиции без драгаемой) — преграды для полётной
        // позиции; сосед неподвижен, драгаемая останавливается на нём.
        var center = PanelRect(name).Center;
        var thisEdge = center.X <= Bounds.Width - center.X ? "left" : "right";
        var rawStart = _draggingStripStartY + dy;
        var minStart = ClampStripStartY(StatusPrototypeBarHeight + StatusPrototypeExpandedHeight + 2);
        var maxStart = ClampStripStartY(Bounds.Height - StripPrototypeLength - 2);
        var blockedMin = minStart;
        var blockedMax = maxStart;
        foreach (var kv in _lastStripRects)
        {
            if (kv.Key == name)
            {
                continue;
            }

            var isSameEdge = thisEdge == "left"
                ? kv.Value.Left < Bounds.Width / 2
                : kv.Value.Left >= Bounds.Width / 2;
            if (!isSameEdge)
            {
                continue;
            }

            var otherStart = kv.Value.Top;
            var otherEnd = otherStart + StripPrototypeLength;
            if (otherEnd < _draggingStripStartY)
            {
                // Сосед выше драгаемой: не дать пройти через него вверх.
                blockedMin = Math.Max(blockedMin, otherEnd);
            }
            else if (otherStart > _draggingStripStartY)
            {
                // Сосед ниже драгаемой: не дать пройти через него вниз.
                blockedMax = Math.Min(blockedMax, otherStart - StripPrototypeLength);
            }
            else
            {
                // Сосед пересекает стартовую позицию (драгаемая уже наслаивалась) —
                // не приближаться к его центру ближе половины длины.
                var otherCenter = otherStart + (StripPrototypeLength / 2);
                blockedMin = Math.Max(blockedMin, otherCenter - (StripPrototypeLength / 2));
                blockedMax = Math.Min(blockedMax, otherCenter + (StripPrototypeLength / 2));
            }
        }

        var desired = ClampStripStartY(rawStart);
        if (desired < blockedMin)
        {
            desired = blockedMin;
        }

        if (desired > blockedMax)
        {
            desired = blockedMax;
        }

        // Позиция запоминается сразу: где остановилась (в т.ч. на соседе) — там и стоит.
        _stripManualY[name] = desired;
    }

    /// <summary>
    /// Отпускание: без движения — разворот панели; состояние драга чистится всегда
    /// (итерация 8).
    /// </summary>
    private void EndStripDrag()
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        if (_draggingStripName is not { } name)
        {
            return;
        }

        if (!_draggingStripMoved)
        {
            ToggleCollapse(name);
        }

        _draggingStripName = null;
        _draggingStripMoved = false;
    }

    /// <summary>Пилюля внизу по центру: одна строка-подсказка.</summary>
    private void DrawCollapseVariantPill(DrawingContext context)
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        if (Bounds.Width < 50 || Bounds.Height < 50)
        {
            return;
        }

        var rect = new Rect((Bounds.Width / 2) - 180, Bounds.Height - 36, 360, 24);
        context.FillRectangle(PanelBrush, rect, 6);
        context.DrawRectangle(PanelBorderPen, rect, 6f);
        Text(
            context,
            "Прототип 97: полоска у края, клик — развернуть",
            rect.X + 12,
            rect.Y + 5,
            PanelHeaderBrush,
            11,
            bold: true);
    }
}
