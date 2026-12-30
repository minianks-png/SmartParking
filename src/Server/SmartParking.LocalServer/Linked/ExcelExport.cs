using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using SmartParking.LocalServer.Core;

namespace SmartParking.LocalServer.Linked;

/// <summary>Tạo file .xlsx tối thiểu, không cần cài Excel hay thư viện ngoài.</summary>
public static class ExcelExport
{
    private static readonly string[] Titles = ["Biển số", "Loại xe", "Ô", "Vào", "Ra", "Phí (VND)", "Hóa đơn", "Thu lúc"];

    public static byte[] Sessions(List<Row> rows)
    {
        static string Cell(object? value, int style = 0) => value switch
        {
            null => "<c/>",
            DateTime d => $"<c s=\"1\"><v>{d.ToOADate().ToString(CultureInfo.InvariantCulture)}</v></c>",
            long or int or double or decimal => $"<c s=\"2\"><v>{Convert.ToString(value, CultureInfo.InvariantCulture)}</v></c>",
            _ => $"<c t=\"inlineStr\" s=\"{style}\"><is><t>{SecurityElement.Escape(value.ToString())}</t></is></c>"
        };
        static object? Time(Row r, string name) => r.Text(name) is { } t ? DateTime.Parse(t, CultureInfo.InvariantCulture) : null;

        var sheet = new StringBuilder("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" state="frozen"/></sheetView></sheetViews><cols><col min="1" max="1" width="16" customWidth="1"/><col min="2" max="3" width="10" customWidth="1"/><col min="4" max="5" width="18" customWidth="1"/><col min="6" max="7" width="14" customWidth="1"/><col min="8" max="8" width="18" customWidth="1"/></cols><sheetData>""");
        sheet.Append("<row>").AppendJoin("", Titles.Select(t => Cell(t, 3))).Append("</row>");
        foreach (var r in rows)
            sheet.Append("<row>").AppendJoin("", Cell(r.Text("plate")), Cell(r.Long("type") == 0 ? "Xe máy" : "Ô tô"), Cell(r.Text("slot")),
                Cell(Time(r, "entry")), Cell(Time(r, "exit")), Cell(r["fee"]),
                Cell(r.LongOrNull("paid") switch { 0 => "Chờ thu", 1 => "Đã thu", 2 => "Đã hủy", _ => "Đang gửi" }), Cell(Time(r, "paid_at"))).Append("</row>");
        sheet.Append($"</sheetData><autoFilter ref=\"A1:H{rows.Count + 1}\"/></worksheet>");

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Part(string name, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + xml);
            }
            Part("[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>""");
            Part("_rels/.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Part("xl/workbook.xml", """<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Lượt gửi xe" sheetId="1" r:id="rId1"/></sheets></workbook>""");
            Part("xl/_rels/workbook.xml.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
            Part("xl/styles.xml", """<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><numFmts count="1"><numFmt numFmtId="164" formatCode="dd/mm/yyyy hh:mm"/></numFmts><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="4"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="3" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/></cellXfs></styleSheet>""");
            Part("xl/worksheets/sheet1.xml", sheet.ToString());
        }
        return buffer.ToArray();
    }
}
