using System.Text;
using MessageAssistant.Core;

namespace MessageAssistant.Receiving;

public enum ReceiptOrigin { SyntheticNativeLab, NativeResearch }
public enum ReceiptDecision { Accepted, DuplicateDelivery, NotAuthorized, WrongRoom, Invalid, IdentityConflict, CapacityReached }
public sealed record ReceiveLease(Guid SessionId, long Epoch, string RoomId, string GroupName, ReceiptOrigin Origin);
public sealed record ReceivedObservation(Guid SessionId, ulong Sequence, string RoomId, string RawText,
    string RecognitionText, string? ReportedSender, DateTimeOffset ObservedAt, ReceiptOrigin Origin, Recognition Result)
{
    public Recognition Automatic { get; init; }=Result;
    public ReviewStatus ReviewStatus { get; init; }=ReviewStatus.Unreviewed;
    public string ReceiptId => $"{SessionId:N}:{Sequence}";
    public DateTimeOffset? SentAt => null;
    public string? WeChatMessageId => null;
    public bool AutomaticAccountingEligible => false;
    public string Heading => $"{(Result.IsRecognized ? "已识别 · " + Result.Summary : "未归类")} · {(ReviewStatus==ReviewStatus.Unreviewed ? "待人工抽查" : "已人工复核")}";
    public string Metadata => $"{ObservedAt.ToOffset(TimeSpan.FromHours(8)):MM-dd HH:mm:ss} · {(Origin == ReceiptOrigin.SyntheticNativeLab ? "原生合成实验" : "微信接收研究")} · 观察序号 {Sequence} · 未计入金额总览";
    public string Fields => Result.Items.Length == 0 ? Result.Evidence : string.Join("；", Result.Items.Select(x=>x.Display));
}
public sealed record ReceiptResult(ReceiptDecision Decision, ReceivedObservation? Observation = null);

public sealed class ReceiveSession
{
    public const int Capacity=2000;
    private readonly object gate=new();
    private readonly Dictionary<ulong,ReceivedObservation> observations=[];
    private ReceiveLease? lease;
    private long epoch;
    private bool paused;
    private ulong lastSequence,missing;
    public ulong MissingObservations { get { lock(gate) return missing; } }
    public ReceiveLease Authorize(string roomId,string groupName,bool explicitConsent,ReceiptOrigin origin)
    {
        if (!explicitConsent) throw new InvalidOperationException("请明确授权读取选定群。");
        if (roomId.Length>255 || roomId.Length<=9 || !roomId.EndsWith("@chatroom",StringComparison.Ordinal) ||
            roomId[..^9].Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_'&&c!='-')) throw new ArgumentException("需要精确群ID；群名称不能代替群ID。");
        if (string.IsNullOrWhiteSpace(groupName)||groupName.Length>100) throw new ArgumentException("请填写1–100字群名称。");
        lock(gate) { observations.Clear(); lastSequence=missing=0; paused=false;
            return lease=new(Guid.NewGuid(),++epoch,roomId,groupName.Trim(),origin); }
    }
    public void Pause() { lock(gate) paused=true; }
    // Pausing invalidates the current lease. Resumption receives a new epoch; old asynchronous reads stay invalid.
    public ReceiveLease Resume(ReceiveLease previous)
    {
        lock(gate) {
            if (lease is null || lease != previous) throw new InvalidOperationException("授权已撤销或目标已变更。");
            paused=false; return lease=previous with { Epoch=++epoch };
        }
    }
    public void Revoke() { lock(gate) { lease=null; paused=false; ++epoch; observations.Clear(); lastSequence=missing=0; } }
    public bool IsCurrent(ReceiveLease current) { lock(gate) return lease==current&&!paused; }
    public ReceiptResult Accept(ReceiveLease current,ulong sequence,string room,ReadOnlySpan<byte> rawBytes,DateTimeOffset observedAt)
    {
        lock(gate) {
            if (lease!=current||paused) return new(ReceiptDecision.NotAuthorized);
            if (!string.Equals(room,current.RoomId,StringComparison.Ordinal)) return new(ReceiptDecision.WrongRoom);
            if (sequence==0 || rawBytes.IsEmpty || rawBytes.Length>4095) return new(ReceiptDecision.Invalid);
            string raw;
            try { raw=new UTF8Encoding(false,true).GetString(rawBytes); } catch(DecoderFallbackException) { return new(ReceiptDecision.Invalid); }
            if (string.IsNullOrWhiteSpace(raw)||raw.IndexOf('\0')>=0) return new(ReceiptDecision.Invalid);
            if (observations.TryGetValue(sequence,out var existing)) {
                if (existing.RawText==raw) return new(ReceiptDecision.DuplicateDelivery,existing);
                paused=true; return new(ReceiptDecision.IdentityConflict);
            }
            if (observations.Count>=Capacity) { paused=true; return new(ReceiptDecision.CapacityReached); }
            if (sequence<=lastSequence) return new(ReceiptDecision.Invalid); // Never silently reorder stale ring slots.
            missing+=sequence-lastSequence-1; lastSequence=sequence;
            var view=TextView(raw);
            var observation=new ReceivedObservation(current.SessionId,sequence,room,raw,view.Text,view.Sender,observedAt,current.Origin,NumberAmountParser.Parse(view.Text));
            observations.Add(sequence,observation);
            return new(ReceiptDecision.Accepted,observation);
        }
    }
    public ReceivedObservation[] Snapshot() { lock(gate) return observations.Values.OrderByDescending(x=>x.Sequence).ToArray(); }
    public ReceivedObservation Review(ReceiveLease current,ulong sequence,ReviewStatus status,string category,string numbers,string amount)
    {
        lock(gate) {
            if(lease!=current||paused||!observations.TryGetValue(sequence,out var before)) throw new InvalidOperationException("当前观察已清空、暂停或授权已变更。");
            Recognition result;
            if(status==ReviewStatus.Returned) result=Recognition.Unknown("人工退回未归类；原文保留。");
            else if(status==ReviewStatus.Confirmed) {
                if(!before.Result.IsRecognized) throw new InvalidOperationException("未归类内容需要先纠正类别或字段。");
                result=before.Result;
            }
            else if(status==ReviewStatus.Corrected) {
                if(string.IsNullOrWhiteSpace(category)||category.Length>80) throw new ArgumentException("分类名称需1–80字。");
                result=string.IsNullOrWhiteSpace(numbers)&&string.IsNullOrWhiteSpace(amount) ?
                    new(category.Trim(),RecognitionMethod.Manual,"人工指定类别，未提取金额。",[],[],[]) : NumberAmountParser.ParseCorrection(numbers,amount) with { Category=category.Trim() };
            }
            else throw new ArgumentException("不支持的复核操作。");
            return observations[sequence]=before with { Result=result,ReviewStatus=status };
        }
    }
    public static (string Text,string? Sender) TextView(string raw)
    {
        int newline=raw.IndexOf('\n');
        if (newline is >1 and <=258) {
            string prefix=raw[..newline].TrimEnd('\r');
            if (prefix.EndsWith(':') && prefix.Length>1) {
                string sender=prefix[..^1];
                if (sender.Length<=256 && sender.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_'||c=='-'))
                    return (raw[(newline+1)..],sender);
            }
        }
        return (raw,null);
    }
}
