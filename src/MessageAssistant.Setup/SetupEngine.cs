using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace MessageAssistant.Setup;
public sealed record ReleaseManifest(string Product, string Version, Dictionary<string, string> Files);
public sealed record InstallationRecord(string Product, string Version, string Directory, Dictionary<string, string> Files);
public static class SetupEngine
{
    public const string Product="WeChatMessageAssistant";
    public static string Hash(string path){using var file=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(file));}
    public static string Contained(string root,string relative)
    {
        if(string.IsNullOrWhiteSpace(relative)||relative.Contains('\\')||relative.Split('/').Any(x=>x.Length==0||x is "." or ".."||x.EndsWith('.')||x.EndsWith(' ')||x.IndexOfAny(Path.GetInvalidFileNameChars())>=0||System.Text.RegularExpressions.Regex.IsMatch(x,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))||Path.IsPathRooted(relative))throw new InvalidDataException("安装包路径无效。");
        string full=Path.GetFullPath(Path.Combine(root,relative.Replace('/',Path.DirectorySeparatorChar)));
        if(!full.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("安装包路径越界。");
        for(string? current=Path.GetDirectoryName(full);current!=null&&current.StartsWith(Path.GetFullPath(root),StringComparison.OrdinalIgnoreCase);current=Path.GetDirectoryName(current))
            if(Directory.Exists(current)&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("安装目录不能包含链接或重定向目录。");
        return full;
    }
    private static void Validate(ReleaseManifest manifest)
    {
        if(manifest.Product!=Product||!System.Version.TryParse(manifest.Version,out _)||manifest.Files.Count is 0 or >5000||!manifest.Files.ContainsKey("MessageAssistant.exe")||!manifest.Files.ContainsKey("MessageAssistant.Uninstall.exe"))throw new InvalidDataException("安装包清单不完整。");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in manifest.Files)
        {
            _=Contained(Path.GetTempPath(),item.Key);
            if(!names.Add(item.Key)||item.Key.Split('/')[0].Equals("data",StringComparison.OrdinalIgnoreCase)||item.Key.EndsWith(".db",StringComparison.OrdinalIgnoreCase)||item.Key is "release-manifest.json" or ".installed-release.json"||item.Value.Length!=64||item.Value.Any(c=>!Uri.IsHexDigit(c)))throw new InvalidDataException("安装包包含重复路径或不允许的文件。");
        }
    }
    public static InstallationRecord Install(Stream payload,string root,Action<int>? progress=null)
    {
        root=Path.GetFullPath(root);Directory.CreateDirectory(root);
        using var lease=File.Open(Path.Combine(root,"setup.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        using var zip=new ZipArchive(payload,ZipArchiveMode.Read,true);
        var manifests=zip.Entries.Where(x=>x.FullName=="release-manifest.json").ToArray();if(manifests.Length!=1||manifests[0].Length>1024*1024)throw new InvalidDataException("缺少唯一安装清单。");
        ReleaseManifest manifest;using(var stream=manifests[0].Open())manifest=JsonSerializer.Deserialize<ReleaseManifest>(stream)??throw new InvalidDataException("安装清单无效。");Validate(manifest);
        if(zip.Entries.Count!=manifest.Files.Count+1||zip.Entries.Sum(x=>x.Length)>2L*1024*1024*1024)throw new InvalidDataException("安装包大小或文件数量异常。");
        var versionName=manifest.Version+"-"+Guid.NewGuid().ToString("N");string relative="versions/"+versionName;string destination=Contained(root,relative),staging=Contained(root,"stage-"+Guid.NewGuid().ToString("N"));
        var created=new List<string>();bool moved=false;
        try
        {
            Directory.CreateDirectory(staging);var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);int count=0;
            foreach(var entry in zip.Entries)
            {
                if(entry.FullName=="release-manifest.json")continue;
                if(!seen.Add(entry.FullName)||!manifest.Files.TryGetValue(entry.FullName,out var expected)||(entry.ExternalAttributes>>16&0xF000)==0xA000)throw new InvalidDataException("安装包存在未列入清单的文件或链接。");
                string file=Contained(staging,entry.FullName);Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using(var input=entry.Open())using(var output=File.Open(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){created.Add(file);input.CopyTo(output);}
                if(!Hash(file).Equals(expected,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("安装文件校验失败。");
                progress?.Invoke(++count*100/manifest.Files.Count);
            }
            var record=new InstallationRecord(Product,manifest.Version,relative,manifest.Files);
            File.WriteAllText(Path.Combine(staging,".installed-release.json"),JsonSerializer.Serialize(record));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);Directory.Move(staging,destination);moved=true;
            string pending=Path.Combine(root,"active-install-"+Guid.NewGuid().ToString("N")+".json");File.WriteAllText(pending,JsonSerializer.Serialize(record));File.Move(pending,Path.Combine(root,"active-install.json"),true);
            return record;
        }
        finally
        {
            if(!moved&&Directory.Exists(staging))
            {
                foreach(string file in created)if(File.Exists(file))File.Delete(file);
                string marker=Path.Combine(staging,".installed-release.json");if(File.Exists(marker))File.Delete(marker);
                RemoveEmptyParents(staging,created);
            }
        }
    }
    private static void RemoveEmptyParents(string root,IEnumerable<string> files)
    {
        var directories=new HashSet<string>(StringComparer.OrdinalIgnoreCase){root};
        foreach(var file in files)for(string? d=Path.GetDirectoryName(file);d!=null&&d.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);d=Path.GetDirectoryName(d))directories.Add(d);
        foreach(string d in directories.OrderByDescending(x=>x.Length))if(Directory.Exists(d)&&!Directory.EnumerateFileSystemEntries(d).Any())Directory.Delete(d);
    }
    public static void Uninstall(string root)
    {
        root=Path.GetFullPath(root);if(!Directory.Exists(root))return;
        using var lease=File.Open(Path.Combine(root,"setup.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        string versions=Path.Combine(root,"versions");if(!Directory.Exists(versions))throw new InvalidOperationException("没有找到安装版本。");
        var releases=new List<(string Folder,string[] Files)>();
        foreach(string folder in Directory.EnumerateDirectories(versions))
        {
            _=Contained(root,"versions/"+Path.GetFileName(folder)+"/.installed-release.json");
            string marker=Path.Combine(folder,".installed-release.json");if(!File.Exists(marker))continue;
            var record=JsonSerializer.Deserialize<InstallationRecord>(File.ReadAllText(marker))??throw new InvalidDataException("卸载清单无效。");
            Validate(new(record.Product,record.Version,record.Files));if(record.Directory!="versions/"+Path.GetFileName(folder))throw new InvalidDataException("卸载清单目录不一致。");
            string[] files=record.Files.Keys.Select(x=>Contained(folder,x)).ToArray();
            foreach(var file in files)if(File.Exists(file))using(File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None)){}
            releases.Add((folder,files));
        }
        if(releases.Count==0)throw new InvalidOperationException("没有找到有效卸载清单。");
        foreach(var release in releases)
        {
            foreach(string file in release.Files)if(File.Exists(file))File.Delete(file);
            File.Delete(Path.Combine(release.Folder,".installed-release.json"));RemoveEmptyParents(release.Folder,release.Files);
        }
        File.Delete(Path.Combine(root,"active-install.json"));
        if(!Directory.EnumerateFileSystemEntries(versions).Any())Directory.Delete(versions);
    }
}
