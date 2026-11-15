using System.Text.Json.Nodes;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

public sealed class ScenarioTests
{
    private const string ValidScenario =
        """
        {
          "format_version": 2,
          "id": "test",
          "name": "Тестовый сценарий",
          "system": "sol",
          "epoch_unix_s": 4102444800,
          "time_limit_s": 3600,
          "sides": [
            { "id": "a", "name": "Сторона A" },
            { "id": "b", "name": "Сторона B" }
          ]
        }
        """;

    [Fact]
    public void Sandbox_scenario_loads_from_content()
    {
        var world = SandboxScenario.Load();

        Assert.Equal(WorldDefinition.CurrentFormatVersion, world.FormatVersion);
        Assert.Equal("sandbox-default", world.Id);
        Assert.Equal(2, world.Sides.Count);
        Assert.Equal("player", world.Sides[0].Id);
        Assert.Equal("enemy", world.Sides[1].Id);
        Assert.True(world.TimeLimitSeconds > 0);
    }

    [Fact]
    public void Scenario_keeps_epoch_as_seconds()
    {
        var world = WorldDefinition.Parse(ValidScenario);

        Assert.Equal(4102444800d, world.EpochUnixSeconds);
        Assert.Equal(3600d, world.TimeLimitSeconds);
    }

    [Fact]
    public void Scenario_without_epoch_uses_default()
    {
        var json = Change(ValidScenario, scenario => scenario.Remove("epoch_unix_s"));

        Assert.Equal(WorldDefinition.DefaultEpochUnixSeconds, WorldDefinition.Parse(json).EpochUnixSeconds);
    }

    [Fact]
    public void Scenario_fingerprint_is_short_lowercase_hex()
    {
        var world = WorldDefinition.Parse(ValidScenario);

        Assert.Matches("^[0-9a-f]{16}$", world.Fingerprint);
    }

    [Fact]
    public void Scenario_fingerprint_ignores_formatting_of_the_file()
    {
        var reformatted = string.Join(' ', ValidScenario.Split('\n').Select(line => line.Trim()));

        Assert.NotEqual(ValidScenario, reformatted);
        Assert.Equal(WorldDefinition.Parse(ValidScenario).Fingerprint, WorldDefinition.Parse(reformatted).Fingerprint);
    }

    [Fact]
    public void Scenario_fingerprint_changes_with_content()
    {
        var changed = Change(ValidScenario, scenario => scenario["time_limit_s"] = 7200);

        Assert.NotEqual(WorldDefinition.Parse(ValidScenario).Fingerprint, WorldDefinition.Parse(changed).Fingerprint);
    }

    [Fact]
    public void Unknown_field_is_rejected()
    {
        var json = Change(ValidScenario, scenario => scenario["unknown"] = 1);

        var exception = Assert.Throws<ContentFormatException>(() => WorldDefinition.Parse(json));
        Assert.Contains("не соответствует формату", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_required_field_is_rejected()
    {
        var json = Change(ValidScenario, scenario => scenario.Remove("name"));

        var exception = Assert.Throws<ContentFormatException>(() => WorldDefinition.Parse(json));
        Assert.Contains("не соответствует формату", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Syntax_error_message_names_place()
    {
        var exception = Assert.Throws<ContentFormatException>(() => WorldDefinition.Parse("{ \"format_version\": "));

        Assert.Contains("строка", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unsupported_format_version_is_rejected()
    {
        var json = Change(ValidScenario, scenario => scenario["format_version"] = 3);

        var exception = Assert.Throws<ContentFormatException>(() => WorldDefinition.Parse(json));
        Assert.Contains("версия", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Scenario_without_system_is_rejected()
    {
        var json = Change(ValidScenario, scenario => scenario.Remove("system"));

        var exception = Assert.Throws<ContentFormatException>(() => WorldDefinition.Parse(json));
        Assert.Contains("system", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Scenario_fingerprint_includes_the_probe()
    {
        var withProbe = Change(ValidScenario, scenario => scenario["probe"] = new JsonObject
        {
            ["around"] = "earth",
            ["orbit"] = new JsonObject
            {
                ["semi_major_axis_m"] = 6678000,
                ["eccentricity"] = 0,
                ["periapsis_longitude_rad"] = 0,
                ["mean_anomaly_rad"] = 0,
            },
        });

        Assert.NotEqual(WorldDefinition.Parse(ValidScenario).Fingerprint, WorldDefinition.Parse(withProbe).Fingerprint);
    }

    [Fact]
    public void Duplicate_side_is_rejected()
    {
        var json = Change(ValidScenario, scenario =>
        {
            var sides = scenario["sides"]!.AsArray();
            sides[1]!.AsObject()["id"] = "a";
        });

        var exception = Assert.Throws<ContentFormatException>(() => WorldDefinition.Parse(json));
        Assert.Contains("больше одного раза", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Non_positive_time_limit_is_rejected()
    {
        var json = Change(ValidScenario, scenario => scenario["time_limit_s"] = 0);

        var exception = Assert.Throws<ContentFormatException>(() => WorldDefinition.Parse(json));
        Assert.Contains("time_limit_s", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Scenario_without_sides_is_rejected()
    {
        var json = Change(ValidScenario, scenario => scenario["sides"] = new JsonArray());

        var exception = Assert.Throws<ContentFormatException>(() => WorldDefinition.Parse(json));
        Assert.Contains("sides", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_text_is_rejected()
    {
        Assert.Throws<ContentFormatException>(() => WorldDefinition.Parse(string.Empty));
    }

    private static string Change(string json, Action<JsonObject> change)
    {
        var scenario = JsonNode.Parse(json)?.AsObject()
            ?? throw new InvalidOperationException("Сценарий должен быть объектом JSON.");
        change(scenario);
        return scenario.ToJsonString();
    }
}
