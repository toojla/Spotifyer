using Spotifyer.Core.Domain;

namespace Spotifyer.Tests;

public class TimeWindowTests
{
    [Theory]
    [InlineData(2025, 3, "2025-03-01T00:00:00Z", "2025-04-01T00:00:00Z")]
    [InlineData(2024, 2, "2024-02-01T00:00:00Z", "2024-03-01T00:00:00Z")]   // leap year: end is still Mar 1
    [InlineData(2025, 12, "2025-12-01T00:00:00Z", "2026-01-01T00:00:00Z")]  // December rolls into next year
    public void ForMonthUtc_ReturnsHalfOpenIsoBounds(int year, int month, string start, string end)
    {
        Assert.Equal((start, end), TimeWindow.ForMonthUtc(year, month));
    }
}