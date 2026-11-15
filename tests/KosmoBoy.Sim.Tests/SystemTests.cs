using System.Text.Json.Nodes;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>Карта звёздной системы как контент: формат, зарезервированные секции, отказы.</summary>
public sealed class SystemTests
{
    private const string OneBodySystem =
        """
        {
          "format_version": 1,
          "id": "test-system",
          "name": "Тестовая карта",
          "epoch_unix_s": 0,
          "star": { "id": "primary", "name": "Звезда", "mass_kg": 1.0e30, "radius_m": 1.0e8 },
          "bodies": [
            {
              "id": "companion",
              "name": "Тело",
              "mass_kg": 1.0e24,
              "radius_m": 1.0e6,
              "orbit": {
                "semi_major_axis_m": 1.0e10,
                "eccentricity": 0.1,
                "periapsis_longitude_rad": 0.5,
                "mean_anomaly_rad": 1.0
              }
            }
          ]
        }
        """;

    [Fact]
    public void System_map_loads_from_data()
    {
        var system = StarSystemDefinition.Parse(OneBodySystem);

        Assert.Equal(1, system.FormatVersion);
        Assert.Equal("test-system", system.Id);
        Assert.Equal("primary", system.Star.Id);
        var body = Assert.Single(system.Bodies);
        Assert.Equal("companion", body.Id);
        Assert.Equal(1.0e10, body.Orbit.SemiMajorAxisM);
        Assert.Matches("^[0-9a-f]{16}$", system.Fingerprint);
    }

    [Fact]
    public void Reserved_sections_are_accepted_and_ignored()
    {
        var json = Change(OneBodySystem, system =>
        {
            var body = system["bodies"]!.AsArray()[0]!.AsObject();
            body["atmosphere"] = new JsonObject { ["scale_height_m"] = 8500, ["density_kg_m3"] = 1.2 };
            body["j2"] = 0.00108263;
        });

        var withReserved = StarSystemDefinition.Parse(json);

        Assert.Equal("companion", Assert.Single(withReserved.Bodies).Id);
        Assert.Equal(StarSystemDefinition.Parse(OneBodySystem).Fingerprint, withReserved.Fingerprint);
    }

    [Fact]
    public void Unknown_field_is_rejected()
    {
        var json = Change(OneBodySystem, system => system["bodies"]!.AsArray()[0]!.AsObject()["moons"] = new JsonArray());

        var exception = Assert.Throws<ContentFormatException>(() => StarSystemDefinition.Parse(json));
        Assert.Contains("не соответствует формату", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Open_orbit_is_rejected()
    {
        var json = Change(
            OneBodySystem,
            system => system["bodies"]!.AsArray()[0]!.AsObject()["orbit"]!.AsObject()["eccentricity"] = 1.0);

        var exception = Assert.Throws<ContentFormatException>(() => StarSystemDefinition.Parse(json));
        Assert.Contains("эксцентриситет", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Duplicate_body_id_is_rejected()
    {
        var json = Change(
            OneBodySystem,
            system => system["bodies"]!.AsArray()[0]!.AsObject()["id"] = "primary");

        var exception = Assert.Throws<ContentFormatException>(() => StarSystemDefinition.Parse(json));
        Assert.Contains("больше одного раза", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unsupported_format_version_is_rejected()
    {
        var json = Change(OneBodySystem, system => system["format_version"] = 2);

        var exception = Assert.Throws<ContentFormatException>(() => StarSystemDefinition.Parse(json));
        Assert.Contains("версия", exception.Message, StringComparison.Ordinal);
    }

    private static string Change(string json, Action<JsonObject> change)
    {
        var system = JsonNode.Parse(json)?.AsObject()
            ?? throw new InvalidOperationException("Карта должна быть объектом JSON.");
        change(system);
        return system.ToJsonString();
    }
}
