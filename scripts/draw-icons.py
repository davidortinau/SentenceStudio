"""Draws the tab icons and the app icon as SVG into the folder named on the command line.

A browser at 1024 x 1024 makes the app icon's PNG files of AppIcon*.svg.
"""
import math,os,sys
os.makedirs(sys.argv[1],exist_ok=True); os.chdir(sys.argv[1])
def svg(body,box=24,w=24,stroke='#000'): return f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{w}" viewBox="0 0 {box} {box}" fill="none" stroke="{stroke}" stroke-width="1.9" stroke-linejoin="round" stroke-linecap="round">{body}</svg>\n'
def gear():
    pts=[]; R,r=10.4,7.6
    for k in range(8):
        a=math.pi/4*k-math.pi/2
        for rad,d in((r,-.285),(R,-.2),(R,.2),(r,.285)):
            pts.append((12+rad*math.cos(a+d),12+rad*math.sin(a+d)))
    return 'M'+' '.join(f'{x:.2f} {y:.2f}' for x,y in pts)+'z'
I={'TabStudy':'M1.6 20.2 10 4.2 15 12.4 17.6 8.3 22.4 20.2z','TabLibrary':'M3.4 3.8h8.6v16.6H3.4zM7.7 3.8v16.6M14 4.9l3.2-.9 4.2 15.5-3.3.9z',
'TabSettings':gear()+'M15.3 12a3.3 3.3 0 1 1-6.6 0 3.3 3.3 0 0 1 6.6 0z','TabSam':'M2.6 4.2h12.6v9.6H8.8l-4 3.4v-3.4H2.6zM18 8.6h3.6v8.2h-2v3.2L15.8 16.8H10.6'}
os.makedirs('tabs',exist_ok=True)
for n,d in I.items(): open(f'tabs/{n}.svg','w').write(svg(f'<path d="{d}"/>'))
# app icon: two peaks of dots; rings are words met, filled ones are known
ORANGE,INK,CREAM,GOLD='#FF7F4D','#200B04','#FFF3E6','#FFD23F'
def icon(bg,ring,known,light,gold):
    s=176; h=s*.866; rad=72; rows=6; peak=600; c=''
    for i in range(rows):            # from the bottom, the lowest row cut by the edge
        y=1024-20-i*h
        for k in range(-9,10):
            x=peak+(i-rows+1)*s/2+k*s
            if not(abs(x-peak)<=(rows-1-i)*s/2+1 or abs(x-72)<=(3-i)*s/2+1 and i<=3): continue
            if x<-rad or x>1024+rad: continue
            col=[known,known,light,ring,ring,ring][i]
            if i<=1: c+=f'<circle cx="{x:.1f}" cy="{y:.1f}" r="{rad}" fill="{col}"/>'
            else: c+=f'<circle cx="{x:.1f}" cy="{y:.1f}" r="{rad-18}" fill="none" stroke="{col}" stroke-width="36"/>'
    return f'<svg xmlns="http://www.w3.org/2000/svg" width="1024" height="1024" viewBox="0 0 1024 1024"><rect width="1024" height="1024" fill="{bg}"/>{c}</svg>'
open('AppIcon.svg','w').write(icon(ORANGE,INK,INK,CREAM,INK))
open('AppIcon-dark.svg','w').write(icon(INK,ORANGE,ORANGE,CREAM,ORANGE))
open('AppIcon-tinted.svg','w').write(icon('#000','#B8B8B8','#FFF','#FFF','#B8B8B8'))
