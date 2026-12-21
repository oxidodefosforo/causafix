"""
CausaFixIt ribbon icons (source of truth). Each tool gets a pictogram that says what it does:
coloured rounded tile (the tool colour), white drawing, amber (#F2B53A) for the key part.
16 px versions use thicker strokes and drop fine details. Excel Link keeps its "XL" letters.

    python tools/icons/make_icons.py            # writes src/CausaFix.Addin/Assets/Icons/<Key>16.png / <Key>32.png
    python tools/icons/make_icons.py --preview  # also writes preview images to tools/icons/preview/

Requires: pip install cairosvg pillow.  Add a new tool: add its drawing in icons() / sub_icons(), its key in KEYS,
and IconImage = "<Key>" in its CommandSpec.
"""
import os, sys
HERE=os.path.dirname(os.path.abspath(__file__))
import cairosvg, io
from PIL import Image, ImageDraw, ImageFont
W="#FFFFFF"; A="#F2B53A"
def tile(c): return f'<rect x="0.5" y="0.5" width="31" height="31" rx="6" fill="{c}"/>'
def svg(body,c): return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32" width="32" height="32">{tile(c)}{body}</svg>'
def icons(small):
    k=1.35 if small else 1.0   # thicker strokes at 16 px
    s=lambda w: w*k
    I={}
    # Excel Link: keeps its letters (the only text icon)
    c="#217346"
    I["Excel Link"]=(c,f'''<text x="16" y="{20.5 if small else 19.5}" text-anchor="middle" font-family="Segoe UI, Liberation Sans, Arial, sans-serif" font-weight="bold" font-size="{15 if small else 14}" fill="{W}">XL</text>
      <rect x="4" y="25" width="24" height="{2.6 if small else 2.2}" fill="{A}"/>''')
    # Room & Zone Data: a room on the plan and the elements in it get its data (location pin)
    c="#2E7D5B"
    I["Room & Zone\nData"]=(c,f'''<rect x="5" y="9" width="13" height="17" fill="{W}" opacity="0.28"/>
      <path d="M4.5 8.5 H27.5 V26.5 H4.5 Z M18 8.5 V15 M18 20 V26.5" stroke="{W}" stroke-width="{s(2)}" fill="none" stroke-linejoin="round"/>
      <path d="M11.5 23.5 C8 18.8 6.6 16.6 6.6 14.4 A4.9 4.9 0 0 1 16.4 14.4 C16.4 16.6 15 18.8 11.5 23.5 Z" fill="{A}" stroke="{c}" stroke-width="0.8"/>
      <circle cx="11.5" cy="14.4" r="{1.9 if small else 1.8}" fill="{c}"/>
      <circle cx="23" cy="13" r="{s(1.6)}" fill="{W}"/><circle cx="23" cy="22" r="{s(1.6)}" fill="{W}"/>''')
    # Project Setup: a stack of sheets, a plan placed in a viewport, title block strip
    c="#5B4B8A"
    I["Project\nSetup"]=(c,f'''<rect x="8" y="4.5" width="20" height="15" rx="1" fill="#C9C0E0"/>
      <rect x="4" y="9" width="21" height="16.5" rx="1" fill="{W}"/>
      <rect x="20.5" y="9" width="4.5" height="16.5" fill="{A}"/>
      <rect x="7" y="12" width="11" height="10.5" fill="none" stroke="{c}" stroke-width="{s(1.5)}"/>
      <path d="M12.5 12 V17.5 H18" stroke="{c}" stroke-width="{s(1.3)}" fill="none"/>''')
    # Project Cleanup: broom + sparkles
    c="#B03A2E"
    sp=lambda x,y,r: f'<path d="M{x} {y-r} Q{x} {y} {x+r} {y} Q{x} {y} {x} {y+r} Q{x} {y} {x-r} {y} Q{x} {y} {x} {y-r} Z" fill="{A}"/>'
    I["Project\nCleanup"]=(c,f'''<line x1="26" y1="4.5" x2="16.5" y2="16" stroke="{W}" stroke-width="{s(2.4)}" stroke-linecap="round"/>
      <path d="M13 13.5 L20 19.5 L15.5 27 L5 21 Z" fill="{W}"/>
      {'' if small else f'<path d="M11 21 L14.5 17.3 M9 20 L12.8 15.8 M13.5 23 L17 18.8" stroke="{c}" stroke-width="1"/>'}
      {sp(25,22,3.6)}{sp(7.5,8.5,2.6)}{'' if small else sp(26.5,28.2,1.8)}''')
    # Keynote Manager: keynote list + keynote tag with leader
    c="#6A4C93"
    I["Keynote\nManager"]=(c,f'''<rect x="5" y="4.5" width="14" height="19" rx="1.2" fill="{W}"/>
      <path d="M8 9 H16 M8 13 H16 M8 17 H13" stroke="{c}" stroke-width="{s(1.4)}" stroke-linecap="round"/>
      <rect x="15" y="17" width="13" height="8.5" rx="1" fill="{A}" stroke="{c}" stroke-width="1"/>
      <path d="M17.5 21.2 H25.5" stroke="{c}" stroke-width="{s(1.6)}" stroke-linecap="round"/>
      <path d="M15 25.5 L9 28.5" stroke="{W}" stroke-width="{s(1.4)}"/><circle cx="8.5" cy="28.6" r="1.6" fill="{W}"/>''')
    # View Range Visualizer: top / cut / bottom planes (cut highlighted)
    c="#1F7A3A"
    pl=lambda y,fill,stroke: f'<path d="M4 {y} L16 {y-4.5} L28 {y} L16 {y+4.5} Z" fill="{fill}" stroke="{stroke}" stroke-width="{s(1.5)}" stroke-linejoin="round"/>'
    I["View Range\nVisualizer"]=(c,pl(9,"none",W)+pl(16.5,A,A)+pl(24,"none",W)+(f'<path d="M4 9 V24 M28 9 V24" stroke="{W}" stroke-width="0.8" stroke-dasharray="1.5 1.5" opacity="0.8"/>' if not small else ''))
    # Connect Conduits: two picked ends joined by an elbow
    c="#B5541B"
    I["Connect\nConduits"]=(c,f'''<path d="M4 23 H12 A9 9 0 0 0 21 14 V4.5" stroke="{W}" stroke-width="{s(4.6)}" fill="none"/>
      {'' if small else f'<path d="M4 23 H12 A9 9 0 0 0 21 14 V4.5" stroke="{c}" stroke-width="0.8" fill="none" stroke-dasharray="2 2"/>'}
      <circle cx="5" cy="23" r="{s(2.8)}" fill="{A}" stroke="{c}" stroke-width="1"/><circle cx="21" cy="5.5" r="{s(2.8)}" fill="{A}" stroke="{c}" stroke-width="1"/>
      <path d="M12 23 A9 9 0 0 0 21 14" stroke="{A}" stroke-width="{s(1.6)}" fill="none" transform="translate(3.2 3.2)" opacity="0"/>''')
    # Batch Connect: a rack of conduits offset together
    c="#7A4A2A"
    I["Batch Connect\n(Advanced)"]=(c,''.join(f'<path d="M5 {y} H11 L18 {y-7} H29" stroke="{W}" stroke-width="{s(2.6)}" fill="none" stroke-linejoin="round"/><circle cx="4.5" cy="{y}" r="{s(2)}" fill="{A}"/>' for y in (14.5,20.5,26.5)))
    return I
def png(svgtext,size): return Image.open(io.BytesIO(cairosvg.svg2png(bytestring=svgtext.encode(),output_width=size,output_height=size))).convert("RGBA")
big=icons(False); sm=icons(True)
KEYS={"Room & Zone\nData":"RoomZone","Project\nSetup":"ProjectSetup","Project\nCleanup":"ProjectCleanup","Keynote\nManager":"KeynoteManager",
      "View Range\nVisualizer":"ViewRange","Connect\nConduits":"ConnectConduits","Batch Connect\n(Advanced)":"BatchConnect","From Profile...":"FromProfile"}
OUT=os.path.join(HERE,"..","..","src","CausaFix.Addin","Assets","Icons"); os.makedirs(OUT,exist_ok=True)
PREVIEW="--preview" in sys.argv
PV=os.path.join(HERE,"preview"); os.makedirs(PV,exist_ok=True) if PREVIEW else None
for n,(c,b) in big.items():
    if n not in KEYS: continue
    png(svg(b,c),32).save(os.path.join(OUT,KEYS[n]+"32.png")); png(svg(sm[n][1],c),16).save(os.path.join(OUT,KEYS[n]+"16.png"))
# --- ribbon mockup at real size, then the whole image scaled x2 for screen readability
try: F=ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",11); FB=ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",11)
except: F=FB=ImageFont.load_default()
groups=[("Data",["Excel Link","Room & Zone\nData"]),("Documentation",["Project\nSetup","Project\nCleanup","Keynote\nManager"]),("Views",["View Range\nVisualizer"]),("Conduit Modeling",["Connect\nConduits","Batch Connect\n(Advanced)"])]
colw=78; H=118
Wd=sum(len(g[1])*colw+10 for g in groups)+10
img=Image.new("RGB",(Wd,H),"#F5F6F7"); d=ImageDraw.Draw(img); x=8
for g,items in groups:
    x0=x
    for n in items:
        c,b=big[n]; ic=png(svg(b,c),32); img.paste(ic,(x+(colw-32)//2,8),ic)
        for i,l in enumerate(n.split("\n")):
            tw=d.textlength(l,font=F); d.text((x+(colw-tw)/2,46+i*14),l+(" ▾" if n=="Project\nSetup" and i==1 else ""),fill="#222",font=F)
        x+=colw
    tw=d.textlength(g,font=F); d.text((x0+(x-x0-tw)/2,96),g,fill="#444",font=F)
    d.line([(x+4,6),(x+4,H-6)],fill="#D0D3D6"); x+=10
if PREVIEW: img.resize((img.width*2,img.height*2),Image.LANCZOS).save(os.path.join(PV,"ribbon_x2.png"))
# --- gallery: each icon large (128) + 32 + 16 real size, with its meaning
mean={"Excel Link":"Keeps its XL letters (approved exception)","Room & Zone\nData":"Room on the plan: elements inside get its data","Project\nSetup":"Sheets with views placed + title block","Project\nCleanup":"Broom: sweep unused items","Keynote\nManager":"Keynote list + keynote tag","View Range\nVisualizer":"Top / Cut (amber) / Bottom planes","Connect\nConduits":"Two picked ends joined by an elbow","Batch Connect\n(Advanced)":"A whole rack offset at once"}
F2=ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",15); F2B=ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",16)
cw=300; rows=2; cols=4
gal=Image.new("RGB",(cols*cw,rows*240+10),"white"); d=ImageDraw.Draw(gal)
for i,n in enumerate(big):
    cx=(i%cols)*cw; cy=(i//cols)*240+10; c,b=big[n]
    L=png(svg(b,c),128); gal.paste(L,(cx+20,cy),L)
    m=png(svg(b,c),32); gal.paste(m,(cx+170,cy+30),m)
    s16=png(svg(sm[n][1],c),16); gal.paste(s16,(cx+215,cy+38),s16)
    d.text((cx+168,cy+70),"32 px   16 px",fill="#888",font=ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",11))
    d.text((cx+20,cy+140),n.replace("\n"," "),fill="#111",font=F2B)
    import textwrap
    for j,l in enumerate(textwrap.wrap(mean[n],32)): d.text((cx+20,cy+165+j*19),l,fill="#555",font=F2)
if PREVIEW: gal.save(os.path.join(PV,"gallery.png"))
# --- Project Setup dropdown entries
def sub_icons(small):
    k=1.35 if small else 1.0; s=lambda w: w*k
    xl=icons(small)["Excel Link"]
    c="#5B4B8A"
    prof=(c,f'''<path d="M7 4.5 H20 L25 9.5 V27.5 H7 Z" fill="{W}"/><path d="M20 4.5 V9.5 H25" fill="#C9C0E0"/>
      <path d="M10.5 14 L12 15.5 L14.5 12.5 M10.5 20 L12 21.5 L14.5 18.5" stroke="{A}" stroke-width="{s(1.6)}" fill="none" stroke-linecap="round" stroke-linejoin="round"/>
      <path d="M16.5 14 H22 M16.5 20 H22" stroke="{c}" stroke-width="{s(1.5)}" stroke-linecap="round"/>''')
    return {"From Excel...":xl,"From Profile...":prof}
sb=sub_icons(False); ss=sub_icons(True)
dd=Image.new("RGB",(250,150),"#F5F6F7"); d=ImageDraw.Draw(dd)
c,b=icons(False)["Project\nSetup"]; ic=png(svg(b,c),32); dd.paste(ic,(24,8),ic)
d.text((14,46),"Project",fill="#222",font=F); d.text((14,60),"Setup ▾",fill="#222",font=F)
d.rectangle([10,80,200,140],fill="white",outline="#B8BCC0")
for i,n in enumerate(sb):
    y=88+i*26
    if i==0: d.rectangle([11,y-4,199,y+20],fill="#DCEBF7")
    c,b=sb[n]; im=png(svg(b,c),16); dd.paste(im,(18,y),im); d.text((44,y+1),n,fill="#222",font=F)
if PREVIEW: dd.resize((dd.width*2,dd.height*2),Image.LANCZOS).save(os.path.join(PV,"dropdown_x2.png"))
for n,(c,b) in sb.items():
    if n in KEYS: png(svg(b,c),32).save(os.path.join(OUT,KEYS[n]+"32.png")); png(svg(ss[n][1],c),16).save(os.path.join(OUT,KEYS[n]+"16.png"))
big2=Image.new("RGB",(330,150),"white"); d=ImageDraw.Draw(big2)
for i,n in enumerate(sb):
    c,b=sb[n]; L=png(svg(b,c),96); big2.paste(L,(15+i*165,10),L); d.text((15+i*165,115),n,fill="#111",font=F2B)

