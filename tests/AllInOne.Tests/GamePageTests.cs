using AllInOne.Modules.Zapret;
using Xunit;

namespace AllInOne.Tests;

public sealed class GamePageTests
{
    [Theory]
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(3, 5, 0, 0, 3)]
    [InlineData(6, 1, 0, 0, 6)]
    [InlineData(100, 16, 16, 96, 100)]
    [InlineData(96, 16, 15, 90, 96)]
    public void ClampsAfterFiltering(int count, int page, int actual, int start, int end) =>
        Assert.Equal((actual, start, end), GamePage.Range(count, page));

    [Fact]
    public void HundredGamesAreReachableExactlyOnce()
    {
        var seen = new List<int>();
        for (var i = 0; i < 17; i++)
        {
            var (_, start, end) = GamePage.Range(100, i);
            Assert.InRange(end - start, 1, 6);
            seen.AddRange(Enumerable.Range(start, end - start));
        }
        Assert.Equal(Enumerable.Range(0, 100), seen);
    }
}
