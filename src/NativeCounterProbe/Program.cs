using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MessageAssistant.Receiving;
using NativeCounterProbe;

// This executable runs bounded counts or route-metadata experiments. It cannot enable body capture.
if(args.Length==1&&args[0]=="--self-check") return SelfCheck.Run();
if(args.Length==2&&args[0]=="--verify-client-signature") {
 try {bool valid=SignatureTrust.IsTencentSigned(args[1]);Console.WriteLine(JsonSerializer.Serialize(new{TencentSignatureVerified=valid,NativeCodeLoaded=false,InjectionAttempted=false}));return valid?0:3;}
 catch(Exception ex) {Console.Error.WriteLine($"Signature check failed: 0x{ex.HResult:X8}");return 4;}
}
if(args.Length!=3||args[0]!="--pid"||!int.TryParse(args[1],out int targetPid)||args[2] is not ("--agree-count-only" or "--agree-routing-only")) {
 Console.Error.WriteLine("Usage: NativeCounterProbe --pid <own Weixin PID> --agree-count-only|--agree-routing-only");return 2;
}
bool routingOnly=args[2]=="--agree-routing-only";
void Report(string stage,object? detail=null)=>Console.WriteLine(JsonSerializer.Serialize(new{At=DateTimeOffset.Now,Stage=stage,Detail=detail}));
IntPtr remote=IntPtr.Zero,local=IntPtr.Zero;Process? target=null;IntPtr remoteModule=IntPtr.Zero;
bool started=false,stopReturned=false;byte[]? entryBefore=null;
try {
 target=Process.GetProcessById(targetPid);long start=target.StartTime.ToUniversalTime().Ticks;
 if(target.ProcessName!="Weixin") throw new InvalidOperationException("NotWeixinTarget");
 var client=target.Modules.Cast<ProcessModule>().Single(x=>x.ModuleName.Equals("Weixin.dll",StringComparison.OrdinalIgnoreCase));
 string? version=client.FileVersionInfo.FileVersion;
 if(version!="4.1.10.27") {Report("VersionBlocked",new{ObservedVersion=version,RequiredVersion="4.1.10.27",InjectionAttempted=false,MessageTextRead=false});return 3;}
 using var clientFile=File.Open(client.FileName,FileMode.Open,FileAccess.Read,FileShare.Read);
 string fingerprint=Convert.ToHexString(SHA256.HashData(clientFile));clientFile.Position=0;
 if(fingerprint!=ClientProfile.DllSha256) throw new InvalidOperationException("SignedClientBuildFingerprintMismatch");
 using var pe=new PEReader(clientFile,PEStreamOptions.LeaveOpen);
 if(pe.PEHeaders.CoffHeader.Machine!=Machine.Amd64) throw new InvalidOperationException("X64TargetRequired");
 if(!SignatureTrust.IsTencentSigned(client.FileName)) throw new InvalidOperationException("TencentSignatureNotVerified");
 if(target.Modules.Cast<ProcessModule>().Any(x=>x.ModuleName.Equals("NativeGroupReceiver.dll",StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("ReceiverAlreadyMapped_NoBlindReattach");
 const int rva=0x16d5180;
 var section=pe.PEHeaders.SectionHeaders.Single(x=>rva-5>=x.VirtualAddress&&rva+16<=x.VirtualAddress+x.SizeOfRawData);
 long fileOffset=(long)section.PointerToRawData+rva-5-section.VirtualAddress;
 clientFile.Position=fileOffset;var diskEntry=new byte[21];clientFile.ReadExactly(diskEntry);
 if(!diskEntry.AsSpan().SequenceEqual(Convert.FromHexString(ClientProfile.ReceivePrefix21))) throw new InvalidOperationException("ReferenceEntryPrefixMismatch");
 remote=Api.OpenProcess(0x0010043a,false,targetPid);if(remote==IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
 IntPtr entry=client.BaseAddress+rva-5;entryBefore=Api.Read(remote,entry,21);
 if(!entryBefore.AsSpan().SequenceEqual(diskEntry)) throw new InvalidOperationException("LiveEntryDiffersFromSignedFile_NoHookChaining");
 Report("CounterPreflightVerified",new{TargetPid=targetPid,StartTicks=start,Version=version,ClientSha256=fingerprint,BodyCaptureEnabled=false});
 string dll=Path.Combine(AppContext.BaseDirectory,"NativeGroupReceiver.dll");
 using var ownFile=File.Open(dll,FileMode.Open,FileAccess.Read,FileShare.Read);
 if(NativeLabManifest.DllSha256.Length!=64||Convert.ToHexString(SHA256.HashData(ownFile))!=NativeLabManifest.DllSha256) throw new InvalidOperationException("OwnReceiverFingerprintMismatch");
 local=NativeLibrary.Load(dll); // Our fingerprint-bound DllMain does not install hooks.
 var ownState=NativeLibrary.GetExport(local,"ReceiverState");
 var ownStart=NativeLibrary.GetExport(local,routingOnly?"ReceiverStartRouting":"ReceiverStartCounts");
 var ownStop=NativeLibrary.GetExport(local,"ReceiverStop");
 var kernel=Api.GetModuleHandle("kernel32.dll");IntPtr localLoad=Api.GetProcAddress(kernel,"LoadLibraryW");
 if(Api.VirtualQuery(localLoad,out var allocation,(UIntPtr)Marshal.SizeOf<Api.MemoryRegion>())==UIntPtr.Zero) throw new InvalidOperationException("SystemLoaderOwnerUnknown");
 var systemPath=new StringBuilder(32768);Api.GetModuleFileName(allocation.AllocationBase,systemPath,systemPath.Capacity);
 var remoteSystem=target.Modules.Cast<ProcessModule>().Single(x=>string.Equals(x.FileName,systemPath.ToString(),StringComparison.OrdinalIgnoreCase));
 IntPtr load=remoteSystem.BaseAddress+(int)(localLoad.ToInt64()-allocation.AllocationBase.ToInt64());
 byte[] path=Encoding.Unicode.GetBytes(dll+'\0');IntPtr argument=Api.VirtualAllocEx(remote,IntPtr.Zero,(UIntPtr)path.Length,0x3000,0x04);
 if(argument==IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
 bool loadReturned=false;
 try { Api.Write(remote,argument,path);Report("OwnReceiverLoadStarting");Api.Call(remote,load,argument);loadReturned=true; }
 finally { if(loadReturned) Api.VirtualFreeEx(remote,argument,UIntPtr.Zero,0x8000); }
 target.Refresh();if(target.StartTime.ToUniversalTime().Ticks!=start) throw new InvalidOperationException("TargetIdentityChanged");
 remoteModule=target.Modules.Cast<ProcessModule>().Single(x=>string.Equals(x.FileName,dll,StringComparison.OrdinalIgnoreCase)).BaseAddress;
 IntPtr state=remoteModule+(int)(ownState.ToInt64()-local.ToInt64());
 IntPtr begin=remoteModule+(int)(ownStart.ToInt64()-local.ToInt64());IntPtr stop=remoteModule+(int)(ownStop.ToInt64()-local.ToInt64());
 var config=new byte[312];
 void U32(int offset,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(config.AsSpan(offset,4),value);
 U32(0,0x57585231);U32(4,1);U32(8,(uint)Environment.ProcessId);U32(12,(uint)targetPid);U32(16,routingOnly?2U:1U);U32(20,1);U32(24,1);
 Guid.NewGuid().TryWriteBytes(config.AsSpan(32,16));Api.Write(remote,state+112,config);
 uint result=Api.Call(remote,begin,IntPtr.Zero);Report("CounterStartReturned",new{ReturnCode=result});
 if(result!=0) throw new InvalidOperationException("NativeCounterStartRefused");started=true;
 var installedEntry=Api.Read(remote,entry,21);
 var initialState=Api.Read(remote,state,424);
 Report("ObservationWindowStarted",new{Seconds=90,EntryPatchPresent=!installedEntry.AsSpan().SequenceEqual(entryBefore),Magic=BinaryPrimitives.ReadUInt32LittleEndian(initialState),Status=BinaryPrimitives.ReadUInt32LittleEndian(initialState.AsSpan(8,4)),Mode=BinaryPrimitives.ReadUInt32LittleEndian(initialState.AsSpan(128,4)),BodyCaptureEnabled=false});
 Thread.Sleep(90000);
 var counts=Api.Read(remote,state,112);
 Report("CounterObservation",new{Calls=BinaryPrimitives.ReadUInt64LittleEndian(counts.AsSpan(16,8)),BodyReadAttempts=BinaryPrimitives.ReadUInt64LittleEndian(counts.AsSpan(56,8)),PublishedTextFrames=BinaryPrimitives.ReadUInt64LittleEndian(counts.AsSpan(64,8)),RealMessageReceptionVerified=false});
 if(routingOnly) {
  var routes=Api.Read(remote,state+424,32*272);var identities=new List<object>();
  for(int i=0;i<32;i++) {
   var row=routes.AsSpan(i*272,272);ulong observed=BinaryPrimitives.ReadUInt64LittleEndian(row[..8]);if(observed==0)continue;
   var name=row.Slice(16,256);int end=name.IndexOf((byte)0);if(end<1)throw new InvalidDataException("InvalidRouteIdentity");
   identities.Add(new{RoomId=Encoding.UTF8.GetString(name[..end]),ObservedItems=observed});
  }
  Report("RoutingMetadataOnly",new{VtableMatches=BinaryPrimitives.ReadUInt64LittleEndian(counts.AsSpan(32,8)),RouteReads=BinaryPrimitives.ReadUInt64LittleEndian(counts.AsSpan(40,8)),Rooms=identities,MessageBodiesDecoded=false});
 }
 uint stopped=Api.Call(remote,stop,IntPtr.Zero);stopReturned=true;
 var restored=Api.Read(remote,entry,21);var final=Api.Read(remote,state,112);
 bool bytesRestored=restored.AsSpan().SequenceEqual(entryBefore);
 Report("CounterStopped",new{ReturnCode=stopped,EntryBytesRestored=bytesRestored,NativeRestoredFlag=BinaryPrimitives.ReadUInt32LittleEndian(final.AsSpan(96,4))==1,NativeModuleRemainsMappedUntilClientExit=true,MessageTextRead=false});
 return stopped==0&&bytesRestored?0:4;
}
catch(Exception ex) {Report("Failed",new{Reason=ex is InvalidOperationException?ex.Message:ex.GetType().Name,ErrorCode=$"0x{ex.HResult:X8}",MessageTextRead=false});return 4;}
finally {
 if(started&&!stopReturned&&remote!=IntPtr.Zero&&remoteModule!=IntPtr.Zero&&local!=IntPtr.Zero) {
  try {var offset=NativeLibrary.GetExport(local,"ReceiverStop").ToInt64()-local.ToInt64();Api.Call(remote,remoteModule+(int)offset,IntPtr.Zero);Report("FinallyStopReturned");}catch{Report("FinallyStopNotConfirmed_WatchdogBound120Seconds");}
 }
 if(local!=IntPtr.Zero) NativeLibrary.Free(local);if(remote!=IntPtr.Zero) Api.CloseHandle(remote);target?.Dispose();
}
