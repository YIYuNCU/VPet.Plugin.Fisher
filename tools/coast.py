from art import ROOT, ART, grad, render
import random,math
rng=random.Random(71)
R=rng.uniform
s=['<svg xmlns="http://www.w3.org/2000/svg" width="1536" height="1024" viewBox="0 0 768 512">',
   grad('sky','379cde','77d8ff','f8ffff'),grad('sea','217dbb','23c3dd','40d9d2','a4f3e0'),grad('sand','ebbe8a','fff3c3'),grad('post','874c37','4e3d45')]

def path(d,c,a=1):s.append(f'<path d="{d}" fill="{c}" opacity="{a}"/>')
def oval(x,y,w,h,c,a=1):s.append(f'<ellipse cx="{x:.1f}" cy="{y:.1f}" rx="{w:.1f}" ry="{h:.1f}" fill="{c}" opacity="{a}"/>')
def line(x,y,u,v,c,w=1,a=1):s.append(f'<path d="M{x:.1f} {y:.1f}L{u:.1f} {v:.1f}" stroke="{c}" stroke-width="{w}" opacity="{a}"/>')
path('M0 0H768V198H0Z','url(#sky)')
for x,y,k in [(70,153,1),(205,120,.46),(428,169,.52),(737,133,1.26),(345,56,.19)]:
    for dx,dy,r in [(-110,-10,20),(-78,-20,30),(-35,-35,42),(4,-60,55),(58,-28,35),(92,-10,19)]:
        for i in range(14):
            t=i*math.pi/7
            xx=x+(dx+math.cos(t)*r*.7)*k; yy=y+(dy+math.sin(t)*r*.65)*k
            oval(xx,yy,r*k*.6,r*k*.55,'#fffdf7')
        oval(x+dx*k,y+dy*k,r*k,r*k,'#fffdf7')
    oval(x,y,152*k,14*k,'#f6fbff')
    for i in range(28): oval(x+R(-108,108)*k,y+R(-6,5)*k,R(12,40)*k,R(4,10)*k,'#d4edff',.68)
path('M0 197L0 115L87 148L142 138L233 176L280 175L345 198Z','#87c9df')
path('M0 197V152L110 167L177 189L231 191L254 199Z','#5aa3ba')
path('M0 195H768V512H0Z','url(#sea)')
for i in range(2000):
    x=R(0,768);y=R(196,510); k=(y-170)/300
    oval(x,y,R(1,28)*k+2,R(.2,1.6)*k+.2,rng.choice(['#0086b9','#efffff','#ebffff']),R(.07,.38))
for i in range(140):
    y=R(200,408);x=R(0,768);k=R(1,4)
    line(x-k,y,x+k,y,'white',1.3,.92);line(x,y-k,x,y+k,'white',1,.9)
path('M462 199L490 184L534 175L577 147L634 154L678 184L723 198Z','#447595')
for i in range(260):
    x=R(490,687); y=150+abs(x-592)*.42+R(0,9)
    oval(x,y,R(4,13),R(3,8),rng.choice(['#357e7b','#519a73','#83bb66','#aad35c']))
path('M562 156L570 93H589L597 156Z','#fffbe6');path('M562 156L570 93H576L574 156Z','#b7cee0')
path('M566 122L568 105H591L593 122Z M563 149L565 134H595L597 149Z','#ef5b49')
path('M565 95V90H570V76H589V90H594V95Z','#295877');path('M565 77L579 66L594 77Z','#d94536');path('M574 79H585V89H574Z','#fff3ad')
line(579,67,579,59,'#295877',2)
path('M0 351 Q70 390 139 440T375 512H0Z','url(#sand)')
for i in range(140):
    x=R(0,370); y=365+min(x*.65,105+x*.13)
    oval(x,y+R(-8,9),R(2,11),R(1,5),'#fffef0',.65)
path('M0 361L260 307L341 343L83 451L0 437Z','#146984',.45)
for x,y in [(202,327),(328,313),(100,390),(256,285)]:
    path(f'M{x-9} {y}h18v64l-8 3l-10 -3Z','url(#post)');line(x+5,y,x+5,y+58,'#bf8360',3)
    for i in range(8):oval(x,y+65+i*2, R(8,26),.9,'white',.58)
path('M0 303L254 269L339 304L340 322L0 416Z','#764939')
for i in range(13):
    x=254-i*24; y=269+i*3.22; u=339-i*28.4; v=304+i*7.8
    path(f'M{x} {y}L{u} {v}l-27 7.4L{x-23} {y+3}Z',rng.choice(['#f5b76f','#ffc782','#e89b5f','#efaf73']))
    for j in range(9):
        t=R(.05,.93);f=R(0,.68);a=x+(u-x)*f-23*t;b=y+(v-y)*f+4*t
        line(a,b,a+(u-x)*.26,b+(v-y)*.26,'#ac633e',.85,.5)
    line(u,v,u-27,v+7.4,'#ffebad',2)
for x,y in [(327,311),(112,371),(246,270)]:
    path(f'M{x-10} {y}v-32h20v32q-10 7 -20 0Z','#874933');line(x+6,y-32,x+6,y,'#cb8156',5)
    oval(x,y-32,10,4,'#ffd08a');oval(x,y-32,6,2,'#c88655')
    for j in range(3):oval(x,y-18+j*3,12,2,'#ffe7ae')
for x,y,angle,k in [(0,12,.12,1),(0,8,.86,.63),(768,15,2.9,.47)]:
    s.append(f'<g transform="translate({x} {y}) rotate({angle*57.296}) scale({k}  {k if x==0 else -k})">')
    for i in range(19):
        a=i*12;b=a*.003*(a-168); h=82-i*3.5
        path(f'M{a} {b}q32 6 38 {h}q-13 -22 -49 {-h}Z',rng.choice(['#207b65','#37925a','#5cb955']))
    path('M0 -16 Q167 -36 248 60Q172 -10 0 0Z','#165e59');s.append('</g>')
for i in range(100):
    x=R(-10,243);y=R(494,535);d=R(-50,40);h=R(18,97)*(1-x/300)
    path(f'M{x} {y}q0 {-h*.6} {d} {-h}l{10-d} {h}Z',rng.choice(['#328965','#71bd54','#b9e362']))
for x,y in [(28,468),(75,486),(118,476),(143,502),(14,498)]:
    for j in range(5):oval(x+math.cos(j*1.257)*7,y+math.sin(j*1.257)*7,6,6,'#fffbe7')
    oval(x,y,5,5,'#ffb227')
s.append('</svg>')
im=render('Coast',''.join(s),ART/'Coast.png');im.thumbnail((600,400));im.save(ROOT/'docs/images/coast-preview.png')
