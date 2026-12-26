"""Offline regression. Only local temporary sources, optional read-only archive tests."""
import argparse
import os
import shutil
import subprocess
import json
from itertools import permutations
from pathlib import Path
import tempfile
import io
import re
import zipfile
from prepare import generate, render, ROOT
from verify import validate, source, sha
from audit_pack import audit, audit_delivery, require, solution_pattern

def rejected(fn,part=''):
    try:
        fn()
    except (ValueError,FileExistsError) as e:
        if part and part not in str(e):
            raise
        return
    raise AssertionError('accepted negative case: '+part)

def run(root,profile):
    n=3 if profile=='rim3' else 4
    variants=list(permutations('1234'[:n]))
    for order in variants:
        folder=root/(profile+''.join(order))
        p=generate(folder,profile,order=''.join(order))
        require(p['expected']!=p['swapped'] and len(set(map(tuple,p['expected'])))==n,'same mapping')
        require(p['expected']==[p['goals'][int(i)-1] for i in order],'wrong order')
        demo=(folder/'Demo.mod').read_text()
        require('TimeFlag:=pickFailed' in demo and p['outputs'][2] in demo,'missing recovery')
        require((folder/'Miss.mod').read_text().replace(',30);',',0);')==demo,'miss changed logic')
    require(source(folder)==p,'source drift')
    pattern=solution_pattern(dict(p,forbidden_procs=['ExtraLesson']))
    require(pattern.search(b'LOCAL PROC extraLesson()') and not pattern.search(b'PROC ExtraLessonOther()'),'profile procedure detection')
    rejected(lambda:solution_pattern(dict(p,forbidden_procs=['.*'])),'invalid forbidden')
    rejected(lambda:generate(folder,profile))
    for kwargs in (dict(lift=59),dict(order='1'*n),dict(tcp_z=250),dict(pitch=999)):
        rejected(lambda:generate(root/'bad',profile,**kwargs))
    for stage in ['Practice','Demo','Reorder','Miss']:
        ok=stage in ('Demo','Reorder')
        active=stage!='Practice'
        count=n if ok else 0
        d=dict(stage=stage,stopped=True,sawReset=True,hits=0,samples=8,ms=100,grabs=count,
               drops=count,completed=count,failed=stage=='Miss',bits=[0,0,1,0,int(ok)],sawOn=active,
               retracted=active,positions=p['swapped'] if stage=='Reorder' else p['expected'] if ok else p['start'],
               shot=ok,joints=p['home'])
        validate(p,d,stage)
        if active:
            rejected(lambda:validate(p,dict(d,joints=[p['home'][0]+.12]+p['home'][1:]),stage),'home mismatch')
            rejected(lambda:validate(p,dict(d,joints=p['home'][:-1]),stage),'home mismatch')
        for key,val in dict(stopped=False,sawReset=False,hits=1,samples=0,ms=0,grabs=count+1,
                            completed=count+1,failed=not d['failed'],bits=[0,0,0,0,0],sawOn=not active,
                            retracted=not active,positions=d['positions'][::-1]).items():
            rejected(lambda:validate(p,dict(d,**{key:val}),stage))
    print(profile,len(variants),'permutations, overwrite/invalid inputs and 54 evidence failures rejected')

def old(root,profile,folder):
    src=root/profile
    p=generate(src,profile)
    if profile=='rim3':
        (src/'Demo.mod').write_text(render((ROOT/'tests/rim3_original.mod.in').read_text(encoding='utf-8-sig'),p),encoding='ascii')
        audit(folder/'IRB1200_Demo.rspag',src,'Demo')
    path=folder/(p['stem']+'_Practice.rspag')
    report=audit(path,src,'Practice')
    # Build a temporary fixture only. No new acceptance report for an old archive.
    record=root/(profile+'-fixture.json')
    report.update(sha256=sha(path))
    record.write_text(json.dumps(dict(packages=[report],version='fixture',job='test')),encoding='utf8')
    result=audit_delivery(path,record,'Practice')
    require(result['mode']=='archive-only' and result['sha256']==report['sha256'],'delivery mismatch')
    rejected(lambda:audit_delivery(path,record,'Demo'),'role')
    other=root/(profile+'.rspag')
    with zipfile.ZipFile(path) as z, zipfile.ZipFile(other,'w') as dst:
        for name in z.namelist():
            dst.writestr(name,z.read(name))
        dst.writestr('Backups/'+p['vc']+'/HOME/other.mod',(src/'Demo.mod').read_bytes())
    rejected(lambda:audit(other,src,'Practice'),'reference solution')
    rejected(lambda:audit_delivery(other,record,'Practice'),'hash')
    def mutate(case):
        buf=io.BytesIO()
        with zipfile.ZipFile(path) as z, zipfile.ZipFile(buf,'w') as dst:
            for name in z.namelist():
                data=z.read(name)
                if name.endswith('/EIO.cfg') and case=='io':
                    data=data.replace(b'doResetCell',b'doOtherCell')
                if name.endswith('.rsstn') and case!='io':
                    new=io.BytesIO()
                    with zipfile.ZipFile(io.BytesIO(data)) as st, zipfile.ZipFile(new,'w') as out:
                        for key in st.namelist():
                            b=st.read(key)
                            if case=='wire' and key=='PIM.xml':
                                b=re.sub(rb'(<(?:\w+:)?SourceSignal\s+Value=")doResetCell"',rb'\1doOtherCell"',b)
                            if case=='blob' and b.startswith(b'MZ'):
                                b=b'XX'+b[2:]
                            out.writestr(key,b)
                    data=new.getvalue()
                dst.writestr(name,data)
        return buf
    for case,error in [('io','wrong EIO'),('wire','wire:'),('blob','empty Smart')]:
        rejected(lambda:audit(mutate(case),src,'Practice'),error)
    print(profile,'V1 compatibility, detached package, hidden solution, EIO, wire and DLL corruption checks passed')

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--rim-v1',type=Path)
    parser.add_argument('--pallet-v1',type=Path)
    args=parser.parse_args()
    with tempfile.TemporaryDirectory() as t:
        for profile,folder in [('rim3',args.rim_v1),('pallet2x2',args.pallet_v1)]:
            run(Path(t),profile)
            if folder:
                old(Path(t),profile,folder)

    if os.name=='nt':
        shell=shutil.which('pwsh') or shutil.which('powershell')
        require(shell,'PowerShell missing for Windows monitor regression')
        subprocess.run([shell,'-NoProfile','-NonInteractive','-File',str(ROOT/'tests/monitor608.ps1')],check=True)
    else:
        print('SKIP Windows-only monitor regression')
