"""Sweep eqlwiki's Category:Focus_Effects and report the drift against data/focus-effects.json (27 Dec 2026, Kunark).

  python -I -X utf8 sweep-focus.py fetch    # every effect page, rendered -> %TEMP%\\eqlwiki-focus\\focus-pages.json
  python -I -X utf8 sweep-focus.py diff     # new effects, new carriers per effect, carriers the wiki no longer lists

An effect page's "Items with Spell Effect" list carries each item's hover card: name, Slot, Class and
which line names the effect (Focus Effect / Effect / Exaltation). Only "Focus Effect:" carriers count.
"""
import html, io, json, os, re, sys, time, urllib.parse, urllib.request

TMP = os.path.join(os.environ.get("TEMP", "."), "eqlwiki-focus")
PAGES = os.path.join(TMP, "focus-pages.json")
TABLE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "data", "focus-effects.json")
UA = "EQL-Assistant-data-sweep/1.0"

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
        d = get({"action": "query", "list": "categorymembers", "cmtitle": "Category:Focus_Effects", "cmlimit": "500", "format": "json", **cont})
        titles += [m["title"] for m in d["query"]["categorymembers"] if m["ns"] == 0]
        if "continue" not in d: break
        cont = d["continue"]
    print("effects in the category:", len(titles), flush=True)
    pages = {}
    for i, t in enumerate(titles):
        d = get({"action": "parse", "page": t, "prop": "text", "format": "json"})
        pages[t] = d.get("parse", {}).get("text", {}).get("*", "")
        if i % 20 == 0: print(f"  {i + 1}/{len(titles)}", flush=True)
        time.sleep(0.3)
    json.dump(pages, open(PAGES, "w", encoding="utf-8"))
    print("fetched", len(pages))

def text(h):
    return html.unescape(re.sub(r"<[^>]+>", "", h)).replace("\xa0", " ")

def parse(title, h):
    """-> (description, levelCap, [(name, slot, classes, how)])"""
    m = re.search(r'id="Overview".*?<p>(.*?)</p>', h, re.S)
    desc = " ".join(text(m.group(1)).split()) if m else ""
    cap = re.search(r"Limit Max Level: (\d+)", h)
    items = []
    sec = h.split('id="Items_with_Spell_Effect"', 1)
    if len(sec) == 2:
        for li in re.split(r"<li>", sec[1])[1:]:
            nm = re.search(r'<div class="itemtitle">(.*?)</div>', li, re.S) or re.search(r'title="([^"]+)"', li)
            if not nm: continue
            name = text(nm.group(1)).strip()
            body = text(li.replace("<br />", "\n").replace("<br>", "\n"))
            slot = re.search(r"^\s*Slot: (.+)$", body, re.M)
            cls = re.search(r"^\s*Class: (.+)$", body, re.M)
            how = ""
            for line in body.split("\n"):
                if title.lower() in line.lower() and ":" in line:
                    how = line.split(":", 1)[0].strip(); break
            items.append((name, " ".join(slot.group(1).split()) if slot else "", " ".join(cls.group(1).split()) if cls else "", how))
    return desc, int(cap.group(1)) if cap else None, items

def diff():
    pages = json.load(open(PAGES, encoding="utf-8"))
    table = json.loads(io.open(TABLE, encoding="utf-8-sig").read())
    have = {t["effect"]: t for f in table["families"] for t in f["tiers"]}
    out = {}
    for title in sorted(pages):
        desc, cap, items = parse(title, pages[title])
        out[title] = {"description": desc, "levelCap": cap, "items": items}
        focus = [i for i in items if i[3].lower().startswith("focus")]
        other = [i for i in items if not i[3].lower().startswith("focus")]
        if title not in have:
            print(f"\nNEW EFFECT  {title}  (cap {cap})\n   {desc}")
            for n, s, c, how in items: print(f"   + {n} | {s} | {c} | {how}")
            continue
        old = {i["name"].lower(): i for i in have[title]["items"]}
        new = [i for i in focus if i[0].lower() not in old]
        gone = [n for n in old if n not in {i[0].lower() for i in items}]
        if have[title].get("description", "") != desc or have[title].get("levelCap") != cap:
            print(f"\nCHANGED TEXT  {title}\n   old: {have[title].get('description')} (cap {have[title].get('levelCap')})\n   new: {desc} (cap {cap})")
        if new or gone:
            print(f"\n{title}")
            for n, s, c, how in new: print(f"   + {n} | {s} | {c} | {how}")
            for n in gone: print(f"   - not on the wiki page: {old[n]['name']}")
        extra = [i for i in other if i[0].lower() not in old]
        if extra: print(f"   (other carriers of {title}: " + "; ".join(f"{n} [{how or '?'}]" for n, s, c, how in extra) + ")")
    for e in have:
        if e not in pages: print(f"\nIN THE TABLE, NOT IN THE CATEGORY  {e}")
    json.dump(out, open(os.path.join(TMP, "focus-parsed.json"), "w", encoding="utf-8"), indent=1)
    print(f"\npages {len(pages)} · table tiers {len(have)}")

if __name__ == "__main__":
    {"fetch": fetch, "diff": diff}[sys.argv[1]]()
