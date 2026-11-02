// One owned test workspace instead of retaining a new database tree per run.
internal sealed class TestScratch:IDisposable
{
    private const string Owner="MessageAssistant.Tests synthetic fixture";
    private readonly FileStream lease;
    public string DirectoryPath {get;}
    private TestScratch(string parent,FileStream lease){this.lease=lease;DirectoryPath=Path.Combine(parent,"current");}
    public static TestScratch Open()
    {
        string parent=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"test-data"));
        if(Directory.Exists(parent)&&(File.GetAttributes(parent)&FileAttributes.ReparsePoint)!=0)throw new InvalidOperationException("Test workspace cannot be a link.");
        Directory.CreateDirectory(parent);var locked=File.Open(Path.Combine(parent,".fixture.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);var scope=new TestScratch(parent,locked);
        try{
            if(Directory.Exists(scope.DirectoryPath))scope.Remove();
            Directory.CreateDirectory(scope.DirectoryPath);File.WriteAllText(Path.Combine(scope.DirectoryPath,".fixture-owner"),Owner);return scope;
        }catch{locked.Dispose();throw;}
    }
    private void Remove()
    {
        string expected=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"test-data","current")),actual=Path.GetFullPath(DirectoryPath);
        if(!string.Equals(expected,actual,StringComparison.OrdinalIgnoreCase)||!File.Exists(Path.Combine(actual,".fixture-owner"))||File.ReadAllText(Path.Combine(actual,".fixture-owner"))!=Owner)throw new InvalidOperationException("Unowned test data is preserved.");
        var entries=new[]{actual}.Concat(Directory.EnumerateFileSystemEntries(actual,"*",SearchOption.AllDirectories));
        if(entries.Any(p=>(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0))throw new InvalidOperationException("Test cleanup refuses links.");
        Directory.Delete(actual,true);
    }
    public void Dispose(){try{if(Directory.Exists(DirectoryPath))Remove();}finally{lease.Dispose();}}
}
