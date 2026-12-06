using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using KosmoBoy.Content;
using KosmoBoy.Diagnostics;
using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Карта и панели — милестоуны 3–4. Рисуется векторами через <see cref="DrawingContext"/>:
/// так символы остаются постоянного экранного размера, а масштаб карты не влияет на читаемость.
///
/// Камера живёт в мировых координатах и переводит их в пиксели только при отрисовке.
/// Смена уровня вида (тикет 44) переносит камеру на якорь уровня и подбирает масштаб,
/// анимируя переход ~0,4 с; между переходами зум и панорама свободны, а бездействие игрока
/// камеру не двигает. Смена доминирующего тела даёт подсказку, а не рывок камеры.
///
/// Данные панелей берутся из двух источников и только из них: из сенсорной картины
/// (<see cref="Observation"/>) и из предрасчёта своей траектории (<see cref="ShipPrediction"/>).
/// Истинное состояние мира читает лишь отладочный слой «Всевидящее око».
/// </summary>
internal sealed partial class GameView : Control
{
    private static readonly IBrush BackgroundBrush = Solid("#05080e");
    private static readonly IBrush PanelBrush = Solid("#d0121c2e");
    private static readonly IBrush PanelHeaderBrush = Solid("#e8eef8");
    private static readonly IBrush TextBrush = Solid("#d7e0ef");
    private static readonly IBrush MutedBrush = Solid("#8fa1bb");
    private static readonly IBrush AccentBrush = Solid("#78dce8");
    private static readonly IBrush ShipBrush = Solid("#ffd166");
    private static readonly IBrush TargetBrush = Solid("#ff7b8a");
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
    private static readonly IPen PredictionPen = new Pen(Solid("#4f9bd9"), 1.5);
    private static readonly IPen StalePredictionPen = new Pen(Solid("#4a5668"), 1.2);
    /// <summary>Расчётная линия прогноза (тикет 58): полупрозрачный серый поверх голубой баллистической.</summary>
    // Цвет задан через FromArgb: Avalonia читает 8-значный hex как #AARRGGBB, а не #RRGGBBAA.
    private static readonly IPen PlannedPredictionPen =
        new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0x8a, 0x94, 0xa6)), 1.5);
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
    private static readonly IPen TrackPen = new Pen(Solid("#ff7b8a"), 1.2);
    private static readonly IPen TrackEllipsePen = new Pen(Solid("#ff7b8a66"), 1);
    private static readonly IPen TrackRayPen = new Pen(Solid("#ff7b8a88"), 1, DashStyle.Dash);

    /// <summary>Гибель корабля (тикет 67): залитый красный круг вместо треугольника.</summary>
    private static readonly IPen WreckPen = new Pen(Solid("#e5484d"), 4.2);
    /// <summary>Точка предсказанного столкновения (тикет 67): жёлтый круг, контур по цвету линии.</summary>
    private static readonly IPen ImpactPlannedPen = new Pen(Solid("#8a94a6"), 4.5);
    private static readonly IPen ImpactBallisticPen = new Pen(Solid("#4f9bd9"), 4.5);

    /// <summary>Радиус меток гибели и предсказанного столкновения, px (тикет 67).</summary>
    private const double ImpactMarkerRadiusPx = 6;

    /// <summary>
    /// Линии орбит тел карты (тикет 65): полупрозрачный серый, ещё более тусклый, чем
    /// расчётная линия прогноза (тикет 58, альфа 0x80) — орбита фон, а не траектория полёта.
    /// Цвет через FromArgb: Avalonia читает 8-значный hex как #AARRGGBB.
    /// </summary>
    private static readonly IPen BodyOrbitPen =
        new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0x8a, 0x94, 0xa6)), 1);


    // Цвета тел карты — временное решение тикета 41: привязка «id тела → цвет» живёт в коде
    // интерфейса и работает только для солнечной системы (content/systems/sol.json), чтобы не
    // менять отпечаток карт систем (SystemFingerprint). У тел без записи в словаре — серый
    // цвет по умолчанию; при переносе цветов в данные карт систем (format_version 2) словарь
    // из кода убирается.
    private static readonly IBrush BodyDefaultBrush = Solid("#8a94a6");
    private static readonly IPen BodyDefaultPen = new Pen(Solid("#5b626e"), 1);

    private static readonly IReadOnlyDictionary<string, (IBrush Fill, IPen Outline)> BodyColors =
        new Dictionary<string, (IBrush, IPen)>
        {
            ["sun"] = (Solid("#ffd93d"), new Pen(Solid("#a8862a"), 1)),
            ["mercury"] = (Solid("#9aa0a6"), new Pen(Solid("#676c71"), 1)),
            ["venus"] = (Solid("#e8c98f"), new Pen(Solid("#99855f"), 1)),
            ["earth"] = (Solid("#4a90d9"), new Pen(Solid("#31608f"), 1)),
            ["mars"] = (Solid("#e2703a"), new Pen(Solid("#974a27"), 1)),
            ["jupiter"] = (Solid("#d8a56b"), new Pen(Solid("#8f6e47"), 1)),
            ["saturn"] = (Solid("#e6c88a"), new Pen(Solid("#99855c"), 1)),
            ["uranus"] = (Solid("#7fd4d4"), new Pen(Solid("#548d8d"), 1)),
            ["neptune"] = (Solid("#3b5bdb"), new Pen(Solid("#273d92"), 1)),
        };

    private static readonly Typeface RegularTypeface = new("Segoe UI", FontStyle.Normal, FontWeight.Normal);
    private static readonly Typeface BoldTypeface = new("Segoe UI", FontStyle.Normal, FontWeight.SemiBold);
    private static readonly CultureInfo TextCulture = CultureInfo.InvariantCulture;

    private readonly Stopwatch _clock = Stopwatch.StartNew();

    /// <summary>
    /// Источник «реального» времени интерфейса. В живом окне это Stopwatch (как и раньше),
    /// в headless-режиме скриншота (тикет 51) — вручную управляемый счётчик виртуальных кадров:
    /// подсказки, баннеры и бюджет прогноза обязаны быть одинаковыми между запусками.
    /// </summary>
    private readonly Func<double> _realTimeSec;

    /// <summary>Виртуальные секунды headless-режима: один кадр драйвера = 1/60 с.</summary>
    private double _virtualTimeSec;

    /// <summary>
    /// Headless-режим: прогноз считается синхронно до полного горизонта, без бюджета
    /// 8 мс/кадр — иначе скриншот ловит «растущий хвост» прогноза и не воспроизводим.
    /// </summary>
    private readonly bool _settlePrediction;

    /// <summary>Прогноз считается живой асинхронной веткой (тикет 107, --live-frames N).</summary>
    private readonly bool _livePrediction;

    /// <summary>
    /// Нижняя граница гиперболического горизонта прогноза (тикет 52). У самой границы сферы
    /// доминирования оценка выхода из неё почти нулевая, а прогноз короче часа на
    /// межпланетных масштабах не информативен — за час корабль едва меняет картину.
    /// </summary>
    private const double HyperbolicHorizonFloorSec = 3_600;

    /// <summary>Длительность анимации перехода уровня/якоря; окно тикета 44 — 0,3–0,5 с.</summary>
    private const double LevelTransitionDurationSec = 0.4;

    /// <summary>
    /// Headless-режим скриншота (тикет 51) — синхронный и детерминированный, без фоновых
    /// потоков. Живое окно считает прогноз в фоне (тикет 52): кадр больше не платит
    /// бюджет интегрирования.
    /// </summary>
    private readonly bool _isHeadless;

    /// <summary>Фоновый расчёт прогноза корабля; создаётся лениво, только живое окно.</summary>
    private ForecastWorker? _forecastWorker;

    /// <summary>Фоновый расчёт баллистической линии прогноза (тикет 58); только живое окно.</summary>
    private ForecastWorker? _ballisticForecastWorker;

    private readonly TimeController _time = new();
    private readonly MapCamera _camera = new();
    private readonly Keymap _keys;
    private readonly LayoutSettings _layouts;
    private readonly InterfaceSettings _interfaceSettings;
    private readonly List<JournalEntry> _journal = [];
    private readonly List<Warning> _warnings = [];
    private readonly List<UiHitArea> _hitAreas = [];
    private readonly List<PointerHit> _pointerHits = [];
    private readonly List<string> _settingsWarnings = [];
    private readonly Dictionary<string, PanelPlacement> _panelPlacements = new(StringComparer.Ordinal);
    private readonly string? _scenarioPath;
    private readonly IReadOnlyList<string> _startupArgs;
    private readonly bool _ironman;
    private readonly bool _radarOnStartup;

    private DispatcherTimer? _timer;
    private double _lastRealTimeSec;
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

    /// <summary>Баллистическая линия прогноза (тикет 58): без отложенных приказов.</summary>
    private ShipPrediction? _shipBallisticPrediction;

    /// <summary>
    /// Отображаемый горизонт прогноза (тикет 60): период замкнутой орбиты, когда экранная
    /// ветка не длиннее его, — линия рисует ровно один виток, а расчёт остаётся 1,05·P.
    /// null — гипербола или экранная ветка длиннее периода: рисуется весь прогноз.
    /// </summary>
    private double? _forecastDisplayHorizonSec;

    /// <summary>
    /// Отображаемый горизонт плановой линии (тикет 64): период финальной орбиты траектории
    /// с приказами. Отличается от <see cref="_forecastDisplayHorizonSec"/> (период текущей
    /// орбиты якоря), потому что маневр поднимает орбиту: срез по текущему периоду обрывал
    /// плановую линию до замыкания. null — финальная орбита незамкнута: линия рисуется
    /// целиком.
    /// </summary>
    private double? _plannedForecastDisplayHorizonSec;
    private DominantBodyInfo? _dominantBody;
    private Vec2? _anchorPositionM;
    private ViewLevel _level = ViewLevel.Ship;
    private MapOrientation _orientation = MapOrientation.Inertial;

    /// <summary>
    /// Анимация перехода уровня/якоря (тикет 44): стартовые центр и масштаб зафиксированы,
    /// цель пересчитывается каждый кадр — якорь движется, камера догоняет. null — перехода нет.
    /// </summary>
    private LevelTransitionState? _levelTransition;

    /// <summary>Id якоря планетного уровня (ближайшая планета) на прошлый кадр — для подсказки о смене.</summary>
    private string? _planetAnchorId;

    /// <summary>
    /// Тело рамки линий прогноза (тикет 93): функция уровня вида, фиксируется в момент
    /// включения уровня и в полёте не пересчитывается. null — ещё не определено.
    /// </summary>
    private string? _forecastFrameBodyId;

    private string? _targetBodyId;
    private int? _targetTrackId;
    private bool _targetIsManual;
    private bool _showApproach;
    private double _dangerUntil;
    private double _lowFuelWarnedAt = double.NegativeInfinity;
    private double _lowRcsWarnedAt = double.NegativeInfinity;
    private int _liveDecoys;
    private string? _dangerText;
    private string? _draggingPanel;
    private PanelPlacement? _draggingPanelOrigin;
    private Point _panelDragPointer;
    private int _layoutIndex;
    private bool _showGrid;
    private bool _showHelp;
    private bool _showTruth;
    private double _burnDeltaVMS = 100;
    private bool _burnRetrograde;
    private bool _dragging;
    private bool _rotating;
    private Point _lastPointerPoint;

    public GameView(string[] args) : this(args, headless: null)
    {
    }

    internal GameView(string[] args, HeadlessOptions? headless)
    {
        _settlePrediction = headless?.SettlePrediction ?? false;
        _livePrediction = (headless?.LiveFrames ?? 0) > 0;
        _isHeadless = headless is not null;
        _realTimeSec = headless is null
            ? () => _clock.Elapsed.TotalSeconds
            : () => _virtualTimeSec;
        ClipToBounds = true;
        Focusable = true;
        _keys = Keymap.Load(AppPaths.FindUiFile("keybindings.json"));
        var layoutsPath = AppPaths.FindUiFile("layouts.json");
        _layouts = LayoutSettings.Load(layoutsPath);
        var interfaceSettingsPath = AppPaths.FindUiFile("settings.json");
        _interfaceSettings = InterfaceSettings.Load(interfaceSettingsPath);
        _settingsWarnings.AddRange(_keys.Warnings);
        _settingsWarnings.AddRange(_layouts.Warnings);
        _settingsWarnings.AddRange(_interfaceSettings.Warnings);

        // Состояние панелей (тикет 98) живёт в том же файле, что и раскладки; файла нет —
        // сохранение создаст его рядом с .exe.
        _panelUiPath = layoutsPath ?? AppPaths.DefaultUiFile("layouts.json");
        var panelState = PanelUiState.Load(_panelUiPath);
        ApplyPanelState(panelState);
        _settingsWarnings.AddRange(panelState.Warnings);

        _startupArgs = [.. args];
        _ironman = args.Contains("--ironman", StringComparer.Ordinal);
        _radarOnStartup = args.Contains("--radar", StringComparer.Ordinal);
        _scenarioPath = AppPaths.FindScenario(args);
        StartStallWatcher();
        LoadWorld();
    }

    // [t74-stall] Вахта интерфейса (тикет 74): пока UI-поток сидит внутри одного вызова
    // AdvanceTo, DispatcherTimer не тикает и в логе тишина. Фоновый поток раз в секунду
    // сверяет счётчик тиков; если он не растёт — пишет в лог снимок внутреннего цикла
    // продвижения из телеметрии Simulation, чтобы зависший кадр оставил след в логе.
    private long _tickHeartbeat;
    private long _watchedHeartbeat;
    private int _stallSeconds;
    private System.Threading.Tasks.Task? _stallWatcher;

    private void StartStallWatcher()
    {
        _stallWatcher = System.Threading.Tasks.Task.Run(async () =>
        {
            while (true)
            {
                await System.Threading.Tasks.Task.Delay(1000).ConfigureAwait(false);
                var current = System.Threading.Interlocked.Read(ref _tickHeartbeat);
                var last = System.Threading.Interlocked.Read(ref _watchedHeartbeat);
                if (current == last)
                {
                    var idle = System.Threading.Interlocked.Increment(ref _stallSeconds);
                    if (idle >= 2)
                    {
                        LogStall(idle);
                    }
                }
                else
                {
                    System.Threading.Interlocked.Exchange(ref _stallSeconds, 0);
                    System.Threading.Interlocked.Exchange(ref _watchedHeartbeat, current);
                }
            }
        });
    }

    private void LogStall(int idleSeconds)
    {
        if (_simulation is null)
        {
            return;
        }

        // Seqlock: ждём чётную версию снимка, чтобы не читать рваную запись.
        var sim = _simulation;
        var version = System.Threading.Volatile.Read(ref sim.StallVersion);
        if ((version & 1) != 0)
        {
            version = System.Threading.Volatile.Read(ref sim.StallVersion);
            if ((version & 1) != 0)
            {
                return;
            }
        }

        const string f = "0.############E+000";
        const string ff = "0.######";
        var detail =
            $"idle={idleSeconds}s "
            + $"display={sim.GameTimeSec.ToString(ff, System.Globalization.CultureInfo.InvariantCulture)} "
            + $"boundary={sim.StallBoundarySec.ToString(ff, System.Globalization.CultureInfo.InvariantCulture)} "
            + $"goal={sim.StallGoalSec.ToString(ff, System.Globalization.CultureInfo.InvariantCulture)} "
            + $"event={sim.StallEventSec.ToString(f, System.Globalization.CultureInfo.InvariantCulture)} "
            + $"stop={sim.StallStopSec.ToString(f, System.Globalization.CultureInfo.InvariantCulture)} "
            + $"step={sim.StallStepSec.ToString(f, System.Globalization.CultureInfo.InvariantCulture)} "
            + $"round={sim.StallRoundKind} "
            + $"commits={sim.StallCommitCount} "
            + $"outer={sim.StallOuterRounds} "
            + $"lastCommit={sim.StallLastCommitSec.ToString(f, System.Globalization.CultureInfo.InvariantCulture)} "
            + $"iter={sim.StallIterations} "
            + $"phase={sim.StallPhase} "
            + $"omega={sim.StallOmega.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} "
            + $"angle={sim.StallAngle.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} "
            + $"dir={sim.StallDirection.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} "
            + $"dv={sim.StallDvRemainingMS.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} "
            + $"rcs={sim.StallRcsKg.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} "
            + $"ttt={sim.StallTimeToTargetSec.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} "
            + $"ttfuel={sim.StallTimeToFuelSec.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} "
            + $"turnStart={sim.StallTurnStartSec.ToString(f, System.Globalization.CultureInfo.InvariantCulture)} "
            + $"burnStart={sim.StallBurnStartSec.ToString(f, System.Globalization.CultureInfo.InvariantCulture)} "
            + $"orderDue={sim.StallOrderDueSec.ToString(f, System.Globalization.CultureInfo.InvariantCulture)} "
            + $"decoy={sim.StallDecoyExpireSec.ToString(f, System.Globalization.CultureInfo.InvariantCulture)}";
        DiagnosticsLog.Write(sim.GameTimeSec, "stall", detail);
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

            DrawBodyOrbits(context);
            DrawPrediction(context);
            DrawBodies(context);
            DrawTracks(context);
            // Узел (тикет 81) рисуется до корабля: его ручки и подписи не должны
            // закрывать обозначение корабля и его метки (порядок прототипа 49).
            DrawNodeLayer(context);
            DrawOwnShip(context);
            if (_showTruth)
            {
                DrawTruthLayer(context);
            }

            DrawOffscreenPointers(context);
            DrawScaleBar(context);
            DrawLevelTransition(context);
            DrawDangerMark(context);
            DrawPanels(context);
            DrawAttentionBadge(context);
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
        // Фоновый поток прогноза живёт, пока жив вид: вместе с окном он гаснет.
        _forecastWorker?.Dispose();
        _forecastWorker = null;
        // Последнее состояние панелей переживает перезапуск (тикет 98).
        SavePanelState();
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

        // Полоска у края (тикет 98): драг вдоль ребра, клик без движения разворачивает
        // панель. Раньше кнопок и перетаскивания панелей.
        if (properties.IsLeftButtonPressed && TryBeginStripDrag(point))
        {
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (properties.IsLeftButtonPressed && TryBeginPanelDrag(point))
        {
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (IsOverPanel(point))
        {
            // Ползунки панели узла (тикет 81): захват драга раньше обычной логики панелей.
            if (NodePanelVisible && PanelRect("node").Contains(point) && BeginNodeSliderDrag(point))
            {
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }

            e.Handled = true;
            return;
        }

        // Прототип тикета 103: клик по маркеру — узел в момент маркера; раньше постановки по линии.
        if (properties.IsLeftButtonPressed && TryHandleMarkerClickPrototype(point))
        {
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (properties.IsLeftButtonPressed && HandleNodeMapPressed(point, e.KeyModifiers))
        {
            // Узел манёвра (тикет 81): постановка, ручки и кнопки у узла — раньше пана и цели.
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        foreach (var pointerHit in _pointerHits.AsEnumerable().Reverse())
        {
            if (pointerHit.Rect.Contains(point))
            {
                if (e.ClickCount >= 2)
                {
                    CancelLevelTransition();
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
        var point = e.GetPosition(this);

        // Узел манёвра (тикет 81): призрак постановки следит за указателем, драги идут всегда.
        _nodePointer = point;
        _nodePointerOverMap = !_showHelp && !IsOverPanel(point);
        if (_nodeDragKind is not null || _nodeDraggingSlider is not null)
        {
            ContinueNodePointer(point, e.KeyModifiers);
            InvalidateVisual();
            return;
        }

        if (_draggingStripName is not null)
        {
            // Полоска (тикет 98) едет за указателем.
            ContinueStripDrag(point);
            InvalidateVisual();
            return;
        }

        if (_draggingPanel is not null)
        {
            ContinuePanelDrag(point);
            InvalidateVisual();
            return;
        }

        if (!_dragging)
        {
            if (_node is null && _nodePointerOverMap)
            {
                // Призрак узла двигается вместе с указателем — кадр перерисовывается.
                InvalidateVisual();
            }

            return;
        }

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
            // Панорама во время анимации прерывает автоперенос: игрок взял управление (тикет 44).
            CancelLevelTransition();
            _camera.PanBy(delta);
        }

        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_draggingStripName is not null)
        {
            // Полоска (тикет 98): клик без движения — разворот панели.
            EndStripDrag();
            e.Pointer.Capture(null);
            e.Handled = true;
            InvalidateVisual();
            return;
        }

        if (_nodeDragKind is not null || _nodeDraggingSlider is not null)
        {
            // Драг узла и ручек (тикет 81) заканчивается без фиксации выбора.
            EndNodePointer();
            e.Pointer.Capture(null);
            e.Handled = true;
            InvalidateVisual();
            return;
        }

        if (_draggingPanel is not null)
        {
            EndPanelDrag();
            e.Pointer.Capture(null);
            e.Handled = true;
            InvalidateVisual();
            return;
        }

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
        // Колесо во время анимации прерывает автоперенос: игрок взял управление (тикет 44).
        CancelLevelTransition();
        _camera.ZoomAt(point, factor);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // Физическая клавиша (тикет 100): управление не зависит от раскладки.
        if (HandleKey(e.PhysicalKey))
        {
            e.Handled = true;
            InvalidateVisual();
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (!_manualKeysDown.Remove(e.PhysicalKey))
        {
            return;
        }

        // Отпускание клавиши ручного управления: rotate сбрасывает момент в автогашение,
        // дроссель замирает на текущей доле (hold) — реализация тикета 48.
        var released = true;
        switch (_keys.ActionFor(e.PhysicalKey))
        {
            case "rotate.left" when _manualRotateTorque == 1:
            case "rotate.right" when _manualRotateTorque == -1:
                _manualRotateTorque = 0;
                SubmitManualOrder(OrderKind.Rotate, new JsonObject { ["torque"] = 0 });
                break;
            case "throttle.up" or "throttle.down" when _manualThrottleHeld:
                _manualThrottleHeld = false;
                SubmitManualOrder(OrderKind.SetThrottle, new JsonObject { ["direction"] = "hold" });
                break;
            default:
                released = false;
                break;
        }

        if (released)
        {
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
            // Множитель инерции поворота — параметр прогона (тикет 69): Ironman — честная k = 1,
            // обычный запуск — аркадное умолчание из SimulationConfig.
            var config = new SimulationConfig();
            if (_ironman)
            {
                config = config with { AttitudeInertiaDivisor = 1 };
            }

            _simulation = Simulation.Create(_world, seed: 1, config);
            var sides = _world.Sides;
            var player = sides.FirstOrDefault(side => side.ShipId is not null) ?? sides[0];
            _playerSide = new SideId(player.Id);

            if (_radarOnStartup)
            {
                // Экспертный запуск: радар включается тем же приказом, что отдал бы игрок.
                // Кнопки сенсоров в спеке интерфейса нет, поэтому пока это аргумент запуска.
                _simulation.Submit(new Order
                {
                    Kind = OrderKind.Sensors,
                    Side = _playerSide,
                    Arguments = new JsonObject { ["radar"] = "active" },
                });
            }

            RefreshState();
            UpdateTargetSelection();
            CenterOnLevelFocus();
            _camera.SetMetersPerPixel(20_000);
            _dominantBody = _simulation.DominantBodyAt(_camera.CenterM);
            CaptureLevelAnchor();
            DrainEvents();
            // Датчик логирования (тикет 72): запуск сцены — сценарий, режимы, конфигурация.
            DiagnosticsLog.WriteStartup(
                $"scenario={_scenarioPath} ironman={_ironman} radar={_radarOnStartup} headless={_isHeadless} "
                + $"base={AppPaths.BaseDirectory} keybindings={AppPaths.FindUiFile("keybindings.json") ?? "<встроенные>"}");
        }
        catch (Exception exception) when (exception is ContentFormatException or IOException or UnauthorizedAccessException)
        {
            _startupError = $"Не удалось загрузить сценарий «{_scenarioPath}»: {exception.Message}";
        }
    }

    private void Tick()
    {
        System.Threading.Interlocked.Increment(ref _tickHeartbeat);
        var tickStartSec = RealTimeSec;
        var now = RealTimeSec;
        // Сырая дельта — для лога (тикет 72): именно реальный межкадровый промежуток
        // показывает зависание; кламп к 0,25 с оставил бы в логе 250 мс.
        var rawDelta = now - _lastRealTimeSec;
        var delta = Math.Clamp(rawDelta, 0, 0.25);
        _lastRealTimeSec = now;

        if (_simulation is null || _snapshot is null)
        {
            return;
        }

        _time.Ceiling = _simulation.WarpStatus(_playerSide);
        // Прореживание тиков программ (тикет 88): эффективный множитель темпа — вход ядра.
        _simulation.ScriptTickWarpMultiplier = _time.EffectiveMultiplier;

        if (_time.TargetGameTimeSec(_simulation.GameTimeSec, delta) is { } target)
        {
            var advanceStartSec = RealTimeSec;
            var result = _simulation.AdvanceTo(target);
            // Датчик логирования (тикет 72): длительность, число шагов, причина остановки.
            DiagnosticsLog.WriteDuration(
                _simulation.GameTimeSec,
                "advance",
                (RealTimeSec - advanceStartSec) * 1000,
                $"steps={result.StepCount} stop={result.Reason} warp={_time.EffectiveMultiplier.ToString("0.##", CultureInfo.InvariantCulture)}");
            DrainEvents();
            if (result.Reason != AdvanceStop.ReachedTarget)
            {
                if (result.Reason == AdvanceStop.Order && ReachedNodeOrderTime(result.ReachedGameTimeSec))
                {
                    // Узел манёвра (тикет 81, 94): расчёт «до события» останавливается у узла
                    // без паузы и без смены множителя — темпом игрок ведёт сам.
                    _time.StopUntilEvent();
                }
                else
                {
                    _time.Stopped(result.Reason);
                    _banner = _time.StopMessage;
                    _bannerUntil = now + 8;
                }
            }

            RefreshState();
        }

        HandleNodeExecution();

        UpdateDerivedWarnings(now);
        UpdateDominantBody(now);
        // Тело рамки прогноза (тикет 93): в живой игре фиксируется один раз — при старте или
        // загрузке, пока рамка ещё не определена. Доминирование и ближайшее тело в полёте
        // её не двигают: смена рамки — только включение уровня (SetLevel).
        if (!_isHeadless && _forecastFrameBodyId is null && OwnShip is not null)
        {
            UpdateForecastFrameBody(_level);
        }
        UpdateTargetSelection();
        UpdatePlanetAnchor(now);
        UpdateLevelTransition();
        FollowLevelAnchor();
        UpdateOrientation();

        // Прогноз скользит и достраивается каждый кадр: скольжение дёшево, а достройка идёт
        // в бюджете секунд реального времени на кадр — дроссель не нужен (тикет 50).
        UpdateShipPrediction();

        // Датчик логирования (тикет 72): полный кадр; дольше 1000 мс лог помечает предупреждением.
        DiagnosticsLog.WriteDuration(
            _simulation.GameTimeSec,
            "tick",
            (RealTimeSec - tickStartSec) * 1000,
            $"real_delta_ms={(rawDelta * 1000).ToString("0.0", CultureInfo.InvariantCulture)}");

        InvalidateVisual();
    }

    /// <summary>Ошибка загрузки сценария: в живом окне она рисуется на экран, в консоли — в лог.</summary>
    internal string? HeadlessStartupError => _startupError;

    /// <summary>
    /// Headless-приказ скриншота (--order): тот же приказ-данные, что отдаёт игрок, с той же
    /// стороной. Подразумевается подача до прогона времени (--time).
    /// </summary>
    internal bool TrySubmitHeadlessOrder(JsonObject orderNode, out string error)
    {
        error = string.Empty;
        if (_simulation is null)
        {
            error = "Simulation is not loaded.";
            return false;
        }

        if (orderNode["kind"] is not JsonValue kindValue || !kindValue.TryGetValue<string>(out var kindName))
        {
            error = "Order JSON must contain a string field 'kind'.";
            return false;
        }

        var kind = OrderKindNames.TryParse(kindName);
        if (kind is null)
        {
            error = $"Unknown order kind '{kindName}'.";
            return false;
        }

        double? atGameTimeSec = null;
        if (orderNode["at_game_time_sec"] is { } atNode)
        {
            if (atNode is not JsonValue atValue
                || !atValue.TryGetValue<double>(out var seconds)
                || !double.IsFinite(seconds)
                || seconds < 0)
            {
                error = "Order field 'at_game_time_sec' must be a non-negative finite number.";
                return false;
            }

            atGameTimeSec = seconds;
        }

        if (orderNode["arguments"] is { } argumentsNode && argumentsNode is not JsonObject)
        {
            error = "Order field 'arguments' must be a JSON object.";
            return false;
        }

        var unknownFields = orderNode
            .Select(pair => pair.Key)
            .Where(key => key is not ("kind" or "at_game_time_sec" or "arguments"))
            .ToList();
        if (unknownFields.Count > 0)
        {
            error = $"Unknown order fields: {string.Join(", ", unknownFields)}.";
            return false;
        }

        _simulation.Submit(new Order
        {
            Kind = kind.Value,
            Side = _playerSide,
            AtGameTimeSec = atGameTimeSec,
            Arguments = (JsonObject?)orderNode["arguments"]?.DeepClone(),
        });
        DrainEvents();
        RefreshState();
        return true;
    }

    /// <summary>
    /// Headless-вариант уровня вида и масштаба (--view, --mpp): как клавиши игрока, но без
    /// подсказок и баннеров — кадр скриншота остаётся чистым и воспроизводимым. Без явного
    /// --mpp масштаб подбирается правилами тикета 44 сразу, без анимации.
    /// </summary>
    internal void HeadlessSetView(ViewLevel level, double? metersPerPixel)
    {
        _level = level;
        // Тело рамки — по правилу уровня (тикет 93), фиксируется на время уровня.
        UpdateForecastFrameBody(level);
        _orientation = MapOrientation.Inertial;
        if (level == ViewLevel.Ship)
        {
            _camera.RotationRad = 0;
        }

        _planetAnchorId = PlanetAnchor()?.Id;
        CenterOnLevelFocus();
        if (metersPerPixel is { } mpp)
        {
            _camera.SetMetersPerPixel(mpp);
        }
        else if (TransitionTarget() is { } target)
        {
            _camera.SetMetersPerPixel(target.MetersPerPixel);
        }

        _levelTransition = null;
        CaptureLevelAnchor();
    }

    /// <summary>
    /// Один детерминированный кадр headless-драйвера: прогнать мир до <paramref name="targetGameTimeSec"/>
    /// циклом AdvanceTo (как в .scratch/tools/shapeprobe), затем — тот же апдейт-проход, что
    /// делает Tick живого окна, но на виртуальных часах. DispatcherTimer не участвует.
    /// </summary>
    /// <summary>
    /// Прогноз живой веткой (тикет 107, --live-frames N): N прогонов кадрового обновления
    /// с паузами на публикацию фоновых работников. Пауза обязательна: сходимость живого
    /// окна строится на том, что каждый кадр читает результат, опубликованный предыдущим.
    /// </summary>
    internal void RunLivePredictionFrames(int frames)
    {
        for (var i = 0; i < frames; i++)
        {
            UpdateShipPrediction();
            Thread.Sleep(40);
        }
    }

    internal void HeadlessAdvanceTo(double targetGameTimeSec)
    {
        _virtualTimeSec += 1.0 / 60;
        if (_simulation is null || _snapshot is null)
        {
            return;
        }

        // AdvanceTo может останавливаться раньше цели (Order, Detection, Resource): крутим
        // до цели, как это делает консоль. Опасности, ставящие живую игру на паузу, здесь
        // прогон не останавливают — детерминированность важнее интерактива.
        for (var i = 0; i < 100_000 && _simulation.GameTimeSec < targetGameTimeSec - 1e-9; i++)
        {
            var before = _simulation.GameTimeSec;
            var result = _simulation.AdvanceTo(targetGameTimeSec);
            DrainEvents();
            if (result.Reason == AdvanceStop.ReachedTarget
                || result.ReachedGameTimeSec >= targetGameTimeSec - 1e-9)
            {
                break;
            }

            if (result.ReachedGameTimeSec <= before + 1e-12)
            {
                // Время не двигается (BattleEnded и т. п.) — дальше не продвинуться.
                break;
            }
        }

        RefreshState();
        var now = RealTimeSec;
        UpdateDerivedWarnings(now);
        UpdateDominantBody(now);
        UpdateTargetSelection();
        UpdatePlanetAnchor(now);
        UpdateLevelTransition();
        FollowLevelAnchor();
        UpdateOrientation();
        UpdateShipPrediction();
    }

    private void RefreshState()
    {
        if (_simulation is null)
        {
            return;
        }

        var snapshot = _simulation.Snapshot();
        _snapshot = snapshot;
        _observation = _simulation.Observe(_playerSide);
    }

    private void UpdateShipPrediction()
    {
        if (_simulation is null || _observation?.OwnShip is not { } ship || ship.State.Destroyed)
        {
            _shipPrediction = null;
            _shipBallisticPrediction = null;
            _forecastDisplayHorizonSec = null;
            _plannedForecastDisplayHorizonSec = null;
            ClearNodePreview();
            return;
        }

        // Горизонт прогноза (тикеты 19, 52, 53, 101, 105). Экранная ветка «за край экрана плюс ещё
        // экран» остаётся оценкой достаточности: на замкнутой орбите она нижняя граница, а
        // замыкание 1,05 периода — как раньше. Правило периода зависит от тела рамки линии
        // (тикет 93): в рамке звезды (гелиоцентрический уровень) период — солнечный, и по
        // требованию 2 тикета 101 он берётся не кеплеровской оценкой, а из самих узлов
        // численного прогноза — повторным прохождением долготы якоря (для плановой линии —
        // финального узла, ведь орбита после маневра другая). Кеплеровский период солнечной
        // орбиты снимка остаётся только seed расчётного горизонта. Тикет 105: корабль,
        // доминируемый планетой с замкнутой орбитой вокруг нее (эпицикл в рамке звезды),
        // меряет виток планетой, а не Солнцем — полный солнечный виток такого корабля
        // требует года интегрирования с планетным шагом (миллионы шагов против потолка
        // 200 000 на вызов) и зависал в цикле продления headless-кадра; правило периода
        // совпадает с рамкой тела (ForecastHorizon.ClosedPeriodSec). Численный солнечный
        // виток из узлов остается для кораблей, доминируемых звездой: у них шаг
        // интегрирования задает звезда (предел 6 ч) и год дуги стоит сотни шагов. В рамке
        // тела — прежнее правило: планетный период, иначе солнечный (тикет 56); на отлётной
        // траектории от тела при сохранной связи со звездой линия замыкается солнечным
        // эллипсом (тикет 53). Незамкнутая орбита — гипербола: расчётный горизонт дотягивается
        // до края экрана (экранная ветка) с предохранителем-потолком, отображаемого горизонта
        // нет — линия рисуется целиком.
        var starId = Bodies.FirstOrDefault(body => body.IsStar)?.Id;
        var frameBodyId = ForecastFrameBodyId();
        var solarFrame = starId is not null && frameBodyId == starId;
        var planetBound = ForecastHorizon.PlanetBound(ship, starId);
        var solarNumericRule = solarFrame && !planetBound;
        var solarPlanetRule = solarFrame && planetBound;
        var horizonPeriodSec = ForecastHorizon.ClosedPeriodSec(ship, starId);
        var goalSec = 30 * 86_400.0;
        var speedMS = RelativeVelocity(ship).Length;
        // Отображаемый горизонт по умолчанию — нет (гипербола, нулевая скорость без орбиты):
        // рисуется весь расчётный прогноз.
        _forecastDisplayHorizonSec = null;
        // Плановая линия замыкается по финальной орбите маневра (тикет 64): оценка — период
        // орбиты финального узла опубликованного прогноза (в живом режиме сходимость по
        // кадрам, в headless — до фиксированной точки ниже).
        var plannedEstimate = FinalPlannedOrbit();
        _plannedForecastDisplayHorizonSec = plannedEstimate.PeriodSec;
        if (speedMS > 1e-6)
        {
            var screenSpanM = ScreenSpanM();
            // Отображаемый горизонт (тикеты 60, 63, 101, 105): в рамке тела баллистическая линия
            // рисует ровно один виток текущей орбиты, плановая — ровно один виток финальной
            // (тикет 64); гипербола рисуется целиком. В рамке звезды для корабля, доминируемого
            // звездой, период для витка берётся из опубликованных узлов (требование 2 тикета
            // 101); для корабля, доминируемого планетой (тикет 105) — тот же планетный виток,
            // что и в рамке тела. До первой численной оценки (и на гиперболе) отображаемого
            // горизонта нет — линия рисуется целиком и сходится по кадрам, как плановая
            // в тикете 64. Расчёт обязан покрыть замыкание обеих линий.
            if (solarNumericRule)
            {
                _forecastDisplayHorizonSec = _shipBallisticPrediction is { } ballistic
                    ? ForecastHorizon.RevolutionPeriodSecFromAnchor(
                        ballistic.Nodes, ballistic.AnchorGameTimeSec)
                    : null;
                _plannedForecastDisplayHorizonSec = _shipPrediction is { } planned
                    ? ForecastHorizon.RevolutionPeriodSecFromAnchor(
                        planned.Nodes, planned.AnchorGameTimeSec)
                    : null;
            }
            else
            {
                _forecastDisplayHorizonSec = ForecastHorizon.DisplayHorizonSec(horizonPeriodSec);
            }

            // Правило экранной ветки для планетно-доминируемого корабля в рамке звезды
            // (тикеты 105, 107) — внутри единой точки входа ForecastHorizon.HorizonGoalSec.
            goalSec = ClosedHorizonGoalSec(
                ship, starId, frameBodyId, screenSpanM, speedMS, horizonPeriodSec, plannedEstimate);
            // Числовой виток может оказаться шире кеплеровского seed (эпициклы, интерполяция):
            // расчётный горизонт дотягивается до него с запасом — в живом режиме сходится за
            // кадр-два повторной подачей задания, в headless добивает цикл продления ниже.
            if (solarNumericRule)
            {
                var numericPeriodSec = Math.Max(
                    _forecastDisplayHorizonSec ?? 0,
                    _plannedForecastDisplayHorizonSec ?? 0);
                if (numericPeriodSec > 0)
                {
                    goalSec = Math.Max(goalSec, numericPeriodSec * 1.1);
                }
            }
        }
        else if (horizonPeriodSec is { } periodSec)
        {
            // Скорость почти нулевая: экранная ветка бесконечна по смыслу, но линия
            // обязана рисовать один виток, как и при живой скорости (тикет 60); плановая —
            // один виток финальной орбиты (тикет 64). Та же единая точка входа с нулевой
            // экранной веткой.
            goalSec = ClosedHorizonGoalSec(ship, starId, frameBodyId, 0, 0, periodSec, plannedEstimate);
            _forecastDisplayHorizonSec = periodSec;
        }

        var goal = Math.Max(60, goalSec);

        // Узел манёвра (тикет 81): расчётный горизонт обязан покрыть обе линии — время до узла
        // и один период орбиты после узла. При поданном плане плановая линия рисует ровно
        // этот горизонт, баллистическая дотягивается до узла, чтобы обе прошли через его точку.
        if (NodeForecastHorizonSec() is { } nodeHorizonSec)
        {
            goal = Math.Max(goal, nodeHorizonSec * 1.05);
            // Отсечка плановой линии только поднимается (тикет 107, дефект A): затирание
            // узловым горизонтом сбрасывало её до узла+виток после узла даже тогда, когда
            // оценка финальной орбиты плана уже доросла до полного солнечного витка, —
            // уходящий в план маневр в гелио оставался без солнечного участка линии.
            if (_nodeInPlan)
            {
                _plannedForecastDisplayHorizonSec = Math.Max(
                    _plannedForecastDisplayHorizonSec ?? 0, nodeHorizonSec);
            }

            if (_forecastDisplayHorizonSec is { } ballisticHorizon
                && ballisticHorizon < nodeHorizonSec)
            {
                _forecastDisplayHorizonSec = nodeHorizonSec;
            }
        }

        // Горизонт обязан покрыть конец маневра (тикет 91): пока расчёт не шагнул за отсечку,
        // период финальной орбиты по последнему узлу — период недожатой орбиты, и продление
        // горизонта ползёт на 1,05 за попытку, оставляя плановую линию обрывочной. Оценка
        // конца — начало прожига плюс остаток Δv на полной тяге с запасом (точность оценки
        // не критична: недобор покрывает удвоение горизонта в цикле продления ниже).
        const double BurnEndReserveSec = 120;
        const double ManeuverCoverageSec = 3600;
        const double MinThrustAccelerationMPerS2 = 0.01;
        if (ship.State.Maneuver is { Phase: not ManeuverPhase.Completed } activeManeuver
            && _snapshot is { } goalSnapshot)
        {
            var burnEndEstimateSec = Math.Max(activeManeuver.StartTimeSec, goalSnapshot.GameTimeSec)
                + (activeManeuver.DeltaVRemainingMS
                    / Math.Max(MinThrustAccelerationMPerS2, ship.Performance.FullThrustAccelerationMPerS2))
                + BurnEndReserveSec;
            goal = Math.Max(goal, (burnEndEstimateSec - goalSnapshot.GameTimeSec) + ManeuverCoverageSec);
        }

        try
        {
            // События предрасчёта ищутся для тела: панель «События» показывает минимальные
            // сближения, а панель «Навигация» — время до минимума. Если цель — трек, его будущая
            // траектория неизвестна, поэтому сближение считается с выбранным телом карты.
            var approachBodyId = TargetBody()?.Id ?? _dominantBody?.Id;
            // Пределы продления горизонта при незавершённом маневре (тикеты 91, 107):
            // headless доводит синхронным циклом, живое окно — удвоением задания по кадрам.
            const double ExtensionFloorSec = 7200;
            const double ExtensionCapSec = 10 * 86400;
            var useSyncPredictionBranch = _isHeadless && !_livePrediction;
            if (useSyncPredictionBranch)
            {
                // Headless-скриншот детерминирован: прогноз считается синхронно на потоке
                // драйвера, в режиме --settle-prediction — до полного горизонта (тикет 51).
                var wallClockBudgetSec = _settlePrediction
                    ? (double?)null
                    : SimulationConfig.Default.ShipPredictionWallClockBudgetSec;
                Func<double> wallClockSec = _realTimeSec;
                // Тело рамки обеих линий — по уровню вида (тикет 93), зафиксированное при
                // включении уровня; значение посчитано выше как frameBodyId.
                void ComputeForecasts(double horizonGoalSec)
                {
                    _shipPrediction = approachBodyId is null
                        ? _simulation.PredictShip(
                            _playerSide,
                            horizonGoalSec,
                            stepBudget: null,
                            wallClockBudgetSec,
                            wallClockSec,
                            frameBodyId: frameBodyId)
                        : _simulation.PredictShip(
                            _playerSide,
                            horizonGoalSec,
                            approachBodyId,
                            stepBudget: null,
                            wallClockBudgetSec,
                            wallClockSec,
                            frameBodyId: frameBodyId);
                    // Баллистическая линия (тикет 58): без тела сближения; тело рамки то же.
                    _shipBallisticPrediction = _simulation.PredictShipBallistic(
                        _playerSide,
                        horizonGoalSec,
                        stepBudget: null,
                        wallClockBudgetSec,
                        wallClockSec,
                        frameBodyId: frameBodyId);
                }

                ComputeForecasts(goal);
                // Плановая линия замыкается по финальной орбите (тикет 64): прогноз синхронный,
                // доводим расчётный горизонт до фиксированной точки — период финального узла
                // пересчитывается по свежепосчитанному прогнозу, и если орбита шире, горизонт
                // и отображаемый период плановой линии продлеваются. Пока последний узел внутри
                // маневра, период по нему — период недожатой орбиты: горизонт удваивается,
                // и период в фиксированную точку не идёт (тикет 91). Критерий продолжения —
                // только флаг NeedsHorizonExtension; оценка конца маневра выше лишь сеет goal.
                const int HorizonExtensionAttempts = 12;
                for (var attempt = 0; attempt < HorizonExtensionAttempts && _shipPrediction is { } iteration; attempt++)
                {
                    if (iteration.Nodes.Count == 0)
                    {
                        break;
                    }

                    var lastNode = iteration.Nodes[^1];
                    if (NodePostOrbit.NeedsHorizonExtension(iteration))
                    {
                        goal = ForecastHorizon.ExtendGoalSec(goal, ExtensionFloorSec, ExtensionCapSec);
                        ComputeForecasts(goal);
                        continue;
                    }

                    // Числовой виток в рамке звезды (тикеты 101, 105): обе линии меряются первым
                    // повторным прохождением долготы якоря. Корабль, доминируемый планетой,
                    // меряется планетой (тикет 105) и проходит ниже — по периоду финальной
                    // орбиты. Кеплеровский seed замкнут, а пересечение не найдено — горизонт
                    // не дотянул до витка, продлеваем; найденный период шире горизонта — тоже
                    // продлеваем. У гиперболы (seed незамкнут) пересечения нет — линия
                    // рисуется целиком.
                    if (solarNumericRule)
                    {
                        var ballisticNumericSec = _shipBallisticPrediction is { } numericBallistic
                            ? ForecastHorizon.RevolutionPeriodSecFromAnchor(
                                numericBallistic.Nodes, numericBallistic.AnchorGameTimeSec)
                            : null;
                        var plannedNumericSec = ForecastHorizon.RevolutionPeriodSecFromAnchor(
                            iteration.Nodes, iteration.AnchorGameTimeSec);
                        _forecastDisplayHorizonSec = ballisticNumericSec;
                        _plannedForecastDisplayHorizonSec = plannedNumericSec;
                        var numericPeriodSec = Math.Max(ballisticNumericSec ?? 0, plannedNumericSec ?? 0);
                        var closedSeedSec = Math.Max(
                            ship.SolarOrbit.PeriodSec ?? 0,
                            plannedEstimate.PeriodSec ?? 0);
                        if (numericPeriodSec > goal / 1.05)
                        {
                            goal = numericPeriodSec * 1.15;
                            ComputeForecasts(goal);
                            continue;
                        }

                        if (numericPeriodSec <= 0 && closedSeedSec > 0)
                        {
                            goal = Math.Min(
                                Math.Max(goal * 1.5, closedSeedSec * 1.15),
                                SimulationConfig.Default.ShipPredictionHyperbolicHorizonMaxSec);
                            ComputeForecasts(goal);
                            continue;
                        }

                        break;
                    }

                    var finalPeriodSec = _simulation.ClosedOrbitPeriodSecForState(
                        lastNode.State, lastNode.GameTimeSec);
                    if (finalPeriodSec is not { } periodValue
                        || periodValue <= (_plannedForecastDisplayHorizonSec ?? 0) * 1.001)
                    {
                        break;
                    }

                    _plannedForecastDisplayHorizonSec = periodValue;
                    goal = Math.Max(goal, periodValue * 1.05);
                    ComputeForecasts(goal);
                }

                // Предпросмотр узла (тикет 81): синхронная линия пунктиром до «в план».
                UpdateNodePreviewHeadless(goal);
            }
            else
            {
                // Живое продление горизонта (тикет 107, дефект A): те же правила, что в
                // синхронном цикле headless-ветки выше. Пока последний узел опубликованного
                // прогноза внутри незавершённого маневра, период по нему — период недожатой
                // орбиты (тикет 91), и оценка FinalPlannedOrbit зацикливает горизонт на
                // планетном витке: уходящий в план маневр в гелио-виде оставался без
                // солнечного участка плановой линии. Наращиваем задание удвоением —
                // сходимость по кадрам через фонового работника.
                if (_shipPrediction is { } published
                    && published.Nodes.Count > 0
                    && NodePostOrbit.NeedsHorizonExtension(published))
                {
                    goal = ForecastHorizon.ExtendGoalSec(goal, ExtensionFloorSec, ExtensionCapSec);
                }

                // Живое окно (тикет 52): интеграл вынесен из кадрового цикла. Здесь только
                // снимается задание — состояние, поколение и горизонт фиксируются разом на
                // потоке интерфейса, а фоновый поток считает прогноз на собственном кэше
                // и публикует результат атомарной заменой ссылки.
                _forecastWorker ??= new ForecastWorker(prediction => Volatile.Write(ref _shipPrediction, prediction));
                _ballisticForecastWorker ??= new ForecastWorker(
                    prediction => Volatile.Write(ref _shipBallisticPrediction, prediction));

                void CaptureAndSubmit(string kind, Func<ShipForecastJob> capture, ForecastWorker worker)
                {
                    var captureStartSec = RealTimeSec;
                    var job = capture();
                    DiagnosticsLog.WriteDuration(
                        _simulation.GameTimeSec,
                        "forecast_capture",
                        (RealTimeSec - captureStartSec) * 1000,
                        $"kind={kind} horizon_end={goal.ToString("0.###", CultureInfo.InvariantCulture)}");
                    worker.Submit(job);
                }

                CaptureAndSubmit(
                    "planned",
                    () => _simulation.CaptureShipForecastJob(
                        _playerSide,
                        approachBodyId,
                        goal,
                        _snapshot?.StateHash ?? string.Empty,
                        // Часы интерфейса: фоновое продление идёт в бюджете секунд реального
                        // времени (тикет 56), первый кадр получает префикс линии сразу.
                        _realTimeSec,
                        // Тело рамки — по уровню вида (тикет 93).
                        frameBodyId: ForecastFrameBodyId()),
                    _forecastWorker);
                CaptureAndSubmit(
                    "ballistic",
                    () => _simulation.CaptureBallisticShipForecastJob(
                        _playerSide,
                        goal,
                        _snapshot?.StateHash ?? string.Empty,
                        _realTimeSec,
                        frameBodyId: ForecastFrameBodyId()),
                    _ballisticForecastWorker);

                // Предпросмотр узла (тикет 81): фоновый работник пунктирной линии до «в план».
                UpdateNodePreviewLive(goal, _snapshot?.StateHash ?? string.Empty);
            }

            _predictionError = null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            _shipPrediction = null;
            _shipBallisticPrediction = null;
            _forecastDisplayHorizonSec = null;
            _plannedForecastDisplayHorizonSec = null;
            _predictionError = exception.Message;
        }
    }

    /// <summary>
    /// Орбита на финальном узле опубликованного планового прогноза (тикет 64): оценка
    /// конечной орбиты маневра, пока свежий прогноз не посчитан. HasEstimate=false —
    /// опубликованного прогноза нет; PeriodSec=null при HasEstimate=true — финальная
    /// орбита незамкнута (маневр уводит на гиперболу).
    /// </summary>
    private (double? PeriodSec, bool HasEstimate) FinalPlannedOrbit()
    {
        var prediction = _shipPrediction;
        if (prediction is null || prediction.Nodes.Count == 0)
        {
            return (null, false);
        }

        var last = prediction.Nodes[^1];
        return (_simulation?.ClosedOrbitPeriodSecForState(last.State, last.GameTimeSec), true);
    }

    /// <summary>
    /// Расчётный горизонт обеих линий прогноза (тикет 64): экранная ветка и замыкания
    /// 1,05 периода текущей и финальной орбит; если ни одна орбита не замкнута — гипербола
    /// (тикет 101): экранная ветка до края видимой области с нижним полом и потолком
    /// <c>ShipPredictionHyperbolicHorizonMaxSec</c> — предохранителем расчёта.
    /// Смешанный случай — маневр уводит с замкнутой орбиты на гиперболу: плановая линия
    /// рисуется целиком, поэтому расчёт продлевается до потолка. Правило рамки звезды
    /// (тикеты 105, 107) — внутри единой точки входа <see cref="ForecastHorizon.HorizonGoalSec"/>.
    /// </summary>
    private double ClosedHorizonGoalSec(
        KosmoBoy.Sim.ShipSnapshot ship,
        string? starId,
        string? frameBodyId,
        double screenSpanM,
        double relativeSpeedMS,
        double? currentPeriodSec,
        (double? PeriodSec, bool HasEstimate) plannedEstimate)
    {
        if (_simulation is not { } simulation)
        {
            return relativeSpeedMS > 1e-6 ? (screenSpanM * 2) / relativeSpeedMS : 0;
        }

        // Единая формула горизонта (тикеты 104, 107): ForecastHorizon.HorizonGoalSec.
        // Потолок гиперболы — предохранитель расчёта (тикет 101).
        var hyperbolicCeilingSec = Math.Clamp(
            simulation.HyperbolicForecastCeilingSec(_playerSide),
            HyperbolicHorizonFloorSec,
            SimulationConfig.Default.ShipPredictionHyperbolicHorizonMaxSec);
        return ForecastHorizon.HorizonGoalSec(
            ship,
            starId,
            frameBodyId,
            screenSpanM,
            relativeSpeedMS,
            currentPeriodSec,
            plannedEstimate.PeriodSec,
            plannedEstimate.HasEstimate,
            hyperbolicCeilingSec);
    }

    /// <summary>Экранный размах по большей стороне окна, метры (тикет 52).</summary>
    private double ScreenSpanM()
    {
        var viewportWidth = Bounds.Width > 0 ? Bounds.Width : 1280;
        var viewportHeight = Bounds.Height > 0 ? Bounds.Height : 720;
        return Math.Max(viewportWidth, viewportHeight) * _camera.MetersPerPixel;
    }

    /// <summary>
    /// Конец отображаемого горизонта прогноза (тикет 60): на замкнутой орбите — «якорь + P»
    /// (ровно один виток), иначе конец расчётного горизонта. Панель состояния показывает
    /// именно отображаемую длину плановой линии (тикет 64).
    /// </summary>
    private double DisplayedPredictionEndSec()
    {
        if (_shipPrediction is not { } prediction)
        {
            return 0;
        }

        return _plannedForecastDisplayHorizonSec is { } displaySec
            ? prediction.AnchorGameTimeSec + displaySec
            : prediction.HorizonEndGameTimeSec;
    }

    /// <summary>
    /// Предупреждения из чисел, а не из событий: иссякающее топливо видно раньше, чем двигатель
    /// встанет. Уровень — «внимание»: дозаправки нет, но приказ ещё можно изменить.
    /// </summary>
    private void UpdateDerivedWarnings(double now)
    {
        if (_observation?.OwnShip is not { } ship)
        {
            return;
        }

        var performance = ship.Performance;
        if (performance.MainPropellantCapacityKg > 0
            && performance.MainPropellantKg > 0
            && performance.MainPropellantKg / performance.MainPropellantCapacityKg < WarningRules.LowFuelShare
            && now - _lowFuelWarnedAt > 60)
        {
            _lowFuelWarnedAt = now;
            AddWarning(
                WarningLevel.Attention,
                $"Топливо на исходе: {Formatting.Share(performance.MainPropellantKg, performance.MainPropellantCapacityKg)} маршевых баков.",
                _snapshot?.GameTimeSec ?? 0,
                now);
        }

        if (performance.RcsPropellantCapacityKg > 0
            && performance.RcsPropellantKg > 0
            && performance.RcsPropellantKg / performance.RcsPropellantCapacityKg < WarningRules.LowFuelShare
            && now - _lowRcsWarnedAt > 60)
        {
            _lowRcsWarnedAt = now;
            AddWarning(
                WarningLevel.Attention,
                $"RCS-топливо на исходе: {Formatting.Share(performance.RcsPropellantKg, performance.RcsPropellantCapacityKg)} баков.",
                _snapshot?.GameTimeSec ?? 0,
                now);
        }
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
            // Доминирующее тело — точка отсчёта панели «Навигация» и подсказок; камеру оно
            // не двигает. Тело рамки прогноза с тикета 59 выбирается по уровню вида
            // (ForecastFrameBodyId). Якорь планетного уровня — ближайшая планета,
            // за сменой якоря следит UpdatePlanetAnchor (тикет 44).
            _dominantHint = $"Доминирующее тело сменилось: {previous.Name} → {dominant.Name}. Камера не двигается.";
            _dominantHintUntil = now + 7;
        }

        _dominantBody = dominant;
    }

    /// <summary>
    /// Тело рамки обеих линий прогноза по уровню вида (тикет 93, решения тикета 92): корабельный
    /// уровень — ближайшее к кораблю тело карты (любое, включая звезду), планетный — доминирующее
    /// тело корабля, гелиоцентрический — звезда системы. Вызывается только в момент включения
    /// уровня (SetLevel, HeadlessSetView) и один раз при старте/загрузке живой игры: в полёте
    /// рамка не пересчитывается — смена доминирования и ближайшего тела её не двигают.
    /// </summary>
    private void UpdateForecastFrameBody(ViewLevel level)
    {
        var ship = OwnShip;
        _forecastFrameBodyId = level switch
        {
            ViewLevel.Ship when ship is not null =>
                LevelFitMath.NearestBody(Bodies, ship.State.Motion.PositionM)?.Id,
            ViewLevel.Planet => ship?.DominantBodyId,
            ViewLevel.Heliocentric => Bodies.FirstOrDefault(body => body.IsStar)?.Id,
            _ => _forecastFrameBodyId,
        };
    }

    /// <summary>
    /// Тело рамки линий прогноза — снятое при последнем включении уровня
    /// (см. <see cref="UpdateForecastFrameBody"/>); null — ещё не определено.
    /// </summary>
    private string? ForecastFrameBodyId() => _forecastFrameBodyId;

    /// <summary>
    /// Конвенция рисования прогноза (тикет 82, п. 15 решений тикета 80): на гелиоцентрическом
    /// уровне узлы рисуются в абсолютных координатах — планетные дуги следуют за планетой по её
    /// эфемеридным позициям в моменты узлов («дуга следует за планетой»), и стыки с солнечной
    /// дугой непрерывны. На корабельном и планетном уровнях дуга в рамке планеты, как и до
    /// тикета 82, стоит вокруг текущей позиции тела рамки («тело сейчас» + относительное
    /// положение узла) — без манёвров кадры побитово прежние.
    /// </summary>
    private bool ForecastFollowsEphemeris => _level == ViewLevel.Heliocentric;

    /// <summary>
    /// Экранная (мировая) позиция узла прогноза по конвенции уровня вида
    /// (<see cref="ForecastFollowsEphemeris"/>): гелиовид — абсолютная позиция узла,
    /// планетный и корабельный — тело рамки «сейчас» + относительное положение.
    /// </summary>
    private Vec2 ForecastNodeWorld(ShipPredictionNode node, BodySnapshot? frameBody) =>
        ForecastFollowsEphemeris || frameBody is null
            ? node.State.Motion.PositionM
            : frameBody.PositionM + node.RelativePositionM;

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

        if (_anchorPositionM is { } previous
            && _levelTransition is null)
        {
            var delta = focus - previous;
            if (delta.LengthSquared > 0)
            {
                _camera.CenterM += delta;
            }
        }

        _anchorPositionM = focus;
    }

    /// <summary>
    /// Событие привязки камеры (тикет 95): смена уровня, перенос на якорь, конец перехода.
    /// Ручной сдвиг сбрасывается — камера снова в режиме слежения, зум идёт к центру.
    /// </summary>
    private void CaptureLevelAnchor()
    {
        _anchorPositionM = LevelFocusPoint();
        _camera.ClearManualOffset();
    }

    private void UpdateOrientation()
    {
        if (_level != ViewLevel.Ship || _orientation == MapOrientation.Inertial || _observation?.OwnShip is not { } ship)
        {
            return;
        }

        var progradeDirectionRad = RelativeVelocityDirection(ship);
        var facingAngleRad = ship.State.AngleRad;

        // «Вверх» на экране — это поворот мира на π/2 минус опорное направление режима:
        // после поворота вектор смотрит в +Y мира, а экранная ось Y направлена вниз.
        // Неопределённый опорный угол (NaN) оставляет камеру в прежнем повороте.
        var rotationRad = OrientationMath.RotationRad(_orientation, progradeDirectionRad, facingAngleRad);
        if (double.IsNaN(rotationRad))
        {
            return;
        }

        _camera.RotationRad = rotationRad;
    }

    private double RelativeVelocityDirection(ShipSnapshot ship)
    {
        var velocity = RelativeVelocity(ship);
        return velocity.LengthSquared > 0 ? Math.Atan2(velocity.Y, velocity.X) : double.NaN;
    }

    /// <summary>
    /// Забрать события движка и разложить их по трём уровням. Журнал и предупреждения — это
    /// картина игрока, а не протокол мира: события чужой стороны в журнал не попадают, кроме
    /// обнаружения нас противником — по спеке «вход в зону обнаружения» это опасность.
    /// </summary>
    private void DrainEvents()
    {
        if (_simulation is null)
        {
            return;
        }

        var now = RealTimeSec;
        foreach (var simEvent in _simulation.DrainEvents())
        {
            var ownSide = simEvent.Side is null || simEvent.Side == _playerSide;
            if (!ownSide)
            {
                // Чужое обнаружение — единственное чужое событие, о котором игрок узнаёт:
                // факт обнаружения нельзя отменить, поэтому это опасность, а не «внимание».
                if (simEvent.Kind == SimEventKind.TrackDetected)
                {
                    ReportForeignContact(simEvent, now);
                }

                continue;
            }

            var level = WarningRules.ForPlayerEvent(simEvent.Kind);

            // Узел манёвра (тикет 81): журнал — только физика. Подача приказов узла, правки,
            // отмена и ускорения в журнал не пишутся: замену приказов и применение узла гасим.
            if (simEvent.Kind == SimEventKind.OrderReplaced
                && _nodeSuppressOrderReplaced)
            {
                _nodeSuppressOrderReplaced = false;
                continue;
            }

            if (simEvent.Kind == SimEventKind.OrderApplied
                && _nodeOwnOrderApplied.Any(own =>
                    simEvent.OrderKind == own.Kind
                    && Math.Abs(simEvent.GameTimeSec - own.TimeSec) <= 1))
            {
                continue;
            }

            var text = JournalText.For(simEvent.Kind, simEvent.KindName, simEvent.Message);
            AddJournal(simEvent.GameTimeSec, simEvent.KindName, text, level);
            AddWarning(level, text, simEvent.GameTimeSec, now);

            // Свои приманки игрок знает по своим же событиям — это не чтение истины.
            if (simEvent.Kind == SimEventKind.DecoyLaunched)
            {
                _liveDecoys++;
            }
            else if (simEvent.Kind == SimEventKind.DecoyExpired)
            {
                _liveDecoys = Math.Max(0, _liveDecoys - 1);
            }
        }
    }

    /// <summary>
    /// Противник завёл трек. Если своих приманок в поле нет, контакт мог быть только нами —
    /// это необратимо и потому опасность. Если приманка горит, различить нельзя: предупреждаем
    /// уровнем «внимание», чтобы не пугать игрока зря.
    /// </summary>
    private void ReportForeignContact(SimEvent simEvent, double now)
    {
        var (level, text) = _liveDecoys == 0
            ? (WarningLevel.Danger, "Противник обнаружил нас: факт обнаружения уже не отменить.")
            : (WarningLevel.Attention,
                $"Противник обнаружил контакт: возможно, нашу приманку (в поле {_liveDecoys}).");

        AddJournal(simEvent.GameTimeSec, simEvent.KindName, text, level);
        AddWarning(level, text, simEvent.GameTimeSec, now);
    }

    /// <summary>Опасность на экране: баннер, остановка времени и метка на карте.</summary>
    private void AddWarning(WarningLevel level, string text, double gameTimeSec, double now)
    {
        if (level == WarningLevel.Information)
        {
            return;
        }

        _warnings.Add(new Warning(level, text, gameTimeSec, now));
        if (_warnings.Count > 40)
        {
            _warnings.RemoveRange(0, _warnings.Count - 40);
        }

        if (level != WarningLevel.Danger)
        {
            // «Внимание» живёт в статусе, журнале и иконке у края: баннер — только для опасности.
            return;
        }

        _banner = $"ОПАСНОСТЬ: {text}";
        _bannerUntil = now + 10;
        _dangerText = text;
        _dangerUntil = now + 10;

        // Опасность сбрасывает темп к ×1 (тикет 94): без паузы, чтобы бой продолжал идти,
        // но разбираться с ней на максимальном ускорении бессмысленно.
        _time.RunAtBaseSpeed();
    }

    private void AddJournal(double gameTimeSec, string kind, string message, WarningLevel severity)
    {
        _journal.Add(new JournalEntry(gameTimeSec, kind, message, severity));
        if (_journal.Count > 200)
        {
            _journal.RemoveRange(0, _journal.Count - 200);
        }
    }

    /// <summary>
    /// Цель: трек, если он есть и выбран вручную, иначе ближайший трек, иначе ближайшее тело.
    /// Автовыбор цели не считается приказом и мир не меняет; ручной выбор живёт до потери трека.
    /// </summary>
    private void UpdateTargetSelection()
    {
        if (OwnShip is not { } ship || _observation is null)
        {
            return;
        }

        var tracks = _observation.Sensors.Tracks;
        if (_targetIsManual && _targetTrackId is { } selectedId)
        {
            if (tracks.Any(track => track.Id == selectedId))
            {
                return;
            }

            // Ручная цель-трек потеряна: возвращаем автовыбор и говорим об этом уровнем «внимание».
            AddWarning(
                WarningLevel.Attention,
                $"Цель потеряна: трек {selectedId} пропал из картины.",
                _observation.GameTimeSec,
                RealTimeSec);
            _targetTrackId = null;
            _targetIsManual = false;
        }

        if (!_targetIsManual && tracks.Count > 0)
        {
            var nearestId = tracks
                .OrderBy(track => track.RangeM ?? double.PositiveInfinity)
                .ThenBy(track => track.Id)
                .First()
                .Id;
            if (_targetTrackId != nearestId)
            {
                _targetTrackId = nearestId;
            }
        }

        if (_targetBodyId is null || Bodies.All(body => body.Id != _targetBodyId))
        {
            var position = ship.State.Motion.PositionM;
            _targetBodyId = (Bodies
                                 .Where(body => !body.IsStar)
                                 .OrderBy(body => body.PositionM.DistanceTo(position))
                                 .FirstOrDefault()
                             ?? Bodies.FirstOrDefault())
                ?.Id;
        }
    }

    /// <summary>Выбранный трек; null — цель сейчас тело карты или контактов нет.</summary>
    private TrackSnapshot? TargetTrack()
    {
        if (_targetTrackId is not { } id)
        {
            return null;
        }

        return _observation?.Sensors.Tracks.FirstOrDefault(track => track.Id == id);
    }

    private void SelectObjectAt(Point point)
    {
        if (_observation is null)
        {
            return;
        }

        // Сначала треки: они мельче тел и на карте важнее.
        var bestTrack = -1;
        var bestTrackDistance = 20.0;
        foreach (var track in _observation?.Sensors.Tracks ?? [])
        {
            if (TrackPosition(track) is not { } position)
            {
                continue;
            }

            var distance = Vector.Distance(point, _camera.WorldToScreen(position));
            if (distance < bestTrackDistance)
            {
                bestTrackDistance = distance;
                bestTrack = track.Id;
            }
        }

        if (bestTrack >= 0)
        {
            _targetTrackId = bestTrack;
            _targetIsManual = true;
            _targetBodyId = null;
            _banner = $"Цель: трек {bestTrack}.";
            _bannerUntil = RealTimeSec + 3;
            return;
        }

        BodySnapshot? bestBody = null;
        var bestDistance = 18.0;
        foreach (var body in Bodies)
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
            _targetTrackId = null;
            _targetIsManual = true;
            _banner = $"Цель: {bestBody.Name}.";
            _bannerUntil = RealTimeSec + 3;
        }
    }

    private void SetLevel(ViewLevel level)
    {
        // Тело рамки пересчитывается при каждом включении уровня (тикет 93): и при ручной
        // смене, и при повторном нажатии клавиши текущего уровня — до раннего выхода.
        // Правило уровня — по НОВОМУ уровню, поэтому уровень передаётся явно.
        UpdateForecastFrameBody(level);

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

        _planetAnchorId = PlanetAnchor()?.Id;
        // Смена уровня переносит камеру на якорь и подбирает масштаб (тикет 44); вращение
        // не анимируется: смена уровня задаёт инерциальный вид.
        BeginLevelTransition();
        _orientationHint = $"Уровень вида: {level.Russian()}. Камера на якоре, масштаб подобран.";
        _orientationHintUntil = RealTimeSec + 3;
    }

    private void CenterOnLevelFocus()
    {
        if (_observation is null)
        {
            return;
        }

        var point = LevelFocusPoint();
        if (point is { } world)
        {
            _levelTransition = null;
            _camera.CenterM = world;
            CaptureLevelAnchor();
        }
    }

    private Vec2? LevelFocusPoint()
    {
        if (_observation is null)
        {
            return null;
        }

        return _level switch
        {
            ViewLevel.Ship => _observation.OwnShip?.State.Motion.PositionM,
            ViewLevel.Planet => PlanetAnchor()?.PositionM ?? _dominantBody?.PositionM,
            ViewLevel.Heliocentric => Bodies.FirstOrDefault(body => body.IsStar)?.PositionM ?? Vec2.Zero,
            _ => null,
        };
    }

    /// <summary>
    /// Якорь планетного уровня (тикет 44) — ближайшая к кораблю планета: тело карты без IsStar
    /// с минимальным расстоянием центр–центр; при равенстве — меньший Id. Планет нет
    /// (one-star) — звезда. Не путать с доминирующим телом: оно ведёт панель «Навигация»
    /// и подсказки; тело рамки прогноза с тикета 59 — тоже доминирующее тело корабля,
    /// а не этот якорь.
    /// </summary>
    private BodySnapshot? PlanetAnchor()
    {
        if (OwnShip is not { } ship)
        {
            return null;
        }

        var shipPosition = ship.State.Motion.PositionM;
        return LevelFitMath.NearestPlanet(Bodies, shipPosition)
            ?? Bodies.FirstOrDefault(body => body.IsStar);
    }

    /// <summary>
    /// Смена якоря планетного уровня без смены уровня: тот же перенос камеры с автоподбором
    /// масштаба и подсказкой (тикет 44). Ближайшая планета считается от корабля каждый кадр.
    /// </summary>
    private void UpdatePlanetAnchor(double now)
    {
        if (_level != ViewLevel.Planet || PlanetAnchor() is not { } anchor)
        {
            return;
        }

        if (_planetAnchorId is { } previousId
            && !string.Equals(previousId, anchor.Id, StringComparison.Ordinal))
        {
            var previousName = Bodies.FirstOrDefault(
                    body => string.Equals(body.Id, previousId, StringComparison.Ordinal))
                ?.Name ?? previousId;
            _dominantHint = $"Ближайшая планета сменилась: {previousName} → {anchor.Name}.";
            _dominantHintUntil = now + 7;
            BeginLevelTransition();
        }

        _planetAnchorId = anchor.Id;
    }

    /// <summary>Начать анимацию перехода: старт фиксируется, цель живёт текущим состоянием.</summary>
    private void BeginLevelTransition()
    {
        _levelTransition = new LevelTransitionState(_camera.CenterM, _camera.MetersPerPixel, RealTimeSec);
        _levelTransitionStartedAt = RealTimeSec;
    }

    /// <summary>
    /// Игрок взял камеру на себя (колесо, панорама, перенос): автоперенос прерывается,
    /// дальше камера ведёт себя как после обычного перехода (тикет 44).
    /// </summary>
    private void CancelLevelTransition()
    {
        if (_levelTransition is null)
        {
            return;
        }

        _levelTransition = null;
        CaptureLevelAnchor();
    }

    /// <summary>
    /// Ведёт анимацию перехода: цель (якорь и подобранный масштаб) пересчитывается каждый кадр,
    /// камера догоняет по smoothstep для центра и по логарифму для масштаба.
    /// </summary>
    private void UpdateLevelTransition()
    {
        if (_levelTransition is not { } transition)
        {
            return;
        }

        var target = TransitionTarget();
        var progress = (RealTimeSec - transition.StartedAtSec) / LevelTransitionDurationSec;
        if (target is null || progress >= 1)
        {
            if (target is { } final)
            {
                _camera.CenterM = final.CenterM;
                _camera.SetMetersPerPixel(final.MetersPerPixel);
            }

            _levelTransition = null;
            CaptureLevelAnchor();
            return;
        }

        // Здесь target не null: ветка выше уже вернула управление для пустой цели.
        var live = target.GetValueOrDefault();
        var smooth = LevelFitMath.Smoothstep(progress);
        _camera.CenterM = new Vec2(
            LevelFitMath.Lerp(transition.StartCenterM.X, live.CenterM.X, smooth),
            LevelFitMath.Lerp(transition.StartCenterM.Y, live.CenterM.Y, smooth));
        _camera.SetMetersPerPixel(
            LevelFitMath.LerpMetersPerPixel(transition.StartMetersPerPixel, live.MetersPerPixel, smooth));
    }

    /// <summary>
    /// Живая цель перехода: текущее положение якоря уровня и текущий подобранный масштаб
    /// по правилам тикета 44. На ускорении якорь проходит час орбиты за 0,4 с — поэтому
    /// цель не фиксируется на старте, а считается каждый кадр.
    /// </summary>
    private (Vec2 CenterM, double MetersPerPixel)? TransitionTarget()
    {
        if (_observation is null || OwnShip is not { } ship)
        {
            return null;
        }

        var shipPosition = ship.State.Motion.PositionM;
        var viewportMinSide = Math.Min(
            Bounds.Width > 0 ? Bounds.Width : 1280,
            Bounds.Height > 0 ? Bounds.Height : 720);

        switch (_level)
        {
            case ViewLevel.Ship:
            {
                // Ближайшее тело — любое, включая звезду; цель-трек ближе тела побеждает.
                var nearest = LevelFitMath.NearestBody(Bodies, shipPosition);
                if (nearest is null)
                {
                    return (shipPosition, _camera.MetersPerPixel);
                }

                var distance = nearest.PositionM.DistanceTo(shipPosition);
                var radius = LevelFitMath.ShipFrameRadius(TargetTrack()?.RangeM, distance, nearest.RadiusM);
                return (shipPosition, LevelFitMath.MetersPerPixel(radius, viewportMinSide));
            }

            case ViewLevel.Planet:
            {
                if (PlanetAnchor() is not { } anchor)
                {
                    return (shipPosition, _camera.MetersPerPixel);
                }

                var distance = anchor.PositionM.DistanceTo(shipPosition);
                var orbit = _simulation!.ShipOrbitRelativeTo(_playerSide, anchor.Id);
                var radius = LevelFitMath.PlanetFrameRadius(orbit, distance);
                return (anchor.PositionM, LevelFitMath.MetersPerPixel(radius, viewportMinSide));
            }

            case ViewLevel.Heliocentric:
            {
                var star = Bodies.FirstOrDefault(body => body.IsStar);
                if (star is null)
                {
                    return (Vec2.Zero, _camera.MetersPerPixel);
                }

                var distance = Math.Max(1, star.PositionM.DistanceTo(shipPosition));
                var radius = LevelFitMath.HeliocentricFrameRadius(ship.SolarOrbit, distance);
                return (star.PositionM, LevelFitMath.MetersPerPixel(radius, viewportMinSide));
            }

            default:
                return null;
        }
    }

    private void FitSystem()
    {
        if (_observation is null)
        {
            return;
        }

        var star = Bodies.FirstOrDefault(body => body.IsStar);
        var center = star?.PositionM ?? Vec2.Zero;
        var radius = Bodies
            .Where(body => !body.IsStar)
            .Select(body => body.PositionM.DistanceTo(center))
            .DefaultIfEmpty(1e9)
            .Max();

        _level = ViewLevel.Heliocentric;
        // Включение гелиоцентрического уровня (тикет 93): тело рамки прогноза — звезда.
        UpdateForecastFrameBody(ViewLevel.Heliocentric);
        _orientation = MapOrientation.Inertial;
        _camera.RotationRad = 0;
        _levelTransition = null;
        _camera.CenterM = center;
        _camera.SetMetersPerPixel((radius * 2.4) / Math.Max(1, Math.Min(Bounds.Width, Bounds.Height)));
        _levelTransitionStartedAt = RealTimeSec;
        CaptureLevelAnchor();
        _banner = "Показана вся система.";
        _bannerUntil = RealTimeSec + 3;
    }

    private void CenterOnOwnShip()
    {
        if (_observation?.OwnShip is { } ship)
        {
            _levelTransition = null;
            _camera.CenterM = ship.State.Motion.PositionM;
        }
    }

    private void CenterOnTarget()
    {
        if (TargetTrack() is { } track && TrackPosition(track) is { } trackPosition)
        {
            _levelTransition = null;
            _camera.CenterM = trackPosition;
            return;
        }

        if (TargetBody() is { } body)
        {
            _levelTransition = null;
            _camera.CenterM = body.PositionM;
        }
    }

    /// <summary>Цель — тело карты: только когда ручной целью выбран не трек.</summary>
    private BodySnapshot? TargetBody() => _targetTrackId is null
        ? Bodies.FirstOrDefault(body =>
            string.Equals(body.Id, _targetBodyId, StringComparison.Ordinal))
        : null;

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

    private void ApplyLayout(int index)
    {
        if (_layouts.Presets.Count == 0)
        {
            return;
        }

        _layoutIndex = ((index % _layouts.Presets.Count) + _layouts.Presets.Count) % _layouts.Presets.Count;
        var preset = _layouts.Presets[_layoutIndex];

        // Пресет из файла задаёт места панелей заново: ручные сдвиги панелей к нему не прилипают.
        _panelPlacements.Clear();
        _prePushPlacement.Clear();
        SavePanelState();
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
        RefreshState();
        _banner =
            $"Прожиг {Formatting.Sig(_burnDeltaVMS)} м/с " +
            $"{(_burnRetrograde ? "против движения" : "по движению")} отдан из интерфейса.";
        _bannerUntil = RealTimeSec + 5;
    }

    /// <summary>
    /// Отладочный чит (F3): приказ <c>refuel</c> — пополнить несброшенные баки своего корабля
    /// до начальной заправки (тикет 54). Не влияет на чужие корабли и боевую механику.
    /// </summary>
    private void SubmitRefuel()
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
            _banner = "В сценарии нет своего корабля: баки некому пополнять.";
            _bannerUntil = RealTimeSec + 5;
            return;
        }

        _simulation.Submit(new Order
        {
            Kind = OrderKind.Refuel,
            Side = _playerSide,
            AtGameTimeSec = _snapshot.GameTimeSec,
            Arguments = new JsonObject(),
        });

        DrainEvents();
        RefreshState();
        _banner = "Баки пополнены из интерфейса (отладочный чит).";
        _bannerUntil = RealTimeSec + 5;
    }

    /// <summary>Зажатые клавиши ручного управления: подавляют автоповтор KeyDown и ждут KeyUp.</summary>
    private readonly HashSet<PhysicalKey> _manualKeysDown = [];
    private int _manualRotateTorque;
    private bool _manualThrottleHeld;

    /// <summary>
    /// Ручное управление (тикет 48): приказы rotate, set_throttle и engine_toggle идут тем же
    /// командным слоем фасада, что и автопилотные, — попадают в лог прогона и воспроизводятся.
    /// Подача ручного приказа сбрасывает ускорение времени к базовой скорости (спека §7).
    /// </summary>
    private void SubmitManualOrder(OrderKind kind, JsonObject arguments, string? banner = null)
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

        if (_observation?.OwnShip is null)
        {
            _banner = "В сценарии нет своего корабля: ручное управление некому передавать.";
            _bannerUntil = RealTimeSec + 5;
            return;
        }

        _simulation.Submit(new Order
        {
            Kind = kind,
            Side = _playerSide,
            Arguments = arguments,
        });

        // Потолок ручного управления отменён (тикет 70): множитель не сбрасывается,
        // безопасность обеспечивает правило шага (квант автопилота, квант сенсоров).
        DrainEvents();
        RefreshState();

        if (banner is not null)
        {
            _banner = banner;
            _bannerUntil = RealTimeSec + 3;
        }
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

    private bool HandleKey(PhysicalKey key)
    {
        if (_showHelp)
        {
            if (key is PhysicalKey.Escape or PhysicalKey.F1)
            {
                _showHelp = false;
            }

            return true;
        }

        if (key == PhysicalKey.Escape)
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
            case "approach.toggle":
                _showApproach = !_showApproach;
                _banner = _showApproach
                    ? "Параметры сближения показаны в панели «Навигация»."
                    : "Параметры сближения скрыты.";
                _bannerUntil = RealTimeSec + 3;
                break;
            case "rotate.left":
            case "rotate.right":
                if (_manualKeysDown.Add(key))
                {
                    // Направления (тикет 69): +1 = против часовой в мире и на экране.
                    // A — против часовой, D — по часовой; симуляция знака не инвертирует.
                    // Ручной поворот ограничивает ускорение сверху (тикет 94): на больших
                    // множителях короткое нажатие даёт несколько оборотов; порог — из настроек.
                    _time.CapMultiplier(_interfaceSettings.ManualAttitudeWarpCap);
                    _manualRotateTorque = action == "rotate.left" ? 1 : -1;
                    SubmitManualOrder(OrderKind.Rotate, new JsonObject { ["torque"] = _manualRotateTorque });
                }

                break;
            case "rcs.toggle":
            {
                var rcsWasOn = OwnShip?.State.RcsEnabled ?? false;
                SubmitManualOrder(
                    OrderKind.RcsToggle,
                    new JsonObject(),
                    rcsWasOn
                        ? "RCS выключен (R): поворот только гиродином, без расхода топлива."
                        : "RCS включён (R): поворот суммой гиродин и RCS, RCS-топливо расходуется.");
                break;
            }
            case "throttle.up":
            case "throttle.down":
                if (_manualKeysDown.Add(key))
                {
                    _manualThrottleHeld = true;
                    SubmitManualOrder(
                        OrderKind.SetThrottle,
                        new JsonObject { ["direction"] = action == "throttle.up" ? "up" : "down" });
                }

                break;
            case "engine.toggle":
                if (_manualKeysDown.Add(key))
                {
                    var engineWasOn = OwnShip?.State.Manual is { EngineOn: true };
                    SubmitManualOrder(
                        OrderKind.EngineToggle,
                        new JsonObject(),
                        engineWasOn ? "Маршевый двигатель остановлен (Space)." : "Маршевый двигатель пущен (Space).");
                }

                break;
            case "debug.eye":
                ToggleTruthEye();
                break;
            case "debug.refuel":
                SubmitRefuel();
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
            case "node.cancel":
                CancelNodeByKey();
                break;
            case "help.toggle":
                _showHelp = !_showHelp;
                break;
            default:
                return false;
        }

        return true;
    }

    private double RealTimeSec => _realTimeSec();

    /// <summary>Тела карты из картины стороны: панели и карта не читают снимок мира.</summary>
    private IReadOnlyList<BodySnapshot> Bodies => _observation?.Bodies ?? [];

    /// <summary>Свой корабль из картины стороны; null — у стороны нет корабля.</summary>
    private ShipSnapshot? OwnShip => _observation?.OwnShip;

    /// <summary>Календарь сценарного пояса для игрового момента.</summary>
    private string CalendarAt(double gameTimeSec) =>
        Formatting.Calendar(_world?.EpochUnixSeconds ?? 0, gameTimeSec);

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
        // Свежесть — по поколению траектории, не по хешу состояния: время и сенсорная картина
        // хеш меняют, а будущую траекторию нет. Прогноз отстаёт от поколения, пока достраивает
        // хвост после принятого приказа.
        var playerGeneration = 0;
        if (_snapshot is not null)
        {
            for (var sideIndex = 0; sideIndex < _snapshot.Sides.Count; sideIndex++)
            {
                if (_snapshot.Sides[sideIndex] == _playerSide)
                {
                    playerGeneration = _snapshot.TrajectoryGenerations[sideIndex];
                    break;
                }
            }
        }

        // Две линии прогноза (тикет 58): баллистическая — по текущей скорости без отложенных
        // приказов, расчётная — с ними. Без отложенных приказов линии совпадают, и расчётная
        // не рисуется вовсе.
        var hasPlannedOrders = _simulation?.HasPlannedOrders(_playerSide) == true;
        if (hasPlannedOrders
            && _shipPrediction is { } planned
            && planned.Nodes.Count >= 2)
        {
            DrawForecastLine(context, planned, playerGeneration, planned: true);
        }

        if (_shipBallisticPrediction is { } ballistic
            && ballistic.Nodes.Count >= 2)
        {
            DrawForecastLine(context, ballistic, playerGeneration, planned: false);
        }

        // Прототип тикета 103: маркеры сближения и пересечения орбит поверх линий прогноза.
        DrawApproachMarkersPrototype(context);
    }

    private void DrawForecastLine(DrawingContext context, ShipPrediction prediction, int playerGeneration, bool planned)
    {
        // Свежесть — по поколению траектории, не по хешу состояния: время и сенсорная картина
        // хеш меняют, а будущую траекторию нет. Прогноз отстаёт от поколения, пока достраивает
        // хвост после принятого приказа.
        var stale = prediction.Generation < playerGeneration;
        var pen = stale
            ? StalePredictionPen
            : planned
                ? PlannedPredictionPen
                : PredictionPen;

        // Рамка едина для всей линии (тикет 93): каждый сегмент рисуется в теле рамки прогноза.
        // Конвенция уровня вида — ForecastFollowsEphemeris (гелиовид: абсолютные позиции,
        // дуга следует за планетой).
        BodySnapshot? FrameBodyOf(string? frameBodyId) => frameBodyId is null
            ? null
            : Bodies.FirstOrDefault(body => string.Equals(body.Id, frameBodyId, StringComparison.Ordinal));

        // Прореживание накопленным экранным расстоянием (тикет 52): узел рисуется, когда
        // отошёл от последнего нарисованного не меньше чем на ~1,5 px экрана. Шаг по номерам
        // узлов (stride) алиасил линию: после схода с орбиты Земли шаг выбирался по паре
        // первых узлов и превращал гиперболу в зигзаг из ~12 точек, на поворотах RCS шаг
        // прыгал от кадра к кадру. Накопленное расстояние гладко в обоих случаях и не
        // «танцует»: нарисованная точка не зависит от того, каким номером узел попал в кэш.
        // Первый и последний узлы рисуются всегда: линия начинается на корабле и доходит
        // до конца прогноза. Событийные узлы в линию не вставляются: корни сближений —
        // в панели «События», а принудительные вставки ломали прореженный ряд.
        //
        // Отсечение по сегментам (тикет 56): публикация делит узлы на блоки с габаритами,
        // кадр за O(1) отбрасывает блоки вне видимой области — при многолетнем горизонте
        // кадр проецирует только видимый кусок линии, а не весь массив узлов. Габарит
        // в относительных координатах тела рамки сегмента, поэтому позиция его тела
        // просто прибавляется. Невидимый блок не обновляет lastScreen: стык видимых кусков
        // рисуется хордой, как и прежде делала проверка IsFarOutside для крайних узлов.
        const double thinningPx = 1.5;
        var nodes = prediction.Nodes;
        // Отображаемый горизонт (тикеты 60, 63, 64): на замкнутой орбите рисуется ровно
        // один виток — узлы дальше «якорь + P» не рисуются ни как линия, ни как стыковая
        // хорда, ни как точка «прогноз». Расчёт при этом покрывает 1,05·P, как раньше.
        // Плановая линия замыкается по финальной орбите маневра (тикет 64), баллистическая —
        // по текущей орбите якоря.
        var lastIndex = ForecastHorizon.LastDrawableNodeIndex(
            nodes,
            prediction.AnchorGameTimeSec,
            planned ? _plannedForecastDisplayHorizonSec : _forecastDisplayHorizonSec);
        var halfWidthM = Bounds.Width * 0.5 * _camera.MetersPerPixel;
        var halfHeightM = Bounds.Height * 0.5 * _camera.MetersPerPixel;
        var marginM = Math.Max(halfWidthM, halfHeightM) * 0.1;
        var visibleMinX = _camera.CenterM.X - halfWidthM - marginM;
        var visibleMaxX = _camera.CenterM.X + halfWidthM + marginM;
        var visibleMinY = _camera.CenterM.Y - halfHeightM - marginM;
        var visibleMaxY = _camera.CenterM.Y + halfHeightM + marginM;

        var firstFrameBody = FrameBodyOf(nodes[0].FrameBodyId ?? prediction.FrameBodyId);
        var lastScreen = _camera.WorldToScreen(ForecastNodeWorld(nodes[0], firstFrameBody));
        var segmentFrameBody = FrameBodyOf(prediction.FrameBodyId);
        foreach (var segment in prediction.Segments)
        {
            Vec2 min, max;
            if (ForecastFollowsEphemeris)
            {
                min = segment.MinAbsoluteM;
                max = segment.MaxAbsoluteM;
            }
            else
            {
                var frameOffset = segmentFrameBody?.PositionM ?? new Vec2(0, 0);
                min = segment.MinRelativeM + frameOffset;
                max = segment.MaxRelativeM + frameOffset;
            }

            if (max.X < visibleMinX || min.X > visibleMaxX || max.Y < visibleMinY || min.Y > visibleMaxY)
            {
                continue;
            }

            var start = segment.StartIndex == 0 ? 1 : segment.StartIndex;
            var end = Math.Min(segment.StartIndex + segment.NodeCount, lastIndex + 1);
            for (var index = start; index < end; index++)
            {
                var currentScreen = _camera.WorldToScreen(ForecastNodeWorld(nodes[index], segmentFrameBody));
                var dxPx = currentScreen.X - lastScreen.X;
                var dyPx = currentScreen.Y - lastScreen.Y;
                if (dxPx * dxPx + dyPx * dyPx < thinningPx * thinningPx)
                {
                    continue;
                }

                if (!IsFarOutside(lastScreen) || !IsFarOutside(currentScreen))
                {
                    context.DrawLine(pen, lastScreen, currentScreen);
                }

                lastScreen = currentScreen;
            }
        }

        var lastNodeFrameBody = FrameBodyOf(nodes[lastIndex].FrameBodyId ?? prediction.FrameBodyId);
        var finalScreen = _camera.WorldToScreen(ForecastNodeWorld(nodes[lastIndex], lastNodeFrameBody));
        if (!IsFarOutside(lastScreen) || !IsFarOutside(finalScreen))
        {
            context.DrawLine(pen, lastScreen, finalScreen);
        }

        var last = nodes[lastIndex];
        var lastPoint = finalScreen;
        if (planned && IsInside(lastPoint))
        {
            var label = prediction.IsTruncated
                ? "прогноз обрезан"
                : stale ? "прогноз устарел" : "прогноз";
            Text(context, label, lastPoint.X + 8, lastPoint.Y - 16, stale ? MutedBrush : AccentBrush, 10);
        }

        // Точка предсказанного столкновения (тикет 67): жёлтый круг; контур — по цвету линии.
        var impactEvent = prediction.Events.FirstOrDefault(item => item.Kind == PredictedEventKind.BodyImpact);
        if (impactEvent is not null)
        {
            var impactIndex = -1;
            for (var index = 0; index <= Math.Min(nodes.Count - 1, lastIndex); index++)
            {
                if (Math.Abs(nodes[index].GameTimeSec - impactEvent.GameTimeSec) <= 0.5)
                {
                    impactIndex = index;
                    break;
                }
            }
            if (impactIndex >= 0 && impactIndex <= lastIndex)
            {
                var impactFrameBody = FrameBodyOf(nodes[impactIndex].FrameBodyId ?? prediction.FrameBodyId);
                var impactPoint = _camera.WorldToScreen(ForecastNodeWorld(nodes[impactIndex], impactFrameBody));
                if (IsInside(impactPoint, 20))
                {
                    var outlinePen = planned ? ImpactPlannedPen : ImpactBallisticPen;
                    context.DrawEllipse(ShipBrush, outlinePen, impactPoint, ImpactMarkerRadiusPx, ImpactMarkerRadiusPx);
                }
            }
        }
    }

    /// <summary>
    /// Линии орбит тел карты (тикет 65). Элементы приходят из снимка — те же, по которым
    /// считает эфемерида, поэтому линия — точный путь тела. Эллипс в гелиоцентрических
    /// координатах: фокус в начале координат (звезда), параметризация по эксцентрической
    /// аномалии E: p(E) = R(ω)·(a·(cosE − e), a·√(1−e²)·sinE). Линия не имеет горизонта —
    /// это статичная геометрия, экран её отсекает сам; целиком крошечный эллипс (меньше
    /// 6 px на экране) не рисуется — точка тела его и так закрывает.
    /// </summary>
    private void DrawBodyOrbits(DrawingContext context)
    {
        const double minScreenRadiusPx = 6;

        // Видимая область в мировых координатах (с запасом 10 %) — для отсечения орбит
        // целиком вне экрана, чтобы крупный план не платил за линии чужих орбит.
        var halfWidthM = Bounds.Width * 0.5 * _camera.MetersPerPixel;
        var halfHeightM = Bounds.Height * 0.5 * _camera.MetersPerPixel;
        var marginM = Math.Max(halfWidthM, halfHeightM) * 0.1;
        var visibleMinX = _camera.CenterM.X - halfWidthM - marginM;
        var visibleMaxX = _camera.CenterM.X + halfWidthM + marginM;
        var visibleMinY = _camera.CenterM.Y - halfHeightM - marginM;
        var visibleMaxY = _camera.CenterM.Y + halfHeightM + marginM;

        foreach (var body in Bodies)
        {
            if (body.Orbit is not { } orbit)
            {
                continue;
            }

            var semiMinorM = orbit.SemiMajorAxisM * Math.Sqrt(1 - (orbit.Eccentricity * orbit.Eccentricity));
            var screenSemiMajorPx = orbit.SemiMajorAxisM / _camera.MetersPerPixel;
            var screenSemiMinorPx = semiMinorM / _camera.MetersPerPixel;
            if (Math.Max(screenSemiMajorPx, screenSemiMinorPx) < minScreenRadiusPx)
            {
                continue;
            }

            // Math.SinCos возвращает (sin, cos) — порядок деконструкции критичен (тикет 43):
            // перепутанный порядок поворачивал эллипс на π/2−ω вместо ω, и тела сходили с линии.
            var (sinW, cosW) = Math.SinCos(orbit.PeriapsisLongitudeRad);

            // Габарит повёрнутого эллипса (центр смещён от фокуса на c·(−cosω, −sinω),
            // c = a·e); орбита целиком вне видимой области не рисуется.
            var focusOffsetXM = -orbit.SemiMajorAxisM * orbit.Eccentricity * cosW;
            var focusOffsetYM = -orbit.SemiMajorAxisM * orbit.Eccentricity * sinW;
            var halfWidthOrbitM = Math.Sqrt(
                (orbit.SemiMajorAxisM * cosW * orbit.SemiMajorAxisM * cosW)
                + (semiMinorM * sinW * semiMinorM * sinW));
            var halfHeightOrbitM = Math.Sqrt(
                (orbit.SemiMajorAxisM * sinW * orbit.SemiMajorAxisM * sinW)
                + (semiMinorM * cosW * semiMinorM * cosW));
            if (focusOffsetXM + halfWidthOrbitM < visibleMinX
                || focusOffsetXM - halfWidthOrbitM > visibleMaxX
                || focusOffsetYM + halfHeightOrbitM < visibleMinY
                || focusOffsetYM - halfHeightOrbitM > visibleMaxY)
            {
                continue;
            }

            // Адаптивная плотность полилинии (тикет 65, расхождение в СО тела): 256 хорд
            // эллипса 1 а.е. провисают на ~11 000 км — на планетном зуме линия шла мимо
            // центра Земли. Провисание хорды s = (Δs)²/(8·r) px; требуя s ≤ 1,5 px,
            // получаем N ≥ 2π·sqrt(r_px/12). Потолок 16 384 точки держит провисание в
            // пределах ~2 px при любом зуме.
            var sampleCount = (int)Math.Clamp(
                Math.Ceiling(2 * Math.PI * Math.Sqrt(screenSemiMajorPx / 12.0)),
                256,
                16_384);

            var points = new Point[sampleCount + 1];
            for (var index = 0; index <= sampleCount; index++)
            {
                var eccentricAnomaly = 2 * Math.PI * index / sampleCount;
                var xPerifocal = orbit.SemiMajorAxisM * (Math.Cos(eccentricAnomaly) - orbit.Eccentricity);
                var yPerifocal = semiMinorM * Math.Sin(eccentricAnomaly);
                var positionM = new Vec2(
                    (xPerifocal * cosW) - (yPerifocal * sinW),
                    (xPerifocal * sinW) + (yPerifocal * cosW));
                points[index] = _camera.WorldToScreen(positionM);
            }

            for (var index = 1; index < points.Length; index++)
            {
                context.DrawLine(BodyOrbitPen, points[index - 1], points[index]);
            }
        }
    }

    private void DrawBodies(DrawingContext context)
    {
        if (_observation is null)
        {
            return;
        }

        var targetBody = TargetBody();
        foreach (var body in Bodies)
        {
            var point = _camera.WorldToScreen(body.PositionM);
            var isTarget = targetBody is not null
                           && string.Equals(body.Id, targetBody.Id, StringComparison.Ordinal);
            var (brush, pen) = BodyColors.GetValueOrDefault(body.Id, (BodyDefaultBrush, BodyDefaultPen));

            var trueRadiusPx = body.RadiusM / _camera.MetersPerPixel;

            // Заливка (тикет 41) рисуется, когда экранная окружность тела пересекает
            // вьюпорт, — без потолка радиуса и отсечения по центру (тикет 77, детали там).
            if (trueRadiusPx > 7 && CircleIntersectsViewport(point, trueRadiusPx))
            {
                context.DrawEllipse(brush, pen, point, trueRadiusPx, trueRadiusPx);
            }

            // Точка 4 px, имя и метка «ЦЕЛЬ» стоят в центре тела — прежнее отсечение по центру:
            // при уходе центра за экран они уходят сами.
            if (!IsInside(point, 80))
            {
                continue;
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

        if (ship.State.Destroyed)
        {
            // Погибший корабль (тикет 67): красный круг того же радиуса на месте гибели,
            // треугольник больше не рисуется.
            var wreckPoint = _camera.WorldToScreen(ship.State.Motion.PositionM);
            if (IsInside(wreckPoint, 40))
            {
                context.DrawEllipse(WreckPen.Brush, WreckPen, wreckPoint, ImpactMarkerRadiusPx, ImpactMarkerRadiusPx);
                Text(context, "корабль погиб", wreckPoint.X + 10, wreckPoint.Y - 20, DangerBrush, 10);
            }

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
    /// Треки на карте — то, что сторона действительно видит: отметка ставится по пеленгу и дальности,
    /// поэтому это место цели в прошлом (возраст показан в панели «Цель»). Без дальности рисуется
    /// только луч пеленга: показывать точку было бы выдумкой. Эллипс неопределённости — тут же.
    /// </summary>
    private void DrawTracks(DrawingContext context)
    {
        if (_observation?.OwnShip is not { } ship)
        {
            return;
        }

        var targetTrackId = TargetTrack()?.Id;
        foreach (var track in _observation.Sensors.Tracks)
        {
            if (TrackPosition(track) is { } position)
            {
                var point = _camera.WorldToScreen(position);
                if (!IsInside(point, 60))
                {
                    continue;
                }

                DrawTrackEllipse(context, point, track);
                DrawTriangle(
                    context,
                    point + new Vector(0, -8),
                    point + new Vector(-6, 5),
                    point + new Vector(6, 5),
                    TargetBrush,
                    TrackPen);

                var label = $"трек {track.Id} · {track.KindName}";
                Text(context, label, point.X + 10, point.Y - 18, TargetBrush, 10);
                if (track.Id == targetTrackId)
                {
                    context.DrawEllipse(null, TargetPen, point, 13, 13);
                    Text(context, "ЦЕЛЬ", point.X + 10, point.Y + 6, TargetBrush, 10, bold: true);
                }
            }
            else if (track.Id == targetTrackId)
            {
                // Пассивный канал без дальности: рисуем луч пеленга от своего корабля.
                var origin = _camera.WorldToScreen(ship.State.Motion.PositionM);
                var direction = new Vector(
                    Math.Cos(_camera.ScreenAngle(track.BearingRad)),
                    Math.Sin(_camera.ScreenAngle(track.BearingRad)));
                var end = PointOnEdge(origin, direction);
                context.DrawLine(TrackRayPen, origin, end);
                var rayLength = new Vector(end.X - origin.X, end.Y - origin.Y).Length;
                var labelPoint = origin + (direction * Math.Min(180, rayLength * 0.6));
                Text(
                    context,
                    $"трек {track.Id}: только пеленг",
                    labelPoint.X + 6,
                    labelPoint.Y - 16,
                    TargetBrush,
                    10);
            }
        }
    }

    /// <summary>Точка на краю карты по направлению от <paramref name="origin"/>.</summary>
    private Point PointOnEdge(Point origin, Vector direction) => _camera.ClampToEdge(
        new Point(
            origin.X + (direction.X * _camera.Viewport.Width * 2),
            origin.Y + (direction.Y * _camera.Viewport.Width * 2)));

    private void DrawTrackEllipse(DrawingContext context, Point center, TrackSnapshot track)
    {
        if (track.Ellipse is not { } ellipse || _camera.MetersPerPixel <= 0)
        {
            return;
        }

        var semiMajorPx = Math.Min(ellipse.SemiMajorM / _camera.MetersPerPixel, 8_000);
        var semiMinorPx = Math.Min(ellipse.SemiMinorM / _camera.MetersPerPixel, 8_000);
        if (!(semiMajorPx > 2))
        {
            return;
        }

        var angle = _camera.ScreenAngle(ellipse.AngleRad);
        var transform =
            Matrix.CreateTranslation(-center.X, -center.Y)
            * Matrix.CreateRotation(angle)
            * Matrix.CreateTranslation(center.X, center.Y);

        using (context.PushTransform(transform))
        {
            context.DrawEllipse(null, TrackEllipsePen, center, semiMajorPx, semiMinorPx);
        }
    }

    /// <summary>Положение трека на карте: свой корабль плюс пеленг и дальность; null — дальности нет.</summary>
    private Vec2? TrackPosition(TrackSnapshot track)
    {
        if (track.RangeM is not { } rangeM || _observation?.OwnShip is not { } ship)
        {
            return null;
        }

        return ship.State.Motion.PositionM
               + (new Vec2(Math.Cos(track.BearingRad), Math.Sin(track.BearingRad)) * rangeM);
    }

    /// <summary>
    /// Метка опасности на карте: кольцо у своего корабля и короткая подпись. Держится десять секунд
    /// экранного времени — столько же, сколько баннер, и не становится постоянной.
    /// </summary>
    private void DrawDangerMark(DrawingContext context)
    {
        if (RealTimeSec >= _dangerUntil || _dangerText is null || _observation?.OwnShip is not { } ship)
        {
            return;
        }

        var point = _camera.WorldToScreen(ship.State.Motion.PositionM);
        if (!IsInside(point, 40))
        {
            return;
        }

        var pulse = 20 + (4 * Math.Sin(RealTimeSec * 6));
        context.DrawEllipse(null, DangerPen, point, pulse, pulse);
        var labelPoint = new Point(
            Math.Clamp(point.X + 26, 8, Bounds.Width - 120),
            Math.Clamp(point.Y + 14, 8, Bounds.Height - 20));
        Text(context, "ОПАСНОСТЬ", labelPoint.X, labelPoint.Y, DangerBrush, 10, bold: true);
    }

    /// <summary>
    /// Иконка «внимания» у края карты: строка в статусе и журнал — это для чтения, а иконка
    /// показывает, что что-то ждёт решения, даже когда игрок смотрит в середину экрана.
    /// </summary>
    private void DrawAttentionBadge(DrawingContext context)
    {
        var now = RealTimeSec;
        var attention = _warnings.Count(warning =>
            warning.Level == WarningLevel.Attention && now - warning.RealTimeSec < Warning.LifetimeSec);
        if (attention == 0)
        {
            return;
        }

        var statusRect = PanelRect("status");
        var top = statusRect.Y < Bounds.Height / 2
            ? statusRect.Bottom + 4
            : (Bounds.Height / 2) - 12;
        var text = $"! {attention}";
        var formatted = FormatText(text, 12, WarningBrush, bold: true);
        var rect = new Rect(10, top, formatted.Width + 14, formatted.Height + 8);
        context.FillRectangle(OverlayBrush, rect, 4);
        context.DrawRectangle(WarningPen, rect, 4);
        context.DrawText(formatted, new Point(rect.X + 7, rect.Y + 4));

        Text(
            context,
            "внимание: см. журнал",
            rect.Right + 6,
            rect.Y + 4,
            MutedBrush,
            10);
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
            if (ship.State.Side == _playerSide || ship.State.Destroyed)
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

    /// <summary>
    /// Скорость корабля относительно тела рамки прогноза (тикет 93): на гелиовиде —
    /// гелиоцентрическая, на корабельном уровне — относительно ближайшего тела, на планетном —
    /// относительно тела рамки уровня. Тело рамки не найдено — доминирующее тело корабля.
    /// </summary>
    private Vec2 RelativeVelocity(ShipSnapshot ship)
    {
        if (_observation is null)
        {
            return Vec2.Zero;
        }

        var relativeBody = Bodies.FirstOrDefault(body =>
                string.Equals(body.Id, _forecastFrameBodyId, StringComparison.Ordinal))
            ?? Bodies.FirstOrDefault(body =>
                string.Equals(body.Id, ship.DominantBodyId, StringComparison.Ordinal));
        return relativeBody is null
            ? ship.State.Motion.VelocityMS
            : ship.State.Motion.VelocityMS - relativeBody.VelocityMS;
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

        if (TargetTrack() is { } track)
        {
            if (TrackPosition(track) is { } trackPosition)
            {
                targets.Add(($"трек {track.Id}", trackPosition, TargetBrush));
            }
        }
        else if (TargetBody() is { } target)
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
            || message.StartsWith("ОПАСНОСТЬ", StringComparison.Ordinal)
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
        Text(context, "Клавиши по умолчанию (физические, раскладка не важна); переназначаются в ui/keybindings.json.", x, y, MutedBrush, 11);
        y += line;

        var lines = new[]
        {
            "1 / 2 / 3 — корабельный, планетный, гелиоцентрический уровень",
            "V — ориентация по скорости/носу, H — показать систему",
            "Колесо — зум к курсору; средняя кнопка — панорама; Shift + мышь — вращение",
            "F / T / C — центрировать свой корабль / цель / фокус уровня",
            "P — пауза, E — до события, , / . — ступени множителя, / — ×1",
            "A / D — ручной поворот (A — против часовой), W / S — дроссель, Пробел — двигатель",
            "R — переключатель RCS: вкл — сумма гиродин и RCS, выкл — только гиродин",
            "F5 / F6 / F7 — раскладки «Перелёт», «Бой», «Отладка скриптов»",
            "G — сетка, Enter — прожиг, ↑ / ↓ — Δv, B — направление прожига",
            "Клик по баллистической линии — узел манёвра: ручки — Δv, панель — план",
            "Backspace / Delete — отменить манёвр узла (приказ cancel_maneuver)",
            "X — параметры сближения в панели «Навигация»",
            "F2 — «Всевидящее око»: истина пунктиром; в Ironman недоступно",
            "F3 — пополнить баки (отладочный чит refuel)",
            "Левый клик по треку или телу — сделать целью; по указателю — перейти",
            "Заголовок панели — перетащить панель по экрану",
            "F1 — эта справка, Esc — пауза или закрыть справку",
            "Подробная справка — docs/ui-controls.md",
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
        Text(
            context,
            "Запуск: --ironman (без «Всевидящего ока»), --radar (включить радар на старте).",
            x,
            y,
            MutedBrush,
            10);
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

    /// <summary>
    /// Экранная окружность тела радиуса <paramref name="radiusPx"/> пересекает вьюпорт:
    /// центр лежит в прямоугольнике, расширенном на радиус с каждой стороны (тикет 77).
    /// </summary>
    private bool CircleIntersectsViewport(Point point, double radiusPx) =>
        IsInside(point, radiusPx);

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

    /// <summary>Состояние анимации перехода: стартовые центр и масштаб, момент начала.</summary>
    private sealed record LevelTransitionState(Vec2 StartCenterM, double StartMetersPerPixel, double StartedAtSec);

    /// <summary>
    /// Фоновый поток прогноза траектории (тикет 52). Задание снимается на потоке интерфейса
    /// разом (<see cref="Simulation.CaptureShipForecastJob"/>), здесь только интегрирование
    /// на собственном кэше производителя и публикация готового неизменяемого результата
    /// обратно атомарной заменой ссылки. Побеждает последнее задание: промежуточные кадры
    /// не считаются, пока поток занят предыдущим расчётом. Полный горизонт (годы) считается
    /// единожды ~секунду, дальше — только скольжение и доращивание хвоста.
    /// </summary>
    private sealed class ForecastWorker : IDisposable
    {
        private readonly Action<ShipPrediction> _publish;
        private readonly AutoResetEvent _wake = new(initialState: false);
        private readonly object _gate = new();
        private readonly Thread _thread;
        private ShipForecastJob? _pending;
        private bool _stopped;

        public ForecastWorker(Action<ShipPrediction> publish)
        {
            _publish = publish;
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "KosmoBoy.ShipForecast",
            };
            _thread.Start();
        }

        public void Submit(ShipForecastJob job)
        {
            lock (_gate)
            {
                if (_stopped)
                {
                    return;
                }

                _pending = job;
            }

            _wake.Set();
        }

        private void Run()
        {
            var producer = new ShipForecastProducer();
            while (true)
            {
                _wake.WaitOne();
                ShipForecastJob? job;
                lock (_gate)
                {
                    if (_stopped)
                    {
                        return;
                    }

                    job = _pending;
                    _pending = null;
                }

                if (job is null)
                {
                    continue;
                }

                try
                {
                    // Датчик логирования (тикет 72): начало/конец пересборки кэша фоновым
                    // потоком, длительность и факт пересборки (штормы пересборок — кандидат
                    // в зависания hang-map.md).
                    DiagnosticsLog.Write(job.AnchorGameTimeSec, "forecast", "produce start");
                    var produceStopwatch = Stopwatch.StartNew();
                    var prediction = producer.Produce(job);
                    _publish(prediction);
                    produceStopwatch.Stop();
                    DiagnosticsLog.WriteDuration(
                        job.AnchorGameTimeSec,
                        "forecast",
                        produceStopwatch.Elapsed.TotalMilliseconds,
                        $"produce end rebuilt={producer.LastProduceRebuiltCache}");

                    // Достройка хвоста не зависит от кадровых Submit (тикет 81): при паузе кадры
                    // перестают рендериться, работник засыпал, и линия замерзала недостроенной.
                    // Пока хвост не достроен, расчёт не дошёл до предела шагов или столкновения
                    // и не пришла более свежая заявка — продлеваем тем же заданием: Slide по
                    // тому же якорю пуст, Extend дорастает бюджетом следующих вызовов.
                    var covered = prediction.ComputedUntilGameTimeSec;
                    while (covered < prediction.HorizonEndGameTimeSec - 1e-9)
                    {
                        ShipForecastJob? newer;
                        lock (_gate)
                        {
                            if (_stopped)
                            {
                                return;
                            }

                            newer = _pending;
                            _pending = null;
                        }

                        if (newer is not null)
                        {
                            break;
                        }

                        var before = covered;
                        prediction = producer.Produce(job);
                        _publish(prediction);
                        covered = prediction.ComputedUntilGameTimeSec;
                        if (prediction.Stop is PredictionStop.StepLimit or PredictionStop.BodyImpact
                            || covered <= before + 1e-9)
                        {
                            // Дальше продление само не идёт: предел шагов, столкновение или
                            // бюджет без сдвига — ждём следующую кадровую заявку.
                            break;
                        }
                    }
                }
                catch (Exception exception)
                {
                    // Сбой фонового расчёта не роняет окно: следующий кадр подаст задание заново,
                    // а линия до тех пор просто остаётся от предыдущего расчёта. В лог — полностью:
                    // тип и стек нужны диагнозу зависаний (тикет 72).
                    DiagnosticsLog.Write(job.AnchorGameTimeSec, "forecast", $"produce failed: {exception}");
                }
            }
        }

        public void Dispose()
        {
            // Неблокирующе: интеграл горизонта в несколько лет занимает секунды, а Join на
            // потоке интерфейса заморозил бы закрытие окна. Поток фоновый (IsBackground):
            // он завершится сам на следующем пробуждении, а с ним и процесс не переживает.
            // Событие _wake не освобождаем — его WaitOne после Dispose выбросил бы
            // ObjectDisposedException в живой поток.
            lock (_gate)
            {
                _stopped = true;
                _pending = null;
            }

            _wake.Set();
        }
    }
}
