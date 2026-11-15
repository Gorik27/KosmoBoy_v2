namespace KosmoBoy.Sim;

/// <summary>
/// Эфемеридный слой: положения тел карты как функция времени. Тела в рантайме не интегрируются —
/// есть ровно один источник их положения, и это эфемерида.
/// </summary>
public interface IEphemeris
{
    /// <summary>Число тел карты, не считая звезду; звезда покоится в начале координат.</summary>
    int BodyCount { get; }

    /// <summary>Вектор состояния тела в гелиоцентрических координатах на момент t от эпохи карты.</summary>
    BodyState StateAt(int bodyIndex, double secondsFromEpoch);
}
