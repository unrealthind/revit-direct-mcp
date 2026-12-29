from PIL import Image,ImageDraw
from pathlib import Path
out=Path('plugin/Ribbon');out.mkdir(exist_ok=True)
ink='#112335';blue='#69c7ff';red='#ff8279';amber='#ffbc52';green='#50dfaa';gray='#b3c4d7'
def new():
 global im,d
 im=Image.new('RGBA',(256,256));d=ImageDraw.Draw(im)
def xy(p):return tuple(round(v*8) for v in p)
def line(c,*p,w=2.3):d.line(xy(p),fill=c,width=round(w*8),joint='curve')
def dot(c,x,y,r):d.ellipse(xy((x-r,y-r,x+r,y+r)),fill=c)
def box(c,a,b,x,y,r=2):d.rounded_rectangle(xy((a,b,x,y)),8*r,fill=c)
def emit(name):im.resize((32,32),Image.Resampling.LANCZOS).save(out/(name+'.png'))
def pencil(c,x,y):
 line(c,x,y,x+10,y-10,w=5);line(ink,x+7,y-7,x+8,y-6,w=1.5);dot(c,x-2,y+2,1)
for name,col in [('paired',green),('unpaired',gray),('waiting',blue),('offline',red)]:
 for on in (0,1):
  new();dot(ink,10,11,10);dot(col,10,11,9)
  if name=='paired':line(ink,5,11,9,15,15,7)
  if name=='unpaired':line(ink,5,11,15,11)
  if name=='waiting':line(ink,10,5,10,11,14,13)
  if name=='offline':line(ink,6,7,14,15);line(ink,6,15,14,7)
  dot(ink,22,22,10)
  if on:pencil(amber,17,27)
  else:
   dot(gray,22,19,4);dot(ink,22,19,2);box(gray,16,20,28,28);line(ink,22,22,22,26)
  emit(name+str(on))
new();dot(blue,11,9,6);box(blue,2,17,20,28,4);dot(ink,23,20,9);line(green,16,20,30,20,w=3);line(green,23,13,23,27,w=3);emit('PairDirect')
new();box(gray,3,4,19,28);box(ink,6,7,16,25);line(red,10,16,29,16,w=3);line(red,22,9,29,16,22,23,w=3);emit('DisconnectDirect')
new();line(amber,6,24,24,6,w=7);line(ink,17,8,24,15);dot(amber,3,27,1.7);line(blue,13,29,29,29);emit('McpAllow')
new();dot(red,16,16,13);box(ink,10,10,22,22);emit('McpRevoke')
new();box(blue,3,4,29,28,4);box(ink,5,6,27,26);line(blue,5,17,10,17,13,10,18,22,21,15,27,15);emit('McpActivity')
assert len(list(out.glob('*.png')))==13
proof=Image.new('RGB',(6*48,4*44),'#394354')
for y,state in enumerate(['unpaired0','waiting0','paired0','paired1']):
 for x,n in enumerate([state,'PairDirect','DisconnectDirect','McpAllow','McpRevoke','McpActivity']):
  icon=Image.open(out/(n+'.png'));icon.load();assert icon.size==(32,32);proof.paste(icon,(8+x*48,6+y*44),icon)
proof.save('proof.png')
