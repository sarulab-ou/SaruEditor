namespace SaruEditor;

public sealed record WindowSession
{
    public string? Path { get; init; }
    public bool IsEditMode { get; init; }
    public int CaretOffset { get; init; }
    public int SelectionStart { get; init; }
    public int SelectionLength { get; init; }
    public double VerticalOffset { get; init; }
    public double HorizontalOffset { get; init; }
    public int Zoom { get; init; } = 100;
    public bool WordWrap { get; init; }
    public string LanguageId { get; init; } = "auto";
    public double Left { get; init; }
    public double Top { get; init; }
    public double Width { get; init; } = 1100;
    public double Height { get; init; } = 780;
    public bool IsMaximized { get; init; }
}
