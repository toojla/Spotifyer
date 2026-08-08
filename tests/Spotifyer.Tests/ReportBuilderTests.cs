using Spotifyer.Cli.Report;
using Spotifyer.Core.Contracts;

namespace Spotifyer.Tests;

public class ReportBuilderTests
{
    private static ReportData Canned() => new()
    {
        Year = 2025,
        GeneratedAtUtc = "2026-08-08 12:00 UTC",
        Wrapped = new WrappedResponse
        {
            Year = 2025,
            TotalPlays = 4,
            TotalMinutes = 14,
            DistinctArtists = 3,
            DistinctTracks = 4,
            NewArtistCount = 2,
            PlaysByMonth = [1, 0, 2, 0, 0, 0, 1, 0, 0, 0, 0, 0],
            SkipRatePercent = 0,
            SkipEligiblePlays = 4,
        },
        TopArtists = new TopResponse { Year = 2025, Artists = [new RankingDto { Name = "Khruangbin", PlayCount = 2, Minutes = 7 }] },
        TopTracks = new TopTracksResponse { Year = 2025, Tracks = [new TrackRankingDto { Track = "Maria Tambien", Artist = "Khruangbin", PlayCount = 1, Minutes = 4 }] },
        TopGenres = new TopGenresResponse { Year = 2025, TotalPlays = 4, CoveredPlays = 4, CoveragePercent = 100, Genres = [new GenreRankingDto { Genre = "psychedelic soul", PlayCount = 2, Minutes = 7, ArtistCount = 1 }] },
        Clock = new ClockResponse { Year = 2025, TotalPlays = 4, ByHour = new long[24], ByDayOfWeek = new long[7] },
        Milestones = new MilestonesResponse { PlayCount = 8, NextMilestone = 1000, PlaysToNextMilestone = 992, YearsOfData = 1.4, ArtistCount = 5 },
    };

    [Fact]
    public void Build_InjectsDataAndLeavesNoToken()
    {
        var html = ReportBuilder.Build(Canned());

        Assert.DoesNotContain("__SPOTIFYER_DATA__", html);        // token replaced
        Assert.Contains("\"totalPlays\": 4", html);                // camelCase data embedded
        Assert.Contains("Khruangbin", html);
        Assert.Contains("psychedelic soul", html);
        Assert.StartsWith("<!DOCTYPE html>", html);
    }

    [Fact]
    public void Build_EscapesScriptBreakingContent()
    {
        var data = Canned();
        data.TopArtists.Artists[0].Name = "Evil</script><script>alert(1)</script>";

        var html = ReportBuilder.Build(data);

        // System.Text.Json's default encoder escapes '<' so the payload can't close the script tag.
        Assert.DoesNotContain("Evil</script>", html);
    }
}
