"""Draws the tab icons and the app icon as SVG into the folder named on the command line.

A browser at 1024 x 1024 makes the app icon's PNG files of AppIcon*.svg, and at 64 x 64 on no background
the web's favicon.png of favicon.svg. MAUI makes its own of appicon.svg, appiconfg.svg and splash.svg
(src/SentenceStudio.AppLib/Resources).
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
# The app icon as the brand sheet has it: ten dots, the top one yolk, on the ink. Measured on the sheet.
INK, PERSIMMON, YOLK = '#2A0F05', '#FF7F4D', '#FFD23F'


def dots(persimmon, yolk):
    out = ''
    for row in range(4):
        for k in range(row + 1):
            x, y = 512 + (k - row / 2) * 189.6, 244 + row * 179.9
            out += f'<circle cx="{x:.1f}" cy="{y:.1f}" r="80.4" fill="{persimmon if row else yolk}"/>'
    return out


def picture(size, back, inner, corner=0):
    ground = f'<rect width="1024" height="1024" rx="{corner}" fill="{back}"/>' if back else ''
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" viewBox="0 0 1024 1024">'
            f'{ground}{inner}</svg>')


open('AppIcon.svg', 'w').write(picture(1024, INK, dots(PERSIMMON, YOLK)))
open('AppIcon-tinted.svg', 'w').write(picture(1024, '#000', dots('#B8B8B8', '#FFF')))
# The launch screen has the same mountain, at half its room, on the page's colour.
half = f'<g transform="translate(256 256) scale(.5)">{dots(PERSIMMON, YOLK)}</g>'
open('LaunchLogo.svg', 'w').write(picture(400, '#1F0B04', half))
# A browser does not round an icon; the sheet has the corner.
open('favicon.svg', 'w').write(picture(64, INK, dots(PERSIMMON, YOLK), corner=235.5))
# MAUI puts the ground and the dots together, and Android moves them apart.
open('appicon.svg', 'w').write(picture(1024, INK, '') + '\n')
open('appiconfg.svg', 'w').write(picture(1024, None, dots(PERSIMMON, YOLK)) + '\n')
open('splash.svg', 'w').write(picture(400, None, half) + '\n')
