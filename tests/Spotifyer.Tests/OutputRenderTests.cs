using System.Text.Json;
using Spotifyer.Cli;
using Spotifyer.Core.Contracts;

namespace Spotifyer.Tests;

public class OutputRenderTests
{
    [Theory]
    [InlineData("Daft Punk", "Daft Punk")]                       // plain values untouched
    [InlineData("AC/DC", "AC/DC")]                               // slash is not a CSV special
    [InlineData("Crosby, Stills & Nash", "\"Crosby, Stills & Nash\"")]
    [InlineData("Say \"Hi\"", "\"Say \"\"Hi\"\"\"")]
    [InlineData(null, "")]
    public void CsvField_QuotesOnlyWhenNeeded(string? value, string expected) =>
        Assert.Equal(expected, OutputRenderer.CsvField(value));

    [Fact]
    public void CsvField_QuotesNewlines()
    {
        Assert.Equal("\"line1\nline2\"", OutputRenderer.CsvField("line1\nline2"));
    }

    [Fact]
    public void CsvLine_JoinsWithCommas()
    {
        Assert.Equal("a,\"b,c\",", OutputRenderer.CsvLine(["a", "b,c", null]));
    }

    [Fact]
    public void JsonOptions_RoundTripsAResponseDto()
    {
        var original = new TopResponse
        {
            Year = 2024,
            By = "minutes",
            MinutesApproxWarning = true,
            Artists = [new RankingDto { Name = "Therapy?", PlayCount = 42, Minutes = 123, ApiPlayCount = 7 }],
        };

        var json = JsonSerializer.Serialize(original, OutputRenderer.JsonOptions);
        Assert.Contains("\"name\": \"Therapy?\"", json);   // camelCase contract

        var parsed = JsonSerializer.Deserialize<TopResponse>(json, OutputRenderer.JsonOptions);
        Assert.NotNull(parsed);
        Assert.Equal(2024, parsed!.Year);
        Assert.Equal("Therapy?", parsed.Artists.Single().Name);
        Assert.Equal(42, parsed.Artists.Single().PlayCount);
    }
}
