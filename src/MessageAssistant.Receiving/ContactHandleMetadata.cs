using System.Runtime.InteropServices;
using System.Text;
using MessageAssistant.Core;
using Microsoft.Win32.SafeHandles;

namespace MessageAssistant.Receiving;

// Windows metadata only: no ReadFile, database connection, VA clone, dump or
// memory scan. Raw paths are discarded here and never leave this module.
public static class ContactHandleMetadata
{
    public sealed record Result(IReadOnlyList<AccountKey> Candidates,int Handles,int DiskFiles,bool Complete,int UnreadableHandles,int UnreadableDiskPaths);
    public static AccountKey? KeyFromContactPath(string path)
    {
        if(string.IsNullOrEmpty(path)||path.Length>32767||path.Contains('\0'))return null;
        var parts=path.Replace('/','\\').Split('\\');
        if(parts.Length<5||!parts[^1].Equals("contact.db",StringComparison.OrdinalIgnoreCase)||!parts[^2].Equals("contact",StringComparison.OrdinalIgnoreCase)||!parts[^3].Equals("db_storage",StringComparison.OrdinalIgnoreCase))return null;
        string folder=parts[^4];
        // Keep the entire account folder (including a client-specific suffix).
        // Moving/recreating a data directory may require explicit reassociation.
        if(!folder.StartsWith("wxid_",StringComparison.Ordinal)||folder.Length is <6 or >255||folder.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_'&&c!='-'))return null;
        return AccountKey.FromStableIdentity(folder);
    }
    public static Result Read(SafeProcessHandle process,CancellationToken token)
    {
        if(IntPtr.Size!=8)throw new InvalidOperationException("账号目录观察只支持x64。");
        IntPtr snapshot=IntPtr.Zero,marker=IntPtr.Zero;var keys=new HashSet<AccountKey>();int count=0,files=0,unreadable=0,pathFailures=0;bool complete=true;
        try{
            // This tested flag combination includes names/basic/type metadata.
            // Omitting NAME_INFORMATION caused a Windows 10 self-fixture AV.
            // Never request VA pages, clones, thread lists or thread contexts.
            Require(PssCaptureSnapshot(process,0x3c,0,out snapshot));Require(PssWalkMarkerCreate(IntPtr.Zero,out marker));
            while(true){
                token.ThrowIfCancellationRequested();uint result=PssWalkSnapshot(snapshot,2,marker,out var entry,136);
                if(result==259)break;Require(result);if(++count>65536)throw new InvalidDataException("账号句柄元数据超过限额。");
                if(entry.TypeName==IntPtr.Zero||entry.TypeNameBytes is 0 or >128||entry.TypeNameBytes%2!=0)continue;
                string type=Marshal.PtrToStringUni(entry.TypeName,entry.TypeNameBytes/2)!.TrimEnd('\0');if(type!="File")continue;
                // Metadata-only duplicate, with no read/write data access. Never
                // close the client's source handle or advance a file position.
                if(!DuplicateHandle(process,entry.Handle,GetCurrentProcess(),out var duplicate,0,false,0)){complete=false;unreadable++;continue;}
                using(duplicate){
                    if(GetFileType(duplicate)!=1)continue;files++;
                    var path=new StringBuilder(32768);uint length=GetFinalPathNameByHandleW(duplicate,path,(uint)path.Capacity,0);
                    if(length==0||length>=path.Capacity){complete=false;pathFailures++;continue;}
                    var key=KeyFromContactPath(path.ToString());if(key!=null)keys.Add(key);
                }
            }
            return new(keys.ToArray(),count,files,complete,unreadable,pathFailures);
        }finally{if(marker!=IntPtr.Zero)PssWalkMarkerFree(marker);if(snapshot!=IntPtr.Zero)Require(PssFreeSnapshot(GetCurrentProcess(),snapshot));}
    }
    private static void Require(uint code){if(code!=0)throw new InvalidOperationException("账号文件元数据读取未完成，Windows错误码 "+code+"。");}
    [StructLayout(LayoutKind.Explicit,Size=136)]private struct HandleEntry
    {
        [FieldOffset(0)]public IntPtr Handle;
        [FieldOffset(56)]public ushort TypeNameBytes;
        [FieldOffset(64)]public IntPtr TypeName;
    }
    [DllImport("kernel32.dll")]private static extern uint PssCaptureSnapshot(SafeProcessHandle process,uint flags,uint context,out IntPtr snapshot);
    [DllImport("kernel32.dll")]private static extern uint PssWalkMarkerCreate(IntPtr allocator,out IntPtr marker);
    [DllImport("kernel32.dll")]private static extern uint PssWalkSnapshot(IntPtr snapshot,uint kind,IntPtr marker,out HandleEntry entry,uint length);
    [DllImport("kernel32.dll")]private static extern uint PssWalkMarkerFree(IntPtr marker);
    [DllImport("kernel32.dll")]private static extern uint PssFreeSnapshot(IntPtr owner,IntPtr snapshot);
    [DllImport("kernel32.dll")]private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool DuplicateHandle(SafeProcessHandle source,IntPtr handle,IntPtr owner,out SafeFileHandle duplicate,uint access,[MarshalAs(UnmanagedType.Bool)]bool inherit,uint options);
    [DllImport("kernel32.dll")]private static extern uint GetFileType(SafeFileHandle file);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file,StringBuilder path,uint size,uint flags);
}
