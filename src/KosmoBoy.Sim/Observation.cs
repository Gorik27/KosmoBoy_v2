namespace KosmoBoy.Sim;

/// <summary>
/// Сенсорная картина стороны — единственное, что видят интерфейс, ИИ и скрипты.
/// Истинного состояния чужих объектов она не содержит по построению. Свой корабль точный:
/// его состояние, загрузка и производные величины известны борту без сенсоров.
/// </summary>
public sealed record Observation
{
    public required SideId Side { get; init; }

    public required double GameTimeSec { get; init; }

    /// <summary>Свой корабль стороны; null — у стороны нет корабля.</summary>
    public ShipSnapshot? OwnShip { get; init; }

    /// <summary>
    /// Тела карты на момент наблюдения. Их эфемериды известны всем сторонам заранее, поэтому это
    /// не истина о противнике, а данные карты; панели и карта берут тела отсюда, а не из снимка мира.
    /// </summary>
    public required IReadOnlyList<BodySnapshot> Bodies { get; init; }

    /// <summary>
    /// Сенсорная картина: режим радара и треки. Чужие объекты видны только как треки —
    /// с пеленгом, дальностью (может отсутствовать), их σ, классом, уверенностью, источником
    /// и возрастом данных.
    /// </summary>
    public required SensorSnapshot Sensors { get; init; }
}
