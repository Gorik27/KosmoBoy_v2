using System.Text.Json;
using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>
/// Определение мира: файл сценария формата 2. Строгий JSON в UTF-8, ключи — snake_case,
/// значения — в СИ. Неизвестные поля и пропущенные обязательные отвергаются;
/// необязательное поле получает значение по умолчанию, а не ошибку.
///
/// Сценарий ссылается на карту звёздной системы по идентификатору; саму карту прикрепляет клиент
/// (<see cref="WithSystem"/>) — ядро потоков не открывает и файлов не знает.
/// </summary>
public sealed class WorldDefinition
{
    public const int CurrentFormatVersion = 2;

    /// <summary>Эпоха по умолчанию — 2100-01-01T00:00:00Z в секундах от 1970-01-01.</summary>
    public const double DefaultEpochUnixSeconds = 4102444800;

    private string? _fingerprint;

    [JsonPropertyName("format_version")]
    public required int FormatVersion { get; init; }

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>Идентификатор карты звёздной системы; файл карты лежит вне сценария.</summary>
    [JsonPropertyName("system")]
    public required string SystemId { get; init; }

    /// <summary>Эпоха сценария: секунды от 1970-01-01T00:00:00Z. Календарь — принадлежность интерфейса.</summary>
    [JsonPropertyName("epoch_unix_s")]
    public double EpochUnixSeconds { get; init; } = DefaultEpochUnixSeconds;

    /// <summary>Лимит времени боя: при его достижении бой заканчивается вничью по времени.</summary>
    [JsonPropertyName("time_limit_s")]
    public required double TimeLimitSeconds { get; init; }

    /// <summary>Стартовое состояние пробного тела; отсутствие — в мире нет пробного тела.</summary>
    [JsonPropertyName("probe")]
    public StartStateDefinition? Probe { get; init; }

    [JsonPropertyName("sides")]
    public required IReadOnlyList<SideDefinition> Sides { get; init; }

    /// <summary>Карта, прикреплённая клиентом. В файле сценария её нет: сценарий несёт только ссылку.</summary>
    [JsonIgnore]
    public StarSystemDefinition? StarSystem { get; private set; }

    /// <summary>
    /// Загрузки кораблей, прикреплённые клиентом по идентификаторам сторон. В файле сценария их нет:
    /// сценарий ссылается на файл корабля, а сам корабль и его модули читает клиент.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, ShipDefinition> Ships { get; private set; } =
        new Dictionary<string, ShipDefinition>(StringComparer.Ordinal);

    /// <summary>Короткий хеш канонической формы файла: входит в манифест сохранения и в отчёт.</summary>
    [JsonIgnore]
    public string Fingerprint => _fingerprint ??= Hashing.Short(CanonicalJson());

    public static WorldDefinition Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        return ParseCore(() => JsonSerializer.Deserialize<WorldDefinition>(json, StrictJson.Options));
    }

    public static WorldDefinition Parse(Stream utf8Stream)
    {
        ArgumentNullException.ThrowIfNull(utf8Stream);

        return ParseCore(() => JsonSerializer.Deserialize<WorldDefinition>(utf8Stream, StrictJson.Options));
    }

    /// <summary>Прикрепить карту системы к сценарию. Отпечаток сценария от этого не меняется.</summary>
    public WorldDefinition WithSystem(StarSystemDefinition system)
    {
        ArgumentNullException.ThrowIfNull(system);
        EnsureSystemMatches(system);

        // MemberwiseClone копирует все поля, включая отпечаток, поэтому новое поле сценария
        // не потребует правки здесь.
        var world = (WorldDefinition)MemberwiseClone();
        world.StarSystem = system;
        return world;
    }

    /// <summary>
    /// Прикрепить загрузки кораблей сторон. Сценарий несёт только идентификаторы, поэтому файлы
    /// кораблей и модулей открывает клиент; отпечаток сценария от этого не меняется.
    /// </summary>
    public WorldDefinition WithShips(IReadOnlyDictionary<string, ShipDefinition> ships)
    {
        ArgumentNullException.ThrowIfNull(ships);

        var world = (WorldDefinition)MemberwiseClone();
        world.Ships = ships;
        return world;
    }

    internal void Validate()
    {
        if (FormatVersion != CurrentFormatVersion)
        {
            throw new ContentFormatException(
                $"Неподдерживаемая версия формата сценария: {FormatVersion}. Поддерживается версия {CurrentFormatVersion}.");
        }

        if (string.IsNullOrWhiteSpace(Id))
        {
            throw new ContentFormatException("В сценарии не задан идентификатор (id).");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new ContentFormatException("В сценарии не задано имя (name).");
        }

        if (string.IsNullOrWhiteSpace(SystemId))
        {
            throw new ContentFormatException("В сценарии не задана карта системы (system).");
        }

        if (!double.IsFinite(EpochUnixSeconds))
        {
            throw new ContentFormatException("Эпоха сценария (epoch_unix_s) должна быть конечным числом.");
        }

        if (!double.IsFinite(TimeLimitSeconds) || TimeLimitSeconds <= 0)
        {
            throw new ContentFormatException("Лимит времени сценария (time_limit_s) должен быть положительным конечным числом.");
        }

        if (Sides is null || Sides.Count == 0)
        {
            throw new ContentFormatException("В сценарии нет ни одной стороны (sides).");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var side in Sides)
        {
            if (side is null)
            {
                throw new ContentFormatException("В списке сторон (sides) есть пустая запись.");
            }

            side.Validate();

            if (!seen.Add(side.Id))
            {
                throw new ContentFormatException($"Сторона «{side.Id}» встречается в сценарии больше одного раза.");
            }
        }

        Probe?.Validate("пробного тела (probe)");
    }

    /// <summary>Проверка перед созданием мира: карта и корабли должны быть прикреплены, а стартовые состояния — разрешаться.</summary>
    internal void ValidateForSimulation()
    {
        Validate();

        if (StarSystem is null)
        {
            throw new ContentFormatException(
                $"К сценарию «{Id}» не прикреплена карта системы «{SystemId}»: клиент обязан передать её через WithSystem.");
        }

        EnsureSystemMatches(StarSystem);

        foreach (var side in Sides)
        {
            side.ValidateAgainst(StarSystem);

            if (side.ShipId is not { } shipId)
            {
                continue;
            }

            if (!Ships.TryGetValue(shipId, out var ship))
            {
                throw new ContentFormatException(
                    $"К сценарию «{Id}» не прикреплён корабль «{shipId}» стороны «{side.Id}»: " +
                    "клиент обязан передать его через WithShips.");
            }

            if (ship.Modules.Count == 0)
            {
                throw new ContentFormatException(
                    $"У корабля «{shipId}» не прикреплены модули: клиент обязан передать их через WithModules.");
            }

            ship.ValidateResolved();
        }

        Probe?.ValidateAgainst(StarSystem, "пробного тела (probe)");
    }

    /// <summary>Сдвиг времени эфемерид: игровое время сценария плюс этот сдвиг — секунды от эпохи карты.</summary>
    internal double EphemerisOffsetSecFor(StarSystemDefinition system) => EpochUnixSeconds - system.EpochUnixSeconds;

    private void EnsureSystemMatches(StarSystemDefinition system)
    {
        if (!string.Equals(system.Id, SystemId, StringComparison.Ordinal))
        {
            throw new ContentFormatException(
                $"Сценарий «{Id}» ссылается на карту «{SystemId}», а передана карта «{system.Id}».");
        }
    }

    private static WorldDefinition ParseCore(Func<WorldDefinition?> deserialize)
    {
        var world = StrictJson.Parse(deserialize, "сценария");
        world.Validate();
        return world;
    }

    private string CanonicalJson() => JsonSerializer.Serialize(new
    {
        format_version = FormatVersion,
        id = Id,
        name = Name,
        system = SystemId,
        epoch_unix_s = EpochUnixSeconds,
        time_limit_s = TimeLimitSeconds,
        probe = Probe?.Canonical(),
        sides = Sides.Select(side => side.Canonical()).ToArray(),
    });
}
