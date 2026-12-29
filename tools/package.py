"""Local build, offline checks and upgrade packaging. Never deploys or pushes."""
import argparse, hashlib, os, subprocess, sys, zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
os.chdir(ROOT)
args = argparse.ArgumentParser()
args.add_argument('--refs', type=Path, required=True)
args.add_argument('--private-settings', type=Path)
args.add_argument('--dotnet', default='dotnet')
a = args.parse_args()
version = Path('VERSION').read_text().strip()
config = a.private_settings.resolve() if a.private_settings else None
mode = 'PRIVATE' if config else 'LOCAL'
if config and (config.is_relative_to(ROOT) or not config.is_file()):
    raise ValueError('Keep the private configuration outside the repository')
for file in ('RevitAPI.dll','RevitAPIUI.dll'):
    if not (a.refs/file).is_file(): raise FileNotFoundError(file)
os.environ.pop('PYTHONPATH',None)
os.environ.pop('REVIT_DIRECT_CONFIG',None)
sys.path.insert(0,str(ROOT/'server'))
from endpoint import load
from catalog import BRIDGE_VERSION
if BRIDGE_VERSION!='0.67.1-D'+version: raise ValueError('Version mismatch')
if config:
    load(config)
    os.environ['REVIT_DIRECT_CONFIG']=str(config)

def run(*cmd):
    subprocess.run(cmd,check=True)

run(sys.executable,'-m','unittest','discover','-s','test','-p','d4_*.py')
opts=['-c','Release','-p:NuGetAudit=false','-p:PrivateTailnet='+str(bool(config)).lower(),'-v:q','-clp:ErrorsOnly']
run(a.dotnet,'build','test/EndpointChecks/EndpointChecks.csproj',*opts)
run(a.dotnet,'--roll-forward','Major','test/EndpointChecks/bin/Release/net8.0/EndpointChecks.dll',version,*([str(config)] if config else []))
run(a.dotnet,'build','plugin/RevitMcpBridge.csproj',*opts,'-p:RevitYear=2025','-p:DeployAddin=false','-p:RevitDir='+a.refs.resolve().as_posix()+'/')
dll=Path('plugin/bin')/('private' if config else '')/'2025/RevitMcpBridge.dll'
data=dll.read_bytes()
icons=list(Path('plugin/Ribbon').glob('*.png'))
if len(icons)!=13 or any(f.read_bytes() not in data or ('RevitMcpBridge.Ribbon.'+f.name).encode() not in data for f in icons): raise ValueError('Ribbon resource mismatch')
if (('revit-direct.settings'.encode('utf-16le') in data)!=bool(config) or b'RevitDirect.VERSION' not in data or Path('VERSION').read_bytes() not in data): raise ValueError('Incorrect build profile/version')
files=[dll,Path('LICENSE.md'),Path('UPGRADE.txt')]
expected={'RevitMcpBridge.dll','LICENSE.md','UPGRADE.txt'}
if config: expected.add('revit-direct.settings')
out=(config.parent if config else ROOT/'dist')/('Revit-Direct-D'+version+'-2025-'+mode+'.zip')
out.parent.mkdir(exist_ok=True)
entries={f.name:f.read_bytes() for f in files}
if config:
    if out.resolve()==config: raise ValueError('Settings cannot be the output ZIP')
    entries['revit-direct.settings']=config.read_bytes()
with zipfile.ZipFile(out,'w',zipfile.ZIP_DEFLATED) as z:
    for name,raw in entries.items(): z.writestr(name,raw)
if config: out.chmod(0o600)
with zipfile.ZipFile(out) as z:
    if sorted(z.namelist())!=sorted(expected): raise ValueError('Incorrect ZIP contents')
    if z.testzip() or {k:z.read(k) for k in z.namelist()}!=entries: raise ValueError('Archive verification failed')
print(mode,version,out,hashlib.sha256(out.read_bytes()).hexdigest())
