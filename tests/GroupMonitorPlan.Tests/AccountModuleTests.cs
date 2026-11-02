using MessageAssistant.Core;
using MessageAssistant.Receiving;
using MessageAssistant.Storage;

internal static class AccountModuleTests
{
    public static int Run()
    {
        int checks=0;void Check(bool condition){if(!condition)throw new InvalidOperationException("Synthetic account isolation check failed");checks++;}
        var a=AccountKey.FromStableIdentity("wxid_synthetic_a");var b=AccountKey.FromStableIdentity("wxid_synthetic_b");
        Check(a==AccountKey.FromStableIdentity("wxid_synthetic_a")&&a!=b);
        Check(a==AccountKey.Parse(a.Value.ToLowerInvariant())&&!a.ToString().Contains("wxid"));
        bool refused=false;try{AccountKey.Parse("../../messages");}catch(ArgumentException){refused=true;}Check(refused);
        var binding=new AccountBinding();var process=new WeChatProcess(42,100);
        Check(binding.Observe(process,null)==null);var first=binding.Observe(process,a)!;
        Check(ReferenceEquals(first,binding.Observe(process,a))&&binding.IsCurrent(first));
        var second=binding.Observe(process,b)!;Check(!binding.IsCurrent(first)&&binding.IsCurrent(second)&&second.Generation>first.Generation);
        binding.Observe(process,null);Check(!binding.IsCurrent(second)&&binding.Current==null);
        var back=binding.Observe(process,a)!;Check(!binding.IsCurrent(first)&&back.Generation>second.Generation);
        var restarted=binding.Observe(new(42,200),a)!;Check(!binding.IsCurrent(back)&&restarted.Generation>back.Generation);
        string root=Path.Combine(Path.GetTempPath(),"AccountModuleTests-"+Guid.NewGuid().ToString("N"));
        try{
            var catalog=new AccountWorkspaceCatalog(root);var legacy=new MessageStore(catalog.LegacyDatabasePath);
            new MessageService(legacy).Submit("legacy synthetic text","Legacy",MessageOrigin.ManualInput);
            var before=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(catalog.LegacyDatabasePath));
            var storeA=catalog.Open(a);var storeB=catalog.Open(b);
            Check(storeA.DatabasePath!=storeB.DatabasePath&&Path.GetDirectoryName(storeA.DatabasePath)==root&&storeA.Stats().Total==0&&storeB.Stats().Total==0);
            var group=new MonitorTarget(ConversationKind.Group,"shared@chatroom","Shared",MonitorPreference.Enabled);
            storeA.SaveMonitor(group,null);storeB.SaveMonitor(group with{Preference=MonitorPreference.Closed},null);
            Check(storeA.MonitorTargets().Single().IsEnabled&&!storeB.MonitorTargets().Single().IsEnabled);
            new MessageService(storeA).Submit("A synthetic text","Shared",MessageOrigin.ManualInput);
            new MessageService(storeB).Submit("B synthetic text","Shared",MessageOrigin.ManualInput);
            Check(catalog.Open(a).Stats().Total==1&&catalog.Open(b).Stats().Total==1);
            Check(storeA.BoundAccount==a&&storeB.BoundAccount==b);
            bool wrongOwner=false;try{new MessageStore(storeA.DatabasePath,b);}catch(InvalidOperationException){wrongOwner=true;}Check(wrongOwner);
            using(var tamper=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+storeA.DatabasePath+";Pooling=False")){tamper.Open();using var edit=tamper.CreateCommand();edit.CommandText="UPDATE Settings SET Value=$owner WHERE Key='accountWorkspace';";edit.Parameters.AddWithValue("$owner",b.Value);edit.ExecuteNonQuery();bool denied=false;try{storeA.Stats();}catch(InvalidOperationException){denied=true;}Check(denied);edit.Parameters[0].Value=a.Value;edit.ExecuteNonQuery();}
            string backupA=Path.Combine(root,"backup-a.db");storeA.SaveAutoReceiveConfiguredGroups(false);storeA.Backup(backupA);storeB.SaveAutoReceiveConfiguredGroups(false);
            bool crossRestore=false;try{storeB.RestoreBackup(backupA);}catch(InvalidDataException){crossRestore=true;}Check(crossRestore&&storeB.Stats().Total==1);
            var unassigned=new MessageStore(Path.Combine(root,"unassigned.db"));unassigned.SaveAutoReceiveConfiguredGroups(false);
            crossRestore=false;try{unassigned.RestoreBackup(backupA);}catch(InvalidDataException){crossRestore=true;}Check(crossRestore&&unassigned.Stats().Total==0);
            string backupLegacy=Path.Combine(root,"backup-legacy.db");unassigned.Backup(backupLegacy);
            crossRestore=false;try{storeA.RestoreBackup(backupLegacy);}catch(InvalidDataException){crossRestore=true;}Check(crossRestore&&storeA.Stats().Total==1);
            bool crossBackup=false;try{storeA.Backup(storeB.DatabasePath);}catch(InvalidOperationException){crossBackup=true;}Check(crossBackup&&storeB.Stats().Total==1);
            storeA.ClearMessages();Check(storeA.Stats().Total==0&&storeB.Stats().Total==1&&legacy.Stats().Total==1);
            storeA.RestoreBackup(backupA);Check(storeA.Stats().Total==1&&storeA.BoundAccount==a);
            using(var inspect=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+storeA.DatabasePath+";Mode=ReadOnly;Pooling=False")){inspect.Open();using var version=inspect.CreateCommand();version.CommandText="PRAGMA user_version;";Check(Convert.ToInt32(version.ExecuteScalar())==4);}
            string foreign=Path.Combine(root,"foreign.db");using(var unrelated=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+foreign+";Pooling=False")){unrelated.Open();using var setup=unrelated.CreateCommand();setup.CommandText="CREATE TABLE Other(X);";setup.ExecuteNonQuery();}
            var foreignHash=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(foreign));bool foreignRejected=false;try{legacy.Backup(foreign);}catch(InvalidDataException){foreignRejected=true;}Check(foreignRejected&&foreignHash.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(foreign))));
            Check(before.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(catalog.LegacyDatabasePath))));
        }finally{
            string resolved=Path.GetFullPath(root),temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            if(!resolved.StartsWith(temp,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(resolved).StartsWith("AccountModuleTests-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe fixture cleanup");
            if(Directory.Exists(resolved))Directory.Delete(resolved,true);
        }
        return checks;
    }
}
