using Spotifyer.Core.Domain;

namespace Spotifyer.Tests;

public class KeysTests
{
    [Theory]
    [InlineData("Daft Punk", "daft punk")]
    [InlineData("  Daft   Punk  ", "daft punk")]
    [InlineData("MØ", "mø")]
    [InlineData("P!nk", "p!nk")]
    [InlineData("100% Silk", "100% silk")] // '%' is allowed in Table keys and must stay untouched
    public void NameKey_NormalizesWithoutChangingStorableNames(string name, string expected) =>
        Assert.Equal(expected, Keys.NameKey(name));

    // Azure Table Storage forbids these in Partition/Row keys; the name key is the artists RowKey.
    [Theory]
    [InlineData("Therapy?", "therapy%3f")]
    [InlineData("AC/DC", "ac%2fdc")]
    [InlineData(@"Back\Slash", "back%5cslash")]
    [InlineData("Track #1", "track %231")]
    [InlineData("Bell\u0007Ring", "bell%07ring")] // non-whitespace control char
    public void NameKey_EscapesTableKeyForbiddenCharacters(string name, string expected) =>
        Assert.Equal(expected, Keys.NameKey(name));

    [Fact]
    public void NameKey_EmptyOrWhitespace_IsEmpty()
    {
        Assert.Equal(string.Empty, Keys.NameKey(null));
        Assert.Equal(string.Empty, Keys.NameKey("   "));
    }

    [Fact]
    public void NaturalKey_DiffersPerArtistKey_ButStableForSameInput()
    {
        var at = Keys.TruncateToSecondUtc(DateTimeOffset.Parse("2010-05-01T12:00:00Z"));
        var a = Keys.NaturalKey(at, "spotify:track:x", null, Keys.NameKey("Therapy?"));
        var b = Keys.NaturalKey(at, "spotify:track:x", null, Keys.NameKey("Therapy?"));
        var c = Keys.NaturalKey(at, "spotify:track:x", null, Keys.NameKey("Therapy"));

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }
}
