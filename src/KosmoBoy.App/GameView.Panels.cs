using Avalonia;
using Avalonia.Media;
using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Панели: статус, корабль, навигация, цель, события и прожиг. Каждая отвечает на свой вопрос
/// (тикет 10, § 3):
/// «где я» — «Навигация», «куда лечу» — «Корабль» и «Прожиг», «когда и с какой скоростью
/// встречусь» — «Цель» и «Навигация» по требованию, «что уже случилось и что будет» — «События».
///
/// Данные берутся только из сенсорной картины и предрасчёта: панель «Цель» никогда не показывает
/// истинное положение чужого корабля, а «События» — истинных событий противника. Отладочный слой
/// «Всевидящее око» проходит мимо панелей по построению.
/// </summary>
internal sealed partial class GameView
{
    /// <summary>Высота полосы заголовка: за неё панель перетаскивается.</summary>
    private const double PanelHeaderHeight = 24;

    private const double PanelTextSize = 11;

    private const double PanelLineHeight = 15;

    private void DrawPanels(DrawingContext context)
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения
        DrawStatusPanelPrototype(context);
        // Итерация 6: полоски расталкивают развёрнутые панели до рисования — PanelRect
        // и попадание указателем всегда соответствуют нарисованному кадру.
        PushExpandedPanelsFromStrips();
        DrawCollapsiblePanel(context, "ship", "Корабль", DrawShipPanel);
        DrawCollapsiblePanel(context, "navigation", "Навигация", DrawNavigationPanel);
        DrawCollapsiblePanel(context, "target", "Цель", DrawTargetPanel);
        DrawCollapsiblePanel(context, "events", "События", DrawEventsPanel);
        DrawCollapsiblePanel(context, "maneuver", "Прожиг", DrawManeuverPanel);
        DrawCollapsiblePanel(context, "node", "Узел манёвра", DrawNodePanel);
        DrawLossPanel(context);
        DrawCollapseVariantPill(context);
    }

    private Rect PanelRect(string name)
    {
        var bounds = new Rect(0, 0, Bounds.Width, Bounds.Height);
        if (_panelPlacements.TryGetValue(name, out var moved))
        {
            return moved.ToRect(bounds);
        }

        return CurrentLayoutPreset.Panels.TryGetValue(name, out var placement)
            ? placement.ToRect(bounds)
            : FallbackPanelRect(bounds);
    }

    private LayoutPreset CurrentLayoutPreset =>
        _layouts.Presets[Math.Clamp(_layoutIndex, 0, _layouts.Presets.Count - 1)];

    private static Rect FallbackPanelRect(Rect bounds) =>
        new(bounds.X + 16, bounds.Y + 16, 320, 220);

    /// <summary>Панель перехватывает мышь: карта под ней не панорамируется и не ставит цель.</summary>
    private bool IsOverPanel(Point point)
    {
        if (_snapshot is null)
        {
            return false;
        }

        // Панель узла (тикет 81) перехватывает мышь первой: её хиты не должны
        // активировать панели, лежащие под ней.
        if (NodePanelVisible && !_collapsedPanels.Contains("node") && PanelRect("node").Contains(point))
        {
            return true;
        }

        foreach (var panelName in LayoutSettings.KnownPanels)
        {
            // ПРОТОТИП (тикет 97) — выбросить после решения: свёрнутая панель не блокирует карту,
        // статус — фиксированная полоса, а не панель раскладки.
        if (_collapsedPanels.Contains(panelName) || panelName == "status")
        {
            continue;
        }

            if (panelName == "loss" && !LossPanelVisible)
            {
                continue;
            }

            // Панель узла (тикет 81) существует, только когда узел поставлен.
            if (panelName == "node" && !NodePanelVisible)
            {
                continue;
            }

            if (PanelRect(panelName).Contains(point))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Панель двигается за заголовок; место пресета остаётся точкой отсчёта сдвига.</summary>
    private bool TryBeginPanelDrag(Point point)
    {
        // Панель узла (тикет 81) — первой: перетаскивание её заголовка не должно
        // цеплять панели, лежащие под ней.
        // ПРОТОТИП (тикет 97) — выбросить после решения: свёрнутая панель не перетаскивается.
        if (NodePanelVisible && !_collapsedPanels.Contains("node"))
        {
            var nodeRect = PanelRect("node");
            var nodeHeader = new Rect(nodeRect.X, nodeRect.Y, nodeRect.Width, Math.Min(PanelHeaderHeight, nodeRect.Height));
            if (nodeHeader.Contains(point))
            {
                _draggingPanel = "node";
                _draggingPanelOrigin = CurrentPlacement("node");
                _panelDragPointer = point;
                // ПРОТОТИП (тикет 97) — выбросить после решения: ручная позиция главнее сдвига
                // от полосок, исходное место забывается (итерация 6).
                _prePushPlacement.Remove("node");
                _panelDragMoved = false;
                return true;
            }
        }

        foreach (var panelName in LayoutSettings.KnownPanels)
        {
            // ПРОТОТИП (тикет 97) — выбросить после решения: свёрнутая панель не перетаскивается,
            // статус — фиксированная полоса, не панель раскладки.
            if (_collapsedPanels.Contains(panelName) || panelName == "status")
            {
                continue;
            }

            if (panelName == "loss" && !LossPanelVisible)
            {
                continue;
            }

            // Панель узла (тикет 81) существует, только когда узел поставлен.
            if (panelName == "node" && !NodePanelVisible)
            {
                continue;
            }

            var rect = PanelRect(panelName);
            var header = new Rect(rect.X, rect.Y, rect.Width, Math.Min(PanelHeaderHeight, rect.Height));
            if (!header.Contains(point))
            {
                continue;
            }

            _draggingPanel = panelName;
            _draggingPanelOrigin = CurrentPlacement(panelName);
            _panelDragPointer = point;
            // ПРОТОТИП (тикет 97) — выбросить после решения: ручная позиция главнее сдвига
            // от полосок, исходное место забывается (итерация 6).
            _prePushPlacement.Remove(panelName);
            _panelDragMoved = false;
            return true;
        }

        return false;
    }

    private void ContinuePanelDrag(Point point)
    {
        if (_draggingPanel is not { } panelName || _draggingPanelOrigin is not { } origin)
        {
            return;
        }

        // ПРОТОТИП (тикет 97) — выбросить после решения: сдвиг больше 3px от точки нажатия
        // считает нажатие перетаскиванием; отпускание без него сворачивает панель
        // (EndPanelDrag, итерация 6).
        if (Math.Abs(point.X - _panelDragPointer.X) > 3 || Math.Abs(point.Y - _panelDragPointer.Y) > 3)
        {
            _panelDragMoved = true;
        }

        var deltaX = (point.X - _panelDragPointer.X) / Math.Max(1, Bounds.Width);
        var deltaY = (point.Y - _panelDragPointer.Y) / Math.Max(1, Bounds.Height);
        var x = Math.Clamp(origin.X + deltaX, 0, Math.Max(0, 1 - origin.Width));
        var y = Math.Clamp(origin.Y + deltaY, 0, Math.Max(0, 1 - origin.Height));
        _panelPlacements[panelName] = origin with { X = x, Y = y };
    }

    private void EndPanelDrag()
    {
        // ПРОТОТИП (тикет 97) — выбросить после решения: клик по заголовку-полоске без
        // движения сворачивает панель (итерация 6). Панель гибели несворачиваемая —
        // только перетаскивается, поэтому сворачиваемые имена проверяются явно.
        if (_draggingPanel is { } panelName
            && !_panelDragMoved
            && CollapsiblePanelNames.Contains(panelName))
        {
            ToggleCollapse(panelName);
        }

        _draggingPanel = null;
        _draggingPanelOrigin = null;
        _panelDragMoved = false;
    }

    private PanelPlacement CurrentPlacement(string name) =>
        _panelPlacements.TryGetValue(name, out var moved)
            ? moved
            : CurrentLayoutPreset.Panels.TryGetValue(name, out var placement)
                ? placement
                : PanelPlacement.Default;

    private void FillPanel(DrawingContext context, Rect rect)
    {
        context.FillRectangle(PanelBrush, rect, 6);
        context.DrawRectangle(PanelBorderPen, rect, 6f);
    }

    /// <summary>Заголовок панели с ручкой перетаскивания: за неё панель двигается.</summary>
    private void PanelHeader(DrawingContext context, Rect rect, string title, PanelCursor cursor)
    {
        Text(context, title, cursor.X, cursor.Y, PanelHeaderBrush, 13, bold: true);
        var handleX = rect.Right - 20;
        for (var index = 0; index < 3; index++)
        {
            var y = rect.Y + 9 + (index * 3.5);
            context.DrawLine(PanelBorderPen, new Point(handleX, y), new Point(handleX + 9, y));
        }

        cursor.Advance(3);
    }

    private bool PanelLine(
        DrawingContext context,
        PanelCursor cursor,
        string text,
        IBrush brush,
        double size = PanelTextSize,
        bool bold = false)
    {
        if (!cursor.CanDraw(size))
        {
            return false;
        }

        Text(context, text, cursor.X, cursor.Y, brush, size, bold);
        cursor.Advance();
        return true;
    }

    private IBrush LevelBrush(WarningLevel level) => level switch
    {
        WarningLevel.Danger => DangerBrush,
        WarningLevel.Attention => WarningBrush,
        _ => TextBrush,
    };

    /// <summary>Дистанция с погрешностью измерения: «409 км ± 1,71 м»; без дальности — так и сказано.</summary>
    private static string RangeText(TrackSnapshot track) => track.RangeM is { } rangeM
        ? $"{Formatting.Distance(rangeM)}" +
          (track.RangeSigmaM is { } sigmaM ? $" ± {Formatting.Distance(sigmaM)}" : string.Empty)
        : "нет (пассивный канал)";

    /// <summary>Составляющая вектора в километрах: три значащие цифры без суффикса.</summary>
    private static string Kilometers(double meters) => Formatting.Sig(meters / 1_000);

    private void DrawStatusPanel(DrawingContext context)
    {
        var rect = PanelRect("status");
        FillPanel(context, rect);
        using (context.PushClip(rect))
        {
            var cursor = new PanelCursor(rect);
            PanelHeader(context, rect, $"Статус   раскладка «{CurrentLayoutPreset.Name}»", cursor);

            var calendar = _snapshot is null
                ? "—"
                : $"{CalendarAt(_snapshot.GameTimeSec)} " +
                  $"[{Formatting.CalendarSeconds(_world?.EpochUnixSeconds ?? 0, _snapshot.GameTimeSec)} с]";
            PanelLine(
                context,
                cursor,
                $"Время: {calendar}   t = {Formatting.Sig(_snapshot?.GameTimeSec ?? 0)} с",
                TextBrush);

            var multiplier = _time.Paused ? "пауза" : Formatting.Multiplier(_time.EffectiveMultiplier);
            var ceiling = _time.Ceiling is { } warp
                ? $"{Formatting.Multiplier(warp.Ceiling)} ({warp.ReasonText})"
                : "—";
            var requested = _time.Multiplier > _time.EffectiveMultiplier
                ? $"   запрошено {Formatting.Multiplier(_time.Multiplier)}"
                : string.Empty;
            PanelLine(context, cursor, $"Множитель: {multiplier}{requested}   потолок: {ceiling}", TextBrush);

            var minusRect = new Rect(cursor.X, cursor.Y, 28, 22);
            var plusRect = new Rect(cursor.X + 32, cursor.Y, 28, 22);
            var pauseRect = new Rect(cursor.X + 118, cursor.Y, 92, 22);
            var eventRect = new Rect(cursor.X + 216, cursor.Y, 100, 22);
            DrawButton(context, minusRect, "−", () => _time.Slower());
            DrawButton(context, plusRect, "+", () => _time.Faster());
            Text(
                context,
                Formatting.Multiplier(_time.EffectiveMultiplier),
                cursor.X + 65,
                cursor.Y + 4,
                AccentBrush,
                11,
                bold: true);
            DrawButton(context, pauseRect, _time.Paused ? "продолжить" : "пауза", () => _time.TogglePause());
            DrawButton(context, eventRect, "до события", () => _time.RunUntilEvent());
            cursor.Skip(26);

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
            // Панель показывает отображаемый горизонт (тикет 60): на замкнутой орбите это
            // период (ровно один виток линии), а не расчётный горизонт 1,05·P.
            var prediction = _shipPrediction is null
                ? (_predictionError ?? "нет")
                : $"{Formatting.Duration(DisplayedPredictionEndSec() - _shipPrediction.AnchorGameTimeSec)}" +
                  (_shipPrediction.IsTruncated ? ", обрезан" : string.Empty);
            PanelLine(context, cursor, $"Шаг: {step}   прогноз: {prediction}", TextBrush);

            if (_time.StopMessage is { } stop)
            {
                PanelLine(context, cursor, Truncate(stop, 120), WarningBrush);
            }

            // Последние предупреждения — по уровням: «опасность» и «внимание» видны в статусе,
            // «информация» живёт только в журнале и в статус не лезет.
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

    /// <summary>Панель гибели существует, только пока корабль погиб: живому она не нужна.</summary>
    private bool LossPanelVisible => OwnShip is { } ship && ship.State.Destroyed;

    /// <summary>
    /// Панель гибели корабля (тикет 67): рисуется только после гибели — имя корабля, тело
    /// и момент столкновения.
    /// </summary>
    private void DrawLossPanel(DrawingContext context)
    {
        if (!LossPanelVisible || OwnShip is not { } ship)
        {
            return;
        }

        var rect = PanelRect("loss");
        FillPanel(context, rect);
        using (context.PushClip(rect))
        {
            var cursor = new PanelCursor(rect);
            PanelHeader(context, rect, "Корабль потерян", cursor);

            PanelLine(context, cursor, $"Корабль {ship.ShipName} уничтожен", DangerBrush, bold: true);
            var bodyName = Bodies.FirstOrDefault(body =>
                    string.Equals(body.Id, ship.State.DestroyedByBodyId, StringComparison.Ordinal))?.Name
                ?? ship.State.DestroyedByBodyId
                ?? "?";
            PanelLine(context, cursor, $"Причина: столкновение с {InstrumentalCase(bodyName)}", TextBrush);
            PanelLine(context, cursor, $"Момент: {CalendarAt(_snapshot?.GameTimeSec ?? 0)}", MutedBrush);
        }
    }

    /// <summary>
    /// Творительный падеж имени тела карты: «столкновение с Землей, с Солнцем» (тикет 67).
    /// Таблица покрывает тела солнечной системы (content/systems/sol.json); для неизвестных
    /// имён имя возвращается как есть — лучше без падежа, чем с исковерканным именем.
    /// </summary>
    private static string InstrumentalCase(string name) => name switch
    {
        "Солнце" => "Солнцем",
        "Меркурий" => "Меркурием",
        "Венера" => "Венерой",
        "Земля" => "Землей",
        "Марс" => "Марсом",
        "Юпитер" => "Юпитером",
        "Сатурн" => "Сатурном",
        "Уран" => "Ураном",
        "Нептун" => "Нептуном",
        var endsWithA when endsWithA.EndsWith("а", StringComparison.Ordinal) => endsWithA[..^1] + "ой",
        var endsWithYa when endsWithYa.EndsWith("я", StringComparison.Ordinal) => endsWithYa[..^1] + "ей",
        _ => name,
    };

    private void DrawShipPanel(DrawingContext context)
    {
        var rect = PanelRect("ship");
        FillPanel(context, rect);
        using (context.PushClip(rect))
        {
            var cursor = new PanelCursor(rect);
            // ПРОТОТИП (тикет 97) — выбросить после решения: заголовок-полоска вместо шапки
            // с кнопкой «—» (итерация 6); Skip(18) — прежний отступ тела от заголовка.
            DrawExpandedStripHeader(context, rect, "Корабль", "ship");
            cursor.Skip(18);

            if (OwnShip is not { } ship)
            {
                PanelLine(context, cursor, "В сценарии нет своего корабля.", WarningBrush);
                PanelLine(context, cursor, "Карта и время работают.", MutedBrush);
                return;
            }

            var performance = ship.Performance;
            PanelLine(context, cursor, $"{ship.ShipName} ({ship.ShipId})", TextBrush, bold: true);
            PanelLine(
                context,
                cursor,
                $"Масса: {Formatting.Mass(performance.WetMassKg)} " +
                $"(сухая {Formatting.Mass(performance.DryMassKg)})",
                TextBrush);
            PanelLine(
                context,
                cursor,
                $"Топливо: {Formatting.Mass(performance.MainPropellantKg)} из " +
                $"{Formatting.Mass(performance.MainPropellantCapacityKg)} " +
                $"({Formatting.Share(performance.MainPropellantKg, performance.MainPropellantCapacityKg)})",
                TextBrush);
            PanelLine(
                context,
                cursor,
                $"Δv: {Formatting.Speed(performance.DeltaVWithJettisonMS)} со сбросом, " +
                $"{Formatting.Speed(performance.DeltaVWithoutJettisonMS)} без",
                TextBrush);
            PanelLine(
                context,
                cursor,
                $"Тяга: {Formatting.Thrust(performance.ThrustN)} макс., " +
                $"сейчас {Formatting.Thrust(performance.CurrentThrustN)}",
                TextBrush);
            // Ручной дроссель (тикет 48): текущая доля тяги и состояние маршевого двигателя.
            PanelLine(
                context,
                cursor,
                ship.State.Manual is { } manual
                    ? $"Дроссель: {manual.Throttle:P0} к цели {manual.ThrottleTarget:P0}, " +
                      $"двигатель {(manual.EngineOn ? "пущен" : "заглушен")}"
                    : "Дроссель: 0%, ручное управление неактивно",
                TextBrush);
            PanelLine(
                context,
                cursor,
                $"Ускорение: {Formatting.Acceleration(performance.FullThrustAccelerationMPerS2)} " +
                $"({Formatting.LoadFactor(performance.LoadFactor)}), " +
                $"сейчас {Formatting.Acceleration(performance.CurrentAccelerationMPerS2)}",
                TextBrush);
            PanelLine(
                context,
                cursor,
                $"Полная тяга: {Formatting.Duration(performance.FullThrustTimeSec)}, " +
                $"I = {Formatting.Number(performance.MomentOfInertiaKgM2 / 1e6)}·10⁶ кг·м²",
                TextBrush);
            PanelLine(
                context,
                cursor,
                $"RCS: {Formatting.Mass(performance.RcsPropellantKg)} из " +
                $"{Formatting.Mass(performance.RcsPropellantCapacityKg)} " +
                $"({Formatting.Share(performance.RcsPropellantKg, performance.RcsPropellantCapacityKg)}), " +
                $"переключатель: {(performance.RcsEnabled ? "вкл" : "выкл")}",
                TextBrush);
            PanelLine(
                context,
                cursor,
                $"Гиродин: момент {Formatting.Torque(performance.GyroTorqueNm)}, без расхода топлива",
                TextBrush);
            PanelLine(
                context,
                cursor,
                $"Разворот 180°: {Formatting.Mass(performance.RcsHalfTurnPropellantKg)}, " +
                $"хватит на {Formatting.Number(performance.RcsHalfTurnCount)}",
                TextBrush);
            PanelLine(
                context,
                cursor,
                $"Боекомплект: {ship.State.AmmoCount} ({Formatting.Mass(performance.AmmoMassKg)})   " +
                $"приманки: {performance.DecoyCount} ({Formatting.Mass(performance.DecoyMassKg)})",
                TextBrush);

            // Баки по порядку расхода: доля каждого видна до сброса, а Δv по бакам —
            // расчёт планировщика, он придёт с борткомпьютером (тикет 26).
            foreach (var tank in ship.Tanks)
            {
                if (tank.Jettisoned)
                {
                    continue;
                }

                PanelLine(
                    context,
                    cursor,
                    $"   {tank.Name}: {Formatting.Mass(tank.FillKg)} из {Formatting.Mass(tank.CapacityKg)} " +
                    $"({Formatting.Share(tank.FillKg, tank.CapacityKg)})" +
                    (tank.Jettisonable ? ", сбрасываемый" : string.Empty),
                    MutedBrush,
                    10);
            }

            // Пределы этапов 2–3: места в панели есть, ограничения ещё не действуют.
            PanelLine(context, cursor, "Пределы этапов 2–3 (не действуют):", MutedBrush, 10);
            var hullLimits = new List<string>();
            if (performance.HullStructuralGLimit is { } structural)
            {
                hullLimits.Add($"конструкция {Formatting.LoadFactor(structural)}");
            }

            if (performance.HullCrewGLimit is { } crew)
            {
                hullLimits.Add($"экипаж {Formatting.LoadFactor(crew)}");
            }

            PanelLine(
                context,
                cursor,
                hullLimits.Count > 0 ? string.Join(" · ", hullLimits) : "данных о перегрузке нет",
                MutedBrush,
                10);

            var engineLimits = new List<string>();
            if (performance.EngineMaxContinuousSec is { } continuous)
            {
                engineLimits.Add($"двигатель {Formatting.Duration(continuous)}");
            }

            if (performance.EngineLifeSec is { } life)
            {
                engineLimits.Add($"ресурс {Formatting.Duration(life)}");
            }

            if (performance.MaxTemperatureK is { } temperature)
            {
                engineLimits.Add($"тепло {Formatting.Sig(temperature)} K");
            }

            PanelLine(
                context,
                cursor,
                engineLimits.Count > 0 ? string.Join(" · ", engineLimits) : "данных о двигателе нет",
                MutedBrush,
                10);

            if (ship.State.Maneuver is { } maneuver)
            {
                var maneuverView = DescribeManeuver(ship);
                PanelLine(context, cursor, Truncate(maneuverView.Text, 90), maneuverView.Brush);
                PanelLine(
                    context,
                    cursor,
                    $"Остаток Δv маневра: {Formatting.Speed(maneuver.DeltaVRemainingMS)}",
                    MutedBrush,
                    10);
            }
        }
    }

    private void DrawNavigationPanel(DrawingContext context)
    {
        var rect = PanelRect("navigation");
        FillPanel(context, rect);
        using (context.PushClip(rect))
        {
            var cursor = new PanelCursor(rect);
            // ПРОТОТИП (тикет 97) — выбросить после решения: заголовок-полоска вместо шапки
            // с кнопкой «—» (итерация 6); Skip(18) — прежний отступ тела от заголовка.
            DrawExpandedStripHeader(context, rect, "Навигация", "navigation");
            cursor.Skip(18);

            if (OwnShip is not { } ship)
            {
                PanelLine(context, cursor, "Вектор состояния неизвестен: нет своего корабля.", WarningBrush);
                return;
            }

            var orbit = ship.Orbit;
            PanelLine(context, cursor, $"Орбита вокруг {orbit.BodyName}", TextBrush, bold: true);

            var shape = orbit.IsClosed
                ? $"a = {Formatting.Distance(orbit.SemiMajorAxisM)}, e = {Formatting.Number(orbit.Eccentricity)}"
                : $"незамкнутая, e = {Formatting.Number(orbit.Eccentricity)}";
            PanelLine(context, cursor, $"Элементы: {shape}", TextBrush);

            var apsides = orbit.ApoapsisRadiusM is { } apoapsis
                ? $"перицентр {Formatting.Distance(orbit.PeriapsisRadiusM)}, " +
                  $"апоцентр {Formatting.Distance(apoapsis)}"
                : $"перицентр {Formatting.Distance(orbit.PeriapsisRadiusM)}";
            PanelLine(context, cursor, apsides, TextBrush);
            PanelLine(
                context,
                cursor,
                $"Период: {Formatting.Duration(orbit.PeriodSec ?? double.NaN)}, " +
                $"фаза M = {Formatting.Angle(orbit.MeanAnomalyRad)}, " +
                $"долгота перицентра {Formatting.Angle(orbit.PeriapsisLongitudeRad)}",
                TextBrush);

            var relative = ship.RelativeState;
            var distanceM = relative.PositionM.Length;
            var speedMS = relative.VelocityMS.Length;
            var radialMS = distanceM > 0 ? relative.PositionM.Dot(relative.VelocityMS) / distanceM : 0;
            var tangentialMS = distanceM > 0 ? relative.PositionM.Cross(relative.VelocityMS) / distanceM : 0;
            PanelLine(
                context,
                cursor,
                $"Вектор состояния от {orbit.BodyName}: |r| = {Formatting.Distance(distanceM)}, " +
                $"|v| = {Formatting.Speed(speedMS)}",
                TextBrush);
            PanelLine(
                context,
                cursor,
                $"   r = ({Kilometers(relative.PositionM.X)}; {Kilometers(relative.PositionM.Y)}) км, " +
                $"v = ({Formatting.Sig(relative.VelocityMS.X)}; {Formatting.Sig(relative.VelocityMS.Y)}) м/с",
                MutedBrush,
                10);
            PanelLine(
                context,
                cursor,
                $"   радиальная {Formatting.Speed(radialMS)}, " +
                $"тангенциальная {Formatting.Speed(tangentialMS)}",
                TextBrush);

            if (!_showApproach)
            {
                PanelLine(context, cursor, "X — параметры сближения с целью", MutedBrush, 10);
                return;
            }

            DrawApproachBlock(context, cursor, ship);
        }
    }

    /// <summary>
    /// Параметры сближения по требованию: дистанция, скорость сближения и время до минимума.
    /// По треку это линейная оценка по измерению (будущий манёвр цели неизвестен), по телу карты —
    /// предрасчёт того же интегратора, что считает мир.
    /// </summary>
    private void DrawApproachBlock(DrawingContext context, PanelCursor cursor, ShipSnapshot ship)
    {
        if (TargetTrack() is { } track)
        {
            PanelLine(context, cursor, $"Сближение с треком {track.Id} ({track.KindName})", AccentBrush, bold: true);
            PanelLine(context, cursor, $"Дистанция: {RangeText(track)}", TextBrush);

            if (track.ClosingSpeedMS is { } closingMS)
            {
                PanelLine(context, cursor, $"Скорость: {Formatting.ClosingSpeed(closingMS)}", TextBrush);
            }
            else
            {
                PanelLine(context, cursor, "Радиальная скорость не измерена", MutedBrush);
            }

            if (track.TimeToClosestApproachSec is { } timeToGoSec)
            {
                PanelLine(
                    context,
                    cursor,
                    $"Время до минимума: {Formatting.Duration(timeToGoSec)} (оценка по треку)",
                    AccentBrush);
            }
            else if (track.RangeM is not null)
            {
                PanelLine(context, cursor, "Минимум: объект не сближается", TextBrush);
            }

            PanelLine(
                context,
                cursor,
                "Оценка линейна: будущий манёвр цели неизвестен",
                MutedBrush,
                10);
            return;
        }

        if (TargetBody() is not { } body)
        {
            PanelLine(context, cursor, "Цели нет: сближение считать не с чем.", MutedBrush);
            return;
        }

        var delta = body.PositionM - ship.State.Motion.PositionM;
        var relativeVelocity = body.VelocityMS - ship.State.Motion.VelocityMS;
        var distance = delta.Length;
        var radialVelocity = distance > 0 ? delta.Dot(relativeVelocity) / distance : 0;
        PanelLine(context, cursor, $"Сближение с телом {body.Name}", AccentBrush, bold: true);
        PanelLine(context, cursor, $"Дистанция: {Formatting.Distance(distance)}", TextBrush);
        PanelLine(context, cursor, $"Скорость: {Formatting.ClosingSpeed(-radialVelocity)}", TextBrush);

        var approach = _shipPrediction?.Events.FirstOrDefault(item =>
            string.Equals(item.BodyId, body.Id, StringComparison.Ordinal));
        if (approach is { } closest)
        {
            var until = closest.GameTimeSec - (_snapshot?.GameTimeSec ?? closest.GameTimeSec);
            PanelLine(
                context,
                cursor,
                $"Минимум: {Formatting.Distance(closest.DistanceM)} через {Formatting.Duration(until)} " +
                $"({CalendarAt(closest.GameTimeSec)})",
                AccentBrush);
        }
        else
        {
            PanelLine(context, cursor, "Минимум: предрасчёт не нашёл сближения в горизонте", MutedBrush);
        }
    }

    private void DrawTargetPanel(DrawingContext context)
    {
        var rect = PanelRect("target");
        FillPanel(context, rect);
        using (context.PushClip(rect))
        {
            var cursor = new PanelCursor(rect);
            // ПРОТОТИП (тикет 97) — выбросить после решения: заголовок-полоска вместо шапки
            // с кнопкой «—» (итерация 6); Skip(18) — прежний отступ тела от заголовка.
            DrawExpandedStripHeader(context, rect, "Цель", "target");
            cursor.Skip(18);

            if (TargetTrack() is not { } track)
            {
                PanelLine(context, cursor, "Контактов в картине нет.", MutedBrush);
                if (TargetBody() is { } body)
                {
                    PanelLine(context, cursor, $"Цель — тело: {body.Name}", TextBrush);
                }

                PanelLine(context, cursor, "Клик по треку или телу ставит цель.", MutedBrush, 10);
                return;
            }

            PanelLine(
                context,
                cursor,
                $"Трек {track.Id}: {track.KindName}, уверенность {Formatting.Number(track.Confidence)}",
                TargetBrush,
                bold: true);

            var source = track.SourceTypeName is { } sourceType
                ? $"{track.SourceName} ({sourceType})"
                : track.SourceName;
            PanelLine(context, cursor, $"Источник: {source}, статус {track.StatusName}", TextBrush);

            var state = track.StateName.Length > 0 ? track.StateName : "не распознано";
            PanelLine(context, cursor, $"Ступень: {track.ClassName}, состояние: {state}", TextBrush);

            PanelLine(
                context,
                cursor,
                $"Пеленг: {Formatting.AngleWithSigma(track.BearingRad, track.BearingSigmaRad)}",
                TextBrush);

            PanelLine(context, cursor, $"Дальность: {RangeText(track)}", TextBrush);

            if (track.RadialVelocityMS is { } radialVelocity)
            {
                PanelLine(
                    context,
                    cursor,
                    $"Радиальная скорость: {Formatting.Speed(radialVelocity)} " +
                    $"({Formatting.ClosingSpeed(-radialVelocity)})",
                    TextBrush);
            }
            else
            {
                PanelLine(context, cursor, "Радиальная скорость: нет", TextBrush);
            }

            PanelLine(
                context,
                cursor,
                $"Возраст: {Formatting.Duration(track.AgeSec)}, " +
                $"задержка света {Formatting.Duration(track.LightDelaySec)}",
                TextBrush);

            if (track.Ellipse is { } ellipse)
            {
                PanelLine(
                    context,
                    cursor,
                    $"Эллипс: {Formatting.Distance(ellipse.SemiMajorM)} × " +
                    $"{Formatting.Distance(ellipse.SemiMinorM)}, {Formatting.Angle(ellipse.AngleRad)}",
                    TextBrush);
            }
            else
            {
                PanelLine(context, cursor, "Эллипс: не определён без дальности", MutedBrush);
            }
        }
    }

    private void DrawEventsPanel(DrawingContext context)
    {
        var rect = PanelRect("events");
        FillPanel(context, rect);
        using (context.PushClip(rect))
        {
            var cursor = new PanelCursor(rect, lineHeight: 13);
            // ПРОТОТИП (тикет 97) — выбросить после решения: заголовок-полоска вместо шапки
            // с кнопкой «—» (итерация 6); Skip(16) — прежний отступ тела (13 + 3).
            DrawExpandedStripHeader(context, rect, "События", "events");
            cursor.Skip(16);

            // Предсказанное — из предрасчёта, прошедшее — из журнала. Уровень записи виден меткой.
            var approachBodyName = _shipPrediction?.Events.FirstOrDefault()?.BodyName
                                   ?? TargetBody()?.Name;
            if (_shipPrediction is { } prediction)
            {
                var horizon = CalendarAt(prediction.ComputedUntilGameTimeSec);
                PanelLine(
                    context,
                    cursor,
                    $"Предсказано до {horizon}" +
                    (approachBodyName is null ? string.Empty : $" (сближение с {approachBodyName})") +
                    (prediction.IsTruncated ? ", прогноз обрезан" : string.Empty),
                    prediction.IsTruncated ? WarningBrush : MutedBrush,
                    10);
                if (prediction.Events.Count == 0)
                {
                    PanelLine(context, cursor, "  событий сближения нет", MutedBrush, 10);
                }
                else
                {
                    foreach (var predicted in prediction.Events)
                    {
                        var until = predicted.GameTimeSec - (_snapshot?.GameTimeSec ?? predicted.GameTimeSec);
                        var text =
                            $"  → {CalendarAt(predicted.GameTimeSec)} " +
                            $"минимум {Formatting.Distance(predicted.DistanceM)} с {predicted.BodyName} " +
                            $"через {Formatting.Duration(until)}";
                        if (!PanelLine(context, cursor, Truncate(text, 130), AccentBrush, 10))
                        {
                            return;
                        }
                    }
                }
            }
            else if (_predictionError is { } error)
            {
                PanelLine(context, cursor, Truncate($"Прогноз недоступен: {error}", 120), WarningBrush, 10);
            }

            PanelLine(context, cursor, "Прошедшее:", MutedBrush, 10);
            var available = Math.Max(0, (int)((rect.Bottom - cursor.Y - 4) / cursor.LineHeight));
            var entries = _journal.Count <= available
                ? _journal
                : _journal.GetRange(_journal.Count - available, available);
            foreach (var entry in entries)
            {
                var line =
                    $"{WarningRules.LevelMark(entry.Severity)} {CalendarAt(entry.GameTimeSec)} " +
                    $"{entry.Kind}: {entry.Message}";
                if (!PanelLine(context, cursor, Truncate(line, 130), LevelBrush(entry.Severity), 10))
                {
                    return;
                }
            }
        }
    }

    private void DrawManeuverPanel(DrawingContext context)
    {
        var rect = PanelRect("maneuver");
        FillPanel(context, rect);

        using (context.PushClip(rect))
        {
            var cursor = new PanelCursor(rect, lineHeight: 17);
            // ПРОТОТИП (тикет 97) — выбросить после решения: заголовок-полоска вместо шапки
            // с кнопкой «—» (итерация 6); Skip(20) — прежний отступ тела (17 + 3).
            DrawExpandedStripHeader(context, rect, "Прожиг", "maneuver");
            cursor.Skip(20);

            if (OwnShip is not { } ship)
            {
                PanelLine(context, cursor, "В сценарии нет своего корабля.", WarningBrush);
                PanelLine(context, cursor, "Карта и время работают; прожиг недоступен.", MutedBrush);
                return;
            }

            // Орбиту показывает панель «Навигация»; здесь только то, что нужно для прожига.
            var maneuver = DescribeManeuver(ship);
            PanelLine(context, cursor, Truncate(maneuver.Text, 90), maneuver.Brush);
            cursor.Skip(6);

            Text(context, "Δv:", cursor.X, cursor.Y + 4, TextBrush, 12);
            var minusRect = new Rect(cursor.X + 34, cursor.Y, 34, 26);
            var plusRect = new Rect(cursor.X + 74, cursor.Y, 34, 26);
            DrawButton(context, minusRect, "−", () => AdjustBurn(-1));
            DrawButton(context, plusRect, "+", () => AdjustBurn(1));
            Text(
                context,
                $"{Formatting.Sig(_burnDeltaVMS)} м/с",
                cursor.X + 118,
                cursor.Y + 4,
                AccentBrush,
                13,
                bold: true);
            cursor.Skip(34);

            var presetRect = new Rect(cursor.X, cursor.Y, 170, 26);
            DrawButton(
                context,
                presetRect,
                _burnRetrograde ? "против движения" : "по движению",
                ToggleBurnPreset);
            cursor.Skip(34);

            var burnRect = new Rect(cursor.X, cursor.Y, Math.Min(190, rect.Width - 24), 32);
            var enabled = _snapshot?.Ended != true;
            DrawButton(context, burnRect, "ПРОЖИГ", ExecuteBurn, enabled);
            cursor.Skip(40);

            PanelLine(context, cursor, "Enter — прожиг, ↑/↓ — Δv, B — направление.", MutedBrush, 10);
            if (!enabled)
            {
                PanelLine(context, cursor, "Бой окончен: приказ будет отклонён.", WarningBrush, 10);
            }
        }
    }

    private static ManeuverView DescribeManeuver(ShipSnapshot ship)
    {
        if (ship.State.Maneuver is not { } maneuver)
        {
            return new ManeuverView("Маневр: нет", TextBrush);
        }

        return maneuver.Phase switch
        {
            ManeuverPhase.Waiting => new("Маневр: ожидание разворота корпуса", TextBrush),
            ManeuverPhase.Turning => new("Маневр: автопилот разворачивает корпус", AccentBrush),
            ManeuverPhase.Holding => new("Маневр: корпус довёрнут, ожидание прожига", TextBrush),
            ManeuverPhase.Burning => new(
                $"Маневр: прожиг, остаток {Formatting.Speed(maneuver.DeltaVRemainingMS)}",
                WarningBrush),
            ManeuverPhase.Completed => new(
                $"Маневр: завершён, остаток {Formatting.Speed(maneuver.DeltaVRemainingMS)}",
                TextBrush),
            _ => new("Маневр: неизвестно", MutedBrush),
        };
    }

    /// <summary>
    /// Курсор панели: следующая строка и проверка, что она ещё влезает в прямоугольник.
    /// Панель не прокручивается, поэтому лишние строки отбрасываются, а не рисуются поверх соседей.
    /// </summary>
    private sealed class PanelCursor
    {
        public PanelCursor(Rect rect, double lineHeight = PanelLineHeight)
        {
            Box = rect;
            X = rect.X + 12;
            Y = rect.Y + 8;
            LineHeight = lineHeight;
        }

        public Rect Box { get; }

        public double X { get; }

        public double Y { get; private set; }

        public double LineHeight { get; }

        public bool CanDraw(double size) => Y + size + 3 <= Box.Bottom;

        public void Advance(double step = 0) => Y += LineHeight + step;

        public void Skip(double pixels) => Y += pixels;
    }
}
