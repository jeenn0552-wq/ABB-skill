"""Preflight trusted local builds. Never use this to authorize an unknown add-in."""
from pathlib import Path
from verify import source, sha, packages, read, require

if __name__=='__main__':
    import argparse
    import re
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source',type=Path)
    parser.add_argument('mode',nargs='?',default='build',help='build or previous out folder')
    parser.add_argument('--record',action='store_true',help='for compile608.ps1 only')
    args=parser.parse_args()
    src=args.source.resolve()
    p=source(src)
    paths=[src/'compiled'/name for name in ('Lab608.rsaddin','Lab608.dll',p['motion']+'.dll')]
    manifest=src/'compiled'/'build.json'
    if args.record:
        import json
        with manifest.open('x',encoding='utf8') as f:
            json.dump({x.name:sha(x) for x in paths},f)
    else:
        require(read(manifest)=={x.name:sha(x) for x in paths},'changed binary')
        if args.mode!='build':
            out=Path(args.mode).resolve()
            require(out.parent.parent==src/'runs' and out.name=='out' and re.fullmatch('[a-f0-9]{32}',out.parent.name),
                    'use runs/<job>/out of this source only. Detached packages use audit_pack.py --record')
            prior=read(out.parent/'PASS.json')
            require(prior['job']==out.parent.name and prior['version']==p['version'] and
                    prior['profile']==p['profile'] and prior['mode']=='build','wrong source record')
            require(packages(src,out,p)==prior['packages'],'unverified package revisions')
