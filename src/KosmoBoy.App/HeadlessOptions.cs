using System.Text.Json;
using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>Настройки headless-режима скриншота (тикет 51).</summary>
/// <param name="SettlePrediction">
/// Прогноз считается синхронно до полного горизонта: бюджет 8 мс/кадр отключается.
/// </param>
/// <param name="LiveFrames">
/// Прогноз считается живой асинхронной веткой (тикет 107): N прогонов кадрового обновления
/// с фоновыми работниками вместо синхронного расчёта.
/// </param>
internal sealed record HeadlessOptions(bool SettlePrediction, int LiveFrames = 0);

/// <summary>
/// Разбор имени вида приказа из данных (snake_case, как в JSON) в <see cref="OrderKind"/>.
/// Обратное преобразование к <c>DataNames.Of</c> ядра: интерфейс не лезет во внутренности Sim.
/// </summary>
internal static class OrderKindNames
{
    private static readonly IReadOnlyDictionary<string, OrderKind> ByName =
        Enum.GetValues<OrderKind>().ToDictionary(
            kind => JsonNamingPolicy.SnakeCaseLower.ConvertName(kind.ToString()),
            StringComparer.Ordinal);

    public static OrderKind? TryParse(string name) =>
        ByName.TryGetValue(name, out var kind) ? kind : null;
}
