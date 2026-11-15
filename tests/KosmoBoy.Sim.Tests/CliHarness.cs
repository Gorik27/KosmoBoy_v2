using System.Globalization;
using KosmoBoy.Cli;

namespace KosmoBoy.Sim.Tests;

internal static class CliHarness
{
    public static CliResult Run(params string[] args)
    {
        var output = new StringWriter(CultureInfo.InvariantCulture);
        var error = new StringWriter(CultureInfo.InvariantCulture);
        var exitCode = CliRunner.Execute(args, output, error);
        return new CliResult(exitCode, output.ToString(), error.ToString());
    }

    internal readonly record struct CliResult(int ExitCode, string Output, string Error);
}
