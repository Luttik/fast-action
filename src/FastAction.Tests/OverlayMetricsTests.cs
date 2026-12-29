using FastAction.Models;
using Xunit;

namespace FastAction.Tests;

public sealed class OverlayMetricsTests
{
    [Fact]
    public void WindowWidth_GrowsWithColumnCount()
    {
        const int tile = 88;
        const int chrome = 220;
        var three = OverlayMetrics.WindowWidth(3, tile, chrome);
        var four = OverlayMetrics.WindowWidth(4, tile, chrome);
        var ten = OverlayMetrics.WindowWidth(10, tile, chrome);

        Assert.True(four > three);
        Assert.True(ten > four);
        Assert.Equal(OverlayMetrics.GridWidth(3, tile), three);
        Assert.Equal(OverlayMetrics.GridWidth(4, tile), four);
    }

    [Fact]
    public void WindowWidth_UsesChromeWhenGridIsNarrower()
    {
        var width = OverlayMetrics.WindowWidth(columns: 1, tileSize: 72, chromeWidth: 240);
        Assert.Equal(240, width);
    }

    [Fact]
    public void WindowWidth_TwoColumnsHugsTilesInsteadOfOldFloor()
    {
        var width = OverlayMetrics.WindowWidth(columns: 2, tileSize: 88, chromeWidth: 180);
        Assert.Equal(OverlayMetrics.GridWidth(2, 88), width);
        Assert.True(width < 320);
    }

    private static readonly (int X, int Y, int Width, int Height) Screen = (0, 0, 1920, 1040);

    [Fact]
    public void Place_SettingsGrowAroundTheCenter()
    {
        Assert.Equal((300, 302), OverlayMetrics.Place(500, 520, 400, 436, 400, 436, Screen));
        Assert.Equal((225, 50), OverlayMetrics.Place(500, 520, 550, 940, 550, 940, Screen));
    }

    [Fact]
    public void Place_EditorGrowsToTheRight() =>
        Assert.Equal((300, 50), OverlayMetrics.Place(500, 268, 400, 436, 760, 700, Screen));

    [Fact]
    public void Place_StaysOnScreen()
    {
        Assert.Equal((1160, 340), OverlayMetrics.Place(1700, 900, 400, 436, 760, 700, Screen));
        Assert.Equal((225, 0), OverlayMetrics.Place(500, 268, 550, 940, 550, 940, Screen));
        Assert.Equal((-1920, 0), OverlayMetrics.Place(-1900, 400, 400, 1040, 400, 1200, (-1920, 0, 1920, 1040)));
    }
}
