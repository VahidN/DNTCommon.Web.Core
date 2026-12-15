namespace DNTCommon.Web.Core;

public sealed class XlsxCell
{
    public int Row { get; set; }

    public required int Column { get; set; }

    public string? Value { get; set; }

    public object? RawValue { get; set; }

    public string? Type { get; set; }

    public string? Style { get; set; }

    public string? Formula { get; set; }

    public bool IsByteArrayImage { get; set; }

    public bool IsImageFilePath { get; set; }

    /// <summary>
    ///     Its default value is XlsxHorizontalAlignment.Center
    /// </summary>
    public XlsxHorizontalAlignment HorizontalAlignment { get; set; } = XlsxHorizontalAlignment.Center;
}
