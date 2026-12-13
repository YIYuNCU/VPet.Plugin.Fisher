"""Package only explicit game assets and dependencies and rescan the extracted ZIP."""
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED
from tempfile import TemporaryDirectory
from shutil import copyfileobj
import subprocess,hashlib
root=Path(__file__).resolve().parents[1]
mod=root/'VPet.Plugin.Fisher/1350_桌宠钓鱼日记'
if 'ver#302:|' not in (mod/'info.lps').read_text(encoding='utf-8-sig'):
    raise RuntimeError('Expected Fisher 0.3.2 manifest')
files=['info.lps','icon.png']+['lang/'+name+'.lps' for name in ('en','zh-Hans','zh-Hant','zh-TW')]
files+=['plugin/'+name+'.dll' for name in ['VPet.Plugin.Fisher','Microsoft.Web.WebView2.Wpf','Microsoft.Web.WebView2.Core']]
files+=['plugin/runtimes/win-'+arch+'/native/WebView2Loader.dll' for arch in ('x64','x86')]
files+=['plugin/Web/'+name for name in ['Lake.png','Creek.png','CoastPainted.png','index.html','game.js','scene.js','game.css']]
files+=[f'plugin/Web/Fish/{i:02}.png' for i in range(30)]
files+=['plugin/pack.schema.json']
if (mod/'plugin/pack.schema.json').read_bytes() != (root/'docs/0.3.2/pack.schema.json').read_bytes():
    raise RuntimeError('Pack schema differs from the specification')
output=root/'artifacts/build'
output.mkdir(parents=True,exist_ok=True)
with TemporaryDirectory(dir=output) as tmp:
    archive=Path(tmp)/'Fisher-local-WebView2.zip'
    with ZipFile(archive,'w',ZIP_DEFLATED) as z:
        for name in files:z.write(mod/name,mod.name+'/'+name)
    with ZipFile(archive) as z:
        if sorted(z.namelist()) != sorted(mod.name+'/'+name for name in files):
            raise RuntimeError('Unexpected package contents')
        if z.testzip() is not None: raise RuntimeError('ZIP integrity')
        z.extractall(tmp)
    subprocess.run(['dotnet','run','--project','tests/Scan/Scan.csproj','--no-restore','--',str(Path(tmp)/mod.name)],cwd=root,check=True)
    # A Windows rename preserves the private temp directory's ACL. Create the
    # published file beside its destination so it inherits the build folder ACL.
    package=output/archive.name
    staged=output/(Path(tmp).name+'.zip.part')
    target=staged.open('xb')
    try:
        with target, archive.open('rb') as source:
            copyfileobj(source,target)
        staged.replace(package)
    finally:
        staged.unlink(missing_ok=True)
print(package,len(files),'files',hashlib.sha256(package.read_bytes()).hexdigest())
