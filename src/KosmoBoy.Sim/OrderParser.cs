using System.Text.Json.Nodes;

namespace KosmoBoy.Sim;

/// <summary>Разобранный приказ корабля: данные, проверенные до применения.</summary>
internal abstract record ShipCommand;

internal sealed record BurnCommand(
    DirectionPreset Preset,
    double DirectionRad,
    double DeltaVMS,
    double Throttle,
    string? FrameBodyId = null) : ShipCommand;

internal sealed record AttitudeCommand(DirectionPreset Preset, double DirectionRad, string? FrameBodyId = null) : ShipCommand;

internal sealed record JettisonCommand(int TankIndex) : ShipCommand;

internal sealed record TankOrderCommand(int[] Tanks) : ShipCommand;

internal sealed record SensorsCommand(bool RadarActive) : ShipCommand;

internal sealed record EcmCommand(EcmMode Mode) : ShipCommand;

internal sealed record DecoysCommand : ShipCommand;

/// <summary>Отладочный чит: пополнить несброшенные баки до начальной заправки.</summary>
internal sealed record RefuelCommand : ShipCommand;

/// <summary>
/// Ручной поворот: знак полного момента RCS, пока клавиша зажата; 0 — клавиша отпущена,
/// начинается автогашение угловой скорости (тикет 48).
/// </summary>
internal sealed record RotateCommand(int Torque) : ShipCommand;

/// <summary>Направление плавного дросселя: к полной тяге, к нулю или удерживать текущую.</summary>
internal enum ManualThrottleDirection
{
    Up,
    Down,
    Hold,
}

/// <summary>Ручной дроссель: цель, к которой текущий дроссель движется со скоростью из конфига.</summary>
internal sealed record SetThrottleCommand(ManualThrottleDirection Direction) : ShipCommand;

/// <summary>Ручной пуск или остановка маршевого двигателя на текущем дросселе.</summary>
internal sealed record EngineToggleCommand : ShipCommand;

/// <summary>Переключатель RCS (тикет 69): включённый RCS добавляет свой момент к гиродину.</summary>
internal sealed record RcsToggleCommand : ShipCommand;

/// <summary>
/// Отмена запланированного манёвра (тикет 81): обнуляет маневр корабля — и заказанный
/// доворот, и заказанный прожиг. Аргументов нет.
/// </summary>
internal sealed record CancelManeuverCommand : ShipCommand;

/// <summary>
/// Разбор аргументов приказа. Приказ — данные, поэтому ошибка в имени или типе аргумента
/// отклоняет его с понятным сообщением, а не молча даёт значение по умолчанию.
/// </summary>
internal static class OrderParser
{
    private static readonly string[] BurnKeys = ["delta_v_m_s", "direction_rad", "preset", "throttle", "frame_body_id"];
    private static readonly string[] AttitudeKeys = ["direction_rad", "preset", "frame_body_id"];
    private static readonly string[] JettisonKeys = ["tank"];
    private static readonly string[] TankOrderKeys = ["tanks"];
    private static readonly string[] SensorsKeys = ["radar"];
    private static readonly string[] EcmKeys = ["mode"];
    private static readonly string[] DecoysKeys = [];
    private static readonly string[] RefuelKeys = [];
    private static readonly string[] RotateKeys = ["torque"];
    private static readonly string[] SetThrottleKeys = ["direction"];
    private static readonly string[] EngineToggleKeys = [];
    private static readonly string[] RcsToggleKeys = [];
    private static readonly string[] CancelManeuverKeys = [];

    public static bool TryParse(
        Order order,
        ShipModel model,
        ShipState state,
        out ShipCommand command,
        out string error,
        Func<string?, bool>? frameBodyExists = null)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(state);

        command = null!;
        error = string.Empty;

        try
        {
            switch (order.Kind)
            {
                case OrderKind.Burn:
                    return TryParseBurn(order.Arguments, model, out command, out error, frameBodyExists);

                case OrderKind.Attitude:
                    return TryParseAttitude(order.Arguments, out command, out error, frameBodyExists);

                case OrderKind.Jettison:
                    return TryParseJettison(order.Arguments, model, out command, out error);

                case OrderKind.TankOrder:
                    return TryParseTankOrder(order.Arguments, model, out command, out error);

                case OrderKind.Sensors:
                    return TryParseSensors(order.Arguments, model, out command, out error);

                case OrderKind.Ecm:
                    return TryParseEcm(order.Arguments, model, out command, out error);

                case OrderKind.Decoys:
                    return TryParseDecoys(order.Arguments, model, state, out command, out error);

                case OrderKind.Refuel:
                    return TryParseRefuel(order.Arguments, out command, out error);

                case OrderKind.Rotate:
                    return TryParseRotate(order.Arguments, out command, out error);

                case OrderKind.SetThrottle:
                    return TryParseSetThrottle(order.Arguments, out command, out error);

                case OrderKind.EngineToggle:
                    return TryParseEngineToggle(order.Arguments, out command, out error);

                case OrderKind.RcsToggle:
                    return TryParseRcsToggle(order.Arguments, out command, out error);

                case OrderKind.CancelManeuver:
                    return TryParseCancelManeuver(order.Arguments, out command, out error);

                default:
                    error = $"Приказ «{DataNames.Of(order.Kind)}» не поддерживается на этом этапе.";
                    return false;
            }
        }
        catch (InvalidOperationException exception)
        {
            error = exception.Message;
            return false;
        }
    }

    /// <summary>
    /// Приказы, которые копятся: каждый отстрел тратит свою приманку и не заменяет другой.
    /// Остальные виды конфликтуют, и побеждает последний поданный; будильники добавятся сюда
    /// вместе со скриптами.
    /// </summary>
    public static bool Accumulates(OrderKind kind) => kind is OrderKind.Jettison or OrderKind.Decoys;

    private static bool TryParseBurn(
        JsonObject? arguments,
        ShipModel model,
        out ShipCommand command,
        out string error,
        Func<string?, bool>? frameBodyExists = null)
    {
        command = null!;
        error = string.Empty;

        if (!EnsureOnly(arguments, BurnKeys, out error))
        {
            return false;
        }

        if (!TryDirection(arguments, required: false, out var preset, out var direction, out error))
        {
            return false;
        }

        if (!TryPositiveDouble(arguments, "delta_v_m_s", out var deltaV, out error))
        {
            return false;
        }

        var throttle = 1.0;
        if (arguments?["throttle"] is { } throttleNode)
        {
            if (!TryDouble(throttleNode, out throttle) || !(throttle > 0) || throttle > 1)
            {
                error = "Аргумент throttle должен быть числом в пределах (0; 1].";
                return false;
            }
        }

        if (throttle < model.ThrottleMin - 1e-12)
        {
            error = $"Тяга {throttle:0.###} ниже минимальной тяги двигателя {model.ThrottleMin:0.###}: приказ отклонён.";
            return false;
        }

        if (!TryFrameBody(arguments, frameBodyExists, out var frameBodyId, out error))
        {
            return false;
        }

        command = new BurnCommand(preset, direction, deltaV, throttle, frameBodyId);
        return true;
    }

    private static bool TryParseAttitude(
        JsonObject? arguments,
        out ShipCommand command,
        out string error,
        Func<string?, bool>? frameBodyExists = null)
    {
        command = null!;
        error = string.Empty;

        if (!EnsureOnly(arguments, AttitudeKeys, out error))
        {
            return false;
        }

        if (!TryDirection(arguments, required: false, out var preset, out var direction, out error))
        {
            return false;
        }

        if (!TryFrameBody(arguments, frameBodyExists, out var frameBodyId, out error))
        {
            return false;
        }

        command = new AttitudeCommand(preset, direction, frameBodyId);
        return true;
    }

    /// <summary>Необязательный аргумент frame_body_id (тикет 137): тело отсчёта пресета.
    /// Отсутствует — null (доминирующее тело); задан, но неизвестен каталогу — ошибка
    /// аргумента, как у остальных аргументов приказа.</summary>
    private static bool TryFrameBody(
        JsonObject? arguments,
        Func<string?, bool>? frameBodyExists,
        out string? frameBodyId,
        out string error)
    {
        frameBodyId = null;
        error = string.Empty;
        if (arguments is null || !arguments.TryGetPropertyValue("frame_body_id", out var node) || node is null)
        {
            return true;
        }

        if (node is not JsonValue value || !value.TryGetValue<string>(out var id))
        {
            error = "Аргумент frame_body_id должен быть строкой — идентификатором тела.";
            return false;
        }

        if (frameBodyExists is not null && !frameBodyExists(id))
        {
            error = $"Неизвестное тело отсчёта frame_body_id: «{id}».";
            return false;
        }

        frameBodyId = id;
        return true;
    }

    private static bool TryParseJettison(
        JsonObject? arguments,
        ShipModel model,
        out ShipCommand command,
        out string error)
    {
        command = null!;
        error = string.Empty;

        if (!EnsureOnly(arguments, JettisonKeys, out error))
        {
            return false;
        }

        if (!TryInt(arguments, "tank", out var tankIndex, out error))
        {
            return false;
        }

        if (tankIndex < 0 || tankIndex >= model.TankCount)
        {
            error = $"Бак с индексом {tankIndex} не найден: в загрузке {model.TankCount} баков.";
            return false;
        }

        command = new JettisonCommand(tankIndex);
        return true;
    }

    private static bool TryParseTankOrder(
        JsonObject? arguments,
        ShipModel model,
        out ShipCommand command,
        out string error)
    {
        command = null!;
        error = string.Empty;

        if (!EnsureOnly(arguments, TankOrderKeys, out error))
        {
            return false;
        }

        if (arguments?["tanks"] is not JsonArray array)
        {
            error = "Аргумент tanks должен быть массивом индексов баков.";
            return false;
        }

        var tanks = new int[array.Count];
        for (var index = 0; index < array.Count; index++)
        {
            if (array[index] is not { } node || !TryInt(node, out tanks[index]))
            {
                error = "Аргумент tanks должен содержать целые индексы баков.";
                return false;
            }
        }

        if (tanks.Length != model.TankCount)
        {
            error = $"В порядке баков {tanks.Length} индексов, а в загрузке {model.TankCount} баков.";
            return false;
        }

        var seen = new HashSet<int>();
        foreach (var tankIndex in tanks)
        {
            if (tankIndex < 0 || tankIndex >= model.TankCount)
            {
                error = $"Бак с индексом {tankIndex} не найден: в загрузке {model.TankCount} баков.";
                return false;
            }

            if (!seen.Add(tankIndex))
            {
                error = $"Индекс бака {tankIndex} повторяется в порядке расхода.";
                return false;
            }
        }

        command = new TankOrderCommand(tanks);
        return true;
    }

    /// <summary>
    /// Приказ сенсоров: режим радара. Включённый радар даёт дальность и радиальную скорость,
    /// но выдаёт корабль чужим приёмникам облучения — это решение с ценой.
    /// </summary>
    private static bool TryParseSensors(
        JsonObject? arguments,
        ShipModel model,
        out ShipCommand command,
        out string error)
    {
        command = null!;
        error = string.Empty;

        if (!EnsureOnly(arguments, SensorsKeys, out error))
        {
            return false;
        }

        if (model.Sensor is null)
        {
            error = $"У корабля «{model.Definition.Id}» нет сенсорного модуля: приказ сенсоров отклонён.";
            return false;
        }

        if (arguments?["radar"] is not JsonValue value || !value.TryGetValue<string>(out var mode))
        {
            error = "Не задан режим радара (radar): нужен active или silent.";
            return false;
        }

        switch (mode)
        {
            case "active":
                command = new SensorsCommand(RadarActive: true);
                return true;

            case "silent":
                command = new SensorsCommand(RadarActive: false);
                return true;

            default:
                error = $"Неизвестный режим радара «{mode}»: поддерживаются active и silent.";
                return false;
        }
    }

    /// <summary>
    /// Приказ помехи: режим <c>noise</c>, <c>deceive</c> или <c>off</c>. Помеха ставится
    /// передатчиком радара, поэтому без сенсорного модуля приказ отклоняется.
    /// </summary>
    private static bool TryParseEcm(
        JsonObject? arguments,
        ShipModel model,
        out ShipCommand command,
        out string error)
    {
        command = null!;
        error = string.Empty;

        if (!EnsureOnly(arguments, EcmKeys, out error))
        {
            return false;
        }

        if (model.Sensor is null)
        {
            error = $"У корабля «{model.Definition.Id}» нет сенсорного модуля: приказ помехи отклонён.";
            return false;
        }

        if (arguments?["mode"] is not JsonValue value || !value.TryGetValue<string>(out var mode))
        {
            error = "Не задан режим помехи (mode): нужен noise, deceive или off.";
            return false;
        }

        switch (mode)
        {
            case "noise":
                command = new EcmCommand(EcmMode.Noise);
                return true;

            case "deceive":
                command = new EcmCommand(EcmMode.Deceive);
                return true;

            case "off":
                command = new EcmCommand(EcmMode.Off);
                return true;

            default:
                error = $"Неизвестный режим помехи «{mode}»: поддерживаются noise, deceive и off.";
                return false;
        }
    }

    /// <summary>Приказ отстрела: одна тепловая ловушка из отстрельщика. Приказы копятся.</summary>
    private static bool TryParseDecoys(
        JsonObject? arguments,
        ShipModel model,
        ShipState state,
        out ShipCommand command,
        out string error)
    {
        command = null!;
        error = string.Empty;

        if (!EnsureOnly(arguments, DecoysKeys, out error))
        {
            return false;
        }

        if (model.DecoyLauncher is null)
        {
            error = $"У корабля «{model.Definition.Id}» нет отстрельщика приманок: приказ отклонён.";
            return false;
        }

        if (state.DecoyCount <= 0)
        {
            // Запас проверяется и при применении: приказы копятся и ждут границы шага,
            // поэтому к моменту отстрела счётчик мог измениться.
            error = "Приманки кончились: отстрел отклонён.";
            return false;
        }

        command = new DecoysCommand();
        return true;
    }

    /// <summary>Отладочный приказ refuel: без аргументов, лишние отклоняются как у прочих приказов.</summary>
    private static bool TryParseRefuel(JsonObject? arguments, out ShipCommand command, out string error)
    {
        command = null!;
        error = string.Empty;

        if (!EnsureOnly(arguments, RefuelKeys, out error))
        {
            return false;
        }

        command = new RefuelCommand();
        return true;
    }

    /// <summary>
    /// Приказ ручного поворота: torque — знак полного момента RCS, −1, 0 или +1.
    /// Ноль означает «клавиша отпущена»: начинается автогашение угловой скорости.
    /// </summary>
    private static bool TryParseRotate(JsonObject? arguments, out ShipCommand command, out string error)
    {
        command = null!;
        error = string.Empty;

        if (!EnsureOnly(arguments, RotateKeys, out error))
        {
            return false;
        }

        if (!TryInt(arguments, "torque", out var torque, out error))
        {
            return false;
        }

        if (torque is < -1 or > 1)
        {
            error = "Аргумент torque должен быть −1, 0 или 1: знак полного момента RCS.";
            return false;
        }

        command = new RotateCommand(torque);
        return true;
    }

    /// <summary>
    /// Приказ ручного дросселя: direction — up (к полной тяге), down (к нулю)
    /// или hold (держать текущую). Сам дроссель движется к цели плавно, скоростью из конфига.
    /// </summary>
    private static bool TryParseSetThrottle(JsonObject? arguments, out ShipCommand command, out string error)
    {
        command = null!;
        error = string.Empty;

        if (!EnsureOnly(arguments, SetThrottleKeys, out error))
        {
            return false;
        }

        if (arguments?["direction"] is not JsonValue value || !value.TryGetValue<string>(out var direction))
        {
            error = "Не задано направление дросселя (direction): нужен up, down или hold.";
            return false;
        }

        command = direction switch
        {
            "up" => new SetThrottleCommand(ManualThrottleDirection.Up),
            "down" => new SetThrottleCommand(ManualThrottleDirection.Down),
            "hold" => new SetThrottleCommand(ManualThrottleDirection.Hold),
            _ => null!,
        };

        if (command is null)
        {
            error = $"Неизвестное направление дросселя «{direction}»: поддерживаются up, down и hold.";
            return false;
        }

        return true;
    }

    /// <summary>Приказ пуска/остановки двигателя: без аргументов, лишние отклоняются как у прочих.</summary>
    private static bool TryParseEngineToggle(JsonObject? arguments, out ShipCommand command, out string error)
    {
        command = null!;
        error = string.Empty;

        if (!EnsureOnly(arguments, EngineToggleKeys, out error))
        {
            return false;
        }

        command = new EngineToggleCommand();
        return true;
    }

    /// <summary>Приказ переключателя RCS: без аргументов, лишние отклоняются как у прочих.</summary>
    private static bool TryParseRcsToggle(JsonObject? arguments, out ShipCommand command, out string error)
    {
        command = null!;
        error = string.Empty;

        if (!EnsureOnly(arguments, RcsToggleKeys, out error))
        {
            return false;
        }

        command = new RcsToggleCommand();
        return true;
    }

    /// <summary>Приказ отмены манёвра: без аргументов, лишние отклоняются как у прочих.</summary>
    private static bool TryParseCancelManeuver(JsonObject? arguments, out ShipCommand command, out string error)
    {
        command = null!;
        error = string.Empty;

        if (!EnsureOnly(arguments, CancelManeuverKeys, out error))
        {
            return false;
        }

        command = new CancelManeuverCommand();
        return true;
    }

    private static bool TryDirection(
        JsonObject? arguments,
        bool required,
        out DirectionPreset preset,
        out double directionRad,
        out string error)
    {
        preset = DirectionPreset.Prograde;
        directionRad = 0;
        error = string.Empty;

        JsonNode? directionNode = null;
        JsonNode? presetNode = null;
        if (arguments is not null)
        {
            arguments.TryGetPropertyValue("direction_rad", out directionNode);
            arguments.TryGetPropertyValue("preset", out presetNode);
        }

        var hasDirection = directionNode is not null;
        var hasPreset = presetNode is not null;

        if (hasDirection && hasPreset)
        {
            error = "Заданы и direction_rad, и preset: нужно ровно одно.";
            return false;
        }

        if (!hasDirection && !hasPreset && required)
        {
            error = "Не задано направление: нужен direction_rad или preset.";
            return false;
        }

        if (hasDirection)
        {
            if (!TryDouble(directionNode!, out directionRad) || !double.IsFinite(directionRad))
            {
                error = "Аргумент direction_rad должен быть конечным числом.";
                return false;
            }

            preset = DirectionPreset.Fixed;
            return true;
        }

        if (hasPreset)
        {
            if (presetNode is not JsonValue value || !value.TryGetValue<string>(out var name))
            {
                error = "Аргумент preset должен быть строкой: prograde или retrograde.";
                return false;
            }

            preset = name switch
            {
                "prograde" => DirectionPreset.Prograde,
                "retrograde" => DirectionPreset.Retrograde,
                _ => DirectionPreset.Fixed,
            };

            if (preset == DirectionPreset.Fixed)
            {
                error = $"Неизвестный пресет направления «{name}»: поддерживаются prograde и retrograde.";
                return false;
            }
        }

        return true;
    }

    private static bool EnsureOnly(JsonObject? arguments, string[] allowed, out string error)
    {
        error = string.Empty;
        if (arguments is null)
        {
            return true;
        }

        foreach (var pair in arguments)
        {
            if (!allowed.Contains(pair.Key, StringComparer.Ordinal))
            {
                error = $"Неизвестный аргумент приказа: {pair.Key}.";
                return false;
            }
        }

        return true;
    }

    private static bool TryPositiveDouble(JsonObject? arguments, string key, out double value, out string error)
    {
        error = string.Empty;
        value = 0;

        if (arguments?[key] is not { } node)
        {
            error = $"Не задан аргумент {key}.";
            return false;
        }

        if (!TryDouble(node, out value) || !(value > 0) || !double.IsFinite(value))
        {
            error = $"Аргумент {key} должен быть положительным конечным числом.";
            return false;
        }

        return true;
    }

    private static bool TryDouble(JsonNode node, out double value)
    {
        value = 0;
        return node is JsonValue jsonValue && jsonValue.TryGetValue(out value);
    }

    private static bool TryInt(JsonObject? arguments, string key, out int value, out string error)
    {
        error = string.Empty;
        value = 0;

        if (arguments?[key] is not { } node)
        {
            error = $"Не задан аргумент {key}.";
            return false;
        }

        if (!TryInt(node, out value))
        {
            error = $"Аргумент {key} должен быть целым числом.";
            return false;
        }

        return true;
    }

    private static bool TryInt(JsonNode node, out int value)
    {
        value = 0;
        return node is JsonValue jsonValue && jsonValue.TryGetValue(out value);
    }
}
