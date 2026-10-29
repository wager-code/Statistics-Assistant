import pathlib,mmap,struct,hashlib,json,sys
path=pathlib.Path(sys.argv[1])
def inspect(data):
    pe=struct.unpack_from('<I',data,0x3c)[0]
    if data[pe:pe+4]!=b'PE\0\0':raise ValueError('Not PE')
    machine,count,_,_,_,optional_size,_=struct.unpack_from('<HHIIIHH',data,pe+4)
    optional=pe+24
    if machine!=0x8664 or struct.unpack_from('<H',data,optional)[0]!=0x20b:raise ValueError('Not x64 PE32+')
    image_base=struct.unpack_from('<Q',data,optional+24)[0]
    image_size=struct.unpack_from('<I',data,optional+56)[0]
    sections=[]
    for i in range(count):
        at=optional+optional_size+i*40
        name=data[at:at+8].split(b'\0')[0].decode('ascii',errors='replace')
        vs,va,raw,offset=struct.unpack_from('<IIII',data,at+8)
        characteristics=struct.unpack_from('<I',data,at+36)[0]
        sections.append((name,va,raw,offset,characteristics))
    def locate(rva,size):
        for name,va,raw,offset,flags in sections:
            delta=rva-va
            if delta>=0 and delta+size<=raw and offset+delta+size<=len(data):return offset+delta
        raise ValueError('RVA not file backed')
    def u32(rva):return struct.unpack_from('<I',data,locate(rva,4))[0]
    def u64(rva):return struct.unpack_from('<Q',data,locate(rva,8))[0]
    def table(rva):
        methods=[]
        for i in range(3):
            method=u64(rva+i*8)-image_base
            section=next((name for name,va,raw,_,flags in sections if va<=method<va+raw and flags&0x20000000),None)
            methods.append({'Rva':hex(method),'ExecutableSection':section})
        typename=None
        try:
            locator=u64(rva-8)-image_base
            if u32(locator)==1:
                descriptor=u32(locator+12);start=locate(descriptor+16,1);end=data.find(b'\0',start,start+256)
                if end>start:typename=data[start:end].decode('ascii',errors='replace')
        except (ValueError,struct.error):pass
        return {'Rva':hex(rva),'Methods':methods,'RttiName':typename}
    exception_rva,exception_size=struct.unpack_from('<II',data,optional+112+3*8)
    runtime_function=None
    for at in range(locate(exception_rva,exception_size),locate(exception_rva,exception_size)+exception_size,12):
        begin,end,unwind=struct.unpack_from('<III',data,at)
        if begin==0x16d5180:runtime_function={'Begin':hex(begin),'End':hex(end),'Unwind':hex(unwind)};break
    needle=struct.pack('<IIIII',0x10,8,0x18,0x14,0x20)
    candidates=[];offset=0
    while len(candidates)<8:
        offset=data.find(needle,offset)
        if offset<0:break
        candidates.append({'FileOffset':hex(offset),'NextOffsets':list(struct.unpack_from('<16I',data,offset))});offset+=4
    prefix=locate(0x16d5180-5,21)
    return {'Path':str(path),'Sha256':hashlib.sha256(data).hexdigest().upper(),'ImageBase':hex(image_base),'ImageSize':image_size,
      'SourceReceiveFunction':runtime_function,'SourceReceivePrefix21':data[prefix:prefix+21].hex(),
      'SourceAddMsgVtable':table(0x83df408),'SourceStringVtable':table(0x82643a8),
      'UnverifiedFieldOffsetCandidates':candidates,'CodeLoaded':False,'MessageTextRead':False}
with path.open('rb') as file:
    with mmap.mmap(file.fileno(),0,access=mmap.ACCESS_READ) as data:print(json.dumps(inspect(data),indent=2))
