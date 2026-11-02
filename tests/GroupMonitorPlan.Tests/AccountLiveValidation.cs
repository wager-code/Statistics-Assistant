using System.Text.Json;
using MessageAssistant.Receiving;

internal static class AccountLiveValidation
{
    public static async Task RunAsync(string hostDirectory)
    {
        // Exercise the exact fingerprint-checked child-process path used by the
        // production provider. Identity strings stay in its private pipe/memory.
        hostDirectory=Path.GetFullPath(hostDirectory);
        var validation=new AccountValidation();var clients=new WeChatProcessLocator();
        string result=Path.GetFullPath("local-only/account-validation.json");Directory.CreateDirectory(Path.GetDirectoryName(result)!);
        string? phase=null;int errors=0,samples=0;
        string? lastErrorKind=null;bool clientAvailable=false;
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(30));
        var overallDeadline=DateTimeOffset.UtcNow+TimeSpan.FromMinutes(90);
        try{
            while(!deadline.IsCancellationRequested&&!validation.Complete&&!validation.CookieConflictObserved){
                try{
                    var client=await clients.FindAsync(deadline.Token);clientAvailable=client!=null;
                    if(client!=null){var sample=await AccountProbeRunner.ReadAsync(hostDirectory,client,deadline.Token);samples++;validation.Observe(sample,client);lastErrorKind=null;}
                    else validation.BreakContinuity();
                }catch(Exception ex)when(ex is InvalidOperationException or InvalidDataException or System.ComponentModel.Win32Exception or ArgumentException or IOException){errors++;lastErrorKind=ex.GetType().Name;validation.BreakContinuity();}
                catch(OperationCanceledException)when(!deadline.IsCancellationRequested){errors++;lastErrorKind="ProbeTimeout";validation.BreakContinuity();}
                Save();
                if(phase!=validation.Phase){phase=validation.Phase;var remaining=overallDeadline-DateTimeOffset.UtcNow;if(remaining<=TimeSpan.Zero)deadline.Cancel();else deadline.CancelAfter(remaining<TimeSpan.FromMinutes(30)?remaining:TimeSpan.FromMinutes(30));Console.WriteLine(JsonSerializer.Serialize(new{Phase=phase,Samples=samples,Errors=errors,RawIdentityPrinted=false,DatabaseContentsRead=false}));}
                if(!validation.Complete)await Task.Delay(1200,deadline.Token);
            }
        }catch(OperationCanceledException)when(deadline.IsCancellationRequested){}
        finally{Save();}
        Console.WriteLine(JsonSerializer.Serialize(new{Finished=true,validation.Complete,validation.Phase,Samples=samples,Errors=errors,RawIdentityPrinted=false,DatabaseContentsRead=false}));
        if(!validation.Complete)Environment.ExitCode=2;
        void Save()=>File.WriteAllText(result,JsonSerializer.Serialize(new{At=DateTimeOffset.UtcNow,ObserverProcessId=Environment.ProcessId,ClientVersion=ClientProfile.Version,ClientFingerprint=ClientProfile.DllSha256,validation.InitialObserved,validation.LogoutObserved,validation.SameAccountReturned,validation.OtherAccountObserved,validation.OriginalAccountReturned,validation.CookieConflictObserved,validation.Complete,validation.Phase,Samples=samples,Errors=errors,ClientAvailable=clientAvailable,LastErrorKind=lastErrorKind,PhaseTimeoutMinutes=30,MaximumDurationMinutes=90,UsesVerifiedChildProcess=true,ProductionGateChanged=false,RawIdentitiesSaved=false,DatabaseContentsRead=false,HooksInstalled=false}));
    }
}
