using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MessageAssistant.Receiving;
using NativeCounterProbe;

// UI-owned anonymous-pipe child. Never redirect this experiment's stdout to a log/file:
// Receipt frames contain ONLY the consented target group's text, for its in-memory review UI.
if(args.Length==1&&args[0]=="--self-check")return SelfCheck.Run();
if(args.Length==4&&args[0]=="--probe-account-identity"&&int.TryParse(args[1],out int accountPid)&&long.TryParse(args[2],out long accountStarted)&&args[3]=="--agree-account-identity"){
 if(!Console.IsOutputRedirected)return 2;
 try{using var accountTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));var accountSample=await new WeChatAccountProbe().ReadAsync(new(accountPid,accountStarted),accountTimeout.Token);Console.WriteLine(JsonSerializer.Serialize(accountSample));return 0;}
 catch{return 4;}
}
if(args.Length==3&&args[0]=="--discover-groups"&&int.TryParse(args[1],out int groupPid)&&args[2]=="--agree-group-metadata-only")return GroupDiscoveryProgram.Run(groupPid);
if(args.Length==3&&args[0]=="--discover-groups-ui"&&int.TryParse(args[1],out int uiGroupPid)&&args[2]=="--agree-group-metadata-only")return GroupDiscoveryProgram.Run(uiGroupPid,1);
if(args.Length==3&&args[0]=="--discover-session-ids"&&int.TryParse(args[1],out int sessionPid)&&args[2]=="--agree-group-metadata-only")return GroupDiscoveryProgram.Run(sessionPid,2);
if(args.Length==3&&args[0]=="--discover-group-names-parser"&&int.TryParse(args[1],out int namePid)&&args[2]=="--agree-group-metadata-only")return GroupDiscoveryProgram.Run(namePid,3);
if(args.Length==3&&args[0]=="--enumerate-contact-groups-prepare"&&int.TryParse(args[1],out int preparePid)&&args[2]=="--agree-group-id-name-enumeration")return GroupDiscoveryProgram.Run(preparePid,6);
if(args.Length==3&&args[0]=="--enumerate-contact-groups"&&int.TryParse(args[1],out int enumeratePid)&&args[2]=="--agree-group-id-name-enumeration")return GroupDiscoveryProgram.Run(enumeratePid,5);
if(args.Length==3&&args[0]=="--read-known-group-names"&&int.TryParse(args[1],out int pipelinePid)&&args[2]=="--agree-known-group-names")return GroupDiscoveryProgram.Run(pipelinePid,4);
if(args.Length!=7||args[0]!="--pid"||!int.TryParse(args[1],out int pid)||args[2]!="--room"||
   args[3]!=TargetPreviewProfile.RoomId||args[4]!="--epoch"||!uint.TryParse(args[5],out uint epoch)||epoch==0||args[6]!="--agree-target-text")return 2;
if(!Console.IsOutputRedirected||!Console.IsInputRedirected)return 2;
void Emit(string kind,object? value=null) {Console.WriteLine(JsonSerializer.Serialize(new{Kind=kind,Value=value}));Console.Out.Flush();}
IntPtr remote=IntPtr.Zero,local=IntPtr.Zero,state=IntPtr.Zero,stop=IntPtr.Zero;
bool started=false,stopped=false;byte[]? original=null;IntPtr entry=IntPtr.Zero;
Process? target=null;FileStream? ownedDll=null;
try {
 target=Process.GetProcessById(pid);long ticks=target.StartTime.ToUniversalTime().Ticks;
 if(target.ProcessName!="Weixin")throw new InvalidOperationException("WrongClient");
 var client=target.Modules.Cast<ProcessModule>().Single(x=>x.ModuleName.Equals("Weixin.dll",StringComparison.OrdinalIgnoreCase));
 if(client.FileVersionInfo.FileVersion!=ClientProfile.Version)throw new InvalidOperationException("VersionMismatch");
 using var clientFile=File.Open(client.FileName,FileMode.Open,FileAccess.Read,FileShare.Read);
 if(Convert.ToHexString(SHA256.HashData(clientFile))!=ClientProfile.DllSha256||!SignatureTrust.IsTencentSigned(client.FileName))throw new InvalidOperationException("ClientFingerprintOrSignatureMismatch");
 clientFile.Position=0;using var pe=new PEReader(clientFile,PEStreamOptions.LeaveOpen);
 if(pe.PEHeaders.CoffHeader.Machine!=Machine.Amd64)throw new InvalidOperationException("X64Required");
 if(target.Modules.Cast<ProcessModule>().Any(x=>x.ModuleName.Equals("NativeGroupReceiver.dll",StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("ReceiverAlreadyMapped_RestartClientFirst");
 const int rva=0x16d5180;
 var section=pe.PEHeaders.SectionHeaders.Single(x=>rva-5>=x.VirtualAddress&&rva+16<=x.VirtualAddress+x.SizeOfRawData);
 clientFile.Position=(long)section.PointerToRawData+rva-5-section.VirtualAddress;
 var disk=new byte[21];clientFile.ReadExactly(disk);
 if(!disk.AsSpan().SequenceEqual(Convert.FromHexString(ClientProfile.ReceivePrefix21)))throw new InvalidOperationException("EntryPrefixMismatch");
 remote=Api.OpenProcess(0x0010043a,false,pid);if(remote==IntPtr.Zero)throw new InvalidOperationException("ClientOpenFailed");
 entry=client.BaseAddress+rva-5;original=Api.Read(remote,entry,21);
 if(!original.AsSpan().SequenceEqual(disk))throw new InvalidOperationException("LiveEntryChanged_NoChaining");
 string path=Path.Combine(AppContext.BaseDirectory,"NativeGroupReceiver.dll");
 ownedDll=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
 if(Convert.ToHexString(SHA256.HashData(ownedDll))!=NativeLabManifest.DllSha256)throw new InvalidOperationException("OwnDllFingerprintMismatch");
 local=NativeLibrary.Load(path);
 var loader=Api.GetProcAddress(Api.GetModuleHandle("kernel32.dll"),"LoadLibraryW");
 if(Api.VirtualQuery(loader,out var region,(UIntPtr)Marshal.SizeOf<Api.MemoryRegion>())==UIntPtr.Zero)throw new InvalidOperationException("LoaderOwnerUnknown");
 var systemPath=new StringBuilder(32768);Api.GetModuleFileName(region.AllocationBase,systemPath,systemPath.Capacity);
 var owner=target.Modules.Cast<ProcessModule>().Single(x=>string.Equals(x.FileName,systemPath.ToString(),StringComparison.OrdinalIgnoreCase));
 IntPtr load=owner.BaseAddress+checked((int)(loader.ToInt64()-region.AllocationBase.ToInt64()));
 byte[] encodedPath=Encoding.Unicode.GetBytes(path+'\0');IntPtr argument=Api.VirtualAllocEx(remote,IntPtr.Zero,(UIntPtr)encodedPath.Length,0x3000,0x04);
 if(argument==IntPtr.Zero)throw new InvalidOperationException("ArgumentAllocationFailed");
 bool loaded=false;try {Api.Write(remote,argument,encodedPath);Api.Call(remote,load,argument);loaded=true;}finally{if(loaded)Api.VirtualFreeEx(remote,argument,UIntPtr.Zero,0x8000);}
 target.Refresh();if(target.StartTime.ToUniversalTime().Ticks!=ticks)throw new InvalidOperationException("ClientIdentityChanged");
 var module=target.Modules.Cast<ProcessModule>().Single(x=>string.Equals(x.FileName,path,StringComparison.OrdinalIgnoreCase)).BaseAddress;
 IntPtr Export(string name)=>module+checked((int)(NativeLibrary.GetExport(local,name).ToInt64()-local.ToInt64()));
 state=Export("ReceiverState");stop=Export("ReceiverStop");
 byte[] config=new byte[312];
 void Put(int at,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(config.AsSpan(at,4),value);
 Put(0,0x57585231);Put(4,1);Put(8,(uint)Environment.ProcessId);Put(12,(uint)pid);Put(16,3);Put(20,1);Put(24,epoch);Put(28,TargetPreviewProfile.ConsentMarker);
 var sessionId=Guid.NewGuid().ToByteArray();sessionId.CopyTo(config,32);Encoding.ASCII.GetBytes(TargetPreviewProfile.RoomId).CopyTo(config,48);
 Api.Write(remote,state+112,config);
 if(Api.Call(remote,Export("ReceiverStartTargetPreview"),IntPtr.Zero)!=0)throw new InvalidOperationException("TargetPreviewStartRefused");started=true;
 Emit("Started",new{Seconds=90,RoomId=TargetPreviewProfile.RoomId,Version=ClientProfile.Version,Epoch=epoch,BodyPreviewOnly=true,AutomaticAccountingEnabled=false});
 var commands=System.Threading.Channels.Channel.CreateUnbounded<string>();
 _=Task.Run(async()=>{while(await Console.In.ReadLineAsync() is { } line){await commands.Writer.WriteAsync(line);}await commands.Writer.WriteAsync("stop");});
 ulong last=0;bool paused=false;var clock=Stopwatch.StartNew();bool quitting=false;
 byte[] Header()=>Api.Read(remote,state,424);
 bool Current(byte[] header,uint wanted)=>BinaryPrimitives.ReadUInt32LittleEndian(header)==0x57585231&&
    BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4))==1&&BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(108))==0&&
    BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(128))==3&&BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(132))==1&&
    BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(136))==wanted&&header.AsSpan(144,16).SequenceEqual(sessionId)&&
    header.AsSpan(160,256).SequenceEqual(config.AsSpan(48,256));
 void Poll() {
  var header=Header();if(!Current(header,epoch))throw new InvalidOperationException("NativeLeaseChanged");
  if(BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8))!=1)return;
  ulong published=BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(64));if(published>long.MaxValue)throw new InvalidOperationException("SequenceOverflow");
  ulong first=Math.Max(last+1,published>32?published-31:1);
  for(ulong sequence=first;sequence<=published;sequence++) {
   IntPtr slot=state+9128+checked((int)((sequence-1)%32))*4376;
   byte[] before=Api.Read(remote,slot,280);ulong seen=BinaryPrimitives.ReadUInt64LittleEndian(before);
   if(seen!=sequence)break;
   uint nativeEpoch=BinaryPrimitives.ReadUInt32LittleEndian(before.AsSpan(16));uint length=BinaryPrimitives.ReadUInt32LittleEndian(before.AsSpan(20));
   if(nativeEpoch!=epoch){last=sequence;continue;} // Explicitly paused/stale data is never replayed as newly received.
   if(length is 0 or >4095||!before.AsSpan(24,256).SequenceEqual(config.AsSpan(48,256)))throw new InvalidOperationException("UnexpectedSlotMetadata");
   byte[] body=Api.Read(remote,slot+280,checked((int)length));byte[] after=Api.Read(remote,slot,280);byte[] finalHeader=Header();
   if(!before.AsSpan().SequenceEqual(after)||!Current(finalHeader,epoch)||BinaryPrimitives.ReadUInt32LittleEndian(finalHeader.AsSpan(8))!=1)break;
   Emit("Receipt",new{Sequence=sequence,Epoch=epoch,RoomId=TargetPreviewProfile.RoomId,RawBase64=Convert.ToBase64String(body),ObservedAt=DateTimeOffset.Now});last=sequence;
  }
 }
 while(clock.Elapsed.TotalSeconds<TargetPreviewProfile.DurationSeconds&&!quitting) {
  while(commands.Reader.TryRead(out string? command)) {
   if(command=="stop"){quitting=true;break;}
   if(command=="pause"&&!paused){if(Api.Call(remote,Export("ReceiverPause"),IntPtr.Zero)!=0)throw new InvalidOperationException("PauseFailed");paused=true;Emit("Paused");}
   if(command.StartsWith("resume:",StringComparison.Ordinal)&&paused&&uint.TryParse(command[7..],out uint next)&&next>epoch){epoch=next;byte[] value=new byte[4];BinaryPrimitives.WriteUInt32LittleEndian(value,epoch);Api.Write(remote,state+136,value);if(Api.Call(remote,Export("ReceiverResume"),IntPtr.Zero)!=0)throw new InvalidOperationException("ResumeFailed");paused=false;Emit("Resumed",new{Epoch=epoch});}
  }
  if(!quitting&&!paused)Poll();Thread.Sleep(100);
 }
 if(!quitting&&!paused)Poll();var summary=Header();
 Emit("Summary",new{Calls=BinaryPrimitives.ReadUInt64LittleEndian(summary.AsSpan(16)),BodyReadAttempts=BinaryPrimitives.ReadUInt64LittleEndian(summary.AsSpan(56)),Published=BinaryPrimitives.ReadUInt64LittleEndian(summary.AsSpan(64)),Invalid=BinaryPrimitives.ReadUInt64LittleEndian(summary.AsSpan(80)),Dropped=BinaryPrimitives.ReadUInt64LittleEndian(summary.AsSpan(72)),AutomaticAccountingEnabled=false});
 uint result=Api.Call(remote,stop,IntPtr.Zero);stopped=true;
 bool restored=Api.Read(remote,entry,21).AsSpan().SequenceEqual(original);var final=Header();
 bool drained=BinaryPrimitives.ReadUInt64LittleEndian(final.AsSpan(88))==0&&BinaryPrimitives.ReadUInt32LittleEndian(final.AsSpan(100))==0;
 Emit("Stopped",new{EntryBytesRestored=restored,Drained=drained,NativeModuleRemainsMappedUntilClientExit=true});
 return result==0&&restored&&drained?0:4;
}catch(Exception ex){Emit("Failed",new{Reason=ex is InvalidOperationException?ex.Message:ex.GetType().Name,ErrorCode=$"0x{ex.HResult:X8}"});return 4;}
finally {
 if(started&&!stopped&&remote!=IntPtr.Zero&&stop!=IntPtr.Zero){try{Api.Call(remote,stop,IntPtr.Zero);}catch{}}
 if(local!=IntPtr.Zero)NativeLibrary.Free(local);if(remote!=IntPtr.Zero)Api.CloseHandle(remote);ownedDll?.Dispose();target?.Dispose();
}
