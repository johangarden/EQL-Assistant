# build-travel.py — data/travel.json for the Tools window's Travel page.
#
#   python -I -X utf8 tools/data-sweeps/build-travel.py "<game folder>"
#
# WHERE THE ZONE GRAPH COMES FROM: the game's own map files (<game>/maps/<zone>[_N].txt). A zone line
# is a point label "to_<Zone>" ("P x, y, z, r, g, b, size, label"), a dock says "(boat_or_translocator)"
# / "(translocator)", a click says "(click)" or "portal_to_". Map points are the /loc negated (x, y),
# so a label gives the spot to stand on as well. The idea of reading the graph off the maps, and the
# corrections below (Timorous Deep's firepots and docks, East Freeport's dock, Veeshan's Peak's
# click-out), are the community edition of EQ Legends Companion's (kaltinril/everquest-companion,
# src/shared/zoneTravel.ts + seamFixes.ts, the fork's own MIT work) — rewritten here, not copied.
#
# WHERE A PORT LANDS: spells_us.txt in the same folder — field 4 of a row is the zone it teleports to,
# effect slots 1-3 the landing X, Y, Z (Ring of the Combines: dreadlands 2484, 7717, 1051), the class
# levels and the cast time are in the same row. The names are the game's ("Ring of Butcherblock").
#
# Re-run after a patch that adds zones; read what it prints (labels it could not place).
import io, json, os, re, sys, collections

GAME = sys.argv[1]
MAPS = os.path.join(GAME, 'maps')
ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))

# stem: (the name the log prints in "You have entered X.", era, [other names: map labels + what players type])
Z = collections.OrderedDict([
    ('akanon', ("Ak'Anon", 'classic', [])),
    ('arena', ('The Arena', 'classic', [])),
    ('befallen', ('Befallen', 'classic', [])),
    ('beholder', ('The Gorge of King Xorbb', 'classic', ['Beholder', 'Gorge'])),
    ('blackburrow', ('Blackburrow', 'classic', ['BB'])),
    ('butcher', ('Butcherblock Mountains', 'classic', ['Butcherblock', 'Butcher', 'BBM'])),
    ('cauldron', ("Dagnor's Cauldron", 'classic', ['Cauldron'])),
    ('cazicthule', ('Temple of Cazic-Thule', 'classic', ['Cazic-Thule', 'Cazic Thule', 'CT'])),
    ('commons', ('West Commonlands', 'classic', ['West Commons', 'WC'])),
    ('crushbone', ('Clan Crushbone', 'classic', ['Crushbone', 'CB'])),
    ('eastkarana', ('The Eastern Plains of Karana', 'classic', ['East Karana', 'EK'])),
    ('ecommons', ('East Commonlands', 'classic', ['East Commons', 'EC'])),
    ('erudnext', ('Erudin', 'classic', [])),
    ('erudnint', ('Erudin Palace', 'classic', [])),
    ('erudsxing', ("Erud's Crossing", 'classic', [])),
    ('everfrost', ('Everfrost Peaks', 'classic', ['Everfrost'])),
    ('fearplane', ('The Plane of Fear', 'classic', ['Fear'])),
    ('feerrott', ('The Feerrott', 'classic', ['Feerott'])),
    ('felwithea', ('Northern Felwithe', 'classic', ['North Felwithe', 'Felwithe'])),
    ('felwitheb', ('Southern Felwithe', 'classic', ['South Felwithe'])),
    ('freporte', ('East Freeport', 'classic', ['Freeport', 'EFP'])),
    ('freportn', ('North Freeport', 'classic', ['NFP'])),
    ('freportw', ('West Freeport', 'classic', ['WFP'])),
    ('gfaydark', ('The Greater Faydark', 'classic', ['GFay'])),
    ('grobb', ('Grobb', 'classic', [])),
    ('gukbottom', ('The Ruins of Old Guk', 'classic', ['Lower Guk', 'Old Guk', 'Guk Bottom'])),
    ('guktop', ('The City of Guk', 'classic', ['Upper Guk', 'Guk Top'])),
    ('halas', ('Halas', 'classic', [])),
    ('hateplane', ('The Plane of Hate', 'classic', ['Hate'])),
    ('highkeep', ('High Keep', 'classic', ['HHK'])),
    ('highpass', ('Highpass Hold', 'classic', ['HHP'])),
    ('hole', ('The Ruins of Old Paineel', 'classic', ['The Hole', 'Hole', 'Old Paineel'])),
    ('innothule', ('Innothule Swamp', 'classic', ['Inno'])),
    ('kaladima', ('South Kaladim', 'classic', ['Kaladim'])),
    ('kaladimb', ('North Kaladim', 'classic', [])),
    ('kedge', ('Kedge Keep', 'classic', [])),
    ('kerraridge', ('Kerra Isle', 'classic', ['Kerra Ridge'])),
    ('kithicor', ('Kithicor Forest', 'classic', ['Kith'])),
    ('lakenerius', ('Lake Nerius', 'classic', [])),
    ('lakerathe', ('Lake Rathetear', 'classic', ['Lake Rathe'])),
    ('lavastorm', ('The Lavastorm Mountains', 'classic', ['Lavastorm'])),
    ('lfaydark', ('The Lesser Faydark', 'classic', ['LFay'])),
    ('mistmoore', ('The Castle of Mistmoore', 'classic', ['Mistmoore', 'MM'])),
    ('misty', ('Misty Thicket', 'classic', ['Misty'])),
    ('najena', ('Najena', 'classic', [])),
    ('nektropos', ('Nektropos Castle', 'classic', ['Castle Nektropos'])),
    ('nektulos', ('Nektulos Forest', 'classic', ['Nek'])),
    ('neriaka', ('Neriak - Foreign Quarter', 'classic', ['Neriak', 'Neriak Foreign Quarter'])),
    ('neriakb', ('Neriak - Commons', 'classic', ['Neriak Commons'])),
    ('neriakc', ('Neriak - Third Gate', 'classic', ['Neriak Third Gate'])),
    ('newsebexp', ('New Sebilis Expedition', 'classic', ['New Sebilis', 'NSE'])),
    ('northkarana', ('The Northern Plains of Karana', 'classic', ['North Karana', 'NK'])),
    ('nro', ('The Northern Desert of Ro', 'classic', ['North Ro', 'NRo'])),
    ('oasis', ('The Oasis of Marr', 'classic', ['Oasis'])),
    ('oggok', ('Oggok', 'classic', [])),
    ('oot', ('The Ocean of Tears', 'classic', ['OOT'])),
    ('paineel', ('Paineel', 'classic', [])),
    ('paw', ('The Lair of the Splitpaw', 'classic', ['Splitpaw', 'Paw'])),
    ('permafrost', ('Permafrost Keep', 'classic', ['Permafrost', 'Perma'])),
    ('qcat', ('The Qeynos Aqueduct System', 'classic', ['Qeynos Aquaduct System', 'Qeynos Catacombs', 'Qcat'])),
    ('qey2hh1', ('The Western Plains of Karana', 'classic', ['West Karana', 'WK'])),
    ('qeynos', ('South Qeynos', 'classic', ['Qeynos', 'SQ'])),
    ('qeynos2', ('North Qeynos', 'classic', ['NQ'])),
    ('qeytoqrg', ('Qeynos Hills', 'classic', ['QH'])),
    ('qrg', ('Surefall Glade', 'classic', ['Surefall'])),
    ('rathemtn', ('The Rathe Mountains', 'classic', ['Rathe'])),
    ('rivervale', ('Rivervale', 'classic', [])),
    ('runnyeye', ('The Liberated Citadel of Runnyeye', 'classic', ['Runnyeye'])),
    ('soldunga', ("Solusek's Eye", 'classic', ['Sol A', 'SolA'])),
    ('soldungb', ("Nagafen's Lair", 'classic', ['Sol B', 'SolB'])),
    ('soltemple', ('The Temple of Solusek Ro', 'classic', ['Sol Temple', 'Temple of Sol Ro'])),
    ('southkarana', ('The Southern Plains of Karana', 'classic', ['South Karana', 'SK'])),
    ('sro', ('The Southern Desert of Ro', 'classic', ['South Ro', 'SRo'])),
    ('steamfont', ('The Steamfont Mountains', 'classic', ['Steamfont'])),
    ('tox', ('Toxxulia Forest', 'classic', ['Toxullia Forest', 'Tox'])),
    ('unrest', ('The Estate of Unrest', 'classic', ['Unrest'])),
    ('warrens', ('The Warrens', 'classic', [])),
    ('airplane', ('The Plane of Sky', 'classic', ['Sky', 'Plane of Air'])),
    ('timorous', ('Timorous Deep', 'kunark', ['TD'])),
    ('burningwood', ('The Burning Woods', 'kunark', ['Burning Wood', 'BW'])),
    ('cabeast', ('East Cabilis', 'kunark', ['Cabilis', 'Cabilis East'])),
    ('cabwest', ('West Cabilis', 'kunark', ['Cabilis', 'Cabilis West'])),
    ('charasis', ('The Howling Stones', 'kunark', ['Charasis', 'HS'])),
    ('chardok', ('Chardok', 'kunark', [])),
    ('citymist', ('The City of Mist', 'kunark', ['COM'])),
    ('dalnir', ('The Crypt of Dalnir', 'kunark', ['Dalnir'])),
    ('dreadlands', ('The Dreadlands', 'kunark', ['DL'])),
    ('droga', ('The Temple of Droga', 'kunark', ['Droga'])),
    ('emeraldjungle', ('The Emerald Jungle', 'kunark', ['EJ'])),
    ('fieldofbone', ('The Field of Bone', 'kunark', ['FOB'])),
    ('firiona', ("Tomar's Terrorfields", 'kunark', ['Firiona Vie', 'FV', 'Terrorfields'])),
    ('frontiermtns', ('Frontier Mountains', 'kunark', ['FM'])),
    ('kaesora', ('Kaesora', 'kunark', [])),
    ('karnor', ("Karnor's Castle", 'kunark', ['Karnor', 'KC'])),
    ('kurn', ("Kurn's Tower", 'kunark', ['Kurn'])),
    ('lakeofillomen', ('Lake of Ill Omen', 'kunark', ['LOIO'])),
    ('nurga', ('The Mines of Nurga', 'kunark', ['Nurga'])),
    ('overthere', ('The Overthere', 'kunark', ['OT'])),
    ('sebilis', ('The Ruins of Sebilis', 'kunark', ['Old Sebilis', 'Sebilis', 'Seb'])),
    ('skyfire', ('The Skyfire Mountains', 'kunark', ['Skyfire'])),
    ('swampofnohope', ('The Swamp of No Hope', 'kunark', ['SONH'])),
    ('trakanon', ("Trakanon's Teeth", 'kunark', ['TT'])),
    ('veeshan', ("Veeshan's Peak", 'kunark', ['VP'])),
    ('warslikswood', ('The Warsliks Woods', 'kunark', ["Warslik's Woods", 'WW'])),
])

# Raid / instance zones and one-way pits: a route may start or end there, never pass through.
LEAF = {'hateplane', 'airplane', 'fearplane', 'veeshan', 'newsebexp', 'hole', 'chardok', 'sebilis', 'kedge', 'timorous'}
LEAF.discard('timorous')  # the dock hub IS a way through

# Timorous Deep (the community Companion's seamFixes): its docks go to Butcherblock, Oasis and the
# Field of Bone; every other "to_<City>" on its map is a firepot in the portal room — one way out.
TIMOROUS_DOCKS = {'butcher', 'oasis', 'fieldofbone'}
# Labels that are no way to travel: Veeshan's Peak's click-out, and East Freeport's dock label names
# Butcherblock though Translocator Setikan offers only Qeynos and the Ocean of Tears.
DROP = {('veeshan', 'freporte'), ('freporte', 'butcher')}
# Seams no map label states (the Ocean of Tears has no labelled map): Translocator Fithop in
# Butcherblock ("[travel to Ocean of Tears]", rig log) and Narrik in the Ocean ("[travel to Freeport]
# or [Butcherblock]", the Companion's log); Setikan in East Freeport.
ADDED = [('oot', 'butcher', 'dock'), ('oot', 'freporte', 'dock')]
# East Freeport's dock label has no "(translocator)" on it: Setikan's two crossings are docks all the same.
FORCE_DOCK = {('freporte', 'oot'), ('freporte', 'qeynos'), ('qeynos', 'freporte'), ('oot', 'freporte')}


def norm(s):
    s = s.lower().replace('_', ' ').replace('`', "'")
    s = re.sub(r"[^a-z0-9 ]", '', s)
    s = re.sub(r'^the ', '', s.strip())
    return re.sub(r'\s+', ' ', s).strip()


NAMES = collections.defaultdict(list)
for stem, (name, era, al) in Z.items():
    for n in [name] + al:
        if stem not in NAMES[norm(n)]: NAMES[norm(n)].append(stem)

raw = collections.defaultdict(list)   # stem -> [(label, locx, locy, z)]
for f in sorted(os.listdir(MAPS)):
    m = re.match(r'^(.+?)(?:_\d+)?\.txt$', f.lower())
    if not m or m.group(1) not in Z: continue
    for line in io.open(os.path.join(MAPS, f), encoding='latin-1'):
        if not line.startswith('P'): continue
        p = line[1:].split(',')
        if len(p) < 8: continue
        label = ','.join(p[7:]).strip()
        if re.match(r'(?i)^(portal_)?to_', label):
            raw[m.group(1)].append((label, -float(p[0]), -float(p[1]), float(p[2])))


def crossing(label):
    """(kind, one_way, [destination names]) or None."""
    if re.search(r'(?i)\(in_zone\)', label): return None
    kind = 'dock' if re.search(r'(?i)\(.*(boat|translocat|ferry).*\)', label) else \
           'portal' if re.match(r'(?i)^portal_to_', label) or re.search(r'(?i)\(click\)', label) else 'walk'
    one = bool(re.search(r'(?i)one-way|jump', label))
    body = re.sub(r'(?i)^(portal_)?to_', '', label)
    body = re.sub(r'\(.*?\)', '', body)
    body = re.sub(r'(?i)_One-Way$', '', body)
    return kind, one, [b for b in re.split(r'/|_or_', body) if b.strip('_ ')]


def stated(stem):
    out = []
    for label, x, y, z in raw[stem]:
        c = crossing(label)
        if c is None: continue
        kind, one, dests = c
        for d in dests:
            out.append((kind, one, norm(d), label, x, y, z))
    return out


unplaced = collections.Counter()
links = {}  # (from, to) -> dict


def resolve(src, key):
    cands = [c for c in NAMES.get(key, []) if c != src]
    if len(cands) <= 1: return cands[0] if cands else None
    # Two zones answer to the name (East / West Cabilis): the one whose own map points back here.
    for c in cands:
        if any(src in NAMES.get(k, []) for _, _, k, *_ in stated(c)): return c
    return cands[0]


for stem in Z:
    for kind, one, key, label, x, y, z in stated(stem):
        to = resolve(stem, key)
        if to is None:
            unplaced[f'{stem}: {label}'] += 1
            continue
        if (stem, to) in DROP: continue
        if stem == 'timorous':
            if to in TIMOROUS_DOCKS: kind = 'dock'
            else: kind, one = 'portal', True      # a firepot
        elif to == 'timorous':
            if stem not in TIMOROUS_DOCKS: continue
            kind = 'dock'
        if (stem, to) in FORCE_DOCK: kind = 'dock'
        k = (stem, to)
        if k in links:
            if links[k]['kind'] == 'walk' and kind != 'walk': continue
            # a second label of the same seam: keep the first spot
            continue
        links[k] = {'from': stem, 'to': to, 'kind': kind, 'x': round(x), 'y': round(y), 'z': round(z), 'label': label, 'oneWay': one}

for a, b, kind in ADDED:
    for f, t in ((a, b), (b, a)):
        links.setdefault((f, t), {'from': f, 'to': t, 'kind': kind, 'label': '', 'oneWay': False})

# A walk or a dock is two-way: where only one side's map says so, the way back has no known spot.
for (f, t), l in list(links.items()):
    if l['oneWay'] or l['kind'] == 'portal': continue
    if (t, f) not in links:
        links[(t, f)] = {'from': t, 'to': f, 'kind': l['kind'], 'label': '', 'oneWay': False, 'mirrored': True}

# ---- ports ------------------------------------------------------------------------------------
CLASSES = ['WAR', 'CLR', 'PAL', 'RNG', 'SHD', 'DRU', 'MNK', 'BRD', 'ROG', 'SHM', 'NEC', 'WIZ', 'MAG', 'ENC', 'BST', 'BER']
# A port you cast on yourself or your group: 83 = teleport, 88 = the Kunark rings' and portals' form.
# Translocate / Zephyr go on someone else, Succor / Evacuate work only inside their own zone.
SKIP = re.compile(r'^(Translocate|Zephyr|Succor|Evacuate|Egress|Lesser|Abscond|Decession|Levant|N/A)')
# The sixteen class levels of a row (255 = not this class): found once, on a spell we know — Ring of
# Feerrott is Druid 22 and nobody else's.
LV = None
for line in io.open(os.path.join(GAME, 'spells_us.txt'), encoding='latin-1'):
    p = line.split('^')
    if len(p) > 60 and p[1] == 'Ring of Feerrott':
        LV = next(i for i in range(10, len(p) - 16) if p[i:i + 16] == ['255'] * 5 + ['22'] + ['255'] * 10)
        break
assert LV is not None, 'Ring of Feerrott (DRU 22) not found in spells_us.txt — the layout changed'
ports = []
for line in io.open(os.path.join(GAME, 'spells_us.txt'), encoding='latin-1'):
    p = line.rstrip('\r\n').split('^')
    if len(p) < 60 or p[3] not in Z or SKIP.match(p[1]): continue
    slots = {}
    for s in p[-1].split('$'):
        q = s.split('|')
        if len(q) >= 3:
            try: slots[int(q[0])] = (int(q[1]), float(q[2]))
            except ValueError: pass
    if slots.get(1, (0, 0))[0] not in (83, 88): continue
    lv = [int(v) for v in p[LV:LV + 16]]
    for cls, level in zip(CLASSES, lv):
        if 1 <= level <= 60:
            ports.append({'spell': p[1], 'cls': cls, 'level': level, 'zone': p[3], 'x': round(slots[1][1]), 'y': round(slots.get(2, (0, 0))[1]),
                          'z': round(slots.get(3, (0, 0))[1]), 'castSec': round(int(p[8]) / 1000, 1)})
skipped = []
# One spell per class and landing zone: the one you get first (a Ring before its Circle, a Gate before its Portal).
best = {}
for p in sorted(ports, key=lambda p: (p['level'], p['castSec'])):
    best.setdefault((p['cls'], p['zone']), p)
ports = sorted(best.values(), key=lambda p: (p['cls'], p['level'], p['spell']))

out = collections.OrderedDict()
out['source'] = ("Zone lines, docks and clicks: the EverQuest Legends client's own map files (maps/*.txt 'to_' labels), read "
                 + __import__('time').strftime('%Y-%m-%d') + "; port landings: the client's spells_us.txt; corrections for Timorous Deep, "
                 "East Freeport's dock and the Ocean of Tears after EQ Legends Companion CE (kaltinril/everquest-companion, MIT)")
out['zones'] = [collections.OrderedDict([('id', k), ('name', v[0]), ('era', v[1]), ('aliases', v[2])] + ([('leaf', True)] if k in LEAF else [])) for k, v in Z.items()]
out['links'] = [collections.OrderedDict((k, v) for k, v in l.items() if k not in ('oneWay', 'mirrored', 'label') or (k == 'oneWay' and v) or (k == 'label' and v))
                for l in sorted(links.values(), key=lambda l: (l['from'], l['to']))]
out['ports'] = ports
with io.open(os.path.join(ROOT, 'data', 'travel.json'), 'w', encoding='utf-8', newline='\n') as f:
    json.dump(out, f, ensure_ascii=False, indent=1)
    f.write('\n')

linked = {l['from'] for l in links.values()} | {l['to'] for l in links.values()}
print(len(Z), 'zones,', len(links), 'links,', len(ports), 'ports')
print('ZONES WITH NO LINK:', ' '.join(z for z in Z if z not in linked))
print('MIRRORED (one side unlabelled):', ' '.join(f'{l["from"]}>{l["to"]}' for l in links.values() if l.get('mirrored')))
print('LABELS NOT PLACED:'); [print('  ', k) for k in sorted(unplaced)]
print('PORTS:', ', '.join(f'{p["cls"]} {p["level"]} {p["spell"]}>{p["zone"]}' for p in ports))
