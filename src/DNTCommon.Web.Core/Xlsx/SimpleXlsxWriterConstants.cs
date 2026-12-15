namespace DNTCommon.Web.Core;

public static class SimpleXlsxWriterConstants
{
    public const string BuildRootRelsXml = """
                                           <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                                           <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                                             <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                                             <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/>
                                             <Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties" Target="docProps/app.xml"/>
                                           </Relationships>
                                           """;

    public const string BuildAppPropsXml = """
                                           <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                                           <Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties">
                                             <Application>PdfRpt Streaming Excel Exporter</Application>
                                           </Properties>
                                           """;

    public const string BuildWorkbookRelsXml = """
                                               <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                                               <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                                                 <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                                                 <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
                                               </Relationships>
                                               """;
}
