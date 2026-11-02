using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using MessageAssistant.Core;
using Microsoft.Win32.SafeHandles;
using NativeCounterProbe;

namespace MessageAssistant.Receiving;

// Candidate reader, NOT a validated login provider. No remote execution or
// injection: reads only the bounded manager/profile account field plus handles.
public sealed class WeChatAccountProbe
{
    public sealed record Snapshot(AccountKey? DirectoryKey,string? ProfileCookie,bool ProfilePresent,bool ProfileIdentifierValid,int ContactDirectories,bool Complete,int UnreadableHandles=0,int UnreadableDiskPaths=0,long ModuleBase=0)
    {
        public bool IsCandidate=>ProfilePresent&&ProfileIdentifierValid&&DirectoryKey!=null&&ContactDirectories==1&&ProfileCookie is{Length:64}&&Complete;
        public override string ToString()=>"[account probe snapshot]";
    }
    public async Task<Snapshot> ReadAsync(WeChatProcess identity,CancellationToken token)=>await Task.Run(()=>Read(identity,token),token);
    private static Snapshot Read(WeChatProcess identity,CancellationToken token)
    {
        using var client=Process.GetProcessById(identity.Pid);
        if(client.ProcessName!="Weixin"||client.StartTime.ToUniversalTime().Ticks!=identity.Started)throw new InvalidOperationException("账号观察客户端身份已改变。");
        var image=client.Modules.Cast<ProcessModule>().Single(m=>m.ModuleName.Equals("Weixin.dll",StringComparison.OrdinalIgnoreCase));
        using var file=File.Open(image.FileName,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(image.FileVersionInfo.FileVersion!=ClientProfile.Version||Convert.ToHexString(SHA256.HashData(file))!=ClientProfile.DllSha256||!SignatureTrust.IsTencentSigned(image.FileName))throw new InvalidOperationException("账号观察客户端版本、签名或指纹不匹配。");
        using var process=OpenProcess(0x450,false,identity.Pid);if(process.IsInvalid)throw new InvalidOperationException("账号观察无法取得只读/句柄元数据权限。");
        file.Position=0;using var pe=new PEReader(file,PEStreamOptions.LeaveOpen);
        if(pe.PEHeaders.CoffHeader.Machine!=Machine.Amd64)throw new InvalidOperationException("账号观察只支持x64。");
        long baseAddress=image.BaseAddress.ToInt64();
        // Offline-verified getters: global manager pointer and shared profile
        // pointer at manager+0x68. We never call either getter in the client.
        VerifyCode(0x410c0,8);VerifyCode(0x41d20,52);
        var before=Profile();var paths=ContactHandleMetadata.Read(process,token);var after=Profile();
        client.Refresh();if(client.HasExited||client.StartTime.ToUniversalTime().Ticks!=identity.Started||before!=after)return new(null,null,false,false,paths.Candidates.Count,false);
        return new(paths.Candidates.Count==1?paths.Candidates[0]:null,after.Cookie,after.Present,after.Valid,paths.Candidates.Count,paths.Complete,paths.UnreadableHandles,paths.UnreadableDiskPaths,baseAddress);

        void VerifyCode(int rva,int count){
            var section=pe.PEHeaders.SectionHeaders.Single(s=>rva>=s.VirtualAddress&&rva+count<=s.VirtualAddress+s.SizeOfRawData);
            file.Position=(long)section.PointerToRawData+rva-section.VirtualAddress;var expected=new byte[count];file.ReadExactly(expected);
            if(!expected.AsSpan().SequenceEqual(ReadBytes(baseAddress+rva,count)))throw new InvalidOperationException("账号观察入口已被修改，不能继续读取。");
        }
        (bool Present,bool Valid,string? Cookie) Profile(){
            token.ThrowIfCancellationRequested();long manager=Pointer(baseAddress+0xa83ab20);if(manager==0)return(false,false,null);
            if(Pointer(manager)!=baseAddress+0x81b1c18||Pointer(baseAddress+0x81b1c18+0x60)!=baseAddress+0x41d20)throw new InvalidOperationException("账号观察资料管理器布局不匹配。");
            long profile=Pointer(manager+0x68);if(profile==0)return(false,false,null);
            string? cookie=ProfileCookie(ReadBytes(profile+0x68,32),profile);return(true,cookie!=null,cookie);
        }
        long Pointer(long address){long p=BinaryPrimitives.ReadInt64LittleEndian(ReadBytes(address,8));if(p!=0&&(p<65536||p>0x7fffffffffff||p%8!=0))throw new InvalidDataException("账号观察指针无效。");return p;}
        byte[] ReadBytes(long address,int count){var bytes=new byte[count];if(!ReadProcessMemory(process,new(address),bytes,(nuint)count,out var read)||read!=(nuint)count)throw new InvalidOperationException("账号观察的限定内存读取失败。");return bytes;}
    }
    public static string? ProfileCookie(ReadOnlySpan<byte> field,long profile)
    {
        if(field.Length!=32||profile<65536||profile>0x7fffffffffff||profile%8!=0)return null;
        int length=field.IndexOf((byte)0);if(length is <=0 or >=32)return null;
        foreach(byte c in field[..length])if(!(c is >=48 and <=57 or >=65 and <=90 or >=97 and <=122 or 45 or 95))return null;
        var input=new byte[length+8];field[..length].CopyTo(input);BinaryPrimitives.WriteInt64LittleEndian(input.AsSpan(length),profile);
        return Convert.ToHexString(SHA256.HashData(input));
    }
    public static bool CookieStillMatches(WeChatProcess identity,long moduleBase,string expected)
    {
        try{
            using var client=Process.GetProcessById(identity.Pid);if(client.HasExited||client.StartTime.ToUniversalTime().Ticks!=identity.Started)return false;
            using var process=OpenProcess(0x410,false,identity.Pid);if(process.IsInvalid)return false;
            long manager=Pointer(moduleBase+0xa83ab20);if(manager==0||Pointer(manager)!=moduleBase+0x81b1c18)return false;
            long profile=Pointer(manager+0x68);if(profile==0)return false;
            var cookie=ProfileCookie(Read(profile+0x68,32),profile);
            return cookie==expected&&Pointer(moduleBase+0xa83ab20)==manager&&Pointer(manager+0x68)==profile;
            byte[] Read(long address,int size){var bytes=new byte[size];if(!ReadProcessMemory(process,new(address),bytes,(nuint)size,out var count)||count!=(nuint)size)throw new InvalidDataException();return bytes;}
            long Pointer(long address){long p=BinaryPrimitives.ReadInt64LittleEndian(Read(address,8));if(p!=0&&(p<65536||p>0x7fffffffffff||p%8!=0))throw new InvalidDataException();return p;}
        }catch(Exception ex)when(ex is InvalidOperationException or InvalidDataException or ArgumentException or System.ComponentModel.Win32Exception){return false;}
    }
    [DllImport("kernel32.dll",SetLastError=true)]private static extern SafeProcessHandle OpenProcess(uint access,[MarshalAs(UnmanagedType.Bool)]bool inherit,int pid);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool ReadProcessMemory(SafeProcessHandle process,IntPtr address,[Out]byte[] bytes,nuint size,out nuint read);
}
