using System.IO.Compression;
using System.Text;
using System.Xml;

namespace RollCall.Core;

public static class Export
{
    private static readonly string[] Headers =
        ["Name", "Home world", "Free company", "FC tag", "Status", "Zone", "Current world", "Job", "FC house", "Ward", "Plot", "House size", "Checked at"];

    public static string StatusText(Player player) => player.Status switch
    {
        LookupStatus.Found => player.InDuty ? "In duty" : "Online",
        LookupStatus.Offline => "Offline",
        LookupStatus.NotFound => "Not found",
        LookupStatus.Failed => "Search failed",
        _ => "Not looked up",
    };

    /// <summary>Tab-separated text, which pastes straight into Excel and Google Sheets.</summary>
    public static string ToTabSeparated(IEnumerable<Player> players) =>
        string.Join("\r\n", Rows(players).Select(r => string.Join('\t', r.Select(c => c.ToString()!.Replace('\t', ' ')))));

    /// <summary>A workbook with the players, plus how many are in each free company and zone.</summary>
    public static void WriteXlsx(Stream output, IReadOnlyCollection<Player> players)
    {
        (string Name, List<object[]> Rows)[] sheets =
        [
            ("Players", Rows(players).ToList()),
            ("By free company", Counts("Free company", players, GroupBy.FreeCompany)),
            ("By FC house", Counts("FC house", players, GroupBy.FcHouse)),
            ("By zone", Counts("Zone", players, GroupBy.Zone)),
        ];

        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string pkg = "http://schemas.openxmlformats.org/package/2006";
        const string type = "application/vnd.openxmlformats-officedocument.spreadsheetml";
        var ids = Enumerable.Range(1, sheets.Length).ToList();

        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        Part(zip, "[Content_Types].xml",
            $"<Types xmlns=\"{pkg}/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
            + $"<Override PartName=\"/xl/workbook.xml\" ContentType=\"{type}.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"{type}.styles+xml\"/>"
            + string.Concat(ids.Select(i => $"<Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"{type}.worksheet+xml\"/>")) + "</Types>");
        Part(zip, "_rels/.rels",
            $"<Relationships xmlns=\"{pkg}/relationships\"><Relationship Id=\"rId1\" Type=\"{rel}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        Part(zip, "xl/workbook.xml",
            $"<workbook xmlns=\"{main}\" xmlns:r=\"{rel}\"><sheets>"
            + string.Concat(ids.Select(i => $"<sheet name=\"{sheets[i - 1].Name}\" sheetId=\"{i}\" r:id=\"rId{i}\"/>")) + "</sheets></workbook>");
        Part(zip, "xl/_rels/workbook.xml.rels",
            $"<Relationships xmlns=\"{pkg}/relationships\">"
            + string.Concat(ids.Select(i => $"<Relationship Id=\"rId{i}\" Type=\"{rel}/worksheet\" Target=\"worksheets/sheet{i}.xml\"/>"))
            + $"<Relationship Id=\"rId{sheets.Length + 1}\" Type=\"{rel}/styles\" Target=\"styles.xml\"/></Relationships>");
        Part(zip, "xl/styles.xml",
            $"<styleSheet xmlns=\"{main}\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>"
            + "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>"
            + "<borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf/></cellStyleXfs>"
            + "<cellXfs count=\"2\"><xf xfId=\"0\"/><xf xfId=\"0\" fontId=\"1\" applyFont=\"1\"/></cellXfs></styleSheet>");
        foreach (var i in ids)
            Sheet(zip, $"xl/worksheets/sheet{i}.xml", main, sheets[i - 1].Rows);
    }

    private static IEnumerable<object[]> Rows(IEnumerable<Player> players) =>
        players.Select(p => new object[]
        {
            p.Name, p.HomeWorld, p.Company?.Name ?? "", p.FcTag.Length > 0 ? p.FcTag : p.Company?.Tag ?? "", StatusText(p), p.Zone, p.CurrentWorld, p.Job,
            p.Company?.House?.District ?? "", p.Company?.House?.Ward ?? (object)"", p.Company?.House?.Plot ?? (object)"", p.Company?.House?.Size ?? "",
            p.CheckedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "",
        }).Prepend(Headers);

    private static List<object[]> Counts(string title, IEnumerable<Player> players, GroupBy by) =>
        Grouping.Build(players, by).Select(g => new object[] { g.Name, g.Players.Count }).Prepend([title, "Players"]).ToList();

    private static void Part(ZipArchive zip, string path, string xml)
    {
        using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
        writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + xml);
    }

    private static void Sheet(ZipArchive zip, string path, string ns, List<object[]> rows)
    {
        var columns = rows[0].Length;
        using var stream = zip.CreateEntry(path).Open();
        using var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CheckCharacters = false });
        xml.WriteStartDocument(true);
        xml.WriteStartElement("worksheet", ns);
        xml.WriteRaw("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews><cols>");
        for (var c = 0; c < columns; c++)
        {
            var width = Math.Min(50, rows.Max(r => r[c].ToString()!.Length) + 3);
            xml.WriteRaw($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{width}\" customWidth=\"1\"/>");
        }

        xml.WriteRaw("</cols>");
        xml.WriteStartElement("sheetData", ns);
        for (var r = 0; r < rows.Count; r++)
        {
            xml.WriteStartElement("row", ns);
            xml.WriteAttributeString("r", $"{r + 1}");
            for (var c = 0; c < columns; c++)
            {
                xml.WriteStartElement("c", ns);
                xml.WriteAttributeString("r", $"{(char)('A' + c)}{r + 1}");
                if (r == 0)
                    xml.WriteAttributeString("s", "1");
                if (rows[r][c] is int number)
                {
                    xml.WriteElementString("v", ns, $"{number}");
                }
                else
                {
                    xml.WriteAttributeString("t", "inlineStr");
                    xml.WriteStartElement("is", ns);
                    xml.WriteElementString("t", ns, new string(rows[r][c].ToString()!.Where(XmlConvert.IsXmlChar).ToArray()));
                    xml.WriteEndElement();
                }

                xml.WriteEndElement();
            }

            xml.WriteEndElement();
        }

        xml.WriteEndElement();
        xml.WriteRaw($"<autoFilter ref=\"A1:{(char)('A' + columns - 1)}{rows.Count}\"/>");
        xml.WriteEndElement();
    }
}
