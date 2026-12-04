using Spotifyer.Cli;

namespace Spotifyer.Tests;

/// <summary>
/// Parses each command's canonical invocation against the real command tree — catches
/// option-wiring regressions without any HTTP.
/// </summary>
public class CliParsingTests
{
    [Theory]
    [InlineData("status")]
    [InlineData("status --format json")]
    [InlineData("new-artists --year 2024 --limit 5")]
    [InlineData("top --year 2025 --by minutes --limit 5 --format csv")]
    [InlineData("top --year 2025 --month 3 --limit 100")]
    [InlineData("top-tracks --year 2024 --by plays --limit 3")]
    [InlineData("top-tracks --month 12")]
    [InlineData("top-genres --year 2019 --by minutes --limit 5")]
    [InlineData("top-genres --year 2019 --month 1")]
    [InlineData("enrich --max 100")]
    [InlineData("enrich --refresh")]
    [InlineData("wrapped --year 2015")]
    [InlineData("artist \"Daft Punk\"")]
    [InlineData("compare 2019 2024 --limit 5")]
    [InlineData("forgotten --min-plays 10 --limit 5")]
    [InlineData("clock --year 2024")]
    [InlineData("history --limit 50")]
    [InlineData("milestones")]
    [InlineData("export --year 2024 --output out.json")]
    [InlineData("export --format csv")]
    [InlineData("report --year 2025 --output wrapped.html")]
    [InlineData("import samples --dry-run")]
    [InlineData("config set-key abc123")]
    public void Command_ParsesWithoutErrors(string commandLine)
    {
        var result = CommandFactory.CreateRootCommand().Parse(commandLine);
        Assert.Empty(result.Errors);
    }

    [Theory]
    [InlineData("compare")]                 // missing both year arguments
    [InlineData("artist")]                  // missing name
    [InlineData("top --format yaml")]       // unknown format
    [InlineData("top --month 13")]          // month out of range
    [InlineData("top-tracks --month 0")]
    [InlineData("top-genres --month march")] // not a number
    public void Command_ReportsErrors_ForInvalidInvocations(string commandLine)
    {
        var result = CommandFactory.CreateRootCommand().Parse(commandLine);
        Assert.NotEmpty(result.Errors);
    }
}