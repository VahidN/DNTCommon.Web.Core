namespace DNTCommon.Web.Core;

public sealed class XlsxDocumentSettings
{
    /// <summary>
    ///     Its default value is Worksheet1
    /// </summary>
    public string WorksheetName { get; set; } = "Worksheet1";

    /// <summary>
    ///     Its default value is #,##0
    /// </summary>
    public string NumberFormat { get; set; } = "#,##0";

    /// <summary>
    ///     Its default value is yyyy-MM-dd hh:mm
    /// </summary>
    public string DateTimeFormat { get; set; } = "yyyy-MM-dd hh:mm";

    /// <summary>
    ///     Its default value is hh:mm:ss
    /// </summary>
    public string TimeSpanFormat { get; set; } = "hh:mm:ss";

    public bool ShowGridLines { get; set; }

    public bool PageLayoutView { get; set; }

    public string? HeaderText { get; set; }

    public string? FooterText { get; set; }

    /// <summary>
    ///     Its default value is XlsxTableStyles.Medium2
    /// </summary>
    public XlsxTableStyles TableStyle { get; set; } = XlsxTableStyles.Medium2;

    public string? TableStyleName => TableStyle == XlsxTableStyles.None ? null : $"TableStyle{TableStyle}";

    public bool IsRightToLeft { get; set; }

    public bool IsPortrait { get; set; }

    public string? Title { get; set; }

    public string? Author { get; set; }

    public string? Subject { get; set; }

    public string? Keywords { get; set; }

    public void ValidateSettings()
    {
        if (string.IsNullOrEmpty(WorksheetName))
        {
            throw new InvalidOperationException(message: "Please set the WorksheetName.");
        }

        if (string.IsNullOrEmpty(NumberFormat))
        {
            NumberFormat = "#,##0";
        }

        if (string.IsNullOrEmpty(DateTimeFormat))
        {
            DateTimeFormat = "yyyy-MM-dd hh:mm";
        }

        if (string.IsNullOrEmpty(TimeSpanFormat))
        {
            TimeSpanFormat = "hh:mm:ss";
        }
    }
}
