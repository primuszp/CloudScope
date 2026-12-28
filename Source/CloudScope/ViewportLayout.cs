namespace CloudScope;

internal readonly record struct ViewportBounds(int X, int Y, int Width, int Height)
{
    public bool Contains(int x, int y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
}

/// <summary>Physical pixel rectangles shared by rendering, picking and pointer input.</summary>
internal static class ViewportLayout
{
    public static int Count(ViewportLayoutKind layout) => layout switch
    {
        ViewportLayoutKind.TwoVertical or ViewportLayoutKind.TwoHorizontal => 2,
        ViewportLayoutKind.Three => 3,
        ViewportLayoutKind.Four => 4,
        ViewportLayoutKind.Five => 5,
        ViewportLayoutKind.Six => 6,
        ViewportLayoutKind.Seven => 7,
        ViewportLayoutKind.Eight => 8,
        ViewportLayoutKind.Nine => 9,
        _ => 1
    };

    public static void Arrange(ViewportLayoutKind layout, ViewportBounds area, Span<ViewportBounds> cells)
    {
        var (left, top, width, height) = area;
        // Two-pane layouts historically give the odd pixel to the second pane.
        if (layout == ViewportLayoutKind.TwoVertical)
        {
            int split = Math.Max(1, width / 2);
            cells[0] = area with { Width = split };
            cells[1] = new(left + split, top, width - split, height);
            return;
        }
        if (layout == ViewportLayoutKind.TwoHorizontal)
        {
            int split = Math.Max(1, height / 2);
            cells[0] = area with { Height = split };
            cells[1] = new(left, top + split, width, height - split);
            return;
        }

        // Balance the rows and expand the last row to fill the whole width.
        int count = cells.Length;
        int columns = (int)Math.Ceiling(Math.Sqrt(count));
        int rows = (count + columns - 1) / columns;
        int index = 0, y = top;
        for (int row = 0; row < rows; row++)
        {
            int rowHeight = height / rows + (row < height % rows ? 1 : 0);
            int rowCount = count / rows + (row < count % rows ? 1 : 0);
            int x = left;
            for (int column = 0; column < rowCount; column++)
            {
                int cellWidth = width / rowCount + (column < width % rowCount ? 1 : 0);
                cells[index++] = new(x, y, cellWidth, rowHeight);
                x += cellWidth;
            }
            y += rowHeight;
        }
    }
}
