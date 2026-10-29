using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MessageAssistant.Setup;
int checks=0;void Check(bool ok,string name){if(!ok)throw new Exception("FAIL "+name);checks++;}
void Reject(Action action,string name){try{action();}catch(Exception ex)when(ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException){checks++;return;}throw new Exception("FAIL "+name);}
MemoryStream Payload(string extra="folder/file.txt",bool mismatch=false,bool duplicate=false)
{
    var files=new Dictionary<string,string>{{"MessageAssistant.exe","FAKE APP; NOT EXECUTED"},{"MessageAssistant.Uninstall.exe","FAKE UNINSTALL; NOT EXECUTED"},{extra,"fixture"}};
    var hashes=files.ToDictionary(x=>x.Key,x=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(x.Value))));if(mismatch)hashes[extra]=new string('0',64);
    var stream=new MemoryStream();using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
    {
        using(var writer=new StreamWriter(zip.CreateEntry("release-manifest.json").Open()))writer.Write(JsonSerializer.Serialize(new ReleaseManifest(SetupEngine.Product,"0.9.0",hashes)));
        foreach(var file in files){using var writer=new StreamWriter(zip.CreateEntry(file.Key).Open());writer.Write(file.Value);}
        if(duplicate){using var writer=new StreamWriter(zip.CreateEntry(extra).Open());writer.Write("fixture");}
    }
    stream.Position=0;return stream;
}
string root=Path.Combine(Path.GetTempPath(),"SetupAcceptance-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
try
{
    string product=Path.Combine(root,"program");string data=Path.Combine(root,"data.db");File.WriteAllText(data,"SYNTHETIC USER DATA SENTINEL");
    using(var payload=Payload()){var record=SetupEngine.Install(payload,product);Check(File.ReadAllText(SetupEngine.Contained(product,record.Directory+"/folder/file.txt"))=="fixture","install nested file");Check(File.Exists(Path.Combine(product,"active-install.json")),"active version recorded");}
    using(var payload=Payload())SetupEngine.Install(payload,product);Check(Directory.GetDirectories(Path.Combine(product,"versions")).Length==2,"upgrade preserves previous version");
    foreach(string path in new[]{"../escape","/rooted","C:/absolute","folder\\file","folder/../../escape","folder/file:stream","NUL.txt","folder/.. /x","folder/trailing.","folder//file"})Reject(()=>SetupEngine.Contained(product,path),"invalid path blocked");
    using(var payload=Payload("../outside"))Reject(()=>SetupEngine.Install(payload,product),"zip traversal rejected");Check(!File.Exists(Path.Combine(root,"outside")),"outside root untouched");
    using(var payload=Payload(mismatch:true))Reject(()=>SetupEngine.Install(payload,product),"hash mismatch rejected");
    using(var payload=Payload(duplicate:true))Reject(()=>SetupEngine.Install(payload,product),"duplicate zip rejected");
    using(var payload=Payload("data/messages.db"))Reject(()=>SetupEngine.Install(payload,product),"user data forbidden in package");
    Check(!Directory.EnumerateDirectories(product,"stage-*").Any(),"failed install staging cleaned");
    string active=Directory.GetDirectories(Path.Combine(product,"versions"))[0];
    using(var locked=File.Open(Path.Combine(active,"MessageAssistant.exe"),FileMode.Open,FileAccess.Read,FileShare.None))Reject(()=>SetupEngine.Uninstall(product),"locked app blocks uninstall before file deletion");
    Check(File.Exists(Path.Combine(active,"folder/file.txt")),"blocked uninstall preserves files");
    File.WriteAllText(Path.Combine(active,"unlisted-user-file.txt"),"PRESERVE");SetupEngine.Uninstall(product);
    Check(!File.Exists(Path.Combine(product,"active-install.json")),"uninstall clears registration marker");Check(File.Exists(Path.Combine(active,"unlisted-user-file.txt")),"unlisted user file preserved");Check(File.ReadAllText(data)=="SYNTHETIC USER DATA SENTINEL","separate user data preserved");
    bool realPayload=args.Length==2&&args[0]=="--payload";
    if(realPayload)
    {
        string realRoot=Path.Combine(root,"actual-payload");using(var stream=File.OpenRead(args[1]))
        {
            var record=SetupEngine.Install(stream,realRoot);Check(record.Files.Count>100,"actual release payload inventory");
            Check(record.Files.All(x=>SetupEngine.Hash(SetupEngine.Contained(realRoot,record.Directory+"/"+x.Key)).Equals(x.Value,StringComparison.OrdinalIgnoreCase)),"every real payload file matches SHA256 manifest");
        }
        SetupEngine.Uninstall(realRoot);Check(!Directory.Exists(Path.Combine(realRoot,"versions")),"actual payload uninstall without launching app");
    }
    Console.WriteLine(JsonSerializer.Serialize(new{Success=true,Checks=checks,SyntheticOnly=!realPayload,RealPayloadVerified=realPayload,UserProfileRegistryOrShortcutsModified=false,RealApplicationStarted=false}));
}
finally
{
    string temp=Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
    if(!Path.GetFullPath(root).StartsWith(temp,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(root).StartsWith("SetupAcceptance-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe cleanup");
    Directory.Delete(root,true);
}
