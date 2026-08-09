namespace Spotifyer.Core.Import;

/// <summary>Running counts produced while parsing a GDPR export (filled by the parser).</summary>
public sealed class GdprParseSummary
{
    public int FilesProcessed { get; set; }
    public int RecordsRead { get; set; }
    public int PodcastsSkipped { get; set; }
    public int NoArtistSkipped { get; set; }
    public int MalformedSkipped { get; set; }
}