using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DNTCommon.Web.Core.Tests;

[TestClass]
public class SimpleXlsxWriterTests
{
    [TestMethod]
    public void VerifySimpleXlsxWriterWorks()
    {
        List<XlsxRow> rows = [];

        for (var i = 0; i < 100; i++)
        {
            var rowNumber = i + 1;
            var row = new XlsxRow(rowNumber);

            row.AddRange([
                new XlsxCell
                {
                    Column = 1,
                    Value = $"Test {rowNumber}"
                },
                new XlsxCell
                {
                    Column = 2,
                    Value = "Test 2"
                }
            ]);

            rows.Add(row);
        }

        var xlsxFileBytes = new SimpleExportToExcel
        {
            Settings = new XlsxDocumentSettings
            {
                WorksheetName = "Test",
                ShowGridLines = true,
                PageLayoutView = false,
                HeaderText = "Report 1",
                FooterText = null,
                IsRightToLeft = false,
                IsPortrait = false,
                Title = "Report 1",
                Author = "User 1",
                Subject = "Report 1",
                Keywords = "App"
            },
            Columns = new List<XlsxColumn>
            {
                new()
                {
                    HeaderCellCaption = "Col 1"
                },
                new()
                {
                    HeaderCellCaption = "Col 2"
                }
            },
            Rows = rows
        }.GenerateExcelDocumentBytes();

        Assert.IsNotNull(xlsxFileBytes);

        File.WriteAllBytes(path: "sample2.xlsx", xlsxFileBytes);
    }
}
