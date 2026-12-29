namespace FastAction.Models;

/// <summary>DIP sizing for the overlay so the window hugs the tile grid.</summary>
public static class OverlayMetrics
{
    public const int TileSpacing = 8;
    public const int GridPadX = 12;
    public const int GridPadTop = 12;
    public const int GridPadBottom = 16;

    public static int TilesWidth(int columns, int tileSize, int spacing = TileSpacing) =>
        (Math.Max(1, columns) * tileSize) + (Math.Max(0, columns - 1) * spacing);

    public static int TilesHeight(int rows, int tileSize, int spacing = TileSpacing) =>
        (Math.Max(1, rows) * tileSize) + (Math.Max(0, rows - 1) * spacing);

    public static int GridWidth(int columns, int tileSize, int spacing = TileSpacing) =>
        TilesWidth(columns, tileSize, spacing) + (GridPadX * 2);

    public static int WindowWidth(int columns, int tileSize, int chromeWidth, int extraWidth = 0) =>
        Math.Max(GridWidth(columns, tileSize), Math.Max(chromeWidth, extraWidth));

    /// <summary>
    /// Position in pixels that keeps the center of the main part (grid and settings) where it is, with
    /// the editor growing to the right. Only moves when the window would otherwise leave the screen.
    /// </summary>
    public static (int X, int Y) Place(
        int centerX,
        int centerY,
        int mainWidth,
        int mainHeight,
        int width,
        int height,
        (int X, int Y, int Width, int Height) work)
    {
        var x = Math.Min(centerX - (mainWidth / 2), work.X + work.Width - width);
        var y = Math.Min(centerY - (mainHeight / 2), work.Y + work.Height - height);
        return (Math.Max(work.X, x), Math.Max(work.Y, y));
    }
}
