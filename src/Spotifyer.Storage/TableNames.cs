namespace Spotifyer.Storage;

public static class TableNames
{
    public const string Plays = "plays";
    public const string Artists = "artists";
    public const string SyncState = "syncstate";
    public const string Tokens = "tokens";
    public const string Meta = "meta";

    public static readonly string[] All = { Plays, Artists, SyncState, Tokens, Meta };
}