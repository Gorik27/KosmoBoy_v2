using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Правила поиска по списку тел снимка мира (тикет 125): ближайшее тело, ближайшая планета,
/// звезда и тело по идентификатору. Четыре теста ближайших тел переехали сюда из
/// <c>LevelFitMathTests</c> (тикет 44) без изменений смысла.
/// </summary>
public sealed class SnapshotBodySearchTests
{
    private static BodySnapshot Body(string id, double xM, double yM, bool isStar = false, double radiusM = 1000) => new()
    {
        Id = id,
        Name = id,
        MassKg = 1e20,
        RadiusM = radiusM,
        PositionM = new Vec2(xM, yM),
        VelocityMS = Vec2.Zero,
        IsStar = isStar,
    };

    // ——— ближайшее тело (включая звезду) ———

    [Fact]
    public void NearestBody_includes_the_star()
    {
        var bodies = new List<BodySnapshot>
        {
            Body("planet", 1e9, 0),
            Body("star", 0, 0, isStar: true),
        };

        var body = SnapshotBodySearch.NearestBody(bodies, new Vec2(1, 0));

        Assert.Equal("star", body!.Id);
    }

    [Fact]
    public void NearestBody_breaks_tie_by_smaller_id_in_both_list_orders()
    {
        var forward = new List<BodySnapshot> { Body("beta", -1e6, 0), Body("alpha", 1e6, 0) };
        var backward = new List<BodySnapshot> { Body("alpha", 1e6, 0), Body("beta", -1e6, 0) };

        Assert.Equal("alpha", SnapshotBodySearch.NearestBody(forward, Vec2.Zero)!.Id);
        Assert.Equal("alpha", SnapshotBodySearch.NearestBody(backward, Vec2.Zero)!.Id);
    }

    [Fact]
    public void NearestBody_empty_list_returns_null()
    {
        Assert.Null(SnapshotBodySearch.NearestBody([], Vec2.Zero));
    }

    // ——— ближайшая планета (без звезды) ———

    [Fact]
    public void NearestPlanet_skips_the_star_and_takes_closest_body()
    {
        var bodies = new List<BodySnapshot>
        {
            Body("star", 0, 0, isStar: true),
            Body("far", 1e9, 0),
            Body("near", 1e6, 0),
        };

        var planet = SnapshotBodySearch.NearestPlanet(bodies, new Vec2(2e6, 0));

        Assert.Equal("near", planet!.Id);
    }

    [Fact]
    public void NearestPlanet_breaks_tie_by_smaller_id_in_both_list_orders()
    {
        var forward = new List<BodySnapshot> { Body("beta", -1e6, 0), Body("alpha", 1e6, 0) };
        var backward = new List<BodySnapshot> { Body("alpha", 1e6, 0), Body("beta", -1e6, 0) };

        Assert.Equal("alpha", SnapshotBodySearch.NearestPlanet(forward, Vec2.Zero)!.Id);
        Assert.Equal("alpha", SnapshotBodySearch.NearestPlanet(backward, Vec2.Zero)!.Id);
    }

    [Fact]
    public void NearestPlanet_without_planets_returns_null()
    {
        var bodies = new List<BodySnapshot> { Body("star", 0, 0, isStar: true) };

        Assert.Null(SnapshotBodySearch.NearestPlanet(bodies, Vec2.Zero));
        Assert.Null(SnapshotBodySearch.NearestPlanet([], Vec2.Zero));
    }

    // ——— якорь планетного уровня (тикет 132) ———

    [Fact]
    public void PlanetAnchor_takes_the_nearest_planet_and_falls_back_to_the_star()
    {
        var bodies = new List<BodySnapshot>
        {
            Body("star", 0, 0, isStar: true),
            Body("far", 1e9, 0),
            Body("near", 1e6, 0),
        };

        Assert.Equal("near", SnapshotBodySearch.PlanetAnchor(bodies, new Vec2(2e6, 0))!.Id);

        // Планет нет — звезда.
        var oneStar = new List<BodySnapshot> { Body("star", 0, 0, isStar: true) };
        Assert.Equal("star", SnapshotBodySearch.PlanetAnchor(oneStar, Vec2.Zero)!.Id);

        // Ни планет, ни звезды — null.
        Assert.Null(SnapshotBodySearch.PlanetAnchor([], Vec2.Zero));
    }

    [Fact]
    public void PlanetAnchor_breaks_tie_by_smaller_id_in_both_list_orders()
    {
        var forward = new List<BodySnapshot> { Body("beta", -1e6, 0), Body("alpha", 1e6, 0) };
        var backward = new List<BodySnapshot> { Body("alpha", 1e6, 0), Body("beta", -1e6, 0) };

        Assert.Equal("alpha", SnapshotBodySearch.PlanetAnchor(forward, Vec2.Zero)!.Id);
        Assert.Equal("alpha", SnapshotBodySearch.PlanetAnchor(backward, Vec2.Zero)!.Id);
    }

    // ——— звезда ———

    [Fact]
    public void Star_returns_the_star_of_the_list()
    {
        var bodies = new List<BodySnapshot> { Body("planet", 1e9, 0), Body("star", 0, 0, isStar: true) };

        Assert.Equal("star", SnapshotBodySearch.Star(bodies)!.Id);
    }

    [Fact]
    public void Star_missing_star_returns_null()
    {
        var bodies = new List<BodySnapshot> { Body("planet", 1e9, 0) };

        Assert.Null(SnapshotBodySearch.Star(bodies));
        Assert.Null(SnapshotBodySearch.Star([]));
    }

    // ——— тело по идентификатору ———

    [Fact]
    public void ById_finds_the_body_by_its_id()
    {
        var bodies = new List<BodySnapshot> { Body("alpha", 1e6, 0), Body("beta", -1e6, 0) };

        Assert.Equal("beta", SnapshotBodySearch.ById(bodies, "beta")!.Id);
    }

    [Fact]
    public void ById_unknown_id_returns_null()
    {
        var bodies = new List<BodySnapshot> { Body("alpha", 1e6, 0) };

        Assert.Null(SnapshotBodySearch.ById(bodies, "nope"));
    }

    [Fact]
    public void ById_null_id_returns_null()
    {
        var bodies = new List<BodySnapshot> { Body("alpha", 1e6, 0) };

        Assert.Null(SnapshotBodySearch.ById(bodies, null));
    }
}
