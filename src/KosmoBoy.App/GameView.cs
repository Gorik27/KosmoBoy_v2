using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using KosmoBoy.Content;
using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Карта и панель статуса — весь милестоун 3. Рисуется векторами через <see cref="DrawingContext"/>:
/// так символы остаются постоянного экранного размера, а масштаб карты не влияет на читаемость.
///
/// Камера живёт в мировых координатах и переводит их в пиксели только при отрисовке.
/// Три уровня вида меняют точку отсчёта и ориентацию, но не двигают камеру: переход сохраняет
/// экранное положение и масштаб фокуса. Смена доминирующего тела даёт подсказку, а не рывок камеры.
/// </summary>
internal sealed class GameView : Control
{
    private static readonly IBrush BackgroundBrush = Solid("#05080e");
    private static readonly IBrush PanelBrush = Solid("#d0121c2e");
    private static readonly IBrush PanelHeaderBrush = Solid("#e8eef8");
    private static readonly IBrush TextBrush = Solid("#d7e0ef");
    private static readonly IBrush MutedBrush = Solid("#8fa1bb");
    private static readonly IBrush AccentBrush = Solid("#78dce8");
    private static readonly IBrush ShipBrush = Solid("#ffd166");
    private static readonly IBrush TargetBrush = Solid("#ff7b8a");
    private static readonly IBrush BodyBrush = Solid("#9fb8d8");
    private static readonly IBrush StarBrush = Solid("#ffe9a8");
    private static readonly IBrush VelocityBrush = Solid("#7ee787");
    private static readonly IBrush WarningBrush = Solid("#ffb86b");
    private static readonly IBrush DangerBrush = Solid("#ff5d6c");
    private static readonly IBrush ButtonBrush = Solid("#29405c");
    private static readonly IBrush ButtonHoverBrush = Solid("#355574");
    private static readonly IBrush DisabledBrush = Solid("#1a2432");
    private static readonly IBrush GridBrush = Solid("#152134");
    private static readonly IBrush OverlayBrush = Solid("#e605080e");
    private static readonly IBrush TruthBrush = Solid("#7d8ba0");

    private static readonly IPen PanelBorderPen = new Pen(Solid("#3c5574"), 1);
    private static readonly IPen BodyPen = new Pen(Solid("#6f8db3"), 1);
    private static readonly IPen StarPen = new Pen(Solid("#c9a54b"), 1);
    private static readonly IPen PredictionPen = new Pen(Solid("#4f9bd9"), 1.5);
    private static readonly IPen StalePredictionPen = new Pen(Solid("#4a5668"), 1.2);
    private static readonly IPen ShipPen = new Pen(Solid("#ffd166"), 1.2);
    private static readonly IPen TargetPen = new Pen(Solid("#ff7b8a"), 1.6);
    private static readonly IPen VelocityPen = new Pen(Solid("#7ee787"), 1.2);
    private static readonly IPen GridPen = new Pen(Solid("#152134"), 1);
    private static readonly IPen ScalePen = new Pen(Solid("#b5c7dd"), 1.4);
    private static readonly IPen ArrowPen = new Pen(Solid("#b5c7dd"), 1.2);
    private static readonly IPen ButtonBorderPen = new Pen(Solid("#54749a"), 1);
    private static readonly IPen WarningPen = new Pen(Solid("#ffb86b"), 1.2);
    private static readonly IPen DangerPen = new Pen(Solid("#ff5d6c"), 1.4);
    private static readonly IPen TruthPen = new Pen(Solid("#7d8ba0"), 1.2, DashStyle.Dash);

    private static readonly Typeface RegularTypeface = new("Segoe UI", FontStyle.Normal, FontWeight.Normal);
    private static readonly Typeface BoldTypeface = new("Segoe UI", FontStyle.Normal, FontWeight.SemiBold);
    private static readonly CultureInfo TextCulture = CultureInfo.InvariantCulture;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly TimeController _time = new();
    private readonly MapCamera _camera = new();
    private readonly Keymap _keys;
    private readonly LayoutSettings _layouts;
    private readonly List<JournalEntry> _journal = [];
    private readonly List<UiHitArea> _hitAreas = [];
    private readonly List<PointerHit> _pointerHits = [];
    private readonly List<string> _settingsWarnings = [];
    private readonly string? _scenarioPath;
    private readonly IReadOnlyList<string> _startupArgs;
    private readonly bool _ironman;

    private DispatcherTimer? _timer;
    private double _lastRealTimeSec;
    private double _predictionRefreshAt;
    private bool _predictionDirty = true;
    private double _bannerUntil;
    private double _levelTransitionStartedAt = double.NegativeInfinity;
    private double _dominantHintUntil;
    private double _orientationHintUntil;
    private string? _banner;
    private string? _dominantHint;
    private string? _orientationHint;
    private string? _startupError;
    private string? _predictionError;

    private Simulation? _simulation;
    private WorldDefinition? _world;
    private SideId _playerSide;
    private WorldSnapshot? _snapshot;
    private Observation? _observation;
    private ShipPrediction? _shipPrediction;
    private DominantBodyInfo? _dominantBody;
    private Vec2? _anchorPositionM;
    private ViewLevel _level = ViewLevel.Ship;
    private MapOrientation _orientation = MapOrientation.Inertial;
    private string? _targetBodyId;
    private int _layoutIndex;
    private bool _showGrid;
    private bool _showHelp;
    private bool _showTruth;
    private double _burnDeltaVMS = 100;
    private bool _burnRetrograde;
    private bool _dragging;
    private bool _rotating;
    private Point _lastPointerPoint;

    public GameView(string[] args)
    {
        ClipToBounds = true;
        Focusable = true;
        _keys = Keymap.Load(AppPaths.FindUiFile("keybindings.json"));
        _layouts = LayoutSettings.Load(AppPaths.FindUiFile("layouts.json"));
        _settingsWarnings.AddRange(_keys.Warnings);
        _settingsWarnings.AddRange(_layouts.Warnings);

        _startupArgs = [.. args];
        _ironman = args.Contains("--ironman", StringComparer.Ordinal);
        _scenarioPath = AppPaths.FindScenario(args);
        LoadWorld();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        _camera.Viewport = new Rect(0, 0, Bounds.Width, Bounds.Height);
        context.FillRectangle(BackgroundBrush, _camera.Viewport);

        _hitAreas.Clear();
        _pointerHits.Clear();

        if (_startupError is not null)
        {
            DrawStartupError(context);
            return;
        }

        if (_simulation is null || _snapshot is null)
        {
            return;
        }

        using (context.PushClip(_camera.Viewport))
        {
            if (_showGrid)
            {
                DrawGrid(context);
            }

            DrawPrediction(context);
            DrawBodies(context);
            DrawOwnShip(context);
            if (_showTruth)
            {
                DrawTruthLayer(context);
            }

            DrawOffscreenPointers(context);
            DrawScaleBar(context);
            DrawLevelTransition(context);
            DrawPanels(context);
            DrawBanner(context);
        }

        if (_showHelp)
        {
            DrawHelp(context);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Focus();
        _lastRealTimeSec = _clock.Elapsed.TotalSeconds;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick());
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer?.Stop();
        _timer = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetPosition(this);
        var properties = e.GetCurrentPoint(this).Properties;

        if (_showHelp)
        {
            _showHelp = false;
            e.Handled = true;
            return;
        }

        foreach (var hit in _hitAreas.AsEnumerable().Reverse())
        {
            if (hit.Rect.Contains(point))
            {
                hit.Action();
                e.Handled = true;
                InvalidateVisual();
                return;
            }
        }

        if (IsOverPanel(point))
        {
            e.Handled = true;
            return;
        }

        foreach (var pointerHit in _pointerHits.AsEnumerable().Reverse())
        {
            if (pointerHit.Rect.Contains(point))
            {
                if (e.ClickCount >= 2)
                {
                    _camera.CenterM = pointerHit.World;
                    CaptureLevelAnchor();
                }

                e.Handled = true;
                InvalidateVisual();
                return;
            }
        }

        if (properties.IsMiddleButtonPressed
            || (properties.IsLeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Shift)))
        {
            _dragging = true;
            _rotating = e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _level != ViewLevel.Ship;
            _lastPointerPoint = point;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (properties.IsLeftButtonPressed)
        {
            SelectObjectAt(point);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging)
        {
            return;
        }

        var point = e.GetPosition(this);
        var delta = point - _lastPointerPoint;
        _lastPointerPoint = point;

        if (_rotating)
        {
            _camera.RotateBy(delta.X * 0.006);
            _orientation = MapOrientation.Inertial;
            _orientationHint = "Свободное вращение карты.";
            _orientationHintUntil = RealTimeSec + 2.5;
        }
        else
        {
            _camera.PanBy(delta);
        }

        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragging)
        {
            _dragging = false;
            _rotating = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var point = e.GetPosition(this);
        if (IsOverPanel(point) || _showHelp)
        {
            return;
        }

        var factor = Math.Pow(1.25, e.Delta.Y);
        _camera.ZoomAt(point, factor);
        _predictionDirty = true;
        _predictionRefreshAt = 0;
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (HandleKey(e.Key))
        {
            e.Handled = true;
            InvalidateVisual();
        }
    }

    private void LoadWorld()
    {
        if (_scenarioPath is null)
        {
            var defaultPath = Path.Combine(AppPaths.BaseDirectory, "scenarios", AppPaths.DefaultScenario + ".json");
            _startupError =
                $"Не найден сценарий запуска. Ожидался scenarios/{AppPaths.DefaultScenario}.json рядом с программой " +
                "или content/scenarios/ в дереве исходников. " +
                $"База: {AppPaths.BaseDirectory}; есть файл: {File.Exists(defaultPath)}; " +
                $"текущая папка: {Environment.CurrentDirectory}; аргументы: {string.Join(" | ", _startupArgs)}.";
            return;
        }

        try
        {
            _world = ContentFiles.LoadScenario(_scenarioPath);
            _simulation = Simulation.Create(_world, seed: 1);
            var sides = _world.Sides;
            var player = sides.FirstOrDefault(side => side.ShipId is not null) ?? sides[0];
            _playerSide = new SideId(player.Id);

            _simulation.DrainEvents();
            RefreshState(forcePrediction: true);
            SelectDefaultTarget();
            CenterOnLevelFocus();
            _camera.SetMetersPerPixel(20_000);
            _dominantBody = _simulation.DominantBodyAt(_camera.CenterM);
            CaptureLevelAnchor();
            DrainEvents();
        }
        catch (Exception exception) when (exception is ContentFormatException or IOException or UnauthorizedAccessException)
        {
            _startupError = $"Не удалось загрузить сценарий «{_scenarioPath}»: {exception.Message}";
        }
    }

    private void Tick()
    {
        var now = RealTimeSec;
        var delta = Math.Clamp(now - _lastRealTimeSec, 0, 0.25);
        _lastRealTimeSec = now;

        if (_simulation is null || _snapshot is null)
        {
            return;
        }

        _time.Ceiling = _simulation.WarpStatus(_playerSide);

        if (_time.TargetGameTimeSec(_simulation.GameTimeSec, delta) is { } target)
        {
            var result = _simulation.AdvanceTo(target);
            DrainEvents();
            if (result.Reason != AdvanceStop.ReachedTarget)
            {
                _time.Stopped(result.Reason);
                _banner = _time.StopMessage;
                _bannerUntil = now + 8;
            }

            RefreshState(forcePrediction: false);
        }

        UpdateDominantBody(now);
        FollowLevelAnchor();
        UpdateOrientation();
        if (_predictionDirty && now >= _predictionRefreshAt)
        {
            UpdateShipPrediction(now);
        }

        InvalidateVisual();
    }

    private void RefreshState(bool forcePrediction)
    {
        if (_simulation is null)
        {
            return;
        }

        var snapshot = _simulation.Snapshot();
        var changed = _snapshot is null || !string.Equals(_snapshot.StateHash, snapshot.StateHash, StringComparison.Ordinal);
        _snapshot = snapshot;
        _observation = _simulation.Observe(_playerSide);

        if (changed || forcePrediction)
        {
            _predictionDirty = true;
            if (forcePrediction)
            {
                UpdateShipPrediction(RealTimeSec);
            }
        }
    }

    private void UpdateShipPrediction(double now)
    {
        if (_simulation is null || _observation?.OwnShip is not { } ship)
        {
            _shipPrediction = null;
            _predictionDirty = false;
            return;
        }

        var horizonSec = ship.Orbit.PeriodSec is { } periodSec
            ? Math.Clamp(periodSec * 1.05, 60, 30 * 86_400)
            : 30 * 86_400;

        // Горизонт — минимум из замыкания орбиты и выхода за край экрана с запасом
        // в один экран. Технический предел шагов проверяет уже сам PredictShip.
        var speedMS = RelativeVelocity(ship).Length;
        if (speedMS > 1e-6)
        {
            var viewportWidth = Bounds.Width > 0 ? Bounds.Width : 1280;
            var viewportHeight = Bounds.Height > 0 ? Bounds.Height : 720;
            var screenSpanM = Math.Max(viewportWidth, viewportHeight) * _camera.MetersPerPixel;
            horizonSec = Math.Min(horizonSec, Math.Max(60, (screenSpanM * 2) / speedMS));
        }

        try
        {
            _shipPrediction = _simulation.PredictShip(_playerSide, horizonSec);
            _predictionError = null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            _shipPrediction = null;
            _predictionError = exception.Message;
        }

        _predictionDirty = false;
        _predictionRefreshAt = now + 0.3;
    }

    private void UpdateDominantBody(double now)
    {
        if (_simulation is null)
        {
            return;
        }

        var dominant = _simulation.DominantBodyAt(_camera.CenterM);
        if (_dominantBody is { } previous
            && !string.Equals(previous.Id, dominant.Id, StringComparison.Ordinal))
        {
            _dominantHint = $"Доминирующее тело сменилось: {previous.Name} → {dominant.Name}. Камера не двигается.";
            _dominantHintUntil = now + 7;

            // Планетный уровень следует за доминирующим телом, но сама смена тела камеру
            // не двигает: новый якорь фиксируется там, где камера стоит сейчас.
            if (_level == ViewLevel.Planet)
            {
                _anchorPositionM = dominant.PositionM;
            }
        }

        _dominantBody = dominant;
    }

    /// <summary>
    /// Уровень вида — это система отсчёта, а не подпись: камера следует за своим якорем
    /// (кораблём, доминирующим телом или звездой), сохраняя ручную панораму как смещение.
    /// </summary>
    private void FollowLevelAnchor()
    {
        if (LevelFocusPoint() is not { } focus)
        {
            _anchorPositionM = null;
            return;
        }

        if (_anchorPositionM is { } previous)
        {
            var delta = focus - previous;
            if (delta.LengthSquared > 0)
            {
                _camera.CenterM += delta;
            }
        }

        _anchorPositionM = focus;
    }

    private void CaptureLevelAnchor() => _anchorPositionM = LevelFocusPoint();

    private void UpdateOrientation()
    {
        if (_level != ViewLevel.Ship || _orientation == MapOrientation.Inertial || _observation?.OwnShip is not { } ship)
        {
            return;
        }

        var angleRad = _orientation == MapOrientation.FacingUp
            ? ship.State.AngleRad
            : RelativeVelocityDirection(ship);

        if (double.IsNaN(angleRad))
        {
            return;
        }

        // «Вверх» на экране — это поворот мира на π/2 минус направление вектора:
        // после поворота вектор смотрит в +Y мира, а экранная ось Y направлена вниз.
        _camera.RotationRad = Math.IEEERemainder((Math.PI / 2) - angleRad, 2 * Math.PI);
    }

    private double RelativeVelocityDirection(ShipSnapshot ship)
    {
        var velocity = RelativeVelocity(ship);
        return velocity.LengthSquared > 0 ? Math.Atan2(velocity.Y, velocity.X) : double.NaN;
    }

    private void DrainEvents()
    {
        if (_simulation is null)
        {
            return;
        }

        foreach (var simEvent in _simulation.DrainEvents())
        {
            var severity = simEvent.Kind switch
            {
                SimEventKind.OrderRejected or SimEventKind.ResourceExhausted => JournalSeverity.Danger,
                SimEventKind.BurnCutoffError or SimEventKind.AutopilotLate => JournalSeverity.Warning,
                _ => JournalSeverity.Information,
            };

            _journal.Add(new JournalEntry(
                simEvent.GameTimeSec,
                simEvent.KindName,
                simEvent.Message ?? string.Empty,
                severity));

            if (_journal.Count > 200)
            {
                _journal.RemoveRange(0, _journal.Count - 200);
            }

            if (severity > JournalSeverity.Information)
            {
                _banner = simEvent.Message;
                _bannerUntil = RealTimeSec + 6;
            }
        }
    }

    private void SelectDefaultTarget()
    {
        if (_snapshot is null || _observation?.OwnShip is not { } ship)
        {
            _targetBodyId = _snapshot?.Bodies.FirstOrDefault()?.Id;
            return;
        }

        var position = ship.State.Motion.PositionM;
        var target = _snapshot.Bodies
            .Where(body => !body.IsStar)
            .OrderBy(body => body.PositionM.DistanceTo(position))
            .FirstOrDefault()
            ?? _snapshot.Bodies.FirstOrDefault();
        _targetBodyId = target?.Id;
    }

    private void SelectObjectAt(Point point)
    {
        if (_snapshot is null)
        {
            return;
        }

        BodySnapshot? bestBody = null;
        var bestDistance = 18.0;
        foreach (var body in _snapshot.Bodies)
        {
            var bodyPoint = _camera.WorldToScreen(body.PositionM);
            var distance = Vector.Distance(point, bodyPoint);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestBody = body;
            }
        }

        if (bestBody is not null)
        {
            _targetBodyId = bestBody.Id;
            _banner = $"Цель: {bestBody.Name}.";
            _bannerUntil = RealTimeSec + 3;
        }
    }

    private void SetLevel(ViewLevel level)
    {
        if (_level == level)
        {
            return;
        }

        _level = level;
        _orientation = MapOrientation.Inertial;
        if (level == ViewLevel.Ship)
        {
            // В корабельном уровне свободного вращения нет: его режимы — инерциальный,
            // по вектору скорости и по носу. Сброс к инерциальному виду обнуляет поворот.
            _camera.RotationRad = 0;
        }

        _levelTransitionStartedAt = RealTimeSec;
        CaptureLevelAnchor();
        _orientationHint = $"Уровень вида: {level.Russian()}. Экранное положение и масштаб сохранены.";
        _orientationHintUntil = RealTimeSec + 3;
    }

    private void CenterOnLevelFocus()
    {
        if (_snapshot is null)
        {
            return;
        }

        var point = LevelFocusPoint();
        if (point is { } world)
        {
            _camera.CenterM = world;
            CaptureLevelAnchor();
        }
    }

    private Vec2? LevelFocusPoint()
    {
        if (_snapshot is null)
        {
            return null;
        }

        return _level switch
        {
            ViewLevel.Ship => _observation?.OwnShip?.State.Motion.PositionM,
            ViewLevel.Planet => _dominantBody?.PositionM,
            ViewLevel.Heliocentric => _snapshot.Bodies.FirstOrDefault(body => body.IsStar)?.PositionM ?? Vec2.Zero,
            _ => null,
        };
    }

    private void FitSystem()
    {
        if (_snapshot is null)
        {
            return;
        }

        var star = _snapshot.Bodies.FirstOrDefault(body => body.IsStar);
        var center = star?.PositionM ?? Vec2.Zero;
        var radius = _snapshot.Bodies
            .Where(body => !body.IsStar)
            .Select(body => body.PositionM.DistanceTo(center))
            .DefaultIfEmpty(1e9)
            .Max();

        _level = ViewLevel.Heliocentric;
        _orientation = MapOrientation.Inertial;
        _camera.RotationRad = 0;
        _camera.CenterM = center;
        _camera.SetMetersPerPixel((radius * 2.4) / Math.Max(1, Math.Min(Bounds.Width, Bounds.Height)));
        _levelTransitionStartedAt = RealTimeSec;
        CaptureLevelAnchor();
        _predictionDirty = true;
        _predictionRefreshAt = 0;
        _banner = "Показана вся система.";
        _bannerUntil = RealTimeSec + 3;
    }

    private void CenterOnOwnShip()
    {
        if (_observation?.OwnShip is { } ship)
        {
            _camera.CenterM = ship.State.Motion.PositionM;
        }
    }

    private void CenterOnTarget()
    {
        if (TargetBody() is { } body)
        {
            _camera.CenterM = body.PositionM;
        }
    }

    private BodySnapshot? TargetBody() => _snapshot?.Bodies.FirstOrDefault(body =>
        string.Equals(body.Id, _targetBodyId, StringComparison.Ordinal));

    private void CycleOrientation()
    {
        if (_level != ViewLevel.Ship)
        {
            _orientation = MapOrientation.Inertial;
            _camera.RotationRad = 0;
            _banner = "В этом уровне карта свободно вращается; сброс — инерциальный вид.";
            _bannerUntil = RealTimeSec + 3;
            return;
        }

        _orientation = _orientation switch
        {
            MapOrientation.Inertial => MapOrientation.ProgradeUp,
            MapOrientation.ProgradeUp => MapOrientation.FacingUp,
            _ => MapOrientation.Inertial,
        };

        if (_orientation == MapOrientation.Inertial)
        {
            _camera.RotationRad = 0;
        }

        _orientationHint = $"Ориентация карты: {_orientation.Russian()}.";
        _orientationHintUntil = RealTimeSec + 3;
    }

    private void SetInertialOrientation()
    {
        _orientation = MapOrientation.Inertial;
        _camera.RotationRad = 0;
        _orientationHint = "Карта сброшена в инерциальный вид.";
        _orientationHintUntil = RealTimeSec + 3;
    }

    private void ApplyLayout(int index)
    {
        if (_layouts.Presets.Count == 0)
        {
            return;
        }

        _layoutIndex = ((index % _layouts.Presets.Count) + _layouts.Presets.Count) % _layouts.Presets.Count;
        var preset = _layouts.Presets[_layoutIndex];
        _banner = $"Раскладка: «{preset.Name}».";
        _bannerUntil = RealTimeSec + 3;
    }

    private void ExecuteBurn()
    {
        if (_simulation is null || _snapshot is null)
        {
            return;
        }

        if (_snapshot.Ended)
        {
            _banner = "Бой окончен: приказ не принят.";
            _bannerUntil = RealTimeSec + 5;
            return;
        }

        if (_observation?.OwnShip is not { } ship)
        {
            _banner = "В сценарии нет своего корабля: прожиг некому отдать.";
            _bannerUntil = RealTimeSec + 5;
            return;
        }

        var arguments = new JsonObject
        {
            ["delta_v_m_s"] = _burnDeltaVMS,
            ["preset"] = _burnRetrograde ? "retrograde" : "prograde",
        };

        _simulation.Submit(new Order
        {
            Kind = OrderKind.Burn,
            Side = _playerSide,
            AtGameTimeSec = _snapshot.GameTimeSec,
            Arguments = arguments,
        });

        DrainEvents();
        RefreshState(forcePrediction: true);
        _banner =
            $"Прожиг {Formatting.Sig(_burnDeltaVMS)} м/с " +
            $"{(_burnRetrograde ? "против движения" : "по движению")} отдан из интерфейса.";
        _bannerUntil = RealTimeSec + 5;
    }

    private void AdjustBurn(double direction)
    {
        var step = _burnDeltaVMS switch
        {
            < 100 => 10,
            < 1_000 => 50,
            < 10_000 => 100,
            _ => 1_000,
        };

        _burnDeltaVMS = Math.Clamp(_burnDeltaVMS + (direction * step), 1, 20_000);
    }

    private void ToggleBurnPreset()
    {
        _burnRetrograde = !_burnRetrograde;
        _banner = $"Направление прожига: {(_burnRetrograde ? "против движения" : "по движению")}.";
        _bannerUntil = RealTimeSec + 3;
    }

    private bool HandleKey(Key key)
    {
        if (_showHelp)
        {
            if (key is Key.Escape or Key.F1)
            {
                _showHelp = false;
            }

            return true;
        }

        if (key == Key.Escape)
        {
            _time.TogglePause();
            return true;
        }

        var action = _keys.ActionFor(key);
        if (action is null)
        {
            return false;
        }

        switch (action)
        {
            case "view.ship":
                SetLevel(ViewLevel.Ship);
                break;
            case "view.planet":
                SetLevel(ViewLevel.Planet);
                break;
            case "view.heliocentric":
                SetLevel(ViewLevel.Heliocentric);
                break;
            case "view.inertial":
                SetInertialOrientation();
                break;
            case "view.orientation":
                CycleOrientation();
                break;
            case "view.fitSystem":
                FitSystem();
                break;
            case "center.ship":
                CenterOnOwnShip();
                break;
            case "center.target":
                CenterOnTarget();
                break;
            case "center.level":
                CenterOnLevelFocus();
                break;
            case "time.pause":
                _time.TogglePause();
                break;
            case "time.untilEvent":
                _time.RunUntilEvent();
                break;
            case "time.slower":
                _time.Slower();
                break;
            case "time.faster":
                _time.Faster();
                break;
            case "time.base":
                _time.RunAtBaseSpeed();
                break;
            case "layout.preset1":
                ApplyLayout(0);
                break;
            case "layout.preset2":
                ApplyLayout(1);
                break;
            case "layout.preset3":
                ApplyLayout(2);
                break;
            case "grid.toggle":
                _showGrid = !_showGrid;
                break;
            case "debug.eye":
                ToggleTruthEye();
                break;
            case "burn.execute":
                ExecuteBurn();
                break;
            case "burn.preset":
                ToggleBurnPreset();
                break;
            case "burn.magnitudeUp":
                AdjustBurn(1);
                break;
            case "burn.magnitudeDown":
                AdjustBurn(-1);
                break;
            case "help.toggle":
                _showHelp = !_showHelp;
                break;
            default:
                return false;
        }

        return true;
    }

    private bool IsOverPanel(Point point)
    {
        if (_snapshot is null)
        {
            return false;
        }

        foreach (var panelName in LayoutSettings.KnownPanels)
        {
            if (PanelRect(panelName).Contains(point))
            {
                return true;
            }
        }

        return false;
    }

    private Rect PanelRect(string name)
    {
        var preset = CurrentLayoutPreset;
        var bounds = new Rect(0, 0, Bounds.Width, Bounds.Height);
        return preset.Panels.TryGetValue(name, out var placement)
            ? placement.ToRect(bounds)
            : FallbackPanelRect(bounds);
    }

    private LayoutPreset CurrentLayoutPreset =>
        _layouts.Presets[Math.Clamp(_layoutIndex, 0, _layouts.Presets.Count - 1)];

    private static Rect FallbackPanelRect(Rect bounds) =>
        new(bounds.X + 16, bounds.Y + 16, 320, 220);

    private double RealTimeSec => _clock.Elapsed.TotalSeconds;

    private void DrawStartupError(DrawingContext context)
    {
        Text(context, "KosmoBoy", 32, 32, AccentBrush, 24, bold: true);
        Text(context, _startupError ?? "Неизвестная ошибка запуска.", 32, 80, DangerBrush, 15);
        Text(context, $"Рабочая папка: {AppPaths.BaseDirectory}", 32, 112, MutedBrush, 12);
        Text(context, "Сценарий можно передать первым аргументом командной строки.", 32, 134, MutedBrush, 12);
    }

    private void DrawGrid(DrawingContext context)
    {
        if (_camera.MetersPerPixel <= 0)
        {
            return;
        }

        var stepM = NiceDistance(_camera.MetersPerPixel * 110);
        if (!(stepM > 0))
        {
            return;
        }

        var center = _camera.CenterM;
        var halfWidthM = (_camera.Viewport.Width / 2) * _camera.MetersPerPixel;
        var halfHeightM = (_camera.Viewport.Height / 2) * _camera.MetersPerPixel;
        var reachM = Math.Sqrt((halfWidthM * halfWidthM) + (halfHeightM * halfHeightM)) * 1.2;
        var firstX = Math.Floor((center.X - reachM) / stepM) * stepM;
        var firstY = Math.Floor((center.Y - reachM) / stepM) * stepM;

        for (var x = firstX; x <= center.X + reachM; x += stepM)
        {
            var p1 = _camera.WorldToScreen(new Vec2(x, center.Y - reachM));
            var p2 = _camera.WorldToScreen(new Vec2(x, center.Y + reachM));
            context.DrawLine(GridPen, p1, p2);
        }

        for (var y = firstY; y <= center.Y + reachM; y += stepM)
        {
            var p1 = _camera.WorldToScreen(new Vec2(center.X - reachM, y));
            var p2 = _camera.WorldToScreen(new Vec2(center.X + reachM, y));
            context.DrawLine(GridPen, p1, p2);
        }
    }

    private void DrawPrediction(DrawingContext context)
    {
        if (_shipPrediction is not { } prediction || prediction.Nodes.Count < 2)
        {
            return;
        }

        var stale = _snapshot is not null
            && !string.Equals(prediction.AnchorStateHash, _snapshot.StateHash, StringComparison.Ordinal);
        var pen = stale ? StalePredictionPen : PredictionPen;

        for (var index = 1; index < prediction.Nodes.Count; index++)
        {
            var previous = _camera.WorldToScreen(prediction.Nodes[index - 1].State.Motion.PositionM);
            var current = _camera.WorldToScreen(prediction.Nodes[index].State.Motion.PositionM);
            if (!IsFarOutside(previous) || !IsFarOutside(current))
            {
                context.DrawLine(pen, previous, current);
            }
        }

        var last = prediction.Nodes[^1];
        var lastPoint = _camera.WorldToScreen(last.State.Motion.PositionM);
        if (IsInside(lastPoint))
        {
            var label = prediction.IsTruncated
                ? "прогноз обрезан"
                : stale ? "прогноз устарел" : "прогноз";
            Text(context, label, lastPoint.X + 8, lastPoint.Y - 16, stale ? MutedBrush : AccentBrush, 10);
        }
    }

    private void DrawBodies(DrawingContext context)
    {
        if (_snapshot is null)
        {
            return;
        }

        foreach (var body in _snapshot.Bodies)
        {
            var point = _camera.WorldToScreen(body.PositionM);
            if (!IsInside(point, 80))
            {
                continue;
            }

            var isTarget = string.Equals(body.Id, _targetBodyId, StringComparison.Ordinal);
            var brush = body.IsStar ? StarBrush : BodyBrush;
            var pen = body.IsStar ? StarPen : BodyPen;

            var trueRadiusPx = body.RadiusM / _camera.MetersPerPixel;
            if (trueRadiusPx > 7 && trueRadiusPx < 4_000)
            {
                context.DrawEllipse(null, pen, point, trueRadiusPx, trueRadiusPx);
            }

            context.DrawEllipse(brush, pen, point, 4, 4);
            Text(context, body.Name, point.X + 8, point.Y + 5, brush, 11);

            if (isTarget)
            {
                context.DrawEllipse(null, TargetPen, point, 11, 11);
                Text(context, "ЦЕЛЬ", point.X + 8, point.Y + 20, TargetBrush, 10, bold: true);
            }
        }
    }

    private void DrawOwnShip(DrawingContext context)
    {
        if (_observation?.OwnShip is not { } ship)
        {
            return;
        }

        var point = _camera.WorldToScreen(ship.State.Motion.PositionM);
        if (IsInside(point, 40))
        {
            var angle = _camera.ScreenAngle(ship.State.AngleRad);
            var direction = new Vector(Math.Cos(angle), Math.Sin(angle));
            var perpendicular = new Vector(-direction.Y, direction.X);
            var tip = point + (direction * 11);
            var left = point - (direction * 6) + (perpendicular * 6);
            var right = point - (direction * 6) - (perpendicular * 6);
            DrawTriangle(context, tip, left, right, ShipBrush, ShipPen);

            var velocity = RelativeVelocity(ship);
            var speed = velocity.Length;
            if (speed > 0)
            {
                var screenDirection = _camera.ScreenDirection(velocity);
                var arrowEnd = point + (screenDirection * 70);
                DrawArrow(context, point, arrowEnd, VelocityPen);
                Text(
                    context,
                    $"v {Formatting.Speed(speed)}",
                    arrowEnd.X + 4,
                    arrowEnd.Y - 8,
                    VelocityBrush,
                    10);
            }

            Text(context, "корабль", point.X + 10, point.Y - 20, ShipBrush, 10);
        }
    }

    /// <summary>
    /// Всевидящее око — отладочный слой показа, а не источник данных: истинные положения чужих
    /// кораблей и приманок рисуются приглушённым пунктиром. Он не попадает ни в панель цели,
    /// ни в журнал, не влияет на ИИ и физику и недоступен в Ironman.
    /// </summary>
    private void ToggleTruthEye()
    {
        if (_ironman)
        {
            _showTruth = false;
            _banner = "Всевидящее око недоступно в Ironman: отладочный слой выключен.";
            _bannerUntil = RealTimeSec + 5;
            return;
        }

        _showTruth = !_showTruth;
        _banner = _showTruth
            ? "Всевидящее око включено: истинные положения показаны пунктиром."
            : "Всевидящее око выключено.";
        _bannerUntil = RealTimeSec + 4;
    }

    private void DrawTruthLayer(DrawingContext context)
    {
        if (_snapshot is null)
        {
            return;
        }

        foreach (var ship in _snapshot.Ships)
        {
            if (ship.State.Side == _playerSide)
            {
                continue;
            }

            DrawTruthMark(context, ship.State.Motion.PositionM, $"истина: {ship.ShipName}");
        }

        foreach (var decoy in _snapshot.Decoys)
        {
            DrawTruthMark(context, decoy.PositionM, $"истина: приманка {decoy.Type}");
        }
    }

    private void DrawTruthMark(DrawingContext context, Vec2 positionM, string label)
    {
        var point = _camera.WorldToScreen(positionM);
        if (!IsInside(point, 30))
        {
            return;
        }

        context.DrawEllipse(null, TruthPen, point, 14, 14);
        context.DrawLine(TruthPen, point + new Vector(-19, 0), point + new Vector(-9, 0));
        context.DrawLine(TruthPen, point + new Vector(9, 0), point + new Vector(19, 0));
        context.DrawLine(TruthPen, point + new Vector(0, -19), point + new Vector(0, -9));
        context.DrawLine(TruthPen, point + new Vector(0, 9), point + new Vector(0, 19));
        Text(context, label, point.X + 16, point.Y - 22, TruthBrush, 10);
    }

    private Vec2 RelativeVelocity(ShipSnapshot ship)
    {
        if (_snapshot is null)
        {
            return Vec2.Zero;
        }

        var dominant = _snapshot.Bodies.FirstOrDefault(body =>
            string.Equals(body.Id, ship.DominantBodyId, StringComparison.Ordinal));
        return dominant is null
            ? ship.State.Motion.VelocityMS
            : ship.State.Motion.VelocityMS - dominant.VelocityMS;
    }

    private void DrawOffscreenPointers(DrawingContext context)
    {
        if (_snapshot is null)
        {
            return;
        }

        var targets = new List<(string Name, Vec2 Position, IBrush Brush)>();
        if (_observation?.OwnShip is { } ship)
        {
            targets.Add(("корабль", ship.State.Motion.PositionM, ShipBrush));
        }

        if (TargetBody() is { } target)
        {
            targets.Add((target.Name, target.PositionM, TargetBrush));
        }

        if (_dominantBody is { } dominant
            && !targets.Any(item => string.Equals(item.Name, dominant.Name, StringComparison.Ordinal)))
        {
            targets.Add((dominant.Name, dominant.PositionM, AccentBrush));
        }

        foreach (var (name, position, brush) in targets)
        {
            var screen = _camera.WorldToScreen(position);
            if (IsInside(screen, 24))
            {
                continue;
            }

            var edge = _camera.ClampToEdge(screen);
            var direction = new Vector(screen.X - edge.X, screen.Y - edge.Y);
            var length = direction.Length;
            if (!(length > 0))
            {
                continue;
            }

            direction = direction / length;
            var perpendicular = new Vector(-direction.Y, direction.X);
            var tip = edge + (direction * 9);
            var left = edge - (direction * 4) + (perpendicular * 5);
            var right = edge - (direction * 4) - (perpendicular * 5);
            DrawTriangle(context, tip, left, right, brush, ArrowPen);

            var distance = _camera.CenterM.DistanceTo(position);
            var label = $"{name} {Formatting.Distance(distance)}";
            var labelX = Math.Clamp(edge.X + 10, 8, Bounds.Width - 180);
            var labelY = Math.Clamp(edge.Y - 8, 8, Bounds.Height - 18);
            Text(context, label, labelX, labelY, brush, 10);

            _pointerHits.Add(new PointerHit(
                new Rect(edge.X - 18, edge.Y - 18, 36, 36),
                position));
        }
    }

    private void DrawScaleBar(DrawingContext context)
    {
        var statusRect = PanelRect("status");
        var scaleY = statusRect.Y > Bounds.Height * 0.6
            ? statusRect.Y - 28
            : Bounds.Height - 28;
        var scaleX = Math.Max(24, (Bounds.Width / 2) - 90);
        var targetPixels = 140.0;
        var worldMeters = _camera.MetersPerPixel * targetPixels;
        var niceMeters = NiceDistance(worldMeters);
        var pixels = niceMeters / _camera.MetersPerPixel;
        if (!(pixels > 4) || !(pixels < Bounds.Width * 0.8))
        {
            return;
        }

        var p1 = new Point(scaleX, scaleY);
        var p2 = new Point(scaleX + pixels, scaleY);
        context.DrawLine(ScalePen, p1, p2);
        context.DrawLine(ScalePen, p1, p1 + new Vector(0, -6));
        context.DrawLine(ScalePen, p2, p2 + new Vector(0, -6));
        Text(context, Formatting.Distance(niceMeters), p1.X, p1.Y - 20, TextBrush, 11);
    }

    private void DrawBanner(DrawingContext context)
    {
        var now = RealTimeSec;
        var message = now < _bannerUntil ? _banner : null;
        if (message is null && now < _dominantHintUntil)
        {
            message = _dominantHint;
        }

        if (message is null && now < _orientationHintUntil)
        {
            message = _orientationHint;
        }

        if (message is null)
        {
            return;
        }

        var warning = message == _dominantHint
            || message.StartsWith("Остановка", StringComparison.Ordinal)
            || message.StartsWith("Бой окончен", StringComparison.Ordinal);
        var formatted = FormatText(message, 12, warning ? WarningBrush : TextBrush);
        var width = Math.Min(Bounds.Width - 40, formatted.Width + 24);
        var statusRect = PanelRect("status");
        var bannerY = statusRect.Y < Bounds.Height / 2
            ? statusRect.Bottom + 8
            : 18;
        var rect = new Rect(
            (Bounds.Width - width) / 2,
            bannerY,
            width,
            formatted.Height + 12);
        context.FillRectangle(OverlayBrush, rect, 4);
        context.DrawRectangle(PanelBorderPen, rect, 4);
        Text(context, message, rect.X + 12, rect.Y + 6, warning ? WarningBrush : TextBrush, 12);
    }

    private void DrawLevelTransition(DrawingContext context)
    {
        var elapsed = RealTimeSec - _levelTransitionStartedAt;
        if (elapsed < 0 || elapsed > 0.4)
        {
            return;
        }

        var progress = elapsed / 0.4;
        var focus = LevelFocusPoint();
        if (focus is not { } world)
        {
            return;
        }

        var point = _camera.WorldToScreen(world);
        var radius = 18 + (progress * 26);
        var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(220 * (1 - progress)), 120, 220, 232)), 1.4);
        context.DrawEllipse(null, pen, point, radius, radius);
        Text(
            context,
            _level.Russian(),
            point.X + radius + 6,
            point.Y - 18,
            AccentBrush,
            11);
    }

    private void DrawPanels(DrawingContext context)
    {
        DrawStatusPanel(context);
        DrawManeuverPanel(context);
    }

    private void DrawStatusPanel(DrawingContext context)
    {
        var rect = PanelRect("status");
        FillPanel(context, rect);
        using (context.PushClip(rect))
        {
            var preset = CurrentLayoutPreset;
            var x = rect.X + 12;
            var y = rect.Y + 8;
            var line = 15.5;

            Text(context, $"Статус   раскладка «{preset.Name}»", x, y, PanelHeaderBrush, 13, bold: true);
            y += line + 2;

            var calendar = _snapshot is null
                ? "—"
                : $"{Formatting.Calendar(_world?.EpochUnixSeconds ?? 0, _snapshot.GameTimeSec)} " +
                  $"[{Formatting.CalendarSeconds(_world?.EpochUnixSeconds ?? 0, _snapshot.GameTimeSec)} с]";
            Text(context, $"Время: {calendar}   t = {Formatting.Sig(_snapshot?.GameTimeSec ?? 0)} с", x, y, TextBrush, 11);
            y += line;

            var multiplier = _time.Paused ? "пауза" : Formatting.Multiplier(_time.EffectiveMultiplier);
            var ceiling = _time.Ceiling is { } warp
                ? $"{Formatting.Multiplier(warp.Ceiling)} ({warp.ReasonText})"
                : "—";
            var requested = _time.Multiplier > _time.EffectiveMultiplier
                ? $"   запрошено {Formatting.Multiplier(_time.Multiplier)}"
                : string.Empty;
            Text(context, $"Множитель: {multiplier}{requested}   потолок: {ceiling}", x, y, TextBrush, 11);
            y += line;

            var minusRect = new Rect(x, y, 28, 22);
            var plusRect = new Rect(x + 32, y, 28, 22);
            var pauseRect = new Rect(x + 118, y, 92, 22);
            var eventRect = new Rect(x + 216, y, 100, 22);
            DrawButton(context, minusRect, "−", () => _time.Slower());
            DrawButton(context, plusRect, "+", () => _time.Faster());
            Text(context, Formatting.Multiplier(_time.EffectiveMultiplier), x + 65, y + 4, AccentBrush, 11, bold: true);
            DrawButton(context, pauseRect, _time.Paused ? "продолжить" : "пауза", () => _time.TogglePause());
            DrawButton(context, eventRect, "до события", () => _time.RunUntilEvent());
            y += 26;

            var orientation = _level == ViewLevel.Ship
                ? _orientation.Russian()
                : "свободное вращение";
            Text(context, $"Уровень: {_level.Russian()}   ориентация: {orientation}", x, y, TextBrush, 11);
            y += line;

            if (_showTruth)
            {
                Text(context, "Всевидящее око: истинные положения пунктиром", x, y, TruthBrush, 11);
                y += line;
            }

            var dominant = _dominantBody?.Name ?? "—";
            var target = TargetBody()?.Name ?? "—";
            Text(context, $"Доминирующее тело: {dominant}   цель: {target}", x, y, TextBrush, 11);
            y += line;

            var step = _snapshot is null ? "—" : Formatting.Duration(_snapshot.StepSec);
            var prediction = _shipPrediction is null
                ? (_predictionError ?? "нет")
                : $"{Formatting.Duration(_shipPrediction.HorizonEndGameTimeSec - _shipPrediction.AnchorGameTimeSec)}" +
                  (_shipPrediction.IsTruncated ? ", обрезан" : string.Empty);
            Text(context, $"Шаг: {step}   прогноз: {prediction}", x, y, TextBrush, 11);
            y += line;

            if (_time.StopMessage is { } stop)
            {
                Text(context, Truncate(stop, 120), x, y, WarningBrush, 11);
                y += line;
            }

            if (_settingsWarnings.Count > 0)
            {
                Text(
                    context,
                    $"Настройки: {_settingsWarnings.Count} предупреждений; F1 — помощь.",
                    x,
                    y,
                    MutedBrush,
                    10);
                y += line - 2;
            }

            var warnings = _journal
                .Where(entry => entry.Severity >= JournalSeverity.Warning)
                .TakeLast(2)
                .ToArray();
            foreach (var warning in warnings)
            {
                var brush = warning.Severity == JournalSeverity.Danger ? DangerBrush : WarningBrush;
                Text(context, Truncate(warning.ToString(), 130), x, y, brush, 10);
                y += line - 2;
            }
        }
    }

    private void DrawManeuverPanel(DrawingContext context)
    {
        var rect = PanelRect("maneuver");
        FillPanel(context, rect);

        using (context.PushClip(rect))
        {
            var x = rect.X + 12;
            var y = rect.Y + 8;
            var line = 17.0;
            Text(context, "Прожиг", x, y, PanelHeaderBrush, 13, bold: true);
            y += line + 2;

            if (_observation?.OwnShip is not { } ship)
            {
                Text(context, "В сценарии нет своего корабля.", x, y, WarningBrush, 11);
                Text(context, "Карта и время работают; прожиг недоступен.", x, y + line, MutedBrush, 11);
                return;
            }

            Text(context, $"Корабль: {ship.ShipName}", x, y, TextBrush, 11);
            y += line;

            var orbit = ship.Orbit;
            var orbitText = orbit.IsClosed
                ? $"Орбита: a = {Formatting.Distance(orbit.SemiMajorAxisM)}, e = {Formatting.Sig(orbit.Eccentricity)}"
                : $"Орбита: незамкнутая, e = {Formatting.Sig(orbit.Eccentricity)}";
            Text(context, orbitText, x, y, TextBrush, 11);
            y += line;

            var maneuver = DescribeManeuver(ship);
            Text(context, Truncate(maneuver.Text, 80), x, y, maneuver.Brush, 11);
            y += line + 6;

            Text(context, "Δv:", x, y + 4, TextBrush, 12);
            var minusRect = new Rect(x + 34, y, 34, 26);
            var plusRect = new Rect(x + 74, y, 34, 26);
            DrawButton(context, minusRect, "−", () => AdjustBurn(-1));
            DrawButton(context, plusRect, "+", () => AdjustBurn(1));
            Text(context, $"{Formatting.Sig(_burnDeltaVMS)} м/с", x + 118, y + 4, AccentBrush, 13, bold: true);
            y += 34;

            var presetRect = new Rect(x, y, 170, 26);
            DrawButton(
                context,
                presetRect,
                _burnRetrograde ? "против движения" : "по движению",
                ToggleBurnPreset);
            y += 34;

            var burnRect = new Rect(x, y, Math.Min(190, rect.Width - 24), 32);
            var enabled = _snapshot?.Ended != true;
            DrawButton(context, burnRect, "ПРОЖИГ", ExecuteBurn, enabled);
            y += 40;

            Text(context, "Enter — прожиг, ↑/↓ — Δv, B — направление.", x, y, MutedBrush, 10);
            y += line;
            if (!enabled)
            {
                Text(context, "Бой окончен: приказ будет отклонён.", x, y, WarningBrush, 10);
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

    private void FillPanel(DrawingContext context, Rect rect)
    {
        context.FillRectangle(PanelBrush, rect, 6);
        context.DrawRectangle(PanelBorderPen, rect, 6f);
    }

    private void DrawButton(
        DrawingContext context,
        Rect rect,
        string label,
        Action action,
        bool enabled = true)
    {
        var brush = enabled ? ButtonBrush : DisabledBrush;
        context.FillRectangle(brush, rect, 4);
        context.DrawRectangle(enabled ? ButtonBorderPen : PanelBorderPen, rect, 4f);
        var formatted = FormatText(label, 11, enabled ? TextBrush : MutedBrush);
        context.DrawText(
            formatted,
            new Point(
                rect.Center.X - (formatted.Width / 2),
                rect.Center.Y - (formatted.Height / 2)));
        if (enabled)
        {
            _hitAreas.Add(new UiHitArea(rect, action));
        }
    }

    private void DrawHelp(DrawingContext context)
    {
        var rect = new Rect(32, 32, Math.Min(Bounds.Width - 64, 760), Math.Min(Bounds.Height - 64, 620));
        context.FillRectangle(OverlayBrush, rect, 6);
        context.DrawRectangle(PanelBorderPen, rect, 6f);

        var x = rect.X + 18;
        var y = rect.Y + 14;
        var line = 18.0;
        Text(context, "KosmoBoy — управление картой", x, y, PanelHeaderBrush, 16, bold: true);
        y += line + 8;
        Text(context, "Клавиши по умолчанию; переназначаются в ui/keybindings.json.", x, y, MutedBrush, 11);
        y += line;

        var lines = new[]
        {
            "1 / 2 / 3 — корабельный, планетный, гелиоцентрический уровень",
            "R — инерциальный вид, V — ориентация по скорости/носу, H — показать систему",
            "Колесо — зум к курсору; средняя кнопка — панорама; Shift + мышь — вращение",
            "F / T / C — центрировать свой корабль / цель / фокус уровня",
            "P — пауза, E — до события, , / . — ступени множителя, Пробел — ×1",
            "F5 / F6 / F7 — раскладки «Перелёт», «Бой», «Отладка скриптов»",
            "G — сетка, Enter — прожиг, ↑ / ↓ — Δv, B — направление прожига",
            "F2 — «Всевидящее око»: истина пунктиром; в Ironman недоступно",
            "Левый клик по телу — сделать целью; клик по указателю — перейти к объекту",
            "F1 — эта справка, Esc — пауза или закрыть справку",
        };

        foreach (var item in lines)
        {
            Text(context, item, x, y, TextBrush, 11);
            y += line;
        }

        y += 8;
        Text(context, "Сценарные файлы", x, y, PanelHeaderBrush, 12, bold: true);
        y += line;
        Text(context, _scenarioPath ?? "—", x, y, MutedBrush, 10);
        y += line;
        Text(context, "Настройки", x, y, PanelHeaderBrush, 12, bold: true);
        y += line;
        Text(context, AppPaths.FindUiFile("keybindings.json") ?? "ui/keybindings.json (по умолчанию)", x, y, MutedBrush, 10);
        y += line;
        Text(context, AppPaths.FindUiFile("layouts.json") ?? "ui/layouts.json (по умолчанию)", x, y, MutedBrush, 10);
        y += line;

        if (_settingsWarnings.Count > 0)
        {
            y += 6;
            Text(context, "Предупреждения настроек:", x, y, WarningBrush, 11, bold: true);
            y += line;
            foreach (var warning in _settingsWarnings.Take(6))
            {
                Text(context, Truncate("• " + warning, 110), x, y, WarningBrush, 10);
                y += line - 2;
            }
        }

        if (RealTimeSec < _bannerUntil && _banner is { } banner)
        {
            y += 6;
            Text(context, Truncate(banner, 110), x, y, AccentBrush, 10);
        }
    }

    private void DrawArrow(DrawingContext context, Point from, Point to, IPen pen)
    {
        context.DrawLine(pen, from, to);
        var direction = new Vector(to.X - from.X, to.Y - from.Y);
        var length = direction.Length;
        if (!(length > 0))
        {
            return;
        }

        direction = direction / length;
        var perpendicular = new Vector(-direction.Y, direction.X);
        var left = to - (direction * 8) + (perpendicular * 4);
        var right = to - (direction * 8) - (perpendicular * 4);
        DrawTriangle(context, to, left, right, VelocityBrush, pen);
    }

    private static void DrawTriangle(
        DrawingContext context,
        Point tip,
        Point left,
        Point right,
        IBrush brush,
        IPen pen)
    {
        var geometry = new StreamGeometry();
        using (var geometryContext = geometry.Open())
        {
            geometryContext.BeginFigure(tip, isFilled: true);
            geometryContext.LineTo(left, isStroked: true);
            geometryContext.LineTo(right, isStroked: true);
            geometryContext.EndFigure(isClosed: true);
        }

        context.DrawGeometry(brush, pen, geometry);
    }

    private void Text(
        DrawingContext context,
        string text,
        double x,
        double y,
        IBrush brush,
        double size = 12,
        bool bold = false)
    {
        var formatted = FormatText(text, size, brush, bold);
        context.DrawText(formatted, new Point(x, y));
    }

    private static FormattedText FormatText(string text, double size, IBrush brush, bool bold = false) =>
        new(
            text,
            TextCulture,
            FlowDirection.LeftToRight,
            bold ? BoldTypeface : RegularTypeface,
            size,
            brush);

    private bool IsInside(Point point, double margin = 0) =>
        point.X >= -margin
        && point.Y >= -margin
        && point.X <= Bounds.Width + margin
        && point.Y <= Bounds.Height + margin;

    private bool IsFarOutside(Point point) =>
        point.X < -Bounds.Width * 2
        || point.Y < -Bounds.Height * 2
        || point.X > Bounds.Width * 3
        || point.Y > Bounds.Height * 3;

    private static string Truncate(string text, int length) =>
        text.Length <= length ? text : text[..Math.Max(0, length - 1)] + "…";

    /// <summary>Круглое расстояние 1, 2 или 5 на порядок, ближайшее снизу к желаемому.</summary>
    private static double NiceDistance(double value)
    {
        if (!(value > 0) || double.IsInfinity(value))
        {
            return 0;
        }

        var exponent = Math.Floor(Math.Log10(value));
        var power = Math.Pow(10, exponent);
        var normalized = value / power;

        var nice = normalized switch
        {
            >= 5 => 5,
            >= 2 => 2,
            _ => 1,
        };

        return nice * power;
    }

    private static IBrush Solid(string hex) => new SolidColorBrush(Color.Parse(hex));

    private sealed record UiHitArea(Rect Rect, Action Action);

    private sealed record ManeuverView(string Text, IBrush Brush);

    private sealed record PointerHit(Rect Rect, Vec2 World);
}
