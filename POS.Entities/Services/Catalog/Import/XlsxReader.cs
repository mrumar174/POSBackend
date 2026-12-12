using System.Globalization;
using System.IO.Compression;
using System.Xml;

namespace POS.Entities.Services.Catalog.Import
{
    /// <summary>One row of a sheet: the row number in Excel and the text of each cell by column (0 = A).</summary>
    public sealed record XlsxRow(int Number, IReadOnlyDictionary<int, string> Cells)
    {
        public string? this[int column] => Cells.TryGetValue(column, out var v) ? v : null;
    }

    /// <summary>
    /// Reads the first sheet of an .xlsx file. Written here instead of using a package: it only reads cell values,
    /// refuses DTDs and outside references, and limits sizes, so an uploaded file cannot do more than fail.
    /// Numbers come as invariant text (dates are Excel day numbers), text as it was typed.
    /// </summary>
    public static class XlsxReader
    {
        public const int MaxFileBytes = 5 * 1024 * 1024;
        public const int MaxRows = 10_000;
        public const int MaxColumns = 40;
        private const long MaxXmlBytes = 80L * 1024 * 1024; // a zip can unpack to much more than it is

        private const string NotXlsx = "This is not an Excel .xlsx file. In Excel use File > Save As > Excel Workbook (.xlsx).";

        public static List<XlsxRow> ReadFirstSheet(Stream file)
        {
            using var copy = new MemoryStream();
            CopyLimited(file, copy, MaxFileBytes, "The file is bigger than 5 MB. Split it into smaller files.");
            copy.Position = 0;

            ZipArchive zip;
            try { zip = new ZipArchive(copy, ZipArchiveMode.Read); }
            catch (InvalidDataException) { throw new InvalidDataException(NotXlsx); }

            using (zip)
            {
                var sheetPath = FirstSheetPath(zip) ?? throw new InvalidDataException(NotXlsx);
                var shared = ReadSharedStrings(zip);
                var sheet = zip.GetEntry(sheetPath) ?? throw new InvalidDataException(NotXlsx);
                return ReadSheet(sheet, shared);
            }
        }

        private static XmlReader Open(ZipArchiveEntry entry)
        {
            if (entry.Length > MaxXmlBytes) throw new InvalidDataException("The file is too big to read. Split it into smaller files.");
            return XmlReader.Create(entry.Open(), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxXmlBytes,
                IgnoreComments = true,
                CloseInput = true
            });
        }

        private static string? FirstSheetPath(ZipArchive zip)
        {
            var workbook = zip.GetEntry("xl/workbook.xml");
            if (workbook == null) return null;

            string? relationId = null;
            using (var xml = Open(workbook))
                while (xml.Read())
                    if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "sheet")
                    {
                        relationId = xml.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships");
                        break;
                    }
            if (relationId == null) return null;

            var rels = zip.GetEntry("xl/_rels/workbook.xml.rels");
            if (rels == null) return null;
            using (var xml = Open(rels))
                while (xml.Read())
                    if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "Relationship" && xml.GetAttribute("Id") == relationId)
                    {
                        var target = (xml.GetAttribute("Target") ?? "").Replace('\\', '/');
                        return target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
                    }
            return null;
        }

        private static List<string> ReadSharedStrings(ZipArchive zip)
        {
            var result = new List<string>();
            var entry = zip.GetEntry("xl/sharedStrings.xml");
            if (entry == null) return result;

            using var xml = Open(entry);
            while (xml.Read())
                if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "si")
                    result.Add(ReadText(xml));
            return result;
        }

        /// <summary>All &lt;t&gt; text inside the current element, without phonetic hints.</summary>
        private static string ReadText(XmlReader xml)
        {
            if (xml.IsEmptyElement) return "";
            var depth = xml.Depth;
            var text = new System.Text.StringBuilder();
            var skipDepth = -1;
            while (xml.Read() && xml.Depth > depth)
            {
                if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "rPh" && !xml.IsEmptyElement) skipDepth = xml.Depth;
                else if (xml.NodeType == XmlNodeType.EndElement && xml.Depth == skipDepth) skipDepth = -1;
                else if (skipDepth < 0 && xml.NodeType == XmlNodeType.Element && xml.LocalName == "t" && !xml.IsEmptyElement)
                    text.Append(xml.ReadElementContentAsString());
            }
            return text.ToString();
        }

        private static List<XlsxRow> ReadSheet(ZipArchiveEntry entry, List<string> shared)
        {
            var rows = new List<XlsxRow>();
            using var xml = Open(entry);
            var rowNumber = 0;
            Dictionary<int, string>? cells = null;
            var nextColumn = 0;

            while (xml.Read())
            {
                if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "row")
                {
                    rowNumber = int.TryParse(xml.GetAttribute("r"), out var r) ? r : rowNumber + 1;
                    if (rows.Count >= MaxRows + 1)
                        throw new InvalidDataException($"The file has more than {MaxRows:N0} rows. Split it into smaller files.");
                    cells = new Dictionary<int, string>();
                    nextColumn = 0;
                    if (xml.IsEmptyElement) { cells = null; continue; }
                }
                else if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName == "row" && cells != null)
                {
                    if (cells.Count > 0) rows.Add(new XlsxRow(rowNumber, cells));
                    cells = null;
                }
                else if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "c" && cells != null)
                {
                    var column = ColumnIndex(xml.GetAttribute("r")) ?? nextColumn;
                    nextColumn = column + 1;
                    var type = xml.GetAttribute("t");
                    var value = ReadCell(xml, type, shared);
                    if (column < MaxColumns && !string.IsNullOrWhiteSpace(value)) cells[column] = value.Trim();
                }
            }
            return rows;
        }

        private static string? ReadCell(XmlReader xml, string? type, List<string> shared)
        {
            if (xml.IsEmptyElement) return null;
            var depth = xml.Depth;
            string? value = null;
            while (xml.Read() && xml.Depth > depth)
            {
                if (xml.NodeType != XmlNodeType.Element) continue;
                if (xml.LocalName == "v") value = xml.ReadElementContentAsString();
                else if (xml.LocalName == "is") value = ReadText(xml);
                if (xml.Depth <= depth) break;
            }

            return type switch
            {
                "s" => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < shared.Count ? shared[i] : null,
                "b" => value == "1" ? "TRUE" : "FALSE",
                "e" => null, // #N/A and other errors
                _ => value
            };
        }

        /// <summary>"C12" -> 2.</summary>
        private static int? ColumnIndex(string? reference)
        {
            if (string.IsNullOrEmpty(reference)) return null;
            var index = 0;
            var letters = 0;
            foreach (var ch in reference)
            {
                if (ch is < 'A' or > 'Z') break;
                index = index * 26 + (ch - 'A' + 1);
                if (++letters > 3) return null;
            }
            return letters == 0 ? null : index - 1;
        }

        private static void CopyLimited(Stream from, Stream to, long limit, string tooBig)
        {
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = from.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > limit) throw new InvalidDataException(tooBig);
                to.Write(buffer, 0, read);
            }
        }
    }
}
