from pathlib import Path
from PIL import Image
imgs=sorted(Path('docs/images').glob('07-*-full.png'));out=Image.new('RGB',(980,330*((len(imgs)+1)//2)))
for n,p in enumerate(imgs):
 i=Image.open(p);i.thumbnail((940,620));i.save(str(p).replace('-full.png','.png'));i.thumbnail((490,330));out.paste(i,(490*(n%2),330*(n//2)))
out.save('docs/images/07-overview.png')
