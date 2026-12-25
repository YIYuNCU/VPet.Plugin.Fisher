"""Package only explicit game assets and dependencies and rescan the extracted ZIP."""
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED
from tempfile import TemporaryDirectory
from shutil import copyfileobj
import subprocess,hashlib
root=Path(__file__).resolve().parents[1]
mod=root/'VPet.Plugin.Fisher/1350_桌宠钓鱼日记'
if 'ver#010100:|' not in (mod/'info.lps').read_text(encoding='utf-8-sig'):
    raise RuntimeError('Expected Fisher 1.1.0 manifest')
files=['info.lps','icon.png']+['lang/'+name+'.lps' for name in ('en','zh-Hans','zh-Hant','ja')]
files+=['plugin/VPet.Plugin.Fisher.dll']
files+=['plugin/Art/'+name for name in ['Lake.png','Creek.png','CoastPainted.png']]
files+=['plugin/Art/Audio/'+name for name in ['fish_surface.mp3','fish_caught.mp3',
    'fishing_bgm_lake.mp3','fishing_bgm_creek.mp3','fishing_bgm_coast.mp3',
    'fishing_bgm_lake_boss.mp3','fishing_bgm_creek_boss.mp3','fishing_bgm_coast_boss.mp3']]
files+=['plugin/Art/Story/'+name for name in [
 'prologue/prologue_0.png','prologue/prologue_1.png',
 'ch1/ch1_intro.png','ch1/ch1_complete.png',
 'ch2/ch2_intro.png','ch2/ch2_complete.png',
 'ch3/ch3_intro.png','ch3/ch3_complete.png',
 'epilogue/epilogue_0.png','epilogue/epilogue_1.png',
 'afterword/afterword_0.png','multiplayer/multiplayer_intro.png',
 'keepsake/keepsake_lake.png','keepsake/keepsake_creek.png','keepsake/keepsake_coast.png']]
files+=['plugin/Art/Endgame/'+name for name in [
 'king_09.png','king_19.png','king_29.png']]
files+=['plugin/Art/Pet/vup/'+name for name in [
 'P00_0.png','P00_1.png','P01_0.png','P01_1.png','P02_0.png','P02_1.png','P02_2.png',
 'P03_0.png','P03_1.png','P03_2.png','P04_0.png','P04_1.png','P05_0.png','P05_1.png',
 'P06_0.png','P06_1.png','P06_2.png','P07_0.png','P07_1.png','P07_2.png','P08_0.png','P08_1.png',
 'P09_0.png','P09_1.png','AutoSit_0.png','AutoSit_1.png']]
files+=[f'plugin/Art/Fish/{i:02}.png' for i in range(30)]
files+=['plugin/pack.schema.json','plugin/pack.schema.v1_1.json','plugin/pack.schema.v1_2.json']
files+=['pet/vup.lps']
files+=['pet/vup/'+folder+'/info.lps' for folder in ['FisherWaitA','FisherWaitB','FisherWaitC','FisherReelA','FisherReelB','FisherReelC','FisherLand','FisherMiss']]
files+=['pet/vup/'+folder+'/'+name for folder,name in [
 ('FisherWaitA','frame_000_150.png'),('FisherWaitA','frame_001_150.png'),('FisherWaitA','frame_002_150.png'),('FisherWaitA','frame_003_150.png'),
 ('FisherWaitB','frame_000_800.png'),('FisherWaitB','frame_001_800.png'),('FisherWaitB','frame_002_200.png'),
 ('FisherWaitC','frame_000_150.png'),('FisherWaitC','frame_001_150.png'),
 ('FisherReelA','frame_000_100.png'),('FisherReelA','frame_001_100.png'),('FisherReelA','frame_002_100.png'),
 ('FisherReelB','frame_000_200.png'),('FisherReelB','frame_001_200.png'),('FisherReelB','frame_002_200.png'),('FisherReelB','frame_003_200.png'),
 ('FisherReelC','frame_000_150.png'),('FisherReelC','frame_001_150.png'),
 ('FisherLand','frame_000_200.png'),('FisherLand','frame_001_200.png'),('FisherLand','frame_002_200.png'),('FisherLand','frame_003_200.png'),('FisherLand','frame_004_200.png'),
 ('FisherMiss','frame_000_200.png'),('FisherMiss','frame_001_200.png'),('FisherMiss','frame_002_200.png'),('FisherMiss','frame_003_200.png')]]
if (mod/'plugin/pack.schema.json').read_bytes() != (root/'docs/0.3.2/pack.schema.json').read_bytes():
    raise RuntimeError('Pack schema differs from the specification')
if (mod/'plugin/pack.schema.v1_1.json').read_bytes() != (root/'docs/0.3.2/pack.schema.v1_1.json').read_bytes():
    raise RuntimeError('Pack schema v1.1 differs from the specification')
if (mod/'plugin/pack.schema.v1_2.json').read_bytes() != (root/'docs/0.3.2/pack.schema.v1_2.json').read_bytes():
    raise RuntimeError('Pack schema v1.2 differs from the specification')
output=root/'artifacts/build'
output.mkdir(parents=True,exist_ok=True)
with TemporaryDirectory(dir=output) as tmp:
    archive=Path(tmp)/'Fisher-local-WPF.zip'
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
