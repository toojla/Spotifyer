using Spotifyer.Core.Contracts;

namespace Spotifyer.Cli.Report;

/// <summary>Everything the report template renders, serialized into the page as window.__DATA__.</summary>
public sealed class ReportData
{
    public int Year { get; set; }
    public string GeneratedAtUtc { get; set; } = "";
    public WrappedResponse Wrapped { get; set; } = new();
    public TopResponse TopArtists { get; set; } = new();
    public TopTracksResponse TopTracks { get; set; } = new();
    public TopGenresResponse TopGenres { get; set; } = new();
    public ClockResponse Clock { get; set; } = new();
    public MilestonesResponse Milestones { get; set; } = new();
}