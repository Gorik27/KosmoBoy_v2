using System.Text.Json.Nodes;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>Приказы корабля для тестов: те же данные, что отдаёт интерфейс или скрипт.</summary>
internal static class ShipOrders
{
    public static readonly SideId Player = new("player");

    public static Order Burn(
        double deltaVMS,
        double? atGameTimeSec = null,
        string preset = "prograde",
        SideId? side = null) =>
        new()
        {
            Kind = OrderKind.Burn,
            Side = side ?? Player,
            AtGameTimeSec = atGameTimeSec,
            Arguments = new JsonObject { ["delta_v_m_s"] = deltaVMS, ["preset"] = preset },
        };

    public static Order BurnToDirection(double deltaVMS, double directionRad, double? atGameTimeSec = null) =>
        new()
        {
            Kind = OrderKind.Burn,
            Side = Player,
            AtGameTimeSec = atGameTimeSec,
            Arguments = new JsonObject
            {
                ["delta_v_m_s"] = deltaVMS,
                ["direction_rad"] = directionRad,
            },
        };

    public static Order Attitude(double directionRad, double? atGameTimeSec = null, SideId? side = null) =>
        new()
        {
            Kind = OrderKind.Attitude,
            Side = side ?? Player,
            AtGameTimeSec = atGameTimeSec,
            Arguments = new JsonObject { ["direction_rad"] = directionRad },
        };

    /// <summary>Приказ сенсоров: включить или выключить радар.</summary>
    public static Order Radar(bool active, SideId? side = null) =>
        new()
        {
            Kind = OrderKind.Sensors,
            Side = side ?? Player,
            Arguments = new JsonObject { ["radar"] = active ? "active" : "silent" },
        };

    /// <summary>Приказ помехи: шумовая, обманная или выключить.</summary>
    public static Order Ecm(EcmMode mode, SideId? side = null) =>
        new()
        {
            Kind = OrderKind.Ecm,
            Side = side ?? Player,
            Arguments = new JsonObject
            {
                ["mode"] = mode switch
                {
                    EcmMode.Noise => "noise",
                    EcmMode.Deceive => "deceive",
                    _ => "off",
                },
            },
        };

    /// <summary>Приказ отстрела приманки.</summary>
    public static Order Decoys(SideId? side = null, double? atGameTimeSec = null) =>
        new()
        {
            Kind = OrderKind.Decoys,
            Side = side ?? Player,
            AtGameTimeSec = atGameTimeSec,
        };

    /// <summary>Отладочный приказ refuel: пополнить несброшенные баки.</summary>
    public static Order Refuel(double? atGameTimeSec = null, SideId? side = null) =>
        new()
        {
            Kind = OrderKind.Refuel,
            Side = side ?? Player,
            AtGameTimeSec = atGameTimeSec,
        };

    public static Order Jettison(int tankIndex, double? atGameTimeSec = null) =>
        new()
        {
            Kind = OrderKind.Jettison,
            Side = Player,
            AtGameTimeSec = atGameTimeSec,
            Arguments = new JsonObject { ["tank"] = tankIndex },
        };

    public static Order TankOrder(int[] tanks)
    {
        var array = new JsonArray();
        foreach (var tank in tanks)
        {
            array.Add(tank);
        }

        return new Order
        {
            Kind = OrderKind.TankOrder,
            Side = Player,
            Arguments = new JsonObject { ["tanks"] = array },
        };
    }

    /// <summary>Ручной поворот: знак полного момента RCS, пока клавиша зажата; 0 — отпускание.</summary>
    public static Order Rotate(int torque, double? atGameTimeSec = null, SideId? side = null) =>
        new()
        {
            Kind = OrderKind.Rotate,
            Side = side ?? Player,
            AtGameTimeSec = atGameTimeSec,
            Arguments = new JsonObject { ["torque"] = torque },
        };

    /// <summary>Ручной дроссель: направление движения к полной тяге, нулю или удержание.</summary>
    public static Order SetThrottle(string direction, double? atGameTimeSec = null, SideId? side = null) =>
        new()
        {
            Kind = OrderKind.SetThrottle,
            Side = side ?? Player,
            AtGameTimeSec = atGameTimeSec,
            Arguments = new JsonObject { ["direction"] = direction },
        };

    /// <summary>Ручной пуск или остановка маршевого двигателя.</summary>
    public static Order EngineToggle(double? atGameTimeSec = null, SideId? side = null) =>
        new()
        {
            Kind = OrderKind.EngineToggle,
            Side = side ?? Player,
            AtGameTimeSec = atGameTimeSec,
        };

    /// <summary>Переключатель RCS (тикет 69): без аргументов, меняет признак на противоположный.</summary>
    public static Order RcsToggle(double? atGameTimeSec = null, SideId? side = null) =>
        new()
        {
            Kind = OrderKind.RcsToggle,
            Side = side ?? Player,
            AtGameTimeSec = atGameTimeSec,
        };

    /// <summary>Отмена запланированного манёвра (тикет 81): без аргументов.</summary>
    public static Order CancelManeuver(double? atGameTimeSec = null, SideId? side = null) =>
        new()
        {
            Kind = OrderKind.CancelManeuver,
            Side = side ?? Player,
            AtGameTimeSec = atGameTimeSec,
        };
}
