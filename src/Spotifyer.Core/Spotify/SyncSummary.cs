namespace Spotifyer.Core.Spotify;

public sealed class SyncSummary
{
    public int Pages { get; set; }
    public int Inserted { get; set; }
    public int Deduped { get; set; }
    public long? CursorMs { get; set; }
}