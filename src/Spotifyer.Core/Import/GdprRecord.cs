using System.Text.Json.Serialization;

namespace Spotifyer.Core.Import;

/// <summary>
/// One record from a Spotify "Extended streaming history" export
/// (Streaming_History_Audio_*.json). Only the fields we use are mapped.
/// </summary>
public sealed class GdprRecord
{
    [JsonPropertyName("ts")]
    public string? Ts { get; set; }

    [JsonPropertyName("ms_played")]
    public long? MsPlayed { get; set; }

    [JsonPropertyName("master_metadata_track_name")]
    public string? TrackName { get; set; }

    [JsonPropertyName("master_metadata_album_artist_name")]
    public string? ArtistName { get; set; }

    [JsonPropertyName("master_metadata_album_album_name")]
    public string? AlbumName { get; set; }

    [JsonPropertyName("spotify_track_uri")]
    public string? TrackUri { get; set; }

    [JsonPropertyName("episode_name")]
    public string? EpisodeName { get; set; }

    [JsonPropertyName("episode_show_name")]
    public string? EpisodeShowName { get; set; }
}