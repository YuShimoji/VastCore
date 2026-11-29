"""Bake original rooted meadow tufts from curved ribbons into two directional views."""
from pathlib import Path
import json
import sys

import numpy as np
from PIL import Image

if len(sys.argv) not in (2, 3):
    raise SystemExit("Usage: python scripts/bake-meadow-clump.py <atlas.png> [evidence-directory]")
output=Path(sys.argv[1])
evidence=Path(sys.argv[2]) if len(sys.argv)==3 else None
output.parent.mkdir(parents=True,exist_ok=True)
frame=512
resolution=frame*2
sheet=Image.new("RGBA",(frame*2,frame*2))

def tuft(seed,dry):
    rng=np.random.default_rng(seed)
    verts=[]; color=[]; tris=[]
    for i in range(286):
        head=i>=268
        angle=rng.uniform(0,2*np.pi)
        radius=np.sqrt(rng.random())*rng.uniform(.16,.37)
        outward=np.array([np.cos(angle),0,np.sin(angle)])
        side=np.array([-outward[2],0,outward[0]])
        root=outward*radius
        upr=rng.random()
        height= (rng.uniform(.69,1.04) if head else .23+.51*upr+rng.uniform(-.085,.11))
        reach=(rng.uniform(.12,.31) if head else rng.uniform(.24,.58)*(1.12-.28*upr))
        flow=np.array([.19,0,.16])*rng.uniform(.5,1.28)
        base_half_width=rng.uniform(.004,.011) if head else rng.uniform(.008,.023)
        hue=rng.uniform(.79,1.12)
        straw=.78 if head else min(.76,rng.beta(1.65,4.6)*(.47+.92*dry))
        for j,t in enumerate(np.linspace(0,1,8)):
            y=height*(t if head else t*(1.89-.92*t))
            center=root+outward*(reach*t**1.66)+flow*t**1.93+[0,y,0]
            if head:
                width=base_half_width*(.65 if t<.74 else 1.85)*(1.0 if t<.95 else .07)
            else:
                width=base_half_width*(.67+.33*np.sin(t*np.pi))*(1-.97*t**1.9)
            greens=(np.array([62.,75.,34.])*(1-(t**.68))+np.array([135.,141.,75.])*(t**.68))
            strawRgb=(np.array([99.,91.,47.])*(1-t)+np.array([190.,166.,94.])*t)
            lit=(greens*(1-straw)+strawRgb*straw)*hue
            heightLight=.73+.24*min(1,y/.62)
            ambient=.82+.18*np.clip((radius+reach*t)/.53,0,1)
            for sign in (-1,1):
                verts.append(center+side*width*sign)
                color.append(lit*heightLight*ambient*(.93 if sign<0 else 1.07))
            if j:
                k=len(verts)-4
                tris.extend([(k,k+2,k+1),(k+1,k+2,k+3)])
    return np.array(verts,dtype=np.float32),np.array(color,dtype=np.float32),tris

def render(verts,colors,faces,angle,altitude):
    az,el=np.deg2rad([angle,altitude])
    right=np.array([np.cos(az),0,-np.sin(az)])
    view=np.array([np.sin(az)*np.cos(el),np.sin(el),np.cos(az)*np.cos(el)])
    up=np.cross(view,right)
    # Keep the root and the seed heads inside the old side projection's padded 0.14–0.81 × 0.04–0.73 crop.
    u=.50+(verts@right)/2.55
    v=.16+(verts@up)*.53
    pp=np.stack([u*resolution-.5,(1-v)*resolution-.5,verts@view],axis=1)
    depth=np.full((resolution,resolution),-np.inf,dtype=np.float32)
    rgba=np.zeros((resolution,resolution,4),dtype=np.uint8)
    for face0 in faces:
        face=list(face0)
        tri=pp[face]
        a,b,c=tri
        lo=np.maximum(0,np.floor(tri[:,:2].min(axis=0)).astype(int))
        hi=np.minimum(resolution-1,np.ceil(tri[:,:2].max(axis=0)).astype(int))
        if (hi<lo).any():continue
        x0,y0=lo; x1,y1=hi
        yy,xx=np.ogrid[y0:y1+1,x0:x1+1]
        e0=b-a; e1=c-a
        norm=e0[0]*e1[1]-e0[1]*e1[0]
        if abs(norm)<.00001:continue
        w1=((xx-a[0])*e1[1]-(yy-a[1])*e1[0])/norm
        w2=(e0[0]*(yy-a[1])-e0[1]*(xx-a[0]))/norm
        w0=1-w1-w2
        z=a[2]*w0+b[2]*w1+c[2]*w2
        dv=depth[y0:y1+1,x0:x1+1]
        mask=(w0>=0)&(w1>=0)&(w2>=0)&(z>=dv)
        if not mask.any():continue
        dv[mask]=z[mask]
        ca,cb,cc=colors[face]
        rgb=w0[mask,None]*ca+w1[mask,None]*cb+w2[mask,None]*cc
        light=.90+.14*np.clip((z[mask]+.31)/.62,0,1)
        rgba[y0:y1+1,x0:x1+1,:3][mask]=(rgb*light[:,None]).clip(0,255)
        rgba[y0:y1+1,x0:x1+1,3][mask]=255
    return Image.fromarray(rgba).resize((frame,frame),Image.Resampling.LANCZOS)

stats=[]
for row,(seed,dry) in enumerate(((1786,.22),(2358,.57))):
    mesh=tuft(seed,dry)
    for col,(azimuth,elevation) in enumerate(((28,8),(118,27))):
        image=render(*mesh,azimuth,elevation)
        sheet.paste(image,(col*frame,row*frame))
        stat=np.asarray(image)
        positive=stat[:,:,3]>86
        stats.append({"seed":seed,"azimuth":azimuth,"elevation":elevation,
                      "alphaAt0p34":float(positive.mean()),
                      "alphaWithinProjectionCrop":float(positive[138:474,70:412].mean()),
                      "rgbMedian":np.median(stat[:,:,:3][positive],axis=0).tolist()})
sheet.save(output,optimize=True)
if evidence is not None:
    evidence.mkdir(parents=True,exist_ok=True)
    preview=Image.new("RGB",sheet.size,"#192a1e")
    preview.paste(sheet,(0,0),sheet)
    preview.resize((900,900),Image.Resampling.LANCZOS).save(evidence/"atlas-proof.jpg",quality=95)
    (evidence/"atlas-receipt.json").write_text(json.dumps(stats,indent=2),encoding="utf-8")
