using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MessageAssistant.Receiving;
using NativeCounterProbe;

internal static class GroupDiscoveryProgram
{
 public static int Run(int pid,int source=0)
 {
  if(!Console.IsInputRedirected||!Console.IsOutputRedirected)return 2;
  void Emit(string kind,object? value=null){Console.WriteLine(JsonSerializer.Serialize(new{Kind=kind,Value=value}));Console.Out.Flush();}
  IntPtr remote=IntPtr.Zero,local=IntPtr.Zero,stop=IntPtr.Zero,entry=IntPtr.Zero,state=IntPtr.Zero;bool started=false,stopped=false;byte[]? original=null;Process? target=null;FileStream? own=null;
  try{
   if(source is <0 or >4)throw new InvalidOperationException("UnsupportedGroupSource");
   target=Process.GetProcessById(pid);long ticks=target.StartTime.ToUniversalTime().Ticks;if(target.ProcessName!="Weixin")throw new InvalidOperationException("WrongClient");
   var client=target.Modules.Cast<ProcessModule>().Single(x=>x.ModuleName.Equals("Weixin.dll",StringComparison.OrdinalIgnoreCase));
   using var file=File.Open(client.FileName,FileMode.Open,FileAccess.Read,FileShare.Read);
   if(client.FileVersionInfo.FileVersion!=ClientProfile.Version||Convert.ToHexString(SHA256.HashData(file))!=ClientProfile.DllSha256||!SignatureTrust.IsTencentSigned(client.FileName))throw new InvalidOperationException("ClientVersionFingerprintOrSignatureMismatch");
   bool uiSource=source==1,sessionSource=source==2,parserSource=source==3,pipelineSource=source==4;
   string probeName=pipelineSource?"NativeGroupNamePipeline.dll":parserSource?"NativeGroupNameParser.dll":sessionSource?"NativeGroupSessionDiscovery.dll":uiSource?"NativeGroupDiscoveryUi.dll":"NativeGroupDiscovery.dll";
   var cachedModule=target.Modules.Cast<ProcessModule>().SingleOrDefault(x=>x.ModuleName.Equals(probeName,StringComparison.OrdinalIgnoreCase));
   if(cachedModule!=null)return ReadKnownCache(target,cachedModule,probeName,source,Emit);
   file.Position=0;using var pe=new PEReader(file,PEStreamOptions.LeaveOpen);if(pe.PEHeaders.CoffHeader.Machine!=Machine.Amd64)throw new InvalidOperationException("X64Required");
   int rva=pipelineSource?0xccd320:parserSource?0x2704f70:sessionSource?0x2cf90a0:uiSource?0x26ac5a0:0x2cec8b0;var section=pe.PEHeaders.SectionHeaders.Single(x=>rva-5>=x.VirtualAddress&&rva+16<=x.VirtualAddress+x.SizeOfRawData);
   file.Position=(long)section.PointerToRawData+rva-5-section.VirtualAddress;var disk=new byte[21];file.ReadExactly(disk);
   if(!disk.AsSpan().SequenceEqual(Convert.FromHexString(pipelineSource?"5DC3CCCCCC5541574156415541545657534881EC28":parserSource?"CCCCCCCCCC554157415641545657534881ECF00000":sessionSource?"5DC3CCCCCC5541574156415541545657534881EC68":uiSource?"CCCCCCCCCC5541574156415541545657534881EC18":"CCCCCCCCCC555657534881ECA8000000488DAC2480")))throw new InvalidOperationException("GroupEntryPrefixMismatch");
   remote=Api.OpenProcess(0x0010043a,false,pid);if(remote==IntPtr.Zero)throw new InvalidOperationException("ClientOpenFailed");entry=client.BaseAddress+rva-5;original=Api.Read(remote,entry,21);
   if(!original.AsSpan().SequenceEqual(disk))throw new InvalidOperationException("GroupLiveEntryChanged_NoChaining");
   string dll=Path.Combine(AppContext.BaseDirectory,probeName);own=File.Open(dll,FileMode.Open,FileAccess.Read,FileShare.Read);
   if(Convert.ToHexString(SHA256.HashData(own))!=(pipelineSource?GroupPipelineManifest.DllSha256:parserSource?GroupNameParserManifest.DllSha256:sessionSource?GroupDiscoveryManifest.SessionDllSha256:uiSource?GroupDiscoveryManifest.UiDllSha256:GroupDiscoveryManifest.DllSha256))throw new InvalidOperationException("GroupProbeFingerprintMismatch");local=NativeLibrary.Load(dll);
   IntPtr loader=Api.GetProcAddress(Api.GetModuleHandle("kernel32.dll"),"LoadLibraryW");
   if(Api.VirtualQuery(loader,out var region,(UIntPtr)Marshal.SizeOf<Api.MemoryRegion>())==UIntPtr.Zero)throw new InvalidOperationException("LoaderOwnerUnknown");
   var ownerPath=new StringBuilder(32768);Api.GetModuleFileName(region.AllocationBase,ownerPath,ownerPath.Capacity);
   var owner=target.Modules.Cast<ProcessModule>().Single(x=>string.Equals(x.FileName,ownerPath.ToString(),StringComparison.OrdinalIgnoreCase));
   IntPtr load=owner.BaseAddress+checked((int)(loader.ToInt64()-region.AllocationBase.ToInt64()));byte[] encoded=Encoding.Unicode.GetBytes(dll+'\0');
   IntPtr argument=Api.VirtualAllocEx(remote,IntPtr.Zero,(UIntPtr)encoded.Length,0x3000,0x04);if(argument==IntPtr.Zero)throw new InvalidOperationException("GroupArgumentAllocationFailed");
   bool returned=false;try{Api.Write(remote,argument,encoded);Api.Call(remote,load,argument);returned=true;}finally{if(returned)Api.VirtualFreeEx(remote,argument,UIntPtr.Zero,0x8000);}
   target.Refresh();if(target.StartTime.ToUniversalTime().Ticks!=ticks)throw new InvalidOperationException("ClientIdentityChanged");
   var module=target.Modules.Cast<ProcessModule>().Single(x=>string.Equals(x.FileName,dll,StringComparison.OrdinalIgnoreCase)).BaseAddress;
   IntPtr Export(string name)=>module+checked((int)(NativeLibrary.GetExport(local,name).ToInt64()-local.ToInt64()));state=Export("GroupState");stop=Export("GroupStop");
   byte[] config=new byte[32];void U32(int at,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(config.AsSpan(at,4),value);
   U32(0,0x47525031);U32(4,1);U32(8,(uint)Environment.ProcessId);U32(12,(uint)pid);U32(16,1);U32(20,1);U32(24,(uint)source);Api.Write(remote,state+80,config);
   if(Api.Call(remote,Export("GroupStart"),IntPtr.Zero)!=0)throw new InvalidOperationException("GroupStartRefused");started=true;
   Emit("GroupStarted",new{Seconds=90,Source=pipelineSource?"ContactMetadataPipeline":parserSource?"ContactResponseParser":sessionSource?"LoginSessionIds":uiSource?"ContactUiList":"ContactResponse",MessageBodiesRead=false,CompleteListVerified=false});
   int quitting=0;_ = Task.Run(async()=>{while(await Console.In.ReadLineAsync() is {} line)if(line=="stop"){Interlocked.Exchange(ref quitting,1);return;}Interlocked.Exchange(ref quitting,1);});
   var revisions=new ulong[512];var clock=Stopwatch.StartNew();
   void Poll(){var header=Api.Read(remote,state,112);if(BinaryPrimitives.ReadUInt32LittleEndian(header)!=0x47525031||BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4))!=1||BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(76))!=0||!header.AsSpan(80,32).SequenceEqual(config))throw new InvalidOperationException("GroupNativeSessionChanged");
    ulong count=BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(32));if(count>512)throw new InvalidOperationException("GroupCountInvalid");
    for(int i=0;i<(int)count;i++){IntPtr address=state+112+i*776;var revision=Api.Read(remote,address+768,8);ulong version=BinaryPrimitives.ReadUInt64LittleEndian(revision);if(version==0||version%2!=0||version==revisions[i])continue;
     var row=Api.Read(remote,address,776);var after=Api.Read(remote,address+768,8);if(!revision.AsSpan().SequenceEqual(after)||!revision.AsSpan().SequenceEqual(row.AsSpan(768,8)))continue;
     string Text(int at,int size){var bytes=row.AsSpan(at,size);int end=bytes.IndexOf((byte)0);if(end<0)throw new InvalidOperationException("GroupMetadataNotTerminated");return new UTF8Encoding(false,true).GetString(bytes[..end]);}
     string id=Text(0,256);if(!id.EndsWith("@chatroom",StringComparison.Ordinal))throw new InvalidOperationException("UnexpectedNonGroupMetadata");
     Emit("Group",new{RoomId=id,Name=Text(256,512),ObservedAt=DateTimeOffset.Now,Source=sessionSource?"LoginSessionIds":"ClientContactObservation",Enabled=false});revisions[i]=version;
    }}
   while(clock.Elapsed.TotalSeconds<90&&Volatile.Read(ref quitting)==0){Poll();Thread.Sleep(200);}Poll();
   var summary=Api.Read(remote,state,112);uint result=Api.Call(remote,stop,IntPtr.Zero);stopped=true;var final=Api.Read(remote,state,112);
   bool restored=Api.Read(remote,entry,21).AsSpan().SequenceEqual(original),drained=BinaryPrimitives.ReadUInt64LittleEndian(final.AsSpan(56))==0&&BinaryPrimitives.ReadUInt32LittleEndian(final.AsSpan(68))==0;
   Emit("GroupCompleted",new{Calls=BinaryPrimitives.ReadUInt64LittleEndian(summary.AsSpan(16)),Records=BinaryPrimitives.ReadUInt64LittleEndian(summary.AsSpan(24)),Groups=BinaryPrimitives.ReadUInt64LittleEndian(summary.AsSpan(32)),Invalid=BinaryPrimitives.ReadUInt64LittleEndian(summary.AsSpan(40)),Dropped=BinaryPrimitives.ReadUInt64LittleEndian(summary.AsSpan(48)),Truncated=BinaryPrimitives.ReadUInt32LittleEndian(summary.AsSpan(72))!=0,EntryRestored=restored,Drained=drained,MessageBodiesRead=false,CompleteListVerified=false});
   return result==0&&restored&&drained?0:4;
  }catch(Exception ex){Emit("GroupFailed",new{Reason=ex is InvalidOperationException?ex.Message:ex.GetType().Name,MessageBodiesRead=false});return 4;}
  finally{if(started&&!stopped&&remote!=IntPtr.Zero&&stop!=IntPtr.Zero){try{Api.Call(remote,stop,IntPtr.Zero);}catch{}}if(local!=IntPtr.Zero)NativeLibrary.Free(local);if(remote!=IntPtr.Zero)Api.CloseHandle(remote);own?.Dispose();target?.Dispose();}
 }
 private static int ReadKnownCache(Process target,ProcessModule module,string probeName,int source,Action<string,object?> emit)
 {
  string expected=source==4?GroupPipelineManifest.DllSha256:source==3?GroupNameParserManifest.DllSha256:source==2?GroupDiscoveryManifest.SessionDllSha256:source==1?GroupDiscoveryManifest.UiDllSha256:GroupDiscoveryManifest.DllSha256;
  using var existing=File.Open(module.FileName,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(expected.Length!=64||Convert.ToHexString(SHA256.HashData(existing))!=expected)throw new InvalidOperationException("ExistingGroupCacheFingerprintMismatch");
  string localPath=Path.Combine(AppContext.BaseDirectory,probeName);using var same=File.Open(localPath,FileMode.Open,FileAccess.Read,FileShare.Read);
  if(Convert.ToHexString(SHA256.HashData(same))!=expected)throw new InvalidOperationException("GroupCacheReaderFingerprintMismatch");
  IntPtr local=NativeLibrary.Load(localPath),handle=IntPtr.Zero;
  try{handle=Api.OpenProcess(0x410,false,target.Id);if(handle==IntPtr.Zero)throw new InvalidOperationException("GroupCacheReadOnlyOpenFailed");
   var state=module.BaseAddress+checked((int)(NativeLibrary.GetExport(local,"GroupState").ToInt64()-local.ToInt64()));var header=Api.Read(handle,state,112);
   if(BinaryPrimitives.ReadUInt32LittleEndian(header)!=0x47525031||BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4))!=1||BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8))!=3||BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(56))!=0||BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(64))!=1||BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(68))!=0||BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(76))!=0||BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(92))!=(uint)target.Id||BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(104))!=(uint)source)throw new InvalidOperationException("ExistingGroupCacheNotSafelyStopped");
   ulong count=BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(32));if(count>512)throw new InvalidOperationException("GroupCacheCountInvalid");
   emit("GroupCacheLoaded",new{Groups=count,ReadOnly=true,NewInjection=false,CompleteListVerified=false});
   for(int i=0;i<(int)count;i++){var row=Api.Read(handle,state+112+i*776,776);ulong revision=BinaryPrimitives.ReadUInt64LittleEndian(row.AsSpan(768));if(revision==0||revision%2!=0)throw new InvalidOperationException("GroupCacheRowChanged");
    string Text(int at,int length){var bytes=row.AsSpan(at,length);int n=bytes.IndexOf((byte)0);if(n<0)throw new InvalidOperationException("GroupCacheStringInvalid");return new UTF8Encoding(false,true).GetString(bytes[..n]);}
    string id=Text(0,256);if(!id.EndsWith("@chatroom",StringComparison.Ordinal))throw new InvalidOperationException("GroupCacheSourceInvalid");
    emit("Group",new{RoomId=id,Name=Text(256,512),Source=source==2?"LoginSessionIds":"ClientContactObservation",Enabled=false});
   }
   emit("GroupCompleted",new{Calls=BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(16)),Records=BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(24)),Groups=count,Invalid=BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(40)),Dropped=BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(48)),Truncated=BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(72))!=0,EntryRestored=true,Drained=true,FromCache=true,MessageBodiesRead=false,CompleteListVerified=false});return 0;
  }finally{if(handle!=IntPtr.Zero)Api.CloseHandle(handle);NativeLibrary.Free(local);}
 }
}
