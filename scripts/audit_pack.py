"""Read-only archive audit for an offline RobotStudio 6.08 Pack & Go; never executes embedded code."""
import argparse
import hashlib
from prepare import PROFILES
import io
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET
import zipfile

def require(test, message):
    if not test:
        raise ValueError(message)

def read(z, path):
    info = z.getinfo(path)
    require(info.file_size <= 128*1024**2, 'oversize member: '+path)
    return z.read(info)

def check_archive(z):
    names = z.namelist()
    require(len(names)==len(set(n.casefold() for n in names)), 'duplicate archive member')
    require(sum(x.file_size for x in z.infolist()) <= 1024**3, 'over 1 GiB expanded; inspect separately')
    require(all(not re.search(r'(^/|\\|:|(?:^|/)\.\.(?:/|$))',n) for n in names),'unsafe member path')
    bad = z.testzip()
    require(bad is None, 'CRC failure: '+str(bad))
    return names

def val(el, key):
    node = el.find(key)
    require(node is not None, 'missing XML node: '+key)
    return node.attrib['Value']

def norm(data):
    return data.decode('ascii').replace('\r\n','\n').strip()

def solution_pattern(plan):
    # Include the other profiles too, so cross-profile leaks remain detectable.
    names=plan.get('forbidden_procs', PROFILES[plan['profile']]['forbidden_procs'])
    require(isinstance(names,list) and names and all(isinstance(s,str) and
            re.fullmatch('[A-Za-z_][A-Za-z0-9_]*',s) for s in names),'invalid forbidden_procs')
    all_names=set(names).union(*(x['forbidden_procs'] for x in PROFILES.values()))
    alternatives='|'.join(re.escape(s) for s in sorted(all_names))
    return re.compile(rb'\bPROC\s+(?:'+alternatives.encode('ascii')+rb')\b',re.I)

def audit_delivery(path,record,role):
    """Match a detached package against a separately trusted, saved acceptance record."""
    manifest=json.loads(record.read_text(encoding='utf-8-sig'))
    entries=[x for x in manifest['packages'] if x['role']==role]
    require(len(entries)==1,'missing or duplicated role in record')
    entry=entries[0]
    with path.open('rb') as f:
        digest=hashlib.sha256()
        for block in iter(lambda:f.read(1024*1024),b''):
            digest.update(block)
        require(digest.hexdigest()==entry['sha256'],'package hash does not match recorded role')
        f.seek(0)
        report=audit(f,None,None)
    require(report['station']==entry['station'],'recorded station mismatch')
    report.update(archive=str(path),mode='archive-only',role=role,sha256=digest.hexdigest(),
                  recorded_job=manifest['job'],recorded_version=manifest['version'])
    return report

def audit(path, src, role):
    with zipfile.ZipFile(path) as z:
        names=check_archive(z)
        stations=[n for n in names if n.lower().endswith('.rsstn') and n.startswith('Stations/')]
        require(len(stations)==1, 'expected one station in Stations/')
        libs=[n for n in names if n.lower().endswith('.rslib')]
        backups=[n for n in names if re.match(r'^Backups/[^/]+/system\.xml$', n, re.I)]
        require(backups and libs, 'missing controller backup or library')
        result={'archive':str(path),'station':stations[0],'libraries':len(libs),
                'backups':len(backups),'scope':'archive only, not simulation'}
        if not role:
            return result
        require(len(backups)==1, 'profile requires a single backup')
        vc=backups[0].split('/')[1]
        require('Systems/'+vc+'/system.xml' in names, 'missing virtual system')
        system=read(z,'Systems/'+vc+'/system.xml').replace(b'\0',b'')
        require(b'IRB 1200-5/0.9 Type B' in system and b'Chinese' in system and b'descr="English"' not in system,
                'unexpected controller model or language')
        plan=json.loads((src/'plan.json').read_text(encoding='utf-8-sig'))
        require('Libraries/'+plan['robot']+'.rslib' in libs, 'robot library mismatch')
        require(vc==plan['vc'],'wrong controller')
        base='Backups/'+vc+'/'
        module=base+'RAPID/TASK1/PROGMOD/'+plan['module']+'.mod'
        expected=(src/(role+'.mod')).read_bytes()
        require(norm(read(z,module))==norm(expected), 'backup RAPID differs from '+role+'.mod')
        if role=='Practice':
            forbidden=solution_pattern(plan)
            for n in names:
                if n.lower().endswith(('.mod','.sys','.modx','.sysx','.txt','.pgf')):
                    data=read(z,n)
                    require(not forbidden.search(data),
                            'reference solution in practice package: '+n)
        eio=read(z,base+'SYSPAR/EIO.cfg').decode('latin1')
        def signals(data):
            return dict(re.findall(r'-Name\s+"(\w+)"\s+-SignalType\s+"(DO|DI)"',data))
        required=signals((src/plan['cfg']).read_text(encoding='utf-8-sig'))
        actual=signals(eio)
        require(required==plan['io'] and len(required) in (6,14),'unexpected EIO plan')
        for sig,typ in required.items():
            require(actual.get(sig)==typ,'wrong EIO direction or missing: '+sig)
        with zipfile.ZipFile(io.BytesIO(read(z,stations[0]))) as st:
            check_archive(st)
            root=ET.fromstring(read(st,'PIM.xml'))
            for node in root.iter():
                node.tag=node.tag.split('}')[-1]
            labels={e.get('Value') for e in root.iter('Name')}
            sc=plan['sc']
            required_objects=['Rack_3_Open','Sort_3_Lanes'] if plan['profile']=='rim3' else ['Tray_Src','Tray_Dst','wobjSrc','wobjDst']
            for key in [sc,'Table','Arm_vs_equipment',plan['tool']]+required_objects:
                require(key in labels,'missing station object: '+key)
            tools=[el for el in root.iter('DataDeclaration') if val(el,'Name')==plan['tool']]
            require(len(tools)==1 and ('[[0,0,%d]'%plan['tcp']) in val(tools[0],'InitialExpression').replace(' ',''),
                    'wrong TCP')
            for kind,key,expr in re.findall(r'(?im)^\s*PERS\s+(tooldata|wobjdata)\s+(\w+)\s*:=\s*([^;]+);',norm(expected)):
                declarations=[val(d,'InitialExpression') for d in root.iter('DataDeclaration') if val(d,'Name')==key]
                require(len(declarations)==1 and re.sub(r'\s+','',declarations[0])==re.sub(r'\s+','',expr),
                        'station '+kind+' differs from RAPID: '+key)
            require(any(e.get('Value')==plan['code']+','+plan['motion']+'.dll' for e in root.iter('CodeBehindLocation')),
                    'missing Smart Component implementation reference')
            assets=[e for e in root.iter('Asset') if val(e,'Name')==plan['motion']+'.dll']
            require(len(assets)==1,'missing embedded DLL')
            blob=assets[0].find('Blob')
            require(blob is not None,'missing DLL blob')
            data=read(st,'Streams/'+blob.attrib['StreamID']+'.BlobStream.bin')
            require(data.startswith(b"MZ"), 'empty Smart Component DLL')
            dll=src/'compiled'/(plan['motion']+'.dll')
            if dll.exists():
                require(data==dll.read_bytes(),'embedded DLL differs from compiled source')
            wires=[tuple(val(e,k) for k in ('SourceObjectName','SourceSignal','TargetObjectName','TargetSignal'))
                   for e in root.findall('.//Element[@type="TIOConnection"]')]
            for sig,typ in required.items():
                a,b=(vc,sc) if typ=='DO' else (sc,vc)
                require(wires.count((a,sig,b,sig))==1,'missing, reversed or repeated wire: '+sig)
            require(len(wires)==len(required), 'unexpected IO connection count')
            require(len(plan['start'])==plan['n'],'unexpected number of slots')
            for i,pos in enumerate(plan['start'],1):
                parts=[x for x in root.iter('ComponentInstance') if val(x,'Name')==plan['part']+str(i)]
                require(len(parts)==1,'missing or duplicated part '+str(i))
                xyz=[1000*float(val(parts[0],'Transform/RowT/'+axis)) for axis in 'XYZ']
                require(len(pos)==3 and all(abs(a-b)<0.1 for a,b in zip(xyz,pos)),
                        'part not reset or wrong pitch: '+str(i))
        result.update(role=role,controller=vc,io=len(wires),source='match',slots='reset')
        return result

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('package',type=Path)
    mode=p.add_mutually_exclusive_group()
    mode.add_argument('--source',type=Path,help='generated V2 source tree')
    mode.add_argument('--record',type=Path,help='trusted saved PASS.json for read-only verification')
    p.add_argument('--role',choices=['Demo','Practice'])
    a=p.parse_args()
    if bool(a.source or a.record)!=bool(a.role):
        p.error('use --role with --source or --record')
    try:
        report=audit_delivery(a.package,a.record,a.role) if a.record else audit(a.package,a.source,a.role)
        print(json.dumps(report,ensure_ascii=False,indent=2))
    except (ValueError,OSError,KeyError,RuntimeError,zipfile.BadZipFile,ET.ParseError) as e:
        p.error(str(e))
