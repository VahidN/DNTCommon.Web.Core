namespace DNTCommon.Web.Core;

public sealed class XlsxColumn
{
    public XlsxColumnAggregateFunction? ColumnAggregateFunction { get; set; }

    /// <summary>
    ///     Its default value is XlsxHorizontalAlignment.Center
    /// </summary>
    public XlsxHorizontalAlignment HorizontalAlignment { get; set; } = XlsxHorizontalAlignment.Center;

    public required string HeaderCellCaption { get; set; }
}
