using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MessageAssistant.Core;

// A compact, fixed report. It contains no message body or duplicate database.
// The digest detects accidental corruption; it is not a signed legal ledger.
public sealed record ReconciliationSnapshot(string Id,string AccountScope,DateTimeOffset SavedAt,OverviewFilter Filter,
    long Total,long Included,long Excluded,NumberTotal[] Numbers,NumberTotal[] Tails,string MembershipDigest,string Digest)
{
    [JsonIgnore] public decimal NumberAmount=>Numbers.Sum(x=>x.Amount);
    [JsonIgnore] public decimal TailAmount=>Tails.Sum(x=>x.Amount);
    [JsonIgnore] public decimal Amount=>NumberAmount+TailAmount;
    [JsonIgnore] public string Heading=>$"{TimeZoneInfo.ConvertTime(SavedAt,OverviewTime.Zone):yyyy-MM-dd HH:mm:ss} · {Filter.Label} · {NumberBoardCsv.Money(Amount)}元 · {Total}条";
    public static ReconciliationSnapshot Create(RecordAuditSnapshot source,string accountScope)
    {
        RecordAuditExport.Validate(source);
        if(source.Selection!=AuditSelection.All)throw new InvalidOperationException("对账快照必须包括范围内全部状态的记录。");
        var sum=new NumberBoardAccumulator(source.Filter);foreach(var row in source.Records)sum.Add(row);var board=sum.Finish();
        var value=new ReconciliationSnapshot(Guid.NewGuid().ToString("N"),accountScope,source.GeneratedAt,source.Filter,source.Records.Count,board.IncludedMessages,board.ExcludedMessages,board.Numbers.ToArray(),board.Tails.ToArray(),Membership(source.Records),"");
        return value with{Digest=Hash(value)};
    }
    public static string Membership(IEnumerable<MessageRecord> records)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var row in records.OrderBy(x=>x.Id,StringComparer.Ordinal)){
            var bytes=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{row.Id,row.Revision,row.ExcludedFromReports,row.Current},AssistantJson.Options));
            hash.AppendData(BitConverter.GetBytes(bytes.Length));hash.AppendData(bytes);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    private static string Hash(ReconciliationSnapshot value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{Format=1,value.Id,value.AccountScope,value.SavedAt,value.Filter.Window,value.Filter.Label,value.Filter.Group,value.Filter.IncludeSynthetic,value.Filter.Query,value.Filter.Market,value.Filter.Play,value.Total,value.Included,value.Excluded,Numbers=value.Numbers.Select(x=>new{x.Number,x.Amount}),Tails=value.Tails.Select(x=>new{x.Number,x.Amount}),value.MembershipDigest},AssistantJson.Options))));
    public void Validate(string accountScope)
    {
        if(AccountScope!=accountScope||!Guid.TryParseExact(Id,"N",out _)||Filter is null||Filter.Label is null||Filter.Group is null||Filter.Query is null||Filter.Market is null||Filter.Play is null||Numbers is null||Tails is null||Numbers.Length!=49||Tails.Length!=10||Total<0||Included<0||Excluded<0||Included+Excluded!=Total||!IsHash(MembershipDigest)||!IsHash(Digest))throw new InvalidDataException("对账快照归属或结构无效。");
        try{Filter.Window?.Validate();}catch(ArgumentException ex){throw new InvalidDataException("快照时间范围无效。",ex);}
        if(Numbers.Where((x,i)=>x is null||x.Number!=(i+1).ToString("D2")||!Money(x.Amount)).Any()||Tails.Where((x,i)=>x is null||x.Number!=i.ToString(System.Globalization.CultureInfo.InvariantCulture)||!Money(x.Amount)).Any()||Digest!=Hash(this))throw new InvalidDataException("对账快照完整性校验失败，未使用损坏汇总。");
    }
    private static bool Money(decimal value)=>value>=0&&decimal.Round(value,2)==value;
    private static bool IsHash(string? value)=>value is{Length:64}&&value.All(char.IsAsciiHexDigit);
    public byte[] Workbook()
    {
        Validate(AccountScope);
        object?[][] scope=[["项目","内容"],["类型","本地固定对账快照，仅汇总，不含原始消息明细"],["保存时间",TimeZoneInfo.ConvertTime(SavedAt,OverviewTime.Zone).ToString("yyyy-MM-dd HH:mm:ss zzz")],["统计范围",Filter.Label],["时间",Filter.Window is null?"全部时间":OverviewTime.Describe(Filter.Window)],["会话筛选",Filter.Group],["彩种",Filter.Market],["玩法",Filter.Play],["搜索",Filter.Query],["包含演示数据",Filter.IncludeSynthetic?"是":"否"],["消息数",Total],["计入",Included],["未计入",Excluded],["号码金额",NumberAmount],["尾组金额",TailAmount],["总金额",Amount],["内容指纹",Digest],["成员与修订指纹",MembershipDigest],["说明","后续消息、纠正或范围删除不会重算本快照；完整明细请另导出当前消息统计。清空全部数据会删除快照。"]];
        return SpreadsheetWorkbook.Write(("快照说明",scope),("号码汇总",new[]{new object?[]{"号码","金额（元）"}}.Concat(Numbers.Select(x=>new object?[]{x.Number,x.Amount})).Append(["合计",NumberAmount])),("尾组汇总",new[]{new object?[]{"尾组","金额（元）"}}.Concat(Tails.Select(x=>new object?[]{x.Number+"尾",x.Amount})).Append(["合计",TailAmount])));
    }
}
