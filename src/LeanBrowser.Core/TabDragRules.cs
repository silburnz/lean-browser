namespace LeanBrowser.Core;

/// <summary>Pure rules for tab drag reorder (keeping pinned tabs grouped on the left) and vertical tear-off detection.</summary>
public static class TabDragRules
{
    public const int DragStartThresholdPx = 6;
    public const int TearOffThresholdPx = 28;

    /// <summary>Clamps a drop index so pinned tabs only reorder among pinned tabs (0..pinnedCount-1)
    /// and normal tabs only reorder among normal tabs (pinnedCount..totalCount-1).</summary>
    public static int ClampDropIndex(int fromIndex, int targetIndex, bool isPinned, int pinnedCount, int totalCount)
    {
        if (totalCount <= 1) return 0;
        int min = isPinned ? 0 : Math.Max(0, pinnedCount);
        int max = isPinned ? Math.Max(0, pinnedCount - 1) : totalCount - 1;
        if (min > max) return Math.Max(0, Math.Min(fromIndex, totalCount - 1));
        if (targetIndex < min) return min;
        if (targetIndex > max) return max;
        return targetIndex;
    }

    /// <summary>Returns true when the pointer has been dragged far enough vertically outside the tab strip to tear the tab off.</summary>
    public static bool IsOutsideStrip(int pointerY, int stripHeight, int threshold = TearOffThresholdPx)
        => pointerY < -threshold || pointerY > stripHeight + threshold;
}
