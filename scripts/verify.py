"""Recheck evidence for one Lab608 job. Archive-only checks use audit_pack.py."""
import argparse
import hashlib
import json
import math
import re
import tempfile
from pathlib import Path
from uuid import UUID
from prepare import generate
from audit_pack import audit, require

def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))

def source(src):
    p=read(src/'plan.json')
    with tempfile.TemporaryDirectory() as tmp:
        ref=Path(tmp)/'ref'
        generate(ref,p['profile'],order=''.join(map(str,p['order'])),lift=p['lift'],
                 pitch=p.get('pitch'),pitch_x=p.get('dx'),pitch_y=p.get('dy'),
                 tcp_z=p['tcp'] if 'dx' in p else None)
        for file in ref.iterdir():
            require(sha(file)==sha(src/file.name),'rebuild source: '+file.name)
    return p

def validate(p,d,stage):
    normal=stage in ('Demo','Reorder')
    miss=stage=='Miss'
    count=p['n'] if normal else 0
    require(d['stage']==stage and d['stopped'] is True and d['sawReset'] is True,'stage/reset/stop')
    require(d['hits']==0 and d['samples']>0 and 0<d['ms']<math.inf,'collision or incomplete trace')
    require(d['grabs']==d['drops']==d['completed']==count and d['failed'] is miss,'counter or timeout')
    require(d['bits']==[0,0,1,0,int(normal)],'final IO')
    require(d['sawOn'] is (normal or miss) and d['retracted'] is (normal or miss),'tool did not cycle')
    expected=p['expected'] if stage=='Demo' else p['swapped'] if stage=='Reorder' else p['start']
    require(len(d['positions'])==p['n'] and all(math.dist(a,b)<=0.5 for a,b in zip(d['positions'],expected)),'part ID or final position')
    if normal:
        require(d['shot'] is True,'missing lift')
    if normal or miss:
        require(len(d['joints'])==len(p['home'])==6 and
                all(abs(a-b)<.1 for a,b in zip(d['joints'],p['home'])),'home mismatch: '+stage)

def packages(src,out,p):
    result=[]
    for role in ('Practice','Demo'):
        path=out/(p['stem']+'_'+role+'.rspag')
        report=audit(path,src,role)
        report.update(sha256=sha(path),archive=path.name)
        result.append(report)
    return result

def verify(job):
    src=job.parent.parent
    p=source(src)
    require(job.parent.name=='runs' and re.fullmatch('[0-9a-f]{32}',job.name),'invalid run directory')
    require(not (job/'failed.txt').exists() and not (job/'timeout.txt').exists(),'failed or timed out')
    for name in ['started.txt','sim.ok']:
        require((job/name).read_text(encoding='utf-8-sig').strip()==job.name,'run token mismatch')
    location=(job/'input.txt').read_text(encoding='utf-8-sig').strip()
    out=job/'out' if location=='build' else Path(location)
    packs=packages(src,out,p)
    tests=[]
    ids={}
    for stage in ('Practice','Demo','Reorder','Miss'):
        d=read(job/(stage+'.json'))
        role='Practice' if stage=='Practice' else 'Demo'
        require(Path(d['vcPath']).resolve()==job/('restore_'+role)/'Systems'/p['vc'],'foreign VC path')
        require(UUID(d['id']).int and ids.setdefault(role,d['id'])==d['id'],'VC changed')
        validate(p,d,stage)
        trace=(job/(stage+'.trace')).read_text(encoding='utf-8-sig')
        states=[set(row.split()) for row in re.findall(r'ms \[([^]]*)\] TCP',trace)]
        require(states and any('doResetCell' in row for row in states),'missing reset trace')
        cmd,on,off,held,done=p['outputs']
        require(off in states[-1] and not states[-1].intersection((cmd,on,held,'doResetCell')),
                'incomplete release in trace')
        require((done in states[-1])==(stage in ('Demo','Reorder')),'trace completion bit')
        for name,want in [(held,d['grabs']),(cmd,max(d['grabs'],int(stage=='Miss')))]:
            edges=sum(name in b and name not in a for a,b in zip([set()]+states,states))
            require(edges==want,'trace edge count: '+name)
        if stage in ('Demo','Reorder'):
            for tag in ['_lift','_done']:
                require((job/(stage+tag+'.png')).read_bytes().startswith(b'\x89PNG'),'missing screenshot')
        del d['vcPath']
        tests.append(d)
    require(UUID(ids['Practice'])!=UUID(ids['Demo']),'restore sessions share one controller ID')
    return dict(version=p['version'],mode='build' if location=='build' else 'reverify',profile=p['profile'],job=job.name,order=p['order'],alternate=p['alternate'],
                packages=packs,tests=tests,scope='offline RS 6.08, sampled collision set only')

if __name__=='__main__':
    a=argparse.ArgumentParser(description=__doc__)
    a.add_argument('job',type=Path)
    a.add_argument('--save',action='store_true')
    args=a.parse_args()
    root=args.job.resolve()
    current=verify(root)
    previous=root/'PASS.json'
    if previous.exists():
        require(read(previous)==current,'evidence or package changed after PASS')
    report=json.dumps(current,indent=2)
    if args.save:
        with (root/'PASS.json').open('x',encoding='utf8') as f:
            f.write(report+'\n')
    print('PASS',root)
