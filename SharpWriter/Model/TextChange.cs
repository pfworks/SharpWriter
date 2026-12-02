namespace SharpWriter.Model;

/// <summary>One edit: <see cref="Removed"/> characters at <see cref="Start"/> replaced by <see cref="Inserted"/>.</summary>
public readonly record struct TextChange(int Start, int Removed, int Inserted)
{
    /// <summary>
    /// Where an offset ends up after this edit. Text before the edit does not
    /// move; text after it shifts by the change in length; an offset inside
    /// the removed span lands at its start, since what it pointed at is gone.
    ///
    /// <paramref name="stickToEnd"/> decides an offset sitting exactly where
    /// text is inserted: false keeps it before the new text, true carries it
    /// past. A block's end marker wants true, so typing at the end of a block
    /// grows it, as WordStar's does.
    /// </summary>
    public int Track(int offset, bool stickToEnd = false)
    {
        if (offset < Start) return offset;
        if (offset == Start && Removed == 0) return stickToEnd ? offset + Inserted : offset;
        if (offset >= Start + Removed) return offset + Inserted - Removed;
        return Start;
    }
}
