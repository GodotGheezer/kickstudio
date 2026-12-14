"""Draws the KickStudio icon (docs/icon/kickstudio-1024.png). Needs Pillow.

The .ico, .icns and 512 px PNG are made from it with Pillow:
  img.save('src/KickStudio.App/Resources/kickstudio.ico', sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)])
  img.save('docs/releases/kickstudio.icns')
  img.resize((512,512)).save('docs/releases/kickstudio.png')
"""
from PIL import Image, ImageDraw
S=1024
PAL=["#000000","#ffffff","#9f4e44","#6abfc6","#a057a3","#5cab5e","#50459b","#c9d487","#a1683c","#6d5412","#cb7e75","#626262","#898989","#9ae29b","#887ecb","#adadad"]
def base():
    im=Image.new('RGBA',(S,S),(0,0,0,0)); g=ImageDraw.Draw(im)
    g.rounded_rectangle([40,40,S-40,S-40],radius=200,fill='#6c5eb5')   # C64 border
    g.rounded_rectangle([130,130,S-130,S-130],radius=110,fill='#352879') # C64 screen
    return im,g
def bars(g,y0):
    cols=[6,4,14,3,13,7,1,7,13,3,14,4,6]
    layer=Image.new('RGBA',(S,S),(0,0,0,0)); lg=ImageDraw.Draw(layer)
    for i,c in enumerate(cols):
        lg.rectangle([130,y0+i*14,S-131,y0+i*14+13],fill=PAL[c])
    mask=Image.new('L',(S,S),0); ImageDraw.Draw(mask).rounded_rectangle([130,130,S-130,S-130],radius=110,fill=255)
    g._image.paste(layer,(0,0),Image.composite(layer.split()[3],Image.new('L',(S,S),0),mask))
# A chunky pixel K, a cursor and raster bars on the C64 screen colours
K=["XX..XX","XX.XX.","XXXX..","XXX...","XXXX..","XX.XX.","XX..XX"]
im,g=base()
px=58; ox=(S-6*px)//2-40; oy=230
for y,row in enumerate(K):
    for x,c in enumerate(row):
        if c=='X': g.rectangle([ox+x*px,oy+y*px,ox+(x+1)*px-1,oy+(y+1)*px-1],fill='#ffffff')
g.rectangle([ox+7*px,oy+6*px,ox+8*px-1,oy+7*px-1],fill='#887ecb')  # cursor
bars(g,700)
im.save('docs/icon/kickstudio-1024.png')
