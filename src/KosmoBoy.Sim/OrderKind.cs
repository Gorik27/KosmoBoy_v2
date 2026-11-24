namespace KosmoBoy.Sim;

/// <summary>
/// Вид приказа — единственного способа изменить мир (спека, § 4).
/// Имена членов совпадают с именами видов в данных (snake_case).
/// </summary>
public enum OrderKind
{
    Attitude,
    Burn,
    Rcs,
    Launch,
    Guide,
    Sensors,
    Ecm,
    Decoys,
    Jettison,
    TankOrder,
    SetTarget,
    Alarm,
    CancelAlarm,
    Refuel,
    Rotate,
    SetThrottle,
    EngineToggle,
    RcsToggle,
}
