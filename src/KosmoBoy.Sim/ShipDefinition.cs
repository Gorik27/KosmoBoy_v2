using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>Корпус корабля: сухая масса, радиус инерции и зарезервированные пределы перегрузки.</summary>
public sealed record HullDefinition
{
    /// <summary>Длина корпуса по умолчанию, м: сенсоры разрешают силуэт и отличают приманку.</summary>
    public const double DefaultLengthM = 100;

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>Сухая масса корпуса без модулей, кг.</summary>
    [JsonPropertyName("dry_mass_kg")]
    public required double DryMassKg { get; init; }

    /// <summary>Радиус инерции, м: момент инерции считается как <c>I = m·r_g²</c>.</summary>
    [JsonPropertyName("radius_of_gyration_m")]
    public required double RadiusOfGyrationM { get; init; }

    /// <summary>Предел перегрузки по конструкции; в первой версии не действует, но в данных есть.</summary>
    [JsonPropertyName("structural_g_limit")]
    public double? StructuralGLimit { get; init; }

    /// <summary>Предел перегрузки экипажа; в первой версии не действует, но в данных есть.</summary>
    [JsonPropertyName("crew_g_limit")]
    public double? CrewGLimit { get; init; }

    /// <summary>
    /// Длина корпуса, м: по ней сенсор разрешает силуэт и отличает корабль от маленькой приманки.
    /// Отсутствие — <see cref="DefaultLengthM"/>; у кораблей, где поле не задано, отпечаток не меняется.
    /// </summary>
    [JsonPropertyName("length_m")]
    public double? LengthM { get; init; }

    /// <summary>Длина корпуса для сенсоров: заданная в данных или <see cref="DefaultLengthM"/>.</summary>
    [JsonIgnore]
    public double EffectiveLengthM => LengthM ?? DefaultLengthM;

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id))
        {
            throw new ContentFormatException("У корпуса не задан идентификатор (id).");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new ContentFormatException($"У корпуса «{Id}» не задано имя (name).");
        }

        if (!double.IsFinite(DryMassKg) || DryMassKg <= 0)
        {
            throw new ContentFormatException(
                $"У корпуса «{Id}» сухая масса (dry_mass_kg) должна быть положительным конечным числом.");
        }

        if (!double.IsFinite(RadiusOfGyrationM) || RadiusOfGyrationM <= 0)
        {
            throw new ContentFormatException(
                $"У корпуса «{Id}» радиус инерции (radius_of_gyration_m) должен быть положительным конечным числом.");
        }

        foreach (var (value, field, what) in new[]
                 {
                     (StructuralGLimit, "structural_g_limit", "предел перегрузки по конструкции"),
                     (CrewGLimit, "crew_g_limit", "предел перегрузки экипажа"),
                     (LengthM, "length_m", "длина корпуса"),
                 })
        {
            if (value is { } limit && (!double.IsFinite(limit) || limit <= 0))
            {
                throw new ContentFormatException(
                    $"У корпуса «{Id}» {what} ({field}) должен быть положительным конечным числом.");
            }
        }
    }

    internal object Canonical() => LengthM is { } length
        ? new
        {
            id = Id,
            name = Name,
            dry_mass_kg = DryMassKg,
            radius_of_gyration_m = RadiusOfGyrationM,
            structural_g_limit = StructuralGLimit,
            crew_g_limit = CrewGLimit,
            length_m = length,
        }
        : new
        {
            id = Id,
            name = Name,
            dry_mass_kg = DryMassKg,
            radius_of_gyration_m = RadiusOfGyrationM,
            structural_g_limit = StructuralGLimit,
            crew_g_limit = CrewGLimit,
        };
}

/// <summary>Строка загрузки: модуль по идентификатору и число его экземпляров.</summary>
public sealed record LoadoutEntry
{
    [JsonPropertyName("module")]
    public required string ModuleId { get; init; }

    [JsonPropertyName("count")]
    public int Count { get; init; } = 1;

    internal void Validate(string shipId)
    {
        if (string.IsNullOrWhiteSpace(ModuleId))
        {
            throw new ContentFormatException($"В загрузке корабля «{shipId}» есть строка без модуля (module).");
        }

        if (Count <= 0)
        {
            throw new ContentFormatException(
                $"В загрузке корабля «{shipId}» у модуля «{ModuleId}» число экземпляров (count) должно быть положительным.");
        }
    }

    internal object Canonical() => new { module = ModuleId, count = Count };
}

/// <summary>
/// Корабль из данных: корпус и загрузка — список модулей с количеством и порядком расхода баков.
/// Геометрии нет: тяга проходит через центр масс, момент инерции считается по радиусу инерции корпуса.
/// Файл корабля ссылается на общие файлы модулей; их прикрепляет клиент через <see cref="WithModules"/>,
/// потому что ядро потоков не открывает и файлов не знает.
/// </summary>
public sealed record ShipDefinition
{
    public const int CurrentFormatVersion = 1;

    private string? _fingerprint;

    [JsonPropertyName("format_version")]
    public required int FormatVersion { get; init; }

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("hull")]
    public required HullDefinition Hull { get; init; }

    [JsonPropertyName("loadout")]
    public required IReadOnlyList<LoadoutEntry> Loadout { get; init; }

    /// <summary>
    /// Начальный порядок расхода баков — индексы экземпляров баков в порядке загрузки.
    /// Отсутствие — порядок загрузки; в бою порядок меняется приказом.
    /// </summary>
    [JsonPropertyName("tank_order")]
    public IReadOnlyList<int>? TankOrder { get; init; }

    /// <summary>
    /// Сигнатура корабля для сенсоров: RCS, оптическое сечение и альбедо по трём секторам,
    /// температура радиаторов и доля излучения факела. Отсутствие — значения по умолчанию
    /// из справочника (<see cref="SignatureDefinition.Default"/>).
    /// </summary>
    [JsonPropertyName("signature")]
    public SignatureDefinition? Signature { get; init; }

    /// <summary>Разобранные модули, прикреплённые клиентом по идентификаторам загрузки.</summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, ModuleDefinition> Modules { get; private set; } =
        new Dictionary<string, ModuleDefinition>(StringComparer.Ordinal);

    /// <summary>
    /// Короткий отпечаток канонической формы: корпус, загрузка, порядок баков и все прикреплённые
    /// модули. Правка файла модуля меняет отпечаток корабля, даже если файл корабля не менялся.
    /// </summary>
    [JsonIgnore]
    public string Fingerprint => _fingerprint ??= Hashing.Short(CanonicalJson());

    public static ShipDefinition Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        return ParseCore(() => JsonSerializer.Deserialize<ShipDefinition>(json, StrictJson.Options));
    }

    public static ShipDefinition Parse(Stream utf8Stream)
    {
        ArgumentNullException.ThrowIfNull(utf8Stream);

        return ParseCore(() => JsonSerializer.Deserialize<ShipDefinition>(utf8Stream, StrictJson.Options));
    }

    /// <summary>Прикрепить разобранные модули загрузки; без них корабль не создаётся.</summary>
    public ShipDefinition WithModules(IReadOnlyDictionary<string, ModuleDefinition> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);

        var required = new Dictionary<string, ModuleDefinition>(StringComparer.Ordinal);
        foreach (var entry in Loadout)
        {
            if (!modules.TryGetValue(entry.ModuleId, out var module))
            {
                throw new ContentFormatException(
                    $"В загрузке корабля «{Id}» модуль «{entry.ModuleId}» не найден среди прикреплённых модулей.");
            }

            module.Validate();
            required[entry.ModuleId] = module;
        }

        var ship = (ShipDefinition)MemberwiseClone();
        ship.Modules = required;
        ship._fingerprint = null;
        ship.ValidateResolved();
        return ship;
    }

    internal void Validate()
    {
        if (FormatVersion != CurrentFormatVersion)
        {
            throw new ContentFormatException(
                $"Неподдерживаемая версия формата корабля: {FormatVersion}. Поддерживается версия {CurrentFormatVersion}.");
        }

        if (string.IsNullOrWhiteSpace(Id))
        {
            throw new ContentFormatException("У корабля не задан идентификатор (id).");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new ContentFormatException($"У корабля «{Id}» не задано имя (name).");
        }

        Hull?.Validate();

        if (Loadout is null || Loadout.Count == 0)
        {
            throw new ContentFormatException($"У корабля «{Id}» пустая загрузка (loadout).");
        }

        foreach (var entry in Loadout)
        {
            entry?.Validate(Id);
        }

        Signature?.Validate();

        if (TankOrder is null)
        {
            return;
        }

        foreach (var index in TankOrder)
        {
            if (index < 0)
            {
                throw new ContentFormatException(
                    $"У корабля «{Id}» в порядке баков (tank_order) отрицательный индекс {index}.");
            }
        }
    }

    /// <summary>Проверка после прикрепления модулей: обязательные виды модулей и порядок баков.</summary>
    internal void ValidateResolved()
    {
        Validate();

        var tankCount = 0;
        var engineCount = 0;
        var rcsCount = 0;
        foreach (var entry in Loadout)
        {
            var module = Modules[entry.ModuleId];
            switch (module.Kind)
            {
                case ModuleKind.Tank:
                    tankCount += entry.Count;
                    break;
                case ModuleKind.Engine:
                    engineCount += entry.Count;
                    break;
                case ModuleKind.Rcs:
                    rcsCount += entry.Count;
                    break;
            }
        }

        if (tankCount == 0)
        {
            throw new ContentFormatException($"У корабля «{Id}» в загрузке нет ни одного бака.");
        }

        if (engineCount == 0)
        {
            throw new ContentFormatException($"У корабля «{Id}» в загрузке нет ни одного маршевого двигателя.");
        }

        if (rcsCount == 0)
        {
            throw new ContentFormatException($"У корабля «{Id}» в загрузке нет ни одного модуля RCS.");
        }

        if (TankOrder is { } order)
        {
            if (order.Count != tankCount)
            {
                throw new ContentFormatException(
                    $"У корабля «{Id}» порядок баков (tank_order) содержит {order.Count} индексов, а баков {tankCount}.");
            }

            var seen = new HashSet<int>();
            foreach (var index in order)
            {
                if (index >= tankCount)
                {
                    throw new ContentFormatException(
                        $"У корабля «{Id}» в порядке баков (tank_order) индекс {index} выходит за пределы списка баков.");
                }

                if (!seen.Add(index))
                {
                    throw new ContentFormatException(
                        $"У корабля «{Id}» в порядке баков (tank_order) индекс {index} повторяется.");
                }
            }
        }
    }

    private static ShipDefinition ParseCore(Func<ShipDefinition?> deserialize)
    {
        var ship = StrictJson.Parse(deserialize, "корабля");
        ship.Validate();
        return ship;
    }

    private string CanonicalJson()
    {
        var ship = new JsonObject
        {
            ["format_version"] = FormatVersion,
            ["id"] = Id,
            ["name"] = Name,
            ["hull"] = JsonSerializer.SerializeToNode(Hull.Canonical()),
            ["loadout"] = JsonSerializer.SerializeToNode(Loadout.Select(entry => entry.Canonical()).ToArray()),
            ["tank_order"] = TankOrder is null ? null : JsonSerializer.SerializeToNode(TankOrder.ToArray()),
            // Модули прикрепляет клиент; порядок сортирован, чтобы отпечаток не зависел от порядка файлов.
            ["modules"] = JsonSerializer.SerializeToNode(Modules
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new { id = pair.Key, fingerprint = pair.Value.Fingerprint })
                .ToArray()),
        };

        // Необязательное поле входит в отпечаток только когда задано: корабли без сигнатуры
        // сохраняют свою идентичность.
        if (Signature is not null)
        {
            ship["signature"] = JsonSerializer.SerializeToNode(Signature.Canonical());
        }

        return ship.ToJsonString();
    }
}
