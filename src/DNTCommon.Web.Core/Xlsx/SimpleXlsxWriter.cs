using System.IO.Compression;
using System.Text;

namespace DNTCommon.Web.Core;

public sealed class SimpleXlsxWriter : IDisposable
{
    private readonly Dictionary<int, double> _customColWidths = new();
    private readonly List<ImageMetadata> _images = [];
    private readonly Dictionary<int, double> _maxColCharLengths = new();
    private readonly Dictionary<int, double> _pendingRowHeights = new();

    // بافر قابل استفاده مجدد برای جلوگیری از تخصیص‌های مکرر رشته در هر سلول
    private readonly StringBuilder _rowBuffer = new(capacity: 1024);

    private readonly Dictionary<string, int> _styleCache = new();
    private readonly List<CellStyleDef> _styles = [];
    private readonly List<TableColumnInfo> _tableColumns = [];
    private ZipArchive? _archive;

    private bool _disposed;

    private bool _hasAnyOutline;
    private int _imageCounter;

    // استریم فشرده موقت برای نگهداری <row> ها در حین ساخت (با حداقل مصرف RAM)
    private FileStream? _sheetRowsBackingStream;
    private DeflateStream? _sheetRowsCompressor;
    private StreamWriter? _sheetRowsWriter;

    private MemoryStream? _zipStream;

    public SimpleXlsxWriter() => GetOrAddStyle(numFmtId: 0, horizontalAlign: "general", isBold: false);

    public required XlsxDocumentSettings XlsxDocumentSettings { get; set; }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _sheetRowsWriter?.Dispose();
        _sheetRowsCompressor?.Dispose();
        _sheetRowsBackingStream?.Dispose();
        _archive?.Dispose();
        _zipStream?.Dispose();

        _disposed = true;
    }

    public void BeginDocument()
    {
        _zipStream?.Dispose();
        _zipStream = new MemoryStream();

        _archive?.Dispose();
        _archive = new ZipArchive(_zipStream, ZipArchiveMode.Create, leaveOpen: true);

        // استفاده از فایل موقت با حذف خودکار پس از بسته شدن برای جلوگیری از مصرف RAM در فایل‌های صدها مگابایتی
        var tempFile = Path.GetRandomFileName();

        _sheetRowsBackingStream?.Dispose();

        _sheetRowsBackingStream = new FileStream(tempFile, FileMode.Create, FileAccess.ReadWrite,
            FileShare.None, bufferSize: 65536, FileOptions.DeleteOnClose);

        _sheetRowsCompressor?.Dispose();
        _sheetRowsCompressor = new DeflateStream(_sheetRowsBackingStream, CompressionLevel.Fastest, leaveOpen: true);

        _sheetRowsWriter?.Dispose();

        _sheetRowsWriter = new StreamWriter(_sheetRowsCompressor,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), bufferSize: 65536);
    }

    public void BeginRow(int row, int? outlineLevel)
    {
        if (outlineLevel > 0)
        {
            _hasAnyOutline = true;
        }

        _rowBuffer.Clear();
        _rowBuffer.Append(value: "<row r=\"").Append(row).Append(value: '"');

        if (outlineLevel > 0)
        {
            _rowBuffer.Append(value: " outlineLevel=\"").Append(outlineLevel.Value).Append(value: '"');
        }

        // جایگاه رزرو شده برای ارتفاع سطر در صورت وجود تصویر در این سطر
        _rowBuffer.Append(value: "{HEIGHT_PLACEHOLDER}>");
    }

    public void EndRow(int row)
    {
        _rowBuffer.Append(value: "</row>");
        var rowXml = _rowBuffer.ToString();

        if (_pendingRowHeights.TryGetValue(row, out var ht))
        {
            var htAttr = $" ht=\"{ht.ToString(format: "F2", CultureInfo.InvariantCulture)}\" customHeight=\"1\"";
            rowXml = rowXml.Replace(oldValue: "{HEIGHT_PLACEHOLDER}", htAttr, StringComparison.Ordinal);
            _pendingRowHeights.Remove(row);
        }
        else
        {
            rowXml = rowXml.Replace(oldValue: "{HEIGHT_PLACEHOLDER}", newValue: "", StringComparison.Ordinal);
        }

        _sheetRowsWriter?.WriteLine(rowXml);
    }

    public void WriteHeaderCell(int row, int col, string text,
        string align)
    {
        ArgumentNullException.ThrowIfNull(text);

        var styleIdx = GetOrAddStyle(numFmtId: 0, align, isBold: true);

        AppendInlineStringCell(row, col, text,
            styleIdx);

        TrackColumnWidth(col, text.Length + 3);
    }

    public void WriteStringCell(int row, int col, string text,
        string align)
    {
        ArgumentNullException.ThrowIfNull(text);

        var styleIdx = GetOrAddStyle(numFmtId: 0, align, isBold: false);

        AppendInlineStringCell(row, col, text,
            styleIdx);

        TrackColumnWidth(col, text.Length);
    }

    public void WriteNumericCell(int row, int col, double value,
        string align)
    {
        var styleIdx = GetOrAddStyle(numFmtId: 164, align, isBold: false);
        var formatted = value.ToString(format: "G", CultureInfo.InvariantCulture);

        AppendNumericCell(row, col, formatted,
            styleIdx);

        TrackColumnWidth(col, value.ToString(format: "#,##0.##", CultureInfo.InvariantCulture).Length);
    }

    public void WriteDateTimeCell(int row, int col, DateTime? value,
        string align)
    {
        var styleIdx = GetOrAddStyle(numFmtId: 165, align, isBold: false);
        var oaDate = value?.ToOADate().ToString(CultureInfo.InvariantCulture);

        AppendNumericCell(row, col, oaDate,
            styleIdx);

        TrackColumnWidth(col, XlsxDocumentSettings.DateTimeFormat.Length);
    }

    public void WriteTimeSpanCell(int row, int col, TimeSpan? value,
        string align)
    {
        var styleIdx = GetOrAddStyle(numFmtId: 166, align, isBold: false);
        var excelTime = value?.TotalDays.ToString(CultureInfo.InvariantCulture);

        AppendNumericCell(row, col, excelTime,
            styleIdx);

        TrackColumnWidth(col, XlsxDocumentSettings.TimeSpanFormat.Length);
    }

    public void RegisterTableColumn(int colIndex, string name, string? totalFunction)
        => _tableColumns.Add(new TableColumnInfo
        {
            Id = colIndex,
            Name = name,
            TotalFunction = totalFunction
        });

    public void AddImage(int row, int col, byte[]? imageBytes)
    {
        if (imageBytes is null || imageBytes.Length < 12)
        {
            return;
        }

        var info = imageBytes.ParseImageDimensions();

        if (info.Width <= 0 || info.Height <= 0)
        {
            return;
        }

        _imageCounter++;
        var mediaPath = string.Create(CultureInfo.InvariantCulture, $"xl/media/image{_imageCounter}.{info.Extension}");

        if (_archive is null)
        {
            throw new InvalidOperationException(message: "_archive is not set.");
        }

        // تصویر بلافاصله در آرشیو نوشته می‌شود تا در RAM باقی نماند
        _archive.WriteBinaryEntry(mediaPath, imageBytes);

        _images.Add(new ImageMetadata
        {
            Index = _imageCounter,
            Row = row,
            Col = col,
            Extension = info.Extension,
            WidthPx = info.Width,
            HeightPx = info.Height
        });

        var rowHeightPt = (info.Height + 2) * 0.75;

        if (!_pendingRowHeights.TryGetValue(row, out var curH) || curH < rowHeightPt)
        {
            _pendingRowHeights[row] = rowHeightPt;
        }

        var colWidthChars = (info.Width + 5) / 7.0;

        if (!_customColWidths.TryGetValue(col, out var curW) || curW < colWidthChars)
        {
            _customColWidths[col] = colWidthChars;
        }
    }

    public byte[] FinishAndGetBytes(int lastDataRow, int totalCols)
    {
        var hasTotals = _tableColumns.Any(c => !string.IsNullOrEmpty(c.TotalFunction));
        var tableEndRow = hasTotals ? lastDataRow + 1 : lastDataRow;

        if (hasTotals)
        {
            var totalRowIdx = lastDataRow + 1;
            var numStyleIdx = GetOrAddStyle(numFmtId: 164, horizontalAlign: "center", isBold: true);

            BeginRow(totalRowIdx, outlineLevel: null);

            foreach (var tc in _tableColumns)
            {
                if (string.IsNullOrEmpty(tc.TotalFunction))
                {
                    continue;
                }

                var subTotalCode = tc.TotalFunction.GetSubtotalFunctionCode();

                var formula = string.Create(CultureInfo.InvariantCulture,
                    $"SUBTOTAL({subTotalCode},Data[{tc.Name.EscapeFormulaBracket()}])");

                var cellRef = string.Create(CultureInfo.InvariantCulture, $"{tc.Id.GetColumnLetter()}{totalRowIdx}");

                _rowBuffer.Append(value: "<c r=\"")
                    .Append(cellRef)
                    .Append(value: "\" s=\"")
                    .Append(numStyleIdx)
                    .Append(value: "\"><f>")
                    .Append(formula.EscapeXml())
                    .Append(value: "</f></c>");
            }

            EndRow(totalRowIdx);
        }

        if (_archive is null)
        {
            throw new InvalidOperationException(message: "_archive is not set.");
        }

        if (_sheetRowsWriter is null)
        {
            throw new InvalidOperationException(message: "_sheetRowsWriter is not set.");
        }

        if (_sheetRowsCompressor is null)
        {
            throw new InvalidOperationException(message: "_sheetRowsCompressor is not set.");
        }

        // بستن استریم فشرده موقت سطرها
        _sheetRowsWriter.Flush();
        _sheetRowsWriter.Dispose();
        _sheetRowsWriter = null;
		
        _sheetRowsCompressor.Dispose();
        _sheetRowsCompressor = null;	
		

        // نوشتن فایل‌های XML نهایی در آرشیو
        _archive.WriteTextEntry(path: "[Content_Types].xml", BuildContentTypesXml());
        _archive.WriteTextEntry(path: "_rels/.rels", SimpleXlsxWriterConstants.BuildRootRelsXml);
        _archive.WriteTextEntry(path: "docProps/core.xml", BuildCorePropsXml());
        _archive.WriteTextEntry(path: "docProps/app.xml", SimpleXlsxWriterConstants.BuildAppPropsXml);
        _archive.WriteTextEntry(path: "xl/workbook.xml", BuildWorkbookXml());
        _archive.WriteTextEntry(path: "xl/_rels/workbook.xml.rels", SimpleXlsxWriterConstants.BuildWorkbookRelsXml);
        _archive.WriteTextEntry(path: "xl/styles.xml", BuildStylesXml());
        WriteWorksheetStreaming(totalCols);
        _archive.WriteTextEntry(path: "xl/worksheets/_rels/sheet1.xml.rels", BuildSheetRelsXml());
        _archive.WriteTextEntry(path: "xl/tables/table1.xml", BuildTableXml(tableEndRow, totalCols, hasTotals));

        if (_images.Count > 0)
        {
            _archive.WriteTextEntry(path: "xl/drawings/drawing1.xml", BuildDrawingXml());
            _archive.WriteTextEntry(path: "xl/drawings/_rels/drawing1.xml.rels", BuildDrawingRelsXml());
        }

        _archive.Dispose();
        _archive = null;

        if (_zipStream is null)
        {
            throw new InvalidOperationException(message: "_zipStream is not set.");
        }

        return _zipStream.ToArray();
    }

    private void AppendInlineStringCell(int row, int col, string text,
        int styleIdx)
    {
        var cellRef = string.Create(CultureInfo.InvariantCulture, $"{col.GetColumnLetter()}{row}");

        _rowBuffer.Append(value: "<c r=\"")
            .Append(cellRef)
            .Append(value: "\" s=\"")
            .Append(styleIdx)
            .Append(value: "\" t=\"inlineStr\"><is><t xml:space=\"preserve\">")
            .Append(text.EscapeXml())
            .Append(value: "</t></is></c>");
    }

    private void AppendNumericCell(int row, int col, string? numericString,
        int styleIdx)
    {
        var cellRef = string.Create(CultureInfo.InvariantCulture, $"{col.GetColumnLetter()}{row}");

        _rowBuffer.Append(value: "<c r=\"")
            .Append(cellRef)
            .Append(value: "\" s=\"")
            .Append(styleIdx)
            .Append(value: "\"><v>")
            .Append(numericString)
            .Append(value: "</v></c>");
    }

    private void WriteWorksheetStreaming(int totalCols)
    {
        if (_archive is null)
        {
            throw new InvalidOperationException(message: "_archive is not set.");
        }

        var entry = _archive.CreateEntry(entryName: "xl/worksheets/sheet1.xml", CompressionLevel.Optimal);

        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            bufferSize: 65536);

        writer.WriteLine(value: """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");

        writer.WriteLine(
            value:
            """<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""");

        if (_hasAnyOutline)
        {
            writer.WriteLine(value: """  <sheetPr><outlinePr summaryBelow="0"/></sheetPr>""");
        }

        var rtlAttr = XlsxDocumentSettings.IsRightToLeft
            ? """
               rightToLeft="1"
              """
            : "";

        var gridAttr = XlsxDocumentSettings.ShowGridLines
            ? """
               showGridLines="1"
              """
            : """
               showGridLines="0"
              """;

        var viewAttr = XlsxDocumentSettings.PageLayoutView
            ? """
               view="pageLayout"
              """
            : "";

        writer.WriteLine(value: "  <sheetViews>");
        writer.WriteLine($"""    <sheetView workbookViewId="0"{rtlAttr}{gridAttr}{viewAttr}/>""");
        writer.WriteLine(value: "  </sheetViews>");
        writer.WriteLine(value: """  <sheetFormatPr defaultRowHeight="15"/>""");

        if (totalCols > 0)
        {
            writer.WriteLine(value: "  <cols>");

            for (var c = 1; c <= totalCols; c++)
            {
                var width = 12.0;

                if (_customColWidths.TryGetValue(c, out var imgW))
                {
                    width = imgW;
                }
                else if (_maxColCharLengths.TryGetValue(c, out var charLen))
                {
                    width = Math.Min(Math.Max(charLen + 4, val2: 10), val2: 65);
                }

                writer.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"""    <col min="{c}" max="{c}" width="{width:F2}" customWidth="1"/>"""));
            }

            writer.WriteLine(value: "  </cols>");
        }

        writer.WriteLine(value: "  <sheetData>");
        writer.Flush();

        if (_sheetRowsBackingStream is null)
        {
            throw new InvalidOperationException(message: "_sheetRowsBackingStream is not set.");
        }

        // بازخوانی و انتقال جریانی سطرهای فشرده‌شده بدون بارگذاری در RAM
        _sheetRowsBackingStream.Position = 0;

        using (var decompressor =
               new DeflateStream(_sheetRowsBackingStream, CompressionMode.Decompress, leaveOpen: true))
        {
            decompressor.CopyTo(writer.BaseStream, bufferSize: 65536);
        }

        writer.WriteLine(value: "  </sheetData>");

        var orientation = XlsxDocumentSettings.IsPortrait ? "portrait" : "landscape";
        writer.WriteLine($"""  <pageSetup orientation="{orientation}"/>""");

        if (!string.IsNullOrEmpty(XlsxDocumentSettings.HeaderText) ||
            !string.IsNullOrEmpty(XlsxDocumentSettings.FooterText))
        {
            writer.WriteLine(value: "  <headerFooter>");

            if (!string.IsNullOrEmpty(XlsxDocumentSettings.HeaderText))
            {
                writer.WriteLine($"    <oddHeader>&amp;C{XlsxDocumentSettings.HeaderText.EscapeXml()}</oddHeader>");
            }

            if (!string.IsNullOrEmpty(XlsxDocumentSettings.FooterText))
            {
                writer.WriteLine($"    <oddFooter>&amp;C{XlsxDocumentSettings.FooterText.EscapeXml()}</oddFooter>");
            }

            writer.WriteLine(value: "  </headerFooter>");
        }

        if (_images.Count > 0)
        {
            writer.WriteLine(value: """  <drawing r:id="rId2"/>""");
        }

        writer.WriteLine(value: """  <tableParts count="1">""");
        writer.WriteLine(value: """    <tablePart r:id="rId1"/>""");
        writer.WriteLine(value: "  </tableParts>");
        writer.WriteLine(value: "</worksheet>");
    }

    private string BuildContentTypesXml()
    {
        var sb = new StringBuilder();
        sb.AppendLine(value: """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.AppendLine(value: """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">""");

        sb.AppendLine(
            value:
            """  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>""");

        sb.AppendLine(value: """  <Default Extension="xml" ContentType="application/xml"/>""");

        if (_images.Any(i => i.Extension == "png"))
        {
            sb.AppendLine(value: """  <Default Extension="png" ContentType="image/png"/>""");
        }

        if (_images.Any(i => i.Extension == "jpg"))
        {
            sb.AppendLine(value: """  <Default Extension="jpg" ContentType="image/jpeg"/>""");
        }

        if (_images.Any(i => i.Extension == "gif"))
        {
            sb.AppendLine(value: """  <Default Extension="gif" ContentType="image/gif"/>""");
        }

        if (_images.Any(i => i.Extension == "bmp"))
        {
            sb.AppendLine(value: """  <Default Extension="bmp" ContentType="image/bmp"/>""");
        }

        sb.AppendLine(
            value:
            """  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>""");

        sb.AppendLine(
            value:
            """  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>""");

        sb.AppendLine(
            value:
            """  <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>""");

        sb.AppendLine(
            value:
            """  <Override PartName="/xl/tables/table1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml"/>""");

        sb.AppendLine(
            value:
            """  <Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/>""");

        sb.AppendLine(
            value:
            """  <Override PartName="/docProps/app.xml" ContentType="application/vnd.openxmlformats-officedocument.extended-properties+xml"/>""");

        if (_images.Count > 0)
        {
            sb.AppendLine(
                value:
                """  <Override PartName="/xl/drawings/drawing1.xml" ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/>""");
        }

        sb.AppendLine(value: "</Types>");

        return sb.ToString();
    }

    private string BuildCorePropsXml()
    {
        var now = DateTime.UtcNow.ToString(format: "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        return $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
                  <dc:title>{XlsxDocumentSettings.Title.EscapeXml()}</dc:title>
                  <dc:subject>{XlsxDocumentSettings.Subject.EscapeXml()}</dc:subject>
                  <dc:creator>{XlsxDocumentSettings.Author.EscapeXml()}</dc:creator>
                  <cp:keywords>{XlsxDocumentSettings.Keywords.EscapeXml()}</cp:keywords>
                  <dcterms:created xsi:type="dcterms:W3CDTF">{now}</dcterms:created>
                  <dcterms:modified xsi:type="dcterms:W3CDTF">{now}</dcterms:modified>
                </cp:coreProperties>
                """;
    }

    private string BuildWorkbookXml()
    {
        var safeSheetName = XlsxDocumentSettings.WorksheetName.SanitizeSheetName().EscapeXml();

        return $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets>
                    <sheet name="{safeSheetName}" sheetId="1" r:id="rId1"/>
                  </sheets>
                </workbook>
                """;
    }

    private string BuildStylesXml()
    {
        var sb = new StringBuilder();
        sb.AppendLine(value: """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.AppendLine(value: """<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");

        // تشخیص استفاده از فرمت استاندارد داخلی #,##0 (معادل ID=3 در اکسل)
        var useBuiltInNumberFormat = XlsxDocumentSettings.NumberFormat == "#,##0";
        var numberFmtId = useBuiltInNumberFormat ? 3 : 164;

        if (useBuiltInNumberFormat)
        {
            sb.AppendLine(value: """  <numFmts count="2">""");

            sb.Append(value: """
                                 <numFmt numFmtId="165" formatCode="
                             """)
                .Append(XlsxDocumentSettings.DateTimeFormat.EscapeXml())
                .AppendLine(value: """
                                   "/>
                                   """);

            sb.Append(value: """
                                 <numFmt numFmtId="166" formatCode="
                             """)
                .Append(XlsxDocumentSettings.TimeSpanFormat.EscapeXml())
                .AppendLine(value: """
                                   "/>
                                   """);

            sb.AppendLine(value: "  </numFmts>");
        }
        else
        {
            sb.AppendLine(value: """  <numFmts count="3">""");

            sb.Append(value: """
                                 <numFmt numFmtId="164" formatCode="
                             """)
                .Append(XlsxDocumentSettings.NumberFormat.EscapeXml())
                .AppendLine(value: """
                                   "/>
                                   """);

            sb.Append(value: """
                                 <numFmt numFmtId="165" formatCode="
                             """)
                .Append(XlsxDocumentSettings.DateTimeFormat.EscapeXml())
                .AppendLine(value: """
                                   "/>
                                   """);

            sb.Append(value: """
                                 <numFmt numFmtId="166" formatCode="
                             """)
                .Append(XlsxDocumentSettings.TimeSpanFormat.EscapeXml())
                .AppendLine(value: """
                                   "/>
                                   """);

            sb.AppendLine(value: "  </numFmts>");
        }

        sb.AppendLine(value: """  <fonts count="2">""");
        sb.AppendLine(value: """    <font><sz val="11"/><name val="Calibri"/></font>""");
        sb.AppendLine(value: """    <font><b/><sz val="11"/><name val="Calibri"/></font>""");
        sb.AppendLine(value: "  </fonts>");

        sb.AppendLine(value: """  <fills count="2">""");
        sb.AppendLine(value: """    <fill><patternFill patternType="none"/></fill>""");
        sb.AppendLine(value: """    <fill><patternFill patternType="gray125"/></fill>""");
        sb.AppendLine(value: "  </fills>");

        sb.AppendLine(value: """  <borders count="1">""");
        sb.AppendLine(value: "    <border><left/><right/><top/><bottom/><diagonal/></border>");
        sb.AppendLine(value: "  </borders>");

        // تعریف ۲ استایل پایه در cellStyleXfs: اندیس 0 برای Normal و اندیس 1 برای TableNumber
        sb.AppendLine(value: """  <cellStyleXfs count="2">""");
        sb.AppendLine(value: """    <xf numFmtId="0" fontId="0" fillId="0" borderId="0"/>""");

        sb.Append(value: """
                             <xf numFmtId="
                         """)
            .Append(numberFmtId)
            .AppendLine(value: """
                               " fontId="0" fillId="0" borderId="0" applyNumberFormat="1"/>
                               """);

        sb.AppendLine(value: "  </cellStyleXfs>");

        sb.Append(value: """
                           <cellXfs count="
                         """)
            .Append(_styles.Count)
            .AppendLine(value: """
                               ">
                               """);

        foreach (var st in _styles)
        {
            var actualNumFmtId = st.NumFmtId == 164 ? numberFmtId : st.NumFmtId;
            var fontId = st.IsBold ? 1 : 0;

            var applyNum = actualNumFmtId > 0
                ? """
                   applyNumberFormat="1"
                  """
                : "";

            var applyFont = st.IsBold
                ? """
                   applyFont="1"
                  """
                : "";

            var alignAttr = st.HorizontalAlign == "general"
                ? """
                  vertical="center"
                  """
                : $"""
                   horizontal="{st.HorizontalAlign}" vertical="center"
                   """;

            sb.Append(value: """
                                 <xf numFmtId="
                             """)
                .Append(actualNumFmtId)
                .Append(value: """
                               " fontId="
                               """)
                .Append(fontId)
                .Append(value: """
                               " fillId="0" borderId="0" xfId="0"
                               """)
                .Append(applyNum)
                .Append(applyFont)
                .AppendLine(value: """ applyAlignment="1">""");

            sb.Append(value: "      <alignment ").Append(alignAttr).AppendLine(value: "/>");
            sb.AppendLine(value: "    </xf>");
        }

        sb.AppendLine(value: "  </cellXfs>");

        // اکنون xfId="1" به درستی به دومین عضو cellStyleXfs اشاره می‌کند
        sb.AppendLine(value: """  <cellStyles count="2">""");
        sb.AppendLine(value: """    <cellStyle name="Normal" xfId="0" builtinId="0"/>""");
        sb.AppendLine(value: """    <cellStyle name="TableNumber" xfId="1"/>""");
        sb.AppendLine(value: "  </cellStyles>");

        sb.AppendLine(value: """  <dxfs count="0"/>""");

        sb.AppendLine(
            value:
            """  <tableStyles count="0" defaultTableStyle="TableStyleMedium2" defaultPivotStyle="PivotStyleLight16"/>""");

        sb.AppendLine(value: "</styleSheet>");

        return sb.ToString();
    }

    private string BuildSheetRelsXml()
    {
        var sb = new StringBuilder();
        sb.AppendLine(value: """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");

        sb.AppendLine(
            value: """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");

        sb.AppendLine(
            value:
            """  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/table" Target="../tables/table1.xml"/>""");

        if (_images.Count > 0)
        {
            sb.AppendLine(
                value:
                """  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing" Target="../drawings/drawing1.xml"/>""");
        }

        sb.AppendLine(value: "</Relationships>");

        return sb.ToString();
    }

    private string BuildTableXml(int endRow, int totalCols, bool hasTotals)
    {
        var endColLetter = Math.Max(totalCols, val2: 1).GetColumnLetter();
        var refRange = string.Create(CultureInfo.InvariantCulture, $"A1:{endColLetter}{Math.Max(endRow, val2: 2)}");

        var totalsAttr = hasTotals
            ? """
               totalsRowCount="1"
              """
            : "";

        var sb = new StringBuilder();
        sb.AppendLine(value: """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");

        sb.Append(
                value:
                "<table xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" id=\"1\" name=\"Data\" displayName=\"Data\" ref=\"")
            .Append(refRange)
            .Append(value: '"')
            .Append(totalsAttr)
            .Append(value: '>')
            .AppendLine();

        sb.Append(value: "  <autoFilter ref=\"A1:")
            .Append(endColLetter)
            .Append(Math.Max(hasTotals ? endRow - 1 : endRow, val2: 1))
            .AppendLine(value: "\"/>");

        sb.Append(value: "  <tableColumns count=\"").Append(_tableColumns.Count).AppendLine(value: "\">");

        foreach (var col in _tableColumns)
        {
            if (!string.IsNullOrEmpty(col.TotalFunction))
            {
                sb.Append(value: "    <tableColumn id=\"")
                    .Append(col.Id)
                    .Append(value: "\" name=\"")
                    .Append(col.Name.EscapeXml())
                    .Append(value: "\" totalsRowFunction=\"")
                    .Append(col.TotalFunction)
                    .AppendLine(value: "\" dataCellStyle=\"TableNumber\"/>");
            }
            else
            {
                sb.Append(value: "    <tableColumn id=\"")
                    .Append(col.Id)
                    .Append(value: "\" name=\"")
                    .Append(col.Name.EscapeXml())
                    .AppendLine(value: "\"/>");
            }
        }

        sb.AppendLine(value: "  </tableColumns>");

        if (!string.IsNullOrEmpty(XlsxDocumentSettings.TableStyleName))
        {
            sb.Append(value: "  <tableStyleInfo name=\"")
                .Append(XlsxDocumentSettings.TableStyleName)
                .AppendLine(
                    value:
                    "\" showFirstColumn=\"0\" showLastColumn=\"0\" showRowStripes=\"1\" showColumnStripes=\"0\"/>");
        }

        sb.AppendLine(value: "</table>");

        return sb.ToString();
    }

    private string BuildDrawingXml()
    {
        var sb = new StringBuilder();
        sb.AppendLine(value: """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");

        sb.AppendLine(
            value:
            """<xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""");

        for (var i = 0; i < _images.Count; i++)
        {
            var img = _images[i];
            var cx = img.WidthPx * 9525L;
            var cy = img.HeightPx * 9525L;
            const long offset = 2 * 9525L;

            sb.AppendLine(value: "  <xdr:oneCellAnchor>");
            sb.AppendLine(value: "    <xdr:from>");
            sb.Append(value: "      <xdr:col>").Append(img.Col - 1).AppendLine(value: "</xdr:col>");
            sb.Append(value: "      <xdr:colOff>").Append(offset).AppendLine(value: "</xdr:colOff>");
            sb.Append(value: "      <xdr:row>").Append(img.Row - 1).AppendLine(value: "</xdr:row>");
            sb.Append(value: "      <xdr:rowOff>").Append(offset).AppendLine(value: "</xdr:rowOff>");
            sb.AppendLine(value: "    </xdr:from>");

            sb.Append(value: "    <xdr:ext cx=\"")
                .Append(cx)
                .Append(value: "\" cy=\"")
                .Append(cy)
                .AppendLine(value: "\"/>");

            sb.AppendLine(value: "    <xdr:pic>");
            sb.AppendLine(value: "      <xdr:nvPicPr>");

            sb.Append(value: "        <xdr:cNvPr id=\"")
                .Append(i + 2)
                .Append(value: "\" name=\"pic")
                .Append(img.Row)
                .Append(img.Col)
                .AppendLine(value: "\"/>");

            sb.AppendLine(value: """        <xdr:cNvPicPr><a:picLocks noChangeAspect="1"/></xdr:cNvPicPr>""");
            sb.AppendLine(value: "      </xdr:nvPicPr>");
            sb.AppendLine(value: "      <xdr:blipFill>");
            sb.Append(value: "        <a:blip r:embed=\"rId").Append(img.Index).AppendLine(value: "\"/>");
            sb.AppendLine(value: "        <a:stretch><a:fillRect/></a:stretch>");
            sb.AppendLine(value: "      </xdr:blipFill>");
            sb.AppendLine(value: "      <xdr:spPr>");

            sb.Append(value: "        <a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"")
                .Append(cx)
                .Append(value: "\" cy=\"")
                .Append(cy)
                .AppendLine(value: "\"/></a:xfrm>");

            sb.AppendLine(value: """        <a:prstGeom prst="rect"><a:avLst/></a:prstGeom>""");
            sb.AppendLine(value: "      </xdr:spPr>");
            sb.AppendLine(value: "    </xdr:pic>");
            sb.AppendLine(value: "    <xdr:clientData/>");
            sb.AppendLine(value: "  </xdr:oneCellAnchor>");
        }

        sb.AppendLine(value: "</xdr:wsDr>");

        return sb.ToString();
    }

    private string BuildDrawingRelsXml()
    {
        var sb = new StringBuilder();
        sb.AppendLine(value: """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");

        sb.AppendLine(
            value: """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");

        foreach (var img in _images)
        {
            sb.Append(value: "  <Relationship Id=\"rId")
                .Append(img.Index)
                .Append(
                    value:
                    "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"../media/image")
                .Append(img.Index)
                .Append(value: '.')
                .Append(img.Extension)
                .AppendLine(value: "\"/>");
        }

        sb.AppendLine(value: "</Relationships>");

        return sb.ToString();
    }

    private void TrackColumnWidth(int col, int length)
    {
        if (!_maxColCharLengths.TryGetValue(col, out var current) || length > current)
        {
            _maxColCharLengths[col] = length;
        }
    }

    private int GetOrAddStyle(int numFmtId, string horizontalAlign, bool isBold)
    {
        var key = string.Create(CultureInfo.InvariantCulture, $"{numFmtId}_{horizontalAlign}_{isBold}");

        if (_styleCache.TryGetValue(key, out var idx))
        {
            return idx;
        }

        idx = _styles.Count;

        _styles.Add(new CellStyleDef
        {
            NumFmtId = numFmtId,
            HorizontalAlign = horizontalAlign,
            IsBold = isBold
        });

        _styleCache[key] = idx;

        return idx;
    }
}
