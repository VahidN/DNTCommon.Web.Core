namespace DNTCommon.Web.Core;

public sealed class SimpleExportToExcel
{
    private int _outlineLevel = -1;

    public required XlsxDocumentSettings Settings { get; set; }

    public required IReadOnlyCollection<XlsxColumn> Columns { get; set; }

    public required IReadOnlyCollection<XlsxRow> Rows { get; set; }

    public byte[]? GenerateExcelDocumentBytes()
    {
        ArgumentNullException.ThrowIfNull(Columns);
        ArgumentNullException.ThrowIfNull(Settings);
        ArgumentNullException.ThrowIfNull(Rows);

        Settings.ValidateSettings();

        if (Rows.Count == 0 || Columns.Count == 0)
        {
            return null;
        }

        using var xlsxWriter = new SimpleXlsxWriter
        {
            XlsxDocumentSettings = Settings
        };

        xlsxWriter.BeginDocument();

        PrintHeader(xlsxWriter);

        foreach (var row in Rows)
        {
            AddRow(xlsxWriter, row);
        }

        return xlsxWriter.FinishAndGetBytes(Rows.Count + 1 , Columns.Count);
    }

    private void AddRow(SimpleXlsxWriter writer, XlsxRow row)
    {
        var rowNumber = row.RowNumber + 1;
        var outlineLevel = GetRowOutlineLevel(row.IsNewGroupStarted);
        writer.BeginRow(rowNumber, outlineLevel);

        foreach (var cell in row.Cells)
        {
            var cellColumn = cell.Column;
            var alignment = cell.HorizontalAlignment.GetHorizontalAlignment();
            var itemType = cell.RawValue?.GetType() ?? typeof(string);

            if (cell.IsByteArrayImageField())
            {
                writer.AddImage(rowNumber, cellColumn, (byte[]?)cell.RawValue);
            }
            else if (cell.IsImageFilePathField())
            {
                var filePath = cell.RawValue.ToSafeString();

                if (File.Exists(filePath))
                {
                    writer.AddImage(rowNumber, cellColumn, File.ReadAllBytes(filePath));
                }
            }
            else if (itemType.IsNumericType())
            {
                var numericVal = Convert.ToDouble(cell.RawValue, CultureInfo.InvariantCulture);

                writer.WriteNumericCell(rowNumber, cellColumn, numericVal,
                    alignment);
            }
            else if (!string.IsNullOrEmpty(cell.Value))
            {
                writer.WriteStringCell(rowNumber, cellColumn, cell.Value.ToSafeString(),
                    alignment);
            }
            else if (itemType == typeof(DateTime))
            {
                writer.WriteDateTimeCell(rowNumber, cellColumn, (DateTime?)cell.RawValue,
                    alignment);
            }
            else if (itemType == typeof(TimeSpan))
            {
                writer.WriteTimeSpanCell(rowNumber, cellColumn, (TimeSpan?)cell.RawValue,
                    alignment);
            }
            else
            {
                var strVal = cell.RawValue?.ToSafeString() ?? "";

                writer.WriteStringCell(rowNumber, cellColumn, strVal,
                    alignment);
            }
        }

        writer.EndRow(rowNumber);
    }

    private void PrintHeader(SimpleXlsxWriter writer)
    {
        writer.BeginRow(row: 1, outlineLevel: null);

        for (var index = 0; index < Columns.Count; index++)
        {
            var column = Columns.ElementAt(index);

            var caption = column.HeaderCellCaption?.Replace(oldChar: '[', newChar: '(')
                .Replace(oldChar: ']', newChar: ')')
                .Trim() ?? "";

            var align = column.HorizontalAlignment.GetHorizontalAlignment();

            writer.WriteHeaderCell(row: 1, index + 1, caption,
                align);

            var cellColumnAggregateFunction = column.ColumnAggregateFunction;

            var funcName = cellColumnAggregateFunction.GetColumnAggregateFunction();
            writer.RegisterTableColumn(index + 1, caption, funcName);
        }

        writer.EndRow(row: 1);
    }

    private int? GetRowOutlineLevel(bool isNewGroupStarted)
    {
        if (isNewGroupStarted)
        {
            _outlineLevel = 1;

            return 0;
        }

        return _outlineLevel != -1 ? _outlineLevel : null;
    }
}
