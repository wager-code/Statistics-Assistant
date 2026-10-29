using MessageAssistant.Core;

namespace MessageAssistant.Storage;

public sealed partial class MessageService(MessageStore store)
{
    private readonly RuleEngine _engine = new();
    public Recognition Preview(string raw, string group, MessageOrigin origin = MessageOrigin.ManualInput,string? memoryScope=null)
        => _engine.Recognize(raw, NormalizeGroup(group), origin, store.Rules(), store.Memories(),memoryScope);
    public IReadOnlyList<BatchPreview> PreviewLines(string raw, string group, MessageOrigin origin)
        => SplitLines(raw).Select(line => new BatchPreview(line.Number, line.Text, Preview(line.Text, group, origin))).ToArray();
    public IReadOnlyList<SubmitResult> SubmitLines(string raw, string group, MessageOrigin origin)
    {
        var lines = SplitLines(raw);
        return store.AddBatch(lines.Select(line => Prepare(line.Text, group, origin)).ToArray());
    }
    private static IReadOnlyList<(int Number, string Text)> SplitLines(string raw)
    {
        if (raw.Length > NumberAmountParser.MaxInputLength) throw new ArgumentException("批量文本最多 32768 字符。");
        var result = raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            .Select((text, index) => (Number: index + 1, Text: text)).Where(l => !string.IsNullOrWhiteSpace(l.Text)).ToArray();
        if (result.Length is 0 or > 200) throw new ArgumentException("按行批量测试需 1–200 个非空行；原本含换行的消息请使用单条模式。");
        return result;
    }
    private static string NormalizeGroup(string group) => string.IsNullOrWhiteSpace(group) ? "未指定群组" : group.Trim();
    public SubmitResult Submit(string raw, string group, MessageOrigin origin)
        => store.Add(Prepare(raw, group, origin));
    public NativeSubmitResult SubmitNative(NativeMessageInput input,NativeCaptureScope scope)
    {
        NativeMessageChecks.Validate(input,scope);
        var target=store.MonitorTargets().SingleOrDefault(x=>x.Kind==ConversationKind.Group&&x.TargetId==input.RoomId);
        if(target is null||!target.IsEnabled||target.Source=="Synthetic")return new(NativeSubmitDecision.NotAuthorized);
        string group=!string.IsNullOrWhiteSpace(target.LocalAlias)?target.LocalAlias:!string.IsNullOrWhiteSpace(target.DisplayName)?target.DisplayName:target.TargetId;
        string view=SourceTextView.ForWeChat(input.RawText).Text;
        var decision=string.IsNullOrWhiteSpace(view)?Recognition.Unknown("空白文字已保留，等待人工判断。"):_engine.Recognize(view,group,MessageOrigin.WeChatGroup,store.Rules(),store.Memories(),input.RoomId);
        var sentAt=DateTimeOffset.FromUnixTimeSeconds(input.SentUnix);
        var record=new MessageRecord(Guid.NewGuid().ToString("N"),NativeMessageChecks.Fingerprint(input.RoomId,input.ServerId),group,input.RawText,MessageOrigin.WeChatGroup,sentAt,decision,decision){NativeIdentity=new(input.RoomId,input.ServerId.ToString(System.Globalization.CultureInfo.InvariantCulture),sentAt,input.ObservedAt,input.Session,input.Epoch)};
        return store.CommitNative(record,target);
    }
    private MessageRecord Prepare(string raw, string group, MessageOrigin origin)
    {
        if (origin is not (MessageOrigin.ManualInput or MessageOrigin.Synthetic)) throw new InvalidOperationException("此测试版仅接受手动输入或明确标记的演示文本，未启用通知接入。");
        group = NormalizeGroup(group);
        if (group.Length > 100) throw new ArgumentException("群组名称不超过 100 字。");
        var decision = Preview(raw, group, origin);
        return new(Guid.NewGuid().ToString("N"), TextIdentity.Fingerprint(group, raw, origin), group, raw,
            origin, DateTimeOffset.Now, decision, decision);
    }
    public MessageRecord Review(string id, ReviewStatus status, string? category, string? numbers, string? amount, string? note, bool remember, TargetKind kind = TargetKind.Number,
        BetMarket? market = null, BetPlay? play = null)
    {
        var before = store.Find(id) ?? throw new InvalidOperationException("记录不存在，请刷新。");
        Recognition current;
        if (status == ReviewStatus.Confirmed)
        {
            if (!before.IsRecognized) throw new InvalidOperationException("未归类消息请先指定类别或填写纠正字段。");
            if (!NumberAmountParser.HasValidTargets(before.Current)) throw new InvalidOperationException("当前字段含超范围号码或无效金额，请先纠正。");
            current = before.Current;
        }
        else if (status == ReviewStatus.Returned) current = Recognition.Unknown("人工判断：当前结果不够明确，退回未归类。原文已保留。");
        else if (status == ReviewStatus.Corrected)
        {
            var context = BetContext.For(before);
            if ((market.HasValue && !Enum.IsDefined(market.Value)) || (play.HasValue && !Enum.IsDefined(play.Value)))
                throw new ArgumentException("请选择有效的开奖类别和玩法。");
            if (string.IsNullOrWhiteSpace(category) || category.Trim().Length > 80) throw new ArgumentException("请填写 1–80 字的分类名称。");
            if (!string.IsNullOrWhiteSpace(numbers) || !string.IsNullOrWhiteSpace(amount))
                current = NumberAmountParser.ParseCorrection(numbers ?? "", amount ?? "", kind, before.Current.SourceLabel,
                    market ?? context.Market, play ?? context.Play) with { Category = category.Trim() };
            else current = new(category.Trim(), RecognitionMethod.Manual, "人工指定类别；未提取号码或金额。", [], [], [],
                Market: market ?? context.Market, Play: play ?? context.Play);
        }
        else throw new ArgumentException("不支持的复核操作。");
        if (note?.Length > 1000) throw new ArgumentException("复核备注不超过 1000 字。");
        var after = before with { Current = current, ReviewStatus = status, ReviewNote = note, ReviewedAt = DateTimeOffset.Now };
        return store.CommitReview(before, after, status.ToString(), remember);
    }
    public MessageRecord UndoReview(string id)
    {
        var before = store.Find(id) ?? throw new InvalidOperationException("记录不存在。");
        if (before.ReviewStatus == ReviewStatus.Unreviewed) throw new InvalidOperationException("该记录尚未人工复核。");
        // Recompute without this record's own remembered correction, so undo cannot resurrect it.
        var automatic = _engine.Recognize(before.RecognitionText, before.GroupName, before.Origin, store.Rules(), store.Memories().Where(m => m.SourceMessageId != id),before.NativeIdentity?.RoomId);
        var after = before with { Automatic = automatic, Current = automatic, ReviewStatus = ReviewStatus.Unreviewed, ReviewNote = null, ReviewedAt = null };
        return store.CommitReview(before, after, "UndoReview", false, true);
    }
    public MessageRecord Reclassify(string id)
    {
        var before = store.Find(id) ?? throw new InvalidOperationException("记录不存在。");
        if (before.ReviewStatus != ReviewStatus.Unreviewed) throw new InvalidOperationException("已人工复核的记录不会自动覆盖，请先撤销复核。");
        var automatic = Preview(before.RecognitionText, before.GroupName, before.Origin,before.NativeIdentity?.RoomId);
        var after = before with { Automatic = automatic, Current = automatic };
        return store.CommitReview(before, after, "Reclassify", false);
    }
}
