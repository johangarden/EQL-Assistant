"""Sweep eqlwiki's Category:Spells and report the drift against data/spell-library.json (27 Dec 2026, Kunark).

  python -I -X utf8 sweep-spells.py fetch   # every spell page's wikitext + era -> %TEMP%\\eqlwiki-focus\\spell-pages.json
  python -I -X utf8 sweep-spells.py diff    # spells the library lacks (per era), landing / wear-off lines that differ

The pages use one template, {{Spellpage| … }}: classes as "* [[Class]] - Level N", msg_cast_on_you,
msg_cast_on_other, msg_wears_off, mana, casting_time, recast_time, duration, target_type, spell_type,
resist, and the effect slots as {{SpellSlotRow | n | text }} or {{SpellSlotRowSmart | n | text | … }}.
"""
import io, json, os, re, sys, time, urllib.parse, urllib.request

TMP = os.path.join(os.environ.get("TEMP", "."), "eqlwiki-focus")
PAGES = os.path.join(TMP, "spell-pages.json")
LIB = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "data", "spell-library.json")
UA = "EQL-Assistant-data-sweep/1.0"

CLASSES = {"Warrior": "WAR", "Cleric": "CLR", "Paladin": "PAL", "Ranger": "RNG", "Shadow Knight": "SHD", "Shadowknight": "SHD",
           "Druid": "DRU", "Monk": "MNK", "Bard": "BRD", "Rogue": "ROG", "Shaman": "SHM", "Necromancer": "NEC", "Wizard": "WIZ",
           "Magician": "MAG", "Enchanter": "ENC", "Beastlord": "BST", "Berserker": "BER"}

def get(params):
    url = "https://eqlwiki.com/api.php?" + urllib.parse.urlencode(params)
    for i in range(6):
        try:
            return json.load(urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": UA}), timeout=120))
        except Exception as e:
            print("retry", i, e, flush=True); time.sleep(4 * (i + 1))
    raise SystemExit("gave up")

def fetch():
    os.makedirs(TMP, exist_ok=True)
    titles, cont = [], {}
    while True:
        d = get({"action": "query", "list": "categorymembers", "cmtitle": "Category:Spells", "cmlimit": "500", "format": "json", **cont})
        titles += [m["title"] for m in d["query"]["categorymembers"] if m["ns"] == 0]
        if "continue" not in d: break
        cont = d["continue"]
    print("spell pages:", len(titles), flush=True)
    pages = {}
    for i in range(0, len(titles), 50):
        d = get({"action": "query", "prop": "revisions", "rvprop": "content", "rvslots": "main", "titles": "|".join(titles[i:i + 50]), "format": "json"})
        for p in d["query"]["pages"].values():
            if "revisions" in p: pages[p["title"]] = p["revisions"][0]["slots"]["main"].get("*", "")
        if (i // 50) % 10 == 0: print(f"  {min(i + 50, len(titles))}/{len(titles)}", flush=True)
        time.sleep(0.4)
    json.dump(pages, open(PAGES, "w", encoding="utf-8"))
    print("fetched", len(pages))

def field(wt, name):
    m = re.search(r"^\|\s*" + re.escape(name) + r"\s*=[ \t]*(.*)$", wt, re.M)
    return m.group(1).strip() if m else ""

def parse(title, wt):
    """-> dict, or None when the page is not a spell page"""
    if "{{Spellpage" not in wt: return None
    era = re.match(r"\s*\{\{([A-Za-z ]+ Era)\}\}", wt)
    cls = []
    for name, lvl in re.findall(r"\*\s*\[\[([^\]|]+)(?:\|[^\]]*)?\]\]\s*-\s*Level\s*(\d+)", wt):
        if name.strip() in CLASSES: cls.append((CLASSES[name.strip()], int(lvl)))
    slots = [re.sub(r"\[\[(?:[^\]|]*\|)?([^\]]*)\]\]", r"\1", s).strip()
             for s in re.findall(r"\{\{SpellSlotRow(?:Smart)?\s*\|\s*\d+\s*\|\s*([^|}]*)", wt)]
    desc = field(wt, "description")
    return {
        "name": (field(wt, "spellname") or title).strip(),
        "title": title,
        "era": era.group(1) if era else "",
        "classes": cls,
        "castOnYou": field(wt, "msg_cast_on_you"),
        "castOnOther": field(wt, "msg_cast_on_other"),
        "wearsOff": field(wt, "msg_wears_off"),
        "mana": field(wt, "mana"), "castTime": field(wt, "casting_time"), "recast": field(wt, "recast_time"),
        "duration": field(wt, "duration"), "target": field(wt, "target_type"), "type": field(wt, "spell_type"),
        "resist": field(wt, "resist"), "skill": re.sub(r"\[\[(?:[^\]|]*\|)?\s*([^\]]*)\]\]", r"\1", field(wt, "skill")).strip(),
        "slots": slots, "description": desc,
    }

def parsed():
    pages = json.load(open(PAGES, encoding="utf-8"))
    out = {}
    for t, wt in pages.items():
        r = parse(t, wt)
        if r: out[r["name"].lower()] = r
    return pages, out

def diff():
    pages, wiki = parsed()
    lib = json.loads(io.open(LIB, encoding="utf-8-sig").read())["spells"]
    have = {s["name"].lower(): s for s in lib}
    print("pages", len(pages), "spell pages", len(wiki), "library", len(lib))
    missing = [w for k, w in wiki.items() if k not in have]
    byera = {}
    for w in missing: byera.setdefault(w["era"] or "(no era)", []).append(w)
    for era, ws in sorted(byera.items()):
        withc = [w for w in ws if w["classes"]]
        print(f"\nMISSING · {era}: {len(ws)} ({len(withc)} with a class level)")
        for w in sorted(withc, key=lambda w: (w["classes"][0][0], w["classes"][0][1], w["name"])):
            print("   ", w["name"], "|", " ".join(f"{c} {l}" for c, l in w["classes"]), "|", w["duration"], "|", w["target"], "|", w["castOnYou"][:60])
    print("\nNOT ON THE WIKI (library only):", len([k for k in have if k not in wiki]))
    print("  ", ", ".join(sorted(s["name"] for k, s in have.items() if k not in wiki))[:1500])
    def norm(s): return " ".join(s.replace("Someone", "").split()).strip().lower()
    n = 0
    print("\nLANDING / WEAR-OFF LINES THAT DIFFER (library => wiki):")
    for k, s in sorted(have.items()):
        w = wiki.get(k)
        if not w: continue
        for a, b in (("castOnYou", "castOnYou"), ("wearsOff", "wearsOff"), ("castOnOther", "castOnOther")):
            if norm(s.get(a, "")) != norm(w[b]):
                n += 1
                print(f"   {s['name']} · {a}: {s.get(a, '')!r} => {w[b]!r}")
    print("differences", n)
    json.dump(wiki, open(os.path.join(TMP, "spell-parsed.json"), "w", encoding="utf-8"), indent=1)

if __name__ == "__main__":
    {"fetch": fetch, "diff": diff}[sys.argv[1]]()
