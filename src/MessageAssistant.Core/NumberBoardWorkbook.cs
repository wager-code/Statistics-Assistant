using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace MessageAssistant.Core;

// Standard Office Open XML, with text cells for identifiers and untrusted message text.
// No macros, external links, formula cells, or Excel installation are needed.
public static class NumberBoardWorkbook
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private sealed record Sheet(string Name, IEnumerable<object?[]> Rows, double[] Widths);

    public static byte[] Write(NumberBoardSnapshot snapshot)
    {
        if (snapshot.ExportRows.Count != snapshot.Keys.Count)
            throw new InvalidOperationException("消息导出快照不完整，请刷新统计后重试。");
        if (snapshot.ExportRows.Count > 1_048_575)
            throw new InvalidOperationException("当前消息超过单张Excel工作表上限，请缩小日期或群组范围。");
        var sheets = BuildSheets(snapshot);
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Part(zip, "[Content_Types].xml", x =>
            {
                x.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
                Element(x, "Default", ("Extension", "rels"), ("ContentType", "application/vnd.openxmlformats-package.relationships+xml"));
                Element(x, "Default", ("Extension", "xml"), ("ContentType", "application/xml"));
                Element(x, "Override", ("PartName", "/xl/workbook.xml"), ("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"));
                Element(x, "Override", ("PartName", "/xl/styles.xml"), ("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"));
                for (int i = 0; i < sheets.Count; i++)
                    Element(x, "Override", ("PartName", $"/xl/worksheets/sheet{i + 1}.xml"), ("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"));
                x.WriteEndElement();
            });
            Part(zip, "_rels/.rels", x =>
            {
                x.WriteStartElement("Relationships", PackageRel);
                Element(x, "Relationship", ("Id", "rId1"), ("Type", Rel + "/officeDocument"), ("Target", "xl/workbook.xml"));
                x.WriteEndElement();
            });
            Part(zip, "xl/workbook.xml", x =>
            {
                x.WriteStartElement("workbook", Main);
                x.WriteAttributeString("xmlns", "r", null, Rel);
                x.WriteStartElement("sheets");
                for (int i = 0; i < sheets.Count; i++)
                {
                    x.WriteStartElement("sheet"); x.WriteAttributeString("name", sheets[i].Name);
                    x.WriteAttributeString("sheetId", (i + 1).ToString(CultureInfo.InvariantCulture));
                    x.WriteAttributeString("r", "id", Rel, "rId" + (i + 1)); x.WriteEndElement();
                }
                x.WriteEndElement(); x.WriteEndElement();
            });
            Part(zip, "xl/_rels/workbook.xml.rels", x =>
            {
                x.WriteStartElement("Relationships", PackageRel);
                for (int i = 0; i < sheets.Count; i++)
                    Element(x, "Relationship", ("Id", "rId" + (i + 1)), ("Type", Rel + "/worksheet"), ("Target", $"worksheets/sheet{i + 1}.xml"));
                Element(x, "Relationship", ("Id", "rIdStyles"), ("Type", Rel + "/styles"), ("Target", "styles.xml"));
                x.WriteEndElement();
            });
            Part(zip, "xl/styles.xml", WriteStyles);
            for (int i = 0; i < sheets.Count; i++)
            {
                var sheet = sheets[i];
                Part(zip, $"xl/worksheets/sheet{i + 1}.xml", x => WriteSheet(x, sheet));
            }
        }
        return output.ToArray();
    }

    private static List<Sheet> BuildSheets(NumberBoardSnapshot s)
    {
        List<object?[]> notes =
        [
            ["项目", "内容"],
            ["统计范围", s.Filter.Label + " · " + (s.Filter.Window is null ? "全部时间" : OverviewTime.Describe(s.Filter.Window))],
            ["群组", s.Filter.Group.Length == 0 ? "全部群组" : s.Filter.Group],
            ["演示数据", s.Filter.IncludeSynthetic ? "包含" : "排除"],
            ["默认规则", "未写开奖类别默认澳门；普通号码未写特默认平码；平特单独保留。"],
            ["金额口径", "只累计当前有效字段。号码与尾组分别统计；尾组不展开。未归类/无效字段不计入金额。"],
            ["导出范围", "包含所选日期/群组范围内全部分类；不受界面号码表切换影响。"],
            ["原文", "超过32000字符的原文拆成原文1/原文2两列，按顺序拼接恢复。非法XML控制符显示为\\uXXXX。"],
            ["已计入消息", s.IncludedMessages], ["未计入消息", s.ExcludedMessages],
            ["全部号码金额", s.NumberAmount], ["全部尾组金额", s.TailAmount], ["全部金额", s.CombinedAmount]
        ];
        List<object?[]> totals = [["开奖类别", "玩法", "号码金额", "尾组金额", "合计金额", "计入消息数"]];
        foreach (var p in s.Partitions)
            totals.Add([p.Context.MarketLabel, p.Context.PlayLabel, p.NumberAmount, p.TailAmount, p.CombinedAmount, p.IncludedMessages]);
        totals.Add(["全部", "", s.NumberAmount, s.TailAmount, s.CombinedAmount, s.IncludedMessages]);
        var sheets = new List<Sheet> { new("说明", notes, [24, 105]), new("分类汇总", totals, [16, 16, 20, 20, 20, 18]) };
        foreach (var market in Enum.GetValues<BetMarket>())
        {
            List<object?[]> rows = [["号码", "平码金额", "特码金额", "平特号码金额"]];
            decimal Sum(BetPlay play, int number) => s.Partitions.FirstOrDefault(p => p.Context == new BetContext(market, play))?.Numbers[number - 1].Amount ?? 0;
            for (int n = 1; n <= 49; n++) rows.Add([n.ToString("D2"), Sum(BetPlay.Flat, n), Sum(BetPlay.Special, n), Sum(BetPlay.FlatSpecial, n)]);
            rows.Add(["号码合计",
                s.Partitions.Where(p => p.Context.Market == market && p.Context.Play == BetPlay.Flat).Sum(p => p.NumberAmount),
                s.Partitions.Where(p => p.Context.Market == market && p.Context.Play == BetPlay.Special).Sum(p => p.NumberAmount),
                s.Partitions.Where(p => p.Context.Market == market && p.Context.Play == BetPlay.FlatSpecial).Sum(p => p.NumberAmount)]);
            sheets.Add(new(BetContext.MarketName(market), rows, [16, 22, 22, 24]));
        }
        List<object?[]> tails = [["开奖类别", "玩法", "尾组", "累计金额"]];
        foreach (var p in s.Partitions)
            foreach (var item in p.Tails) tails.Add([p.Context.MarketLabel, p.Context.PlayLabel, item.Number + "尾组", item.Amount]);
        tails.Add(["全部", "", "尾组合计", s.TailAmount]);
        sheets.Add(new("尾组汇总", tails, [16, 16, 16, 22]));
        sheets.Add(new("消息明细", MessageRows(s), [36, 26, 26, 18, 16, 16, 14, 18, 65, 45, 80, 50]));
        return sheets;
    }

    private static IEnumerable<object?[]> MessageRows(NumberBoardSnapshot s)
    {
        yield return ["消息ID", "时间", "群组", "来源", "开奖类别", "玩法", "是否计入", "复核状态", "当前号码/尾组与金额", "统计状态", "原文1", "原文2"];
        foreach (var row in s.ExportRows)
        {
            var m = row.Message; var context = BetContext.For(m);
            int cut = Math.Min(m.RawText.Length, 32000);
            if (cut > 0 && cut < m.RawText.Length && char.IsHighSurrogate(m.RawText[cut - 1])) cut--;
            yield return [m.Id, TimeZoneInfo.ConvertTime(m.CreatedAt, OverviewTime.Zone).ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
                m.GroupName, m.OriginLabel, context.MarketLabel, m.Current.IsRecognized && m.Current.Items.Length > 0 ? context.PlayLabel : "待核对", row.Counted ? "是" : "否", m.ReviewLabel,
                string.Join("；", m.Current.Items.Select(i => i.Display)), row.Status, m.RawText[..cut], m.RawText[cut..]];
        }
    }

    private static void Part(ZipArchive zip, string path, Action<XmlWriter> write)
    {
        using var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
        using var x = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = false });
        x.WriteStartDocument(); write(x); x.WriteEndDocument();
    }
    private static void Element(XmlWriter x, string name, params (string Name, string Value)[] attrs)
    {
        x.WriteStartElement(name);
        foreach (var (key, value) in attrs) x.WriteAttributeString(key, value);
        x.WriteEndElement();
    }
    private static void WriteSheet(XmlWriter x, Sheet sheet)
    {
        x.WriteStartElement("worksheet", Main);
        x.WriteStartElement("sheetViews"); x.WriteStartElement("sheetView"); x.WriteAttributeString("workbookViewId", "0");
        Element(x, "pane", ("ySplit", "1"), ("topLeftCell", "A2"), ("activePane", "bottomLeft"), ("state", "frozen"));
        x.WriteEndElement(); x.WriteEndElement();
        x.WriteStartElement("cols");
        for (int i = 0; i < sheet.Widths.Length; i++)
            Element(x, "col", ("min", (i + 1).ToString(CultureInfo.InvariantCulture)), ("max", (i + 1).ToString(CultureInfo.InvariantCulture)),
                ("width", sheet.Widths[i].ToString(CultureInfo.InvariantCulture)), ("customWidth", "1"));
        x.WriteEndElement();
        x.WriteStartElement("sheetData");
        int rowIndex = 0;
        foreach (var row in sheet.Rows)
        {
            rowIndex++; x.WriteStartElement("row"); x.WriteAttributeString("r", rowIndex.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < row.Length; i++)
            {
                object? value = row[i];
                bool numeric = value is decimal or int or long;
                x.WriteStartElement("c"); x.WriteAttributeString("r", Column(i) + rowIndex);
                x.WriteAttributeString("s", rowIndex == 1 ? "1" : value is decimal ? "2" : numeric ? "0" : "3");
                if (numeric) x.WriteElementString("v", Convert.ToString(value, CultureInfo.InvariantCulture));
                else
                {
                    x.WriteAttributeString("t", "inlineStr"); x.WriteStartElement("is"); x.WriteStartElement("t");
                    x.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
                    x.WriteString(XmlText(value?.ToString() ?? "")); x.WriteEndElement(); x.WriteEndElement();
                }
                x.WriteEndElement();
            }
            x.WriteEndElement();
        }
        x.WriteEndElement();
        if (rowIndex > 1) Element(x, "autoFilter", ("ref", "A1:" + Column(sheet.Widths.Length - 1) + rowIndex));
        x.WriteEndElement();
    }
    private static string Column(int n)
    {
        string value = "";
        for (n++; n > 0; n = (n - 1) / 26) value = (char)('A' + (n - 1) % 26) + value;
        return value;
    }
    private static string XmlText(string text)
    {
        var b = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (XmlConvert.IsXmlChar(c)) b.Append(c);
            else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { b.Append(c).Append(text[++i]); }
            else b.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
        }
        if (b.Length > 32767) throw new InvalidOperationException("某个导出字段超过Excel单元格字符上限，请缩小字段或使用JSON导出。");
        return b.ToString();
    }
    private static void WriteStyles(XmlWriter x)
    {
        x.WriteStartElement("styleSheet", Main);
        x.WriteStartElement("fonts"); x.WriteAttributeString("count", "2");
        for (int i = 0; i < 2; i++)
        {
            x.WriteStartElement("font"); Element(x, "sz", ("val", "11")); Element(x, "name", ("val", "Calibri"));
            if (i == 1) { Element(x, "b"); Element(x, "color", ("rgb", "FFFFFFFF")); } x.WriteEndElement();
        }
        x.WriteEndElement();
        x.WriteStartElement("fills"); x.WriteAttributeString("count", "3");
        foreach (string pattern in new[] { "none", "gray125", "solid" })
        {
            x.WriteStartElement("fill"); x.WriteStartElement("patternFill"); x.WriteAttributeString("patternType", pattern);
            if (pattern == "solid") { Element(x, "fgColor", ("rgb", "FF178462")); Element(x, "bgColor", ("indexed", "64")); }
            x.WriteEndElement(); x.WriteEndElement();
        }
        x.WriteEndElement();
        x.WriteStartElement("borders"); x.WriteAttributeString("count", "1"); x.WriteStartElement("border");
        foreach (string side in new[] { "left", "right", "top", "bottom", "diagonal" }) Element(x, side);
        x.WriteEndElement(); x.WriteEndElement();
        x.WriteStartElement("cellStyleXfs"); x.WriteAttributeString("count", "1");
        Element(x, "xf", ("numFmtId", "0"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0")); x.WriteEndElement();
        x.WriteStartElement("cellXfs"); x.WriteAttributeString("count", "4");
        for (int i = 0; i < 4; i++)
        {
            x.WriteStartElement("xf"); x.WriteAttributeString("numFmtId", i == 2 ? "4" : "0");
            x.WriteAttributeString("fontId", i == 1 ? "1" : "0"); x.WriteAttributeString("fillId", i == 1 ? "2" : "0");
            x.WriteAttributeString("borderId", "0"); x.WriteAttributeString("xfId", "0");
            if (i == 2) x.WriteAttributeString("applyNumberFormat", "1");
            if (i == 3) { x.WriteAttributeString("applyAlignment", "1"); Element(x, "alignment", ("vertical", "top"), ("wrapText", "1")); }
            x.WriteEndElement();
        }
        x.WriteEndElement();
        x.WriteStartElement("cellStyles"); x.WriteAttributeString("count", "1");
        Element(x, "cellStyle", ("name", "Normal"), ("xfId", "0"), ("builtinId", "0"));
        x.WriteEndElement(); x.WriteEndElement();
    }
}
