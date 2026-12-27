"""Add the spells eqlwiki has and data/spell-library.json lacks (27 Dec 2026, Kunark sweep).

Run sweep-spells.py fetch + diff first: this reads its spell-parsed.json.

  python -I -X utf8 update-spells-2026-12-27.py check   # how well the rules below re-derive the library's own fields
  python -I -X utf8 update-spells-2026-12-27.py apply   # add the missing spells, fix the lines the rig log contradicts

Why they were missing: the Companion scrape the library began as kept only spells with a "cast on you"
line — so pet buffs (Burnout, Spirit of Vermin, Primal Remedy), pet heals, charms on animals and undead,
pet summons, ports, gates and item summons never came along. They matter: pet bars start on the
third-person landing ("<pet> goes berserk."), the level-up card lists what a level gives.

Rules:
  * only pages with a class level join (the rest are item clicks, procs and NPC spells);
  * an existing library entry is never rewritten here, except the OBSERVED corrections at the bottom;
  * castOnOther gets the library's "Someone " subject when the wiki line starts with a verb or "'s";
  * the wiki's "You ." / "Someone ." junk stays junk (the app falls back to the begin-cast line);
  * effect / bucket follow the page's effect slots, target and duration — `check` shows the agreement
    with the entries the library already has (the scratch classify-spells.py of 25 Sep is gone);
  * damage and heal spells get the efficiency fields (hit / tick / ticks / targets / resist / recastSec /
    durSec) only when the page states the amount.
"""
import io, json, os, re, sys
from collections import Counter, OrderedDict

LIB = r"C:\Repos\EQL_Assistant\data\spell-library.json"
PARSED = os.path.join(os.environ["TEMP"], "eqlwiki-focus", "spell-parsed.json")

def num(s):
    m = re.search(r"-?\d[\d,]*\.?\d*", s or "")
    return float(m.group(0).replace(",", "")) if m else 0.0

def duration_sec(d):
    d = (d or "").strip()
    if not d or d.lower() in ("instant", "permanent", "0"): return 0
    m = re.match(r"(\d+):(\d\d)(?::(\d\d))?", d)
    if m:
        a, b, c = int(m.group(1)), int(m.group(2)), m.group(3)
        return a * 3600 + b * 60 + int(c) if c else a * 60 + b
    if " to " in d and "@" in d: d = d.split(" to ")[-1]  # "3 minutes @L1 to 25 minutes @L9": the top figure, as the library has it
    total, found = 0.0, False
    for v, unit in re.findall(r"(\d+(?:\.\d+)?)\s*(hours?|hr|min(?:ute)?s?|sec(?:ond)?s?|s\b|ticks?)", d, re.I):
        u = unit.lower(); found = True
        total += float(v) * (3600 if u.startswith("h") else 60 if u.startswith("m") else 6 if u.startswith("t") else 1)
    return int(round(total)) if found else 0

def other_line(s):
    s = " ".join((s or "").replace("<br>", " ").split())
    if not s: return ""
    if s.startswith("Soandso"): s = "Someone" + s[len("Soandso"):]
    if s.startswith("'s ") or s[0].islower(): s = "Someone " + s
    return s

def effect_of(w):
    """What the spell does, in the library's vocabulary; "" when the page says too little."""
    slots = [s.lower() for s in w["slots"]]
    j = " | ".join(slots)
    name = w["name"].lower()
    target = (w["target"] or "").lower()
    typ = (w["type"] or "").lower()
    dur = duration_sec(w["duration"])
    det = typ.startswith("detrimental") or typ in ("direct damage", "dd", "damage over time", "curse", "slow", "stun", "root", "utility detrimental", "statistic debuff")
    ae = "ae" in target and "bard" not in target
    def has(*ks): return any(k in j for k in ks)
    if name.startswith("illusion") or has("illusion:"): return "Illusion"
    if has("charm"): return "Charm"
    if has("mesmerize"): return "Mez"
    if has("fear"): return "Fear"
    if has("teleport", "evacuate", "gate", "translocate", "succor", "summon pc") or re.search(r"\b(gate|portal)$|^(ring|circle|translocate|alter plane)\b", name): return "Travel"
    if typ == "pet" or has("summon pet", "summon familiar", "swarm pet") : return "Pet"
    if has("summon item", "summon:") : return "Summon"
    hp = r"(?:hitpoints|hp|current hit points)(?: v2)?"
    self_only = target == "self"
    if has("increase mana") and re.search("decrease " + hp, j) and self_only: return "Mana"      # Cannibalize
    if re.search("decrease " + hp, j) or has("decrease hp when cast"):                              # damage outranks its rider (a stun, a snare)
        if has("increase hitpoints", "lifetap") or "lifetap" in target: return "Lifetap"
        if "per tick" in j or dur > 0: return "Damage over time"
        return "AE damage" if ae else "Direct damage"
    if "lifetap" in target: return "Lifetap"
    if re.search("increase " + hp + r" by [\d,]+(?: \(l\d+\))?(?: to [\d,]+ \(l\d+\))? per tick", j):
        return "Regen" if dur > 120 else "Heal over time"                                           # Torpor heals first, slows second
    if has("stun"): return "Stun"
    if has("root"): return "Root"
    if has("decrease movement speed"): return "Snare"
    if has("decrease attack speed", "decrease melee haste", "decrease haste"): return "Slow"
    if has("reduce aggro radius", "pacify", "harmony", "lull"): return "Calm"
    if re.search("increase " + hp + " by", j) and dur == 0: return "Heal"
    if has("cure ", "remove ", "decrease poison counter", "decrease disease counter", "decrease curse counter"): return "Cure"
    if has("cancel magic", "dispel"): return "Cure" if not det else "Dispel"
    if has("decrease hate"): return "Jolt"
    if has("increase hate"): return "Hate"
    if has("decrease mana"): return "Mana drain"
    if has("invisibility"): return "Invisibility"
    if has("damage shield"): return "Damage shield"
    if has("rune", "absorb", "mitigate"): return "Rune"
    if has("procs ", "add proc", "add melee proc"): return "Proc buff"
    if has("increase attack speed", "increase attackspeed", "increase melee haste", "increase haste"): return "Haste"
    if has("increase mana by") and "per tick" in j: return "Mana regen"
    if has("increase mana"): return "Mana"
    if has("increase movement speed"): return "Movement"
    if det: return "Debuff" if (dur > 0 or slots) else ""
    if has("vision", "see invisible", "bind sight", "levitate", "water breathing", "enduring breath", "identify", "locate", "sense "): return "Utility"
    if slots or dur > 0: return "Buff"
    return ""

def efficiency(w, effect):
    """hit / tick / ticks / targets / resist / recastSec / durSec for damage and heal spells that state an amount."""
    if effect not in ("Direct damage", "AE damage", "Damage over time", "Lifetap", "Heal", "Heal over time"): return None
    j = " | ".join(w["slots"])
    key = "Increase" if effect in ("Heal", "Heal over time") else "Decrease"
    hp = r"(?:Hitpoints|HP|Current Hit Points)(?: v2)?"
    amt = r"([\d,]+)(?: \(L\d+\))?(?: to ([\d,]+) \(L\d+\))?"
    def top(m): return int((m.group(2) or m.group(1)).replace(",", "")) if m else 0
    tick = top(re.search(key + " " + hp + " by " + amt + " per tick", j, re.I))
    hit = top(re.search(key + " HP when cast by " + amt, j, re.I))
    if not hit:
        for m in re.finditer(key + " " + hp + " by " + amt + r"(?![\d,])", j, re.I):
            if not j[m.end():].lstrip().lower().startswith("per tick"): hit = top(m); break
    if not hit and not tick: return None
    dur = duration_sec(w["duration"])
    target = (w["target"] or "").lower()
    targets = "ae" if ("ae" in target and "bard" not in target) else "group" if "group" in target else "single"
    return OrderedDict([("hit", hit), ("tick", tick),
                        ("ticks", dur // 6 if tick else 0), ("targets", targets),
                        ("resist", w["resist"] or ""), ("resistMod", 0),
                        ("recastSec", num(w["recast"])), ("durSec", dur)])

def record(w):
    effect = effect_of(w)
    typ = w["type"] or ""
    debuff = typ.lower().startswith("detrimental") or effect in (
        "Direct damage", "AE damage", "Damage over time", "Lifetap", "Mez", "Stun", "Root", "Snare", "Slow", "Charm", "Fear",
        "Calm", "Debuff", "Dispel", "Mana drain", "Jolt", "Hate")
    r = OrderedDict([
        ("name", w["name"]), ("bucket", "Debuff" if debuff else "Buff"), ("type", typ),
        ("classes", " \u00b7 ".join(f"{c} {l}" for c, l in w["classes"])),
        ("classList", [c for c, _ in w["classes"]]),
        ("castOnYou", " ".join(w["castOnYou"].split())), ("castOnOther", other_line(w["castOnOther"])),
        ("wearsOff", " ".join(w["wearsOff"].split())), ("durationSec", duration_sec(w["duration"])),
        ("illusion", effect == "Illusion"),
    ])
    if effect: r["effect"] = effect
    mana, cast = num(w["mana"]), num(w["castTime"])
    if mana > 0: r["mana"] = int(mana)
    if cast > 0 or mana > 0: r["castSec"] = cast
    eff = efficiency(w, effect)
    if eff and mana > 0: r.update(eff)
    return r

# What the rig log (31 Jul – 27 Dec 2026) prints where the library and the wiki say otherwise.
OBSERVED = {
    "Shield of Lava": {"castOnYou": "You are enveloped by lava.", "castOnOther": "Someone is enveloped by lava."},       # 9 landings
    "Shield of Flame": {"castOnYou": "You are enveloped by flame.", "castOnOther": "Someone is enveloped by flame."},    # 5 after the cast; mobs' by the hundred
    "Greater Healing": {"castOnYou": "You feel much better.", "castOnOther": "Someone feels much better."},              # 189 after the cast
    "Resist Magic": {"castOnYou": "You feel resistant to magic."},                                                       # 153
    # the scrape left template junk on these wear-off lines — they could never match
    "Harmshield": {"wearsOff": "Your invulnerability fades."},
    "Instill": {"wearsOff": "Your feet come free."},
    "Invisibility Versus Undead": {"wearsOff": "Your skin stops tingling."},
    "Share Form of the Great Wolf": {"wearsOff": "You are no longer a wolf."},
    # 15 Dec 2026: the game renamed Slugs Healing and mended its typo ("being" -> "begin")
    "Slug's Healing": {"castOnYou": "You begin to feel healed by the slug.", "castOnOther": "Someone is healed by the spirit of the slug.",
                       "wearsOff": "You feel the slug spirit depart.", "durationSec": 24},
}

def main(mode):
    wiki = json.load(open(PARSED, encoding="utf-8"))
    doc = json.loads(io.open(LIB, encoding="utf-8-sig").read(), object_pairs_hook=OrderedDict)
    lib = doc["spells"]
    have = {s["name"].lower(): s for s in lib}

    if mode == "check":
        agree = Counter(); wrong = Counter(); ex = {}
        for k, s in have.items():
            w = wiki.get(k)
            if not w or not s.get("effect"): continue
            e = effect_of(w)
            if e == s["effect"]: agree[e] += 1
            else: wrong[(s["effect"], e)] += 1; ex.setdefault((s["effect"], e), []).append(s["name"])
        print("effect agrees", sum(agree.values()), "differs", sum(wrong.values()))
        for (a, b), n in wrong.most_common(40): print(f"   {n:3d}  library {a!r} / rules {b!r}:", ", ".join(ex[(a, b)][:5]))
        dd = dm = 0
        for k, s in have.items():
            w = wiki.get(k)
            if not w: continue
            d = duration_sec(w["duration"])
            if d == int(s.get("durationSec", 0)): dd += 1
            else:
                dm += 1
                if dm <= 12: print("   duration", s["name"], s.get("durationSec"), "/", w["duration"], "->", d)
        print("duration agrees", dd, "differs", dm)
        fa = fd = 0
        for k, s in have.items():
            w = wiki.get(k)
            if not w or "hit" not in s: continue
            e = efficiency(w, s.get("effect", ""))
            if e and all(e[f] == s.get(f) for f in ("hit", "tick", "ticks", "targets")): fa += 1
            else:
                fd += 1
                if fd <= 12: print("   efficiency", s["name"], {f: s.get(f) for f in ("hit", "tick", "ticks", "targets")}, "/", dict(e) if e else None, w["slots"][:2])
        print("efficiency agrees", fa, "differs", fd)
        return

    added = []
    for k, w in sorted(wiki.items()):
        if k in have or not w["classes"]: continue
        r = record(w)
        lib.append(r); have[k] = r; added.append(r)
    fixed = []
    for name, fields in OBSERVED.items():
        s = have[name.lower()]
        for f, v in fields.items():
            if s.get(f) != v: s[f] = v; fixed.append(f"{name}.{f}")
    lib.sort(key=lambda s: s["name"].lower())
    doc["count"] = len(lib)
    doc["source"] = doc["source"].split(" Missing spells")[0] + " Missing spells (pet buffs, pet heals, charms, summons, ports) added from eqlwiki.com Category:Spells, 2026-12-27."
    raw = open(LIB, "rb").read()
    bom = raw[:3] == b"\xef\xbb\xbf"
    nl = "\r\n" if b"\r\n" in raw else "\n"
    compact = b"\n" not in raw.strip()
    out = json.dumps(doc, ensure_ascii=False, separators=(",", ":")) if compact else json.dumps(doc, ensure_ascii=False, indent=2)
    io.open(LIB, "w", encoding="utf-8-sig" if bom else "utf-8", newline="").write(out.replace("\n", nl) + ("" if compact else nl))
    print("added", len(added), "library", len(lib), "fixed", fixed)
    print("effects of the added:", Counter(r.get("effect", "(none)") for r in added).most_common())
    print("with a pet landing:", sum(1 for r in added if r["bucket"] == "Buff" and r["castOnOther"] and not r["castOnYou"]))

if __name__ == "__main__":
    main(sys.argv[1])
