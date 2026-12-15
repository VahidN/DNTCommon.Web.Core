namespace DNTCommon.Web.Core;

public sealed class XlsxRow(
    int rowNumber)
{
    private readonly Dictionary<int, XlsxCell> _cells = new();

    public IReadOnlyCollection<XlsxCell> Cells => _cells.Values;

    public bool IsNewGroupStarted { get; set; }

    public int RowNumber { get; } = rowNumber;

    public int ColumnsCount => _cells.Count;

    public void Add(XlsxCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        cell.Row = RowNumber;
        _cells[cell.Column] = cell;
    }

    public void AddRange(IReadOnlyCollection<XlsxCell> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);

        foreach (var cell in cells)
        {
            cell.Row = RowNumber;
            _cells[cell.Column] = cell;
        }
    }

    public XlsxCell? GetCell(int column) => _cells.TryGetValue(column, out var cell) ? cell : null;

    public string GetValue(int column) => GetCell(column)?.Value?.Trim() ?? "";
}
