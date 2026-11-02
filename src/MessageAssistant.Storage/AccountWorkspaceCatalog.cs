using MessageAssistant.Core;

namespace MessageAssistant.Storage;

// Non-destructive expansion: one SQLite file per verified account, in the
// existing data directory. Legacy data remains unassigned and is never guessed.
public sealed class AccountWorkspaceCatalog(string directory)
{
    private readonly string root=Path.GetFullPath(directory);
    public string LegacyDatabasePath=>Path.Combine(root,"messages.db");
    public string DatabasePath(AccountKey account)
    {
        ArgumentNullException.ThrowIfNull(account);
        var key=AccountKey.Parse(account.Value);
        return Path.Combine(root,"account-"+key.Value+".db");
    }
    public MessageStore Open(AccountKey account)=>new(DatabasePath(account),account);
}
