namespace DNTCommon.Web.Core;

public sealed class ImageDimensions(
    int width,
    int height,
    string? extension)
{
    public int Width { get; } = width;

    public int Height { get; } = height;

    public string? Extension { get; } = extension;
}
