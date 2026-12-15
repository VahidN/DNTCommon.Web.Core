namespace DNTCommon.Web.Core;

internal sealed class TableColumnInfo
{
    public int Id { get; set; }

    public required string Name { get; set; }

    public string? TotalFunction { get; set; }
}
