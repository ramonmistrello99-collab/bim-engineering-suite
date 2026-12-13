"""Copy the installed, ABI-compatible offline dependencies to an owned runtime.
No downloads, shell execution or changes to the source installations.
"""
from pathlib import Path
import hashlib,json,os,shutil,subprocess,sys
root=Path(__file__).resolve().parents[1]
# dependencias.json com caminhos relativos ao RMV1 (pasta Plugins portátil); o instalador passa a versão já resolvida
deps=Path(os.environ.get('RMV1_DEPENDENCIAS') or root/'dependencias.json')
cfg=json.loads(deps.read_text(encoding='utf-8-sig'))
for k in ('pythonExecutable','nodeExecutable','nodeModulesDirectory'):
 if cfg.get(k) and not Path(cfg[k]).is_absolute():cfg[k]=str((root/cfg[k]).resolve())
# runtime privado = pasta do python configurado (Plugins\_runtime\rmv1\v015\python\python.exe -> ...\v015)
target=Path(cfg['pythonExecutable']).resolve().parents[1]
manifest=target/'runtime-manifest.json'
if manifest.exists():
 m=json.loads(manifest.read_text())
 for r in m['files']:
  if hashlib.sha256((target/r['path']).read_bytes()).hexdigest()!=r['sha256']:raise ValueError('Runtime privado alterado: '+r['path'])
 print('Runtime privado verificado: '+str(target));raise SystemExit(0)
py=Path(cfg['pythonExecutable']).parent
sources=[py/'Lib/site-packages',Path.home()/'AppData/Local/Programs/Python/Python312/Lib/site-packages']
private=target/'python';private.mkdir(parents=True,exist_ok=True)
ignore=shutil.ignore_patterns('__pycache__','*.pyc','test','tests','site-packages')
shutil.copytree(py/'Lib',private/'Lib',dirs_exist_ok=True,ignore=ignore)
shutil.copytree(py/'DLLs',private/'DLLs',dirs_exist_ok=True,ignore=ignore)
for pattern in ('python*.exe','python*.dll','vcruntime*.dll','LICENSE*'):
 for f in py.glob(pattern):shutil.copy2(f,private/f.name)
site=private/'Lib/site-packages';site.mkdir(exist_ok=True)
# Keep license/distribution metadata for every copied package and its compiled libraries.
modules=['PIL','pillow.libs','openpyxl','et_xmlfile','pypdf','reportlab','charset_normalizer','pymupdf','fitz','ezdxf','numpy','numpy.libs','fontTools','pyparsing','typing_extensions.py','packaging']
for name in modules:
 source=next((p/name for p in sources if (p/name).exists()),None)
 if source is None:
  if name.endswith('.libs') or name=='fitz':continue
  raise ValueError('Dependência local ausente: '+name)
 if source.is_dir():shutil.copytree(source,site/name,dirs_exist_ok=True,ignore=shutil.ignore_patterns('__pycache__','*.pyc','tests'))
 else:shutil.copy2(source,site/name)
for p in sources:
 for meta in p.glob('*.dist-info'):
  top=(meta/'top_level.txt').read_text().splitlines() if (meta/'top_level.txt').exists() else []
  if any((site/n).exists() or (site/(n+'.py')).exists() for n in top) or meta.name.lower().startswith(('pypdf-','pymupdf-','charset_normalizer-','typing_extensions-','packaging-','pillow-','fonttools-','numpy-')):
   if not (site/meta.name).exists():shutil.copytree(meta,site/meta.name)
node=target/'node';node.mkdir(exist_ok=True)
shutil.copy2(cfg['nodeExecutable'],node/'node.exe')
for f in Path(cfg['nodeExecutable']).parent.glob('LICENSE*'):shutil.copy2(f,node/f.name)
package=Path(cfg['nodeModulesDirectory'])/'@oai/artifact-tool'
shutil.copytree('\\\\?\\'+str(package),'\\\\?\\'+str(node/'node_modules/@oai/artifact-tool'),dirs_exist_ok=True,ignore=shutil.ignore_patterns('__pycache__'))
subprocess.run([str(private/'python.exe'),'-I','-c','import sys,pypdf,openpyxl,reportlab,PIL,pymupdf,ezdxf,numpy; assert sys.prefix==sys.base_prefix; print(sys.prefix)'],check=True)
files=[{'path':str(f.relative_to(target)),'sha256':hashlib.sha256(f.read_bytes()).hexdigest(),'bytes':f.stat().st_size} for f in sorted(target.rglob('*')) if f.is_file() and '__pycache__' not in f.parts]
manifest.write_text(json.dumps({'contract':'rmv1.private.runtime','python':'3.12','offline':True,'files':files},indent=2),encoding='utf-8')
print(json.dumps({'runtime':str(target),'files':len(files),'megabytes':round(sum(f['bytes'] for f in files)/1024**2,1)}))
