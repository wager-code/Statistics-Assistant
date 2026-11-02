namespace MessageAssistant.Core;

// Ephemeral trial results. They are never committed as message/review payloads.
public sealed record ParserComparisonRow(MessageRecord Stored, Recognition SavedRules, Recognition DraftRules,
    bool RuleChanged, bool StoredChanged, bool Protected)
{
    public string Heading => Stored.CompactContext+" · "+(Protected?"保留人工结果":RuleChanged?"规则有变化":"与历史结果不同");
    public string Preview => Stored.CompactPreview;
}

public sealed record ParserComparisonReport(DateTimeOffset CapturedAt, long Available, int Limit,
    IReadOnlyList<ParserComparisonRow> Rows, NumberBoardSnapshot Current, NumberBoardSnapshot Trial)
{
    public bool Truncated => Available>Rows.Count;
    public int Changed => Rows.Count(x=>x.RuleChanged);
    public int StoredDifferences => Rows.Count(x=>x.StoredChanged);
    public int Protected => Rows.Count(x=>x.Protected);
}

public static class ParserComparison
{
    public const int MaxRecords=1000;

    public static ParserComparisonReport Compare(IReadOnlyList<MessageRecord> records, long available,
        ParserConfiguration saved, ParserConfiguration draft, IReadOnlyList<KeywordRule> rules,
        IReadOnlyList<HumanMemory> memories, DateTimeOffset capturedAt, CancellationToken cancellationToken=default)
    {
        saved.Validate();draft.Validate();
        if(records.Count>MaxRecords||available<records.Count)throw new ArgumentException("规则对比最多读取最近1000条记录。");
        var engine=new RuleEngine();var rows=new List<ParserComparisonRow>();
        var filter=new OverviewFilter(null,"规则试算样本",IncludeSynthetic:true);
        var current=new NumberBoardAccumulator(filter);var trial=new NumberBoardAccumulator(filter);
        foreach(var record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Recognition Recognize(ParserConfiguration config)=>string.IsNullOrWhiteSpace(record.RecognitionText)
                ?Recognition.Unknown("空白文字保留待处理。")
                :engine.Recognize(record.RecognitionText,record.GroupName,record.Origin,rules,memories,record.NativeIdentity?.RoomId,config);
            var oldResult=Recognize(saved);var proposed=Recognize(draft);
            bool preserve=record.ReviewStatus!=ReviewStatus.Unreviewed||record.ExcludedFromReports;
            rows.Add(new(record,oldResult,proposed,!SameOutcome(oldResult,proposed),!SameOutcome(record.Current,proposed),preserve));
            current.Add(record);trial.Add(preserve?record:record with{Current=proposed});
        }
        return new(capturedAt,available,MaxRecords,rows.AsReadOnly(),current.Finish(),trial.Finish());
    }

    // Compare structured meaning, not prose evidence or incidental array order.
    // Keep repeated items separate: duplicate admission is controlled by NumberBoardPolicy.
    public static bool SameOutcome(Recognition left,Recognition right)=>
        left.IsRecognized==right.IsRecognized&&left.Category==right.Category&&
        MessageClassification.Market(left)==MessageClassification.Market(right)&&
        MessageClassification.Play(left)==MessageClassification.Play(right)&&left.ZodiacTableVersion==right.ZodiacTableVersion&&
        left.Items.OrderBy(x=>x.Kind).ThenBy(x=>x.Number,StringComparer.Ordinal).ThenBy(x=>x.Amount)
            .SequenceEqual(right.Items.OrderBy(x=>x.Kind).ThenBy(x=>x.Number,StringComparer.Ordinal).ThenBy(x=>x.Amount));

    public static string Describe(Recognition result)=>!result.IsRecognized?"待处理":
        MessageClassification.Market(result)+" · "+MessageClassification.Play(result)+"\n"+
        (result.Items.Length==0?result.Summary:string.Join("；",result.Items.Select(x=>x.Display)));
}
