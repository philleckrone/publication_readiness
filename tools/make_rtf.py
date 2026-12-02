# -*- coding: utf-8 -*-
# Writes the Publication Readiness user guides (English, Spanish and French) from rtf_text.py:
#     python tools/make_rtf.py
# Lines starting with '# ' are headings; '> ' lines are indented; '!img FILE' embeds a PNG
# from the tools folder, scaled to the page width. Run it BEFORE building the plugin: the
# guides are embedded in it.
import binascii, io, os, re, struct

def esc(s):
    out = []
    for ch in s:
        o = ord(ch)
        if ch in u'\\{}':
            out.append(u'\\' + ch)
        elif o < 128:
            out.append(ch)
        elif o < 256:
            out.append(u"\\'%02x" % o)
        else:
            out.append(u'\\u%d?' % (o if o < 32768 else o - 65536))
    return u''.join(out)

HERE = os.path.dirname(os.path.abspath(__file__))
PAGE_WIDTH_TWIPS = 9360   # 6.5 inches

def picture(name):
    data = io.open(os.path.join(HERE, name), 'rb').read()
    width, height = struct.unpack('>II', data[16:24])   # PNG IHDR
    goal_w = PAGE_WIDTH_TWIPS
    goal_h = int(round(goal_w * height / float(width)))
    hexdata = binascii.hexlify(data).decode('ascii')
    lines = [hexdata[i:i + 128] for i in range(0, len(hexdata), 128)]
    return (u'{\\pict\\pngblip\\picw%d\\pich%d\\picwgoal%d\\pichgoal%d\r\n' % (width, height, goal_w, goal_h)
            + u'\r\n'.join(lines) + u'}\\par')

def rtf(title, lines):
    r = [u'{\\rtf1\\ansi\\ansicpg1252\\deff0\\nouicompat{\\fonttbl{\\f0\\fswiss\\fcharset0 Arial;}}',
         u'\\viewkind4\\uc1',
         u'\\pard\\sa200\\sl276\\slmult1\\f0\\fs28\\b ' + esc(title) + u'\\b0\\fs22\\par']
    for ln in lines:
        if ln.startswith(u'# '):
            r.append(u'\\par')
            r.append(u'\\b ' + esc(ln[2:]) + u'\\b0\\par')
        elif ln.startswith(u'> '):
            r.append(u'\\tab ' + esc(ln[2:]) + u'\\par')
        elif ln.startswith(u'!img '):
            r.append(picture(ln[5:].strip()))
        else:
            r.append(esc(ln) + u'\\par')
    r.append(u'}')
    return u'\r\n'.join(r) + u'\r\n'

from rtf_text import EN, ES, FR

ROOT = os.path.join(HERE, '..')
VERSION = re.search(r'ToolVersion = "([^"]+)"', io.open(os.path.join(ROOT, 'ReadinessPlugin', 'Strings.cs'), encoding='ascii').read()).group(1)

def write(name, title, lines, folder_name='plugin'):
    folder = os.path.join(ROOT, folder_name)
    if not os.path.isdir(folder):
        os.makedirs(folder)
    io.open(os.path.join(folder, name), 'w', encoding='ascii', newline='').write(rtf(title, lines))

write('PublicationReadiness_UserGuide.rtf', u'PUBLICATION READINESS %s (PARATEXT PLUGIN)' % VERSION, EN)
write('PublicationReadiness_UserGuide_sp.rtf', u'PREPARACIÓN PARA LA PUBLICACIÓN %s (COMPLEMENTO DE PARATEXT)' % VERSION, ES)
write('PublicationReadiness_UserGuide_fr.rtf', u'PRÉPARATION À LA PUBLICATION %s (MODULE COMPLÉMENTAIRE DE PARATEXT)' % VERSION, FR)

# The several-projects fork (its own version, Strings.ProjectsToolVersion).
import rtf_text_projects as P
PVERSION = re.search(r'ProjectsToolVersion = "([^"]+)"', io.open(os.path.join(ROOT, 'ReadinessPlugin', 'Strings.cs'), encoding='ascii').read()).group(1)
write('PublicationReadinessProjects_UserGuide.rtf', u'PUBLICATION READINESS (SEVERAL PROJECTS) %s (PARATEXT PLUGIN)' % PVERSION, P.EN, 'plugin_projects')
write('PublicationReadinessProjects_UserGuide_sp.rtf', u'PREPARACIÓN PARA LA PUBLICACIÓN (VARIOS PROYECTOS) %s (COMPLEMENTO DE PARATEXT)' % PVERSION, P.ES, 'plugin_projects')
write('PublicationReadinessProjects_UserGuide_fr.rtf', u'PRÉPARATION À LA PUBLICATION (PLUSIEURS PROJETS) %s (MODULE COMPLÉMENTAIRE DE PARATEXT)' % PVERSION, P.FR, 'plugin_projects')
print('ok')
