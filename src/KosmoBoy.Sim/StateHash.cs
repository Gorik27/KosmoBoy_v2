using System.Text.Json;

namespace KosmoBoy.Sim;

/// <summary>
/// Каноническая форма состояния мира и её короткий хеш. Состояние описывается только тем,
/// от чего зависит следующий шаг; порядок полей фиксирован, культура и системное время
/// не участвуют.
/// </summary>
internal static class StateHash
{
    public static string Compute(
        WorldDefinition world,
        IReadOnlyList<SideId> sides,
        double gameTimeSec,
        ulong seed,
        bool ended)
    {
        var canonical = JsonSerializer.Serialize(new
        {
            format_version = WorldSnapshot.CurrentFormatVersion,
            game_time_s = gameTimeSec,
            seed = seed,
            scenario_id = world.Id,
            scenario_fingerprint = world.Fingerprint,
            sides = sides.Select(side => side.Value).ToArray(),
            ended = ended,
        });

        return Hashing.Short(canonical);
    }
}
