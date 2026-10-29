import pathlib,sys,json
root=pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0,str(root/'artifacts/tooling/python'))
import py7zr
archive=root/'artifacts/client-reference/payload-0.7z'
destination=root/'artifacts/client-reference/extracted-4.1.10.27'
destination.mkdir(exist_ok=True)
with py7zr.SevenZipFile(archive,'r') as package:
    names=package.getnames()
    selected=[]
    for name in names:
        pure=pathlib.PurePosixPath(name.replace('\\','/'))
        if pure.name.lower() not in ('weixin.dll','weixin.exe'):continue
        if pure.is_absolute() or '..' in pure.parts or ':' in name:raise SystemExit('Unsafe archive path')
        if not (destination/pathlib.Path(*pure.parts)).resolve().is_relative_to(destination.resolve()):raise SystemExit('Path escapes reference directory')
        selected.append(name)
    if not selected:raise SystemExit('No client binaries in archive')
    print(json.dumps({'Selected':selected,'AllEntryCount':len(names),'Executed':False},ensure_ascii=False),flush=True)
    package.extract(path=destination,targets=selected)
for name in selected:
    path=destination/pathlib.Path(*pathlib.PurePosixPath(name.replace('\\','/')).parts)
    print(json.dumps({'Path':str(path),'Bytes':path.stat().st_size},ensure_ascii=False),flush=True)
