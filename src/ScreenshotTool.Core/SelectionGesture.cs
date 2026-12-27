using System;

namespace ScreenshotTool.Core;

/// <summary>Virtual desktop pixels. The right and bottom edges are exclusive.</summary>
public readonly record struct SelectionArea(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

/// <summary>
/// Input is always in physical screen coordinates. The origin can be negative when
/// the primary display has a monitor to its left or above it.
/// </summary>
public sealed class SelectionGesture
{
    private readonly SelectionArea desktop;
    private int anchorX, anchorY;
    private int mouseX, mouseY;
    private int offsetX, offsetY;
    private bool moving;

    public SelectionGesture(SelectionArea desktop)
    {
        if (desktop.IsEmpty) throw new ArgumentOutOfRangeException(nameof(desktop));
        this.desktop = desktop;
    }

    public bool Dragging { get; private set; }
    public SelectionArea Area { get; private set; }

    public void Start(int x, int y)
    {
        Dragging = true;
        mouseX = Math.Clamp(x, desktop.X, desktop.Right - 1);
        mouseY = Math.Clamp(y, desktop.Y, desktop.Bottom - 1);
        // Treat either endpoint at the last physical pixel as the outside edge.
        // Full-screen selections then have the same size in all four directions.
        anchorX = mouseX == desktop.Right - 1 ? desktop.Right : mouseX;
        anchorY = mouseY == desktop.Bottom - 1 ? desktop.Bottom : mouseY;
        offsetX = offsetY = 0;
        moving = false;
        Area = new SelectionArea(anchorX, anchorY, 0, 0);
    }

    public void Update(int x, int y, bool square, bool pan)
    {
        if (!Dragging) return;

        if (pan && !Area.IsEmpty)
        {
            // Translate the whole selection, preserving both dimensions even against an edge.
            int dx = Math.Clamp(x - mouseX, desktop.X - Area.X, desktop.Right - Area.Right);
            int dy = Math.Clamp(y - mouseY, desktop.Y - Area.Y, desktop.Bottom - Area.Bottom);
            anchorX += dx;
            anchorY += dy;
            Area = Area with { X = Area.X + dx, Y = Area.Y + dy };
            moving = true;
        }
        else
        {
            if (moving)
            {
                // The pointer may no longer coincide with the dragged corner after clamping.
                // Rebase to prevent a jump as Space is released.
                offsetX = (anchorX == Area.X ? Area.Right : Area.X) - mouseX;
                offsetY = (anchorY == Area.Y ? Area.Bottom : Area.Y) - mouseY;
                moving = false;
            }
            int targetX = Math.Clamp(x + offsetX, desktop.X, desktop.Right);
            int targetY = Math.Clamp(y + offsetY, desktop.Y, desktop.Bottom);
            // A physical cursor cannot go beyond the last device pixel.
            if (x == desktop.Right - 1 && offsetX == 0) targetX++;
            if (y == desktop.Bottom - 1 && offsetY == 0) targetY++;
            if (square)
            {
                int signX = targetX < anchorX || anchorX == desktop.Right ? -1 : 1;
                int signY = targetY < anchorY || anchorY == desktop.Bottom ? -1 : 1;
                int availableX = signX < 0 ? anchorX - desktop.X : desktop.Right - anchorX;
                int availableY = signY < 0 ? anchorY - desktop.Y : desktop.Bottom - anchorY;
                int side = Math.Max(Math.Abs(targetX - anchorX), Math.Abs(targetY - anchorY));
                side = Math.Min(side, Math.Min(availableX, availableY));
                targetX = anchorX + signX * side;
                targetY = anchorY + signY * side;
            }
            Area = new SelectionArea(Math.Min(anchorX, targetX), Math.Min(anchorY, targetY),
                                     Math.Abs(targetX - anchorX), Math.Abs(targetY - anchorY));
        }
        mouseX = x;
        mouseY = y;
    }

    public SelectionArea Finish()
    {
        Dragging = false;
        return Area;
    }

    public void Cancel()
    {
        Dragging = false;
        Area = default;
    }
}
