"""Generate a fresh, portable RS 6.08 project source directory. No controller access."""
import argparse
import json
from pathlib import Path
import re
import shutil

ROOT = Path(__file__).resolve().parents[1]
PROFILES = {
    'rim3': dict(vc='RimLab', module='RimPractice', tool='tGrip', sc='Grip_IO',
                 motion='RimLabMotion', model='RackModel', part='Rim_', cfg='WheelIO.cfg',
                 forbidden_procs=['TransferRim','SortRim'],
                 stem='IRB1200', tcp=145, load=0.65, cog=65, n=3, lift=120,
                 code='RimTraining.Logic', home=[0,12,14,0,64,0],
                 outputs=['doGrip','diGripOpen','diGripClose','diGripOK','diSorted']),
    'pallet2x2': dict(vc='PalletVac', module='PalletPractice', tool='tVac', sc='Vac_IO',
                 motion='VacLabMotion', model='PalletModel', part='Block_', cfg='VacIO.cfg',
                 forbidden_procs=['PickAndPlace'],
                 stem='IRB1200_PalletPick', tcp=120, load=0.55, cog=55, n=4, lift=100,
                 code='PalletVacTraining.Logic', home=[0,10,12,0,68,0],
                 outputs=['doVac','diVacOn','diVacOff','diVacOK','diAllPlaced'])
}

def bounds(name, value, lower, upper):
    if type(value) is not int or not lower <= value <= upper:
        raise ValueError(f'{name} must be an integer in {lower}..{upper} mm')
    return value

def plan(profile, pitch=None, pitch_x=None, pitch_y=None, lift=None, tcp_z=None, order=None):
    p = dict(PROFILES[profile], profile=profile, version='2.1', robot='IRB1200_5_90_STD_02')
    rim = profile == 'rim3'
    n = p['n']
    if lift is not None:
        p['lift'] = bounds('lift',lift,60,200 if rim else 160)
    if order is None:
        order = '123' if rim else '1234'
    if sorted(order) != list('1234'[:n]):
        raise ValueError('order must be a permutation of '+'1234'[:n])
    p.update(order=list(map(int,order)), alternate=list(map(int,order[1:]+order[:1])))
    if rim:
        if any(z is not None for z in (pitch_x,pitch_y,tcp_z)):
            raise ValueError('rim3 uses --pitch and a fixed 145 mm mandrel')
        dx = bounds('pitch',180 if pitch is None else pitch,150,195)
        p.update(pitch=dx, start=[[430+i*dx,-390,185] for i in (-1,0,1)],
                 goals=[[805,390+210*i,185] for i in range(3)], drops=[[545,180,185]])
    else:
        if pitch is not None:
            raise ValueError('pallet2x2 uses --pitch-x and --pitch-y')
        dx = bounds('pitch-x',120 if pitch_x is None else pitch_x,100,140)
        dy = bounds('pitch-y',120 if pitch_y is None else pitch_y,100,140)
        x,y = (260-dx)/2,(260-dy)/2
        def tray(oy):
            return [[340+x+i%2*dx,oy+y+i//2*dy,160] for i in range(4)]
        p.update(dx=dx,dy=dy,pad_x=x,pad_y=y,start=tray(-420),goals=tray(160),drops=tray(160))
        if tcp_z is not None:
            p['tcp'] = bounds('tcp-z',tcp_z,90,160)
    p['expected'] = [p['goals'][i-1] for i in p['order']]
    p['swapped'] = [p['goals'][i-1] for i in p['alternate']]
    p['status']='generated only'
    return p

def render(text, p, swap=False, empty=False):
    order = p['alternate'] if swap else p['order']
    subst = dict(LIFT=p['lift'],TCPZ=p['tcp'],MISS=30 if empty else 0)
    if p['profile']=='rim3':
        subst.update(PITCH=p['pitch'],FIRST=p['start'][0][0],DECL='',LANE='slotNo')
        if order != [1,2,3]:
            subst.update(DECL='    CONST num route{3}:=['+','.join(map(str,order))+'];\n',LANE='route{slotNo}')
    else:
        subst.update(PITCHX=p['dx'],PITCHY=p['dy'],PADX=p['pad_x'],PADY=p['pad_y'],
                     PICKX=p['pad_x'],PICKY=p['pad_y'],
                     MAPROW=','.join(str((i-1)//2) for i in order),
                     MAPCOL=','.join(str((i-1)%2) for i in order))
    for key,v in subst.items():
        value=format(v,'g') if isinstance(v,float) else str(v)
        text=text.replace('@'+key+'@',value)
    if re.search(r'@[A-Z0-9_]+@',text):
        raise ValueError('unresolved template token')
    return text

def generate(out, profile='rim3', **options):
    p=plan(profile,**options)
    src=ROOT/'profiles'/profile
    out=Path(out)
    out.mkdir(parents=True,exist_ok=False)
    def write(name, body):
        enc='ascii' if name.endswith('.mod') else 'utf-8-sig'
        with (out/name).open('w',encoding=enc,newline='\r\n') as f:
            f.write(body)
    for template in src.glob('*.in'):
        body=template.read_text(encoding='utf-8-sig')
        write(template.stem,render(body,p))
        if template.stem=='Demo.mod':
            write('Reorder.mod',render(body,p,swap=True))
            write('Miss.mod',render(body,p,empty=True))
    if len({(out/k).read_bytes() for k in ['Demo.mod','Reorder.mod','Miss.mod']})!=3:
        raise ValueError('test modules must be distinct')
    shutil.copyfile(src/p['cfg'],out/p['cfg'])
    for f in (ROOT/'core').glob('*.cs'):
        shutil.copyfile(f,out/f.name)
    io=re.findall(r'-Name\s+"(\w+)"\s+-SignalType\s+"(D[IO])"',(out/p['cfg']).read_text(encoding='utf-8-sig'))
    if len(io)!=(14 if profile=='rim3' else 6) or len(dict(io))!=len(io):
        raise ValueError('unexpected IO count or duplicates')
    p['io']=dict(io)
    (out/'plan.json').write_text(json.dumps(p,indent=2)+'\n',encoding='utf8')
    return p

def cli(default='rim3'):
    a=argparse.ArgumentParser(description=__doc__)
    a.add_argument('out',type=Path)
    a.add_argument('--profile',choices=PROFILES,default=default)
    a.add_argument('--order','--lanes')
    for name in ('pitch','pitch-x','pitch-y','lift','tcp-z'):
        a.add_argument('--'+name,type=int)
    args=a.parse_args()
    try:
        p=generate(**vars(args))
        print(args.out.resolve(),p['profile'],p['status'],p['order'],'->',p['alternate'])
    except (ValueError,OSError) as e:
        a.error(str(e))

if __name__=='__main__':
    cli()
