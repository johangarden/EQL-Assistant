"""Merge the 27 Dec 2026 (Kunark) Category:Focus_Effects sweep into data/focus-effects.json.

Run sweep-focus.py fetch + diff first: this reads its focus-parsed.json.

Rules (the 29 Oct ones, kept):
  * only carriers whose card says "Focus Effect:" join — an "Effect:" line is a click or a proc;
  * existing items stay: the wiki dropping a Companion-only carrier is not evidence against it;
  * Minor Improved Damage I stays off the board (owner's call); Heritage of Mistmoore (exaltation-only),
    Lifebite (a weapon proc) and Corruption of Life (an "Effect", A Failed Phylactery) stay out;
  * a tier's text and level cap follow the wiki only where the table had none, or where the wiki's
    sentence merely continues ours ("… This bonus will decay on spells over level 44.") — the wiki's
    cap for Improved Vampirism (none) and Naki's Superior Pernicity (51) contradict its own sentences;
  * slots upper-case, FINGERS -> FINGER; classes without commas.
New tiers: Affliction Haste III, Enhancement Haste III (both cap 60).
Renamed: "Djarns Amethyst Ring" -> "Djarn's Amethyst Ring" (the wiki's and the game's spelling).
Same item, two spellings — not added twice: Kelin`s / Kelin's Seven Stringed Lute.
"""
import io, json, os, re
from collections import OrderedDict

P = r"C:\Repos\EQL_Assistant\data\focus-effects.json"
PARSED = os.path.join(os.environ["TEMP"], "eqlwiki-focus", "focus-parsed.json")
d = json.loads(io.open(P, encoding="utf-8-sig").read(), object_pairs_hook=OrderedDict)
wiki = json.load(open(PARSED, encoding="utf-8"))

SKIP = {"Minor Improved Damage I", "Heritage of Mistmoore", "Lifebite", "Corruption of Life"}
NEW_TIERS = {"Affliction Haste III": "Affliction Haste", "Enhancement Haste III": "Enhancement Haste"}
KEEP_CAP = {"Improved Vampirism II", "Improved Vampirism III", "Naki's Superior Pernicity"}

def key(name):
    return re.sub(r"[`'’]", "", name).lower()

def norm_slot(s):
    return " ".join("FINGER" if w == "FINGERS" else w for w in s.upper().split())

def norm_cls(s):
    return " ".join(s.replace(",", " ").upper().split())

def item(name, slot, classes):
    return OrderedDict([("name", name), ("slot", norm_slot(slot)), ("classes", norm_cls(classes))])

tiers = {t["effect"]: t for f in d["families"] for t in f["tiers"]}

# the one rename
for t in tiers.values():
    for i in t["items"]:
        if i["name"] == "Djarns Amethyst Ring": i["name"] = "Djarn's Amethyst Ring"

for effect, family in NEW_TIERS.items():
    assert effect not in tiers, effect
    f = next(f for f in d["families"] if f["family"] == family)
    w = wiki[effect]
    t = OrderedDict([("effect", effect), ("tier", len(f["tiers"]) + 1), ("description", w["description"]), ("levelCap", w["levelCap"]), ("items", [])])
    f["tiers"].append(t)
    tiers[effect] = t

added, texts = [], []
for effect in sorted(wiki):
    if effect in SKIP: continue
    assert effect in tiers, "unplanned new effect: " + effect
    t, w = tiers[effect], wiki[effect]
    have = {key(i["name"]) for i in t["items"]}
    for name, slot, classes, how in w["items"]:
        if not how.lower().startswith("focus") or key(name) in have: continue
        t["items"].append(item(name, slot, classes)); have.add(key(name)); added.append((effect, name))
    old = (t.get("description") or "").strip()
    new = w["description"]
    if new and new != old and (not old or new.startswith(old.rstrip("."))):
        t["description"] = new; texts.append(effect)
    if t.get("levelCap") is None and w["levelCap"] is not None and effect not in KEEP_CAP:
        t["levelCap"] = w["levelCap"]; texts.append(effect + " cap " + str(w["levelCap"]))

d["source"] = ("eqlwiki.com Category:Focus_Effects pages (fetched 2026-08-17, new-zone gear re-swept 2026-10-29, Kunark gear 2026-12-27) "
               "+ jmoyers/everquest-companion items.json (FSL-1.1-MIT, (c) Josh Moyers)")
io.open(P, "w", encoding="utf-8-sig", newline="\n").write(json.dumps(d, indent=2, ensure_ascii=False) + "\n")
print("families", len(d["families"]), "tiers", sum(len(f["tiers"]) for f in d["families"]), "items", sum(len(t["items"]) for f in d["families"] for t in f["tiers"]))
print("added", len(added))
for e, n in added: print("  +", e, "|", n)
print("texts/caps:", "; ".join(texts))
