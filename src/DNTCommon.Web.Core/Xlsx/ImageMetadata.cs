namespace DNTCommon.Web.Core;

internal sealed class ImageMetadata
{
    public int Index { get; set; }

    public int Row { get; set; }

    public int Col { get; set; }

    public string? Extension { get; set; }

    public int WidthPx { get; set; }

    public int HeightPx { get; set; }
}
