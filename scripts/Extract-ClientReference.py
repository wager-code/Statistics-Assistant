"""Read-only installer analysis. Never executes the installer or extracted DLLs."""
import json,mmap,struct,zlib,hashlib,subprocess,pathlib
root=pathlib.Path(__file__).resolve().parent.parent
source=root/'artifacts/client-reference/WeChatSetup-4.1.10.27-verified.exe'
if hashlib.sha256(source.read_bytes()).hexdigest()!='54203fc2b41983fa106b0af0d67f86befc56ccd3dc1005d4bab6de8ea36b4f74':
    raise SystemExit('Installer fingerprint mismatch')
candidates=[]
with source.open('rb') as file:
    with mmap.mmap(file.fileno(),0,access=mmap.ACCESS_READ) as data:
        offset=0
        while True:
            offset=data.find(bytes.fromhex('377abcaf271c'),offset)
            if offset<0:break
            if offset+32<=len(data):
                header=data[offset:offset+32]
                if zlib.crc32(header[12:32])==struct.unpack_from('<I',header,8)[0]:
                    relative,size=struct.unpack_from('<QQ',header,12)
                    end=offset+32+relative+size
                    if end<=len(data) and zlib.crc32(data[offset+32+relative:end])==struct.unpack_from('<I',header,28)[0]:
                        candidates.append((offset,end))
            offset+=6
        for index,(begin,end) in enumerate(candidates):
            archive=source.parent/f'payload-{index}.7z'
            with archive.open('wb') as out:out.write(data[begin:end])
            result=subprocess.run(['tar.exe','-tf',str(archive)],capture_output=True)
            listing=result.stdout.decode('utf-8',errors='replace')
            (source.parent/f'payload-{index}-listing.txt').write_text(listing,encoding='utf-8')
            print(json.dumps({'index':index,'begin':begin,'end':end,'bytes':end-begin,'tarExit':result.returncode,'entries':listing.splitlines()[:15],'error':result.stderr.decode(errors='replace')[:200]},ensure_ascii=False))
if not candidates:raise SystemExit('No CRC-valid embedded 7z archive found')
