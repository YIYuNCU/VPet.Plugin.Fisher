"""Rebuild original vector assets locally. Requires resvg-py and Pillow."""
from pathlib import Path
import io, sys, random, math
from PIL import Image
ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'tools/.deps'))
import resvg_py
ART=ROOT/'VPet.Plugin.Fisher/Art'
SRC=ROOT/'art-src'
SRC.mkdir(exist_ok=True)
(ART/'Fish').mkdir(exist_ok=True)


def render(name, svg, output):
    (SRC/(name+'.svg')).write_text(svg,encoding='utf8')
    raw=resvg_py.svg_to_bytes(svg_string=svg)
    output.write_bytes(raw)
    return Image.open(io.BytesIO(raw)).convert('RGBA')


def grad(name,*colors):
    stops=''.join(f'<stop offset="{i/(len(colors)-1):.3f}" stop-color="#{c}"/>' for i,c in enumerate(colors))
    return f'<linearGradient id="{name}" x2="0" y2="100%">{stops}</linearGradient>'

# Body depth, dorsal color, flank, fin, distinctive marking, silhouette
styles='''23 49738c b8e9f7 7895b7 stripe fork
40 65768b b9c7ce b69276 scale round
32 466b6b 92b591 658c71 scale fork
39 a65032 ffc55a e57139 scale round
17 665040 c6a276 8b654b spots eel
38 506836 bbc672 91a948 bars spine
34 fbf3da fffdf1 e5533d patches round
42 fa83a3 ffd4de f795b4 petals veil
31 789bdd f6ffff 9adcef stars veil
37 ff889f fff1e0 fbb9c1 petals crown
24 406990 7bd4e4 f28859 bars fork
25 355779 9bbce3 fa6958 stripe spine
19 48584f bacd99 a9a85a stripe fork
25 497765 a0c3a1 f4cb55 sun fork
16 885a44 eabe78 d28a47 bars eel
29 407f82 b4dbd1 b17179 trout fork
31 4a6994 c3e0f9 e98571 spots round
33 ac341b f58430 f4bd42 maple spine
28 934536 ffba45 ff9436 stars veil
35 b82126 f96926 ffba32 maple crown
21 1d589c a8d9ed 6499ca spots fork
25 265e8a a9eef4 f4c837 stripe fork
26 345c79 91b9bf 66889c scale round
46 61684a cbbc6c d49143 spots puff
39 ff5a16 ff972e ff731b clown round
39 b54262 ff9989 e34b61 spots spine
33 143f83 6096c6 ffc430 stripe blade
44 48728b 93c5d5 426481 scale disk
22 6751ac 68ebf1 c492fe stars wing
31 152882 198ecb 23cddd stars sail'''.splitlines()


def fish(index,style):
    h,back,mid,fin,mark,form=style.split(); h=int(h)
    ink='#243b52'; light='#fffcee'; accent='#'+fin
    def path(d,fill='url(#fin)',stroke=ink,w=2.6):
        return f'<path d="{d}" fill="{fill}" stroke="{stroke}" stroke-width="{w}"/>'
    def dot(x,y,r,color):
        return f'<circle cx="{x}" cy="{y}" r="{r}" fill="{color}"/>'
    body=f'M27 84 Q39 {81-h} 92 {80-h} C137 {79-h} 157 76 185 74 L185 88 C148 87 130 {81+h} 86 {81+h} Q39 {81+h} 27 84Z'
    if form in ('disk','puff'):
        body='M39 82 C39 24 109 17 144 50 Q162 80 144 112 C114 150 39 136 39 82Z'
    if form=='eel': body='M24 84 Q45 57 119 69 Q180 81 209 54 Q236 49 222 69 Q195 98 132 96 Q35 104 24 84Z'
    s='<svg xmlns="http://www.w3.org/2000/svg" width="480" height="320" viewBox="0 0 240 160" stroke-linecap="round" stroke-linejoin="round">'
    s+='<defs>'+grad('body',back,mid,'fffbee')+grad('fin',fin,mid,fin)+f'<clipPath id="shape">{path(body)}</clipPath></defs>'
    s+='<g transform="translate(36 19) scale(.83)" >' if form=='sail' else '<g>'
    if form=='sail': s+=path('M35 78 L-35 82 L38 89Z')
    if form=='disk':
        s+=path('M108 46 Q125 8 143 7 L140 64 M110 114 Q123 148 142 153 L141 104 M136 50 Q190 80 136 112Z')
    elif form=='puff': s+=path('M139 74 Q194 41 184 80 Q194 121 139 89Z')
    elif form!='eel':
        tail={'round':'M173 76 Q204 42 220 53 Q230 68 215 81 Q231 99 218 112 Q202 119 173 86Z',
              'blade':'M171 80 L228 24 Q197 80 228 136 L171 85Z',
              'veil':'M166 75 Q192 22 233 35 Q217 39 215 59 Q211 77 197 81 Q222 87 232 130 C202 115 197 150 166 86Z'}
        s+=path(tail.get('veil' if form=='crown' else 'blade' if form=='sail' else form,'M170 77 Q201 54 224 49 L207 81 L224 114 Q201 111 170 86Z'))
        s+=path('M184 81 L208 64 M184 83 L208 101','none','#ffffff88',2)
        top=80-h
        dorsal=f'M67 {top+12} Q97 {top-23} 123 {top-12} L115 {top-4} Q138 {top-8} 149 70Z'
        if form in ('spine','crown','sail'): dorsal='M60 59 L86 18 L90 30 L108 11 L108 28 L131 18 L128 35 L150 32 L141 45 L166 50 L160 73Z'
        s+=path(dorsal)+path(f'M96 {77+h} Q120 {111+h} 130 {94+h} L123 {69+h}Z')
    s+=path(body,'url(#body)')+ '<g clip-path="url(#shape)">'
    if mark in ('stripe','trout'): s+=path('M32 76 Q108 75 188 81','none','#fd899a' if mark=='trout' else light,7 if mark=='trout' else 3)
    if mark in ('trout','spots','sun'):
        for j in range(12): s+=dot(82+j*8,69-(j%2)*11,2 if mark=='trout' else 3,'#254361')
        if mark=='sun': s+=dot(86,80,9,'#ffbe27')
    if mark=='scale':
        for j in range(3):
            for i in range(6): s+=path(f'M{81+i*14+j%2*6} {55+j*12} q10 6 0 12','none','#ffffff88',1.8)
    if mark in ('clown','bars'):
        for x in ([63,109,154] if mark=='clown' else range(73,185,20)):
            d=f'M{x} 31 q-18 39 2 95' if mark=='clown' else f'M{x} 39 l-6 38'
            if mark=='clown': s+=path(d,'none',ink,24)
            s+=path(d,'none',light if mark=='clown' else '#21364e99',17 if mark=='clown' else 8)
    if mark=='patches':
        for x,y,r in [(50,46,22),(95,57,19),(113,47,19),(145,82,13),(168,60,14)]:s+=dot(x,y,r,accent)
    if mark in ('stars','petals','maple'):
        for x,y,r in [(93,66,1),(122,82,.7),(145,67,.6),(77,51,.55),(105,90,.5)]:
            s+=f'<g transform="translate({x} {y}) scale({r})">'
            if mark=='petals':
                for a in range(0,360,72): s+=f'<ellipse cy="-7" rx="4" ry="7" fill="#ff728f" transform="rotate({a})"/>'
                s+=dot(0,0,3,'#ffe283')
            elif mark=='maple': s+=path('M0 -14 L4 -4 L12 -9 L8 1 L14 4 L2 8 L0 14 L-2 8 L-14 4 L-8 1 L-12 -9 L-4 -4Z','#ffe276','none')
            else: s+=path('M0 -12 Q1 -1 9 0 Q1 1 0 12 Q-1 1 -9 0 Q-1 -1 0 -12',light,'none')
            s+='</g>'
    s+=path(f'M46 69 Q76 {67-h} 124 {91-h}','none','#ffffff80',4)+'</g>'+path(body,'none')
    if form=='wing':s+=path('M77 87 Q112 26 194 16 Q189 57 77 87Z')+path('M80 85 L175 31 M80 85 L157 48','none',light,2)
    else:s+=path('M75 87 Q100 80 108 100 Q88 110 75 87Z')+path('M80 89 L97 96','none',light,1.6)
    x=61 if form in ('disk','puff') else 50
    s+=dot(x,76,10,ink)+dot(x-2,73,4,'white')+dot(x+3,80,2,'#70dbee')+dot(x+2,90,4,'#fc978a')
    s+=path(f'M{x-20} 86 q5 5 10 0','none',ink,2)
    if index in (3,4,6,8,9,14):s+=path('M34 89 Q14 89 13 104 M36 90 Q23 102 32 107','none',ink,2)
    if form=='crown':s+=path('M38 47 L26 27 L46 34 L51 16 L60 33 L76 21 L69 44Z','#ffd45f')+dot(52,36,4,'#f04b46')
    return s+'</g></svg>'


def draw_fish():
    page=Image.new('RGB',(1000,5*116),'#eef7f5')
    for i,style in enumerate(styles):
        image=render(f'fish-{i:02}',fish(i,style),ART/'Fish'/f'{i:02}.png')
        thumb=image.resize((168,112), Image.Resampling.LANCZOS)
        page.paste(thumb,(i%6*166,i//6*116),thumb)
    page.save(ROOT/'docs/images/fish-preview.png')

if __name__=='__main__': draw_fish()


def icon():
    koi=fish(6,styles[6]).split('>',1)[1].removesuffix('</svg>')
    svg='''<svg xmlns="http://www.w3.org/2000/svg" width="512" height="512" viewBox="0 0 256 256">
    <circle cx="128" cy="128" r="121" fill="#284b65"/><circle cx="128" cy="128" r="114" fill="#7de0d4"/>
    <circle cx="128" cy="128" r="107" fill="#fff4d4"/>
    <path d="M19 125Q41 182 68 169Q53 148 79 125Q72 187 146 166T232 112Q254 207 151 237Q49 254 19 125Z" fill="#44c7d5" stroke="white" stroke-width="5"/>
    <path d="M62 209Q144 230 209 186Q145 261 62 209" fill="#397aa5"/>
    <path d="M61 38Q50 48 55 62L87 163" stroke="#294e68" fill="none" stroke-width="4"/>
    <g transform="rotate(-14 60 78)"><rect x="49" y="52" width="22" height="51" rx="11" fill="#fa5c40" stroke="#294e68" stroke-width="4"/><path d="M51 74H69V85H51Z" fill="white"/></g>
    <g transform="translate(12 36) rotate(24 112 80) scale(.96)">'''+koi+'''</g>
    <path d="M181 39Q183 55 195 54Q182 58 181 69Q179 57 165 54Q178 53 181 39" fill="#f3ad21"/>
    <circle cx="45" cy="152" r="9" fill="#76e3ff" stroke="white" stroke-width="4"/></svg>'''
    render('icon',svg,ROOT/'VPet.Plugin.Fisher/1350_桌宠钓鱼日记/icon.png')

if __name__=='__main__': icon()
