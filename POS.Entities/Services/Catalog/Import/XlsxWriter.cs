using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace POS.Entities.Services.Catalog.Import
{
    public sealed class XlsxSheet
    {
        public required string Name { get; init; }
        public required IReadOnlyList<string> Headers { get; init; }
        public IReadOnlyList<double> Widths { get; init; } = [];
        public List<object?[]> Rows { get; } = new();
    }

    /// <summary>Writes a plain .xlsx file: text, numbers and dates, a bold header row that stays on screen.</summary>
    public static class XlsxWriter
    {
        public static byte[] Write(params XlsxSheet[] sheets)
        {
            using var memory = new MemoryStream();
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            {
                Add(zip, "[Content_Types].xml", $"""
                    <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                    <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>{string.Concat(sheets.Select((_, i) => $"""<Override PartName="/xl/worksheets/sheet{i + 1}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>"""))}</Types>
                    """);
                Add(zip, "_rels/.rels", """
                    <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>
                    """);
                Add(zip, "xl/workbook.xml", $"""
                    <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                    <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>{string.Concat(sheets.Select((s, i) => $"""<sheet name="{Esc(s.Name)}" sheetId="{i + 1}" r:id="rId{i + 1}"/>"""))}</sheets></workbook>
                    """);
                Add(zip, "xl/_rels/workbook.xml.rels", $"""
                    <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{string.Concat(sheets.Select((_, i) => $"""<Relationship Id="rId{i + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i + 1}.xml"/>"""))}<Relationship Id="rId{sheets.Length + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>
                    """);
                // Styles: 0 normal, 1 bold header on grey, 2 date, 3 wrapped text
                Add(zip, "xl/styles.xml", """
                    <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                    <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><numFmts count="1"><numFmt numFmtId="164" formatCode="yyyy-mm-dd"/></numFmts><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFE7E5DF"/><bgColor indexed="64"/></patternFill></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="4"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/><xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" applyAlignment="1"><alignment wrapText="1" vertical="top"/></xf></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>
                    """);
                for (var i = 0; i < sheets.Length; i++)
                    Add(zip, $"xl/worksheets/sheet{i + 1}.xml", Sheet(sheets[i]));
            }
            return memory.ToArray();
        }

        private static string Sheet(XlsxSheet sheet)
        {
            var xml = new StringBuilder();
            xml.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
            xml.Append("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
            if (sheet.Widths.Count > 0)
            {
                xml.Append("<cols>");
                for (var c = 0; c < sheet.Widths.Count; c++)
                    xml.Append(CultureInfo.InvariantCulture, $"""<col min="{c + 1}" max="{c + 1}" width="{sheet.Widths[c]}" customWidth="1"/>""");
                xml.Append("</cols>");
            }
            xml.Append("<sheetData>");
            Row(xml, 1, sheet.Headers.Cast<object?>().ToArray(), header: true);
            for (var r = 0; r < sheet.Rows.Count; r++) Row(xml, r + 2, sheet.Rows[r], header: false);
            xml.Append("</sheetData></worksheet>");
            return xml.ToString();
        }

        private static void Row(StringBuilder xml, int number, object?[] values, bool header)
        {
            xml.Append(CultureInfo.InvariantCulture, $"""<row r="{number}">""");
            for (var c = 0; c < values.Length; c++)
            {
                var reference = Column(c) + number;
                switch (values[c])
                {
                    case null:
                        break;
                    case DateTime date:
                        xml.Append(CultureInfo.InvariantCulture, $"""<c r="{reference}" s="2"><v>{date.ToOADate()}</v></c>""");
                        break;
                    case decimal or int or long or double:
                        xml.Append(CultureInfo.InvariantCulture, $"""<c r="{reference}"><v>{Convert.ToString(values[c], CultureInfo.InvariantCulture)}</v></c>""");
                        break;
                    default:
                        var text = values[c]!.ToString()!;
                        var style = header ? " s=\"1\"" : text.Contains('\n') ? " s=\"3\"" : "";
                        xml.Append($"""<c r="{reference}" t="inlineStr"{style}><is><t xml:space="preserve">{Esc(text)}</t></is></c>""");
                        break;
                }
            }
            xml.Append("</row>");
        }

        private static string Column(int index)
        {
            var name = "";
            for (index++; index > 0; index = (index - 1) / 26) name = (char)('A' + (index - 1) % 26) + name;
            return name;
        }

        private static string Esc(string text)
        {
            // Characters XML 1.0 does not allow at all are left out.
            var clean = new string(text.Where(ch => ch is '\t' or '\n' or '\r' || ch >= ' ').ToArray());
            return SecurityElement.Escape(clean)!;
        }

        private static void Add(ZipArchive zip, string path, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(path, CompressionLevel.Fastest).Open(), new UTF8Encoding(false));
            writer.Write(content.Trim());
        }
    }
}
