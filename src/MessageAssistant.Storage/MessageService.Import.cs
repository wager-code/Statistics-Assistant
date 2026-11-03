using System.Security.Cryptography;
using System.Text;
using MessageAssistant.Core;

namespace MessageAssistant.Storage;
public sealed partial class MessageService
{
    public Recognition[] PreviewImports(IReadOnlyList<ImportedMessage> rows,bool pastedRules=false)
    {
        if (rows.Count is 0 or > TextImport.MaxMessages) throw new ArgumentException("每次导入需要1–10000条消息。");
        var rules = store.Rules(); var memories = store.Memories();var configuration=store.ParsingConfiguration();
        return rows.Select(row => { TextImport.Validate(row); return pastedRules?PastedBetParser.Parse(row.Text,configuration):_engine.Recognize(row.Text, row.Group.Trim(), MessageOrigin.ImportedText, rules, memories,configuration:configuration); }).ToArray();
    }
    public IReadOnlyList<SubmitResult> Import(IReadOnlyList<ImportedMessage> rows,bool pastedRules=false)
    {
        if (rows.Count is 0 or > TextImport.MaxMessages) throw new ArgumentException("每次导入需要1–10000条消息。");
        var now = DateTimeOffset.Now;
        var decisions = PreviewImports(rows,pastedRules);
        var prepared = rows.Select((row, index) =>
        {
            TextImport.Validate(row);
            var decision = decisions[index];
            var identity = TextIdentity.Fingerprint(row.Group, row.Text, MessageOrigin.ImportedText) + "\0" + (row.UseTimeIdentity ? row.At?.ToUniversalTime().ToString("O") : null);
            return new MessageRecord(Guid.NewGuid().ToString("N"), Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))), row.Group.Trim(), row.Text,
                MessageOrigin.ImportedText, row.At ?? now, decision, decision) { ImportHadTimestamp = row.UseTimeIdentity && row.At is not null };
        }).ToArray();
        return store.AddBatch(prepared);
    }
}
