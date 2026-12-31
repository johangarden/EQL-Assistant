"""Build data/cabilis-quests.json — the Trials of Cabilis pack of the Quests window.

    python -I -X utf8 tools/data-sweeps/build-cabilis.py

Kunark's six Cabilis class quest lines ("pseudo-epics" — the game's own news post of 4 Dec 2026,
"The Trials of Cabilis": Warrior → Pride of the Legion, Shadow Knight → Greenmist, Monk →
Whistling Fists, Shaman → Skyiron Cudgel of the Ancients, Necromancer → Demi-Lich Skullcap,
Beastlord → Claw of the Spiritual Elder; by CLASS, not race; most start with a penance).

The steps are HAND-TRANSCRIBED from eqlwiki (16 Dec 2026): Crusader's Tests, Warrior Pike Quests
(+ Geozite Tool Quest), Monk Shackle Quests, Shaman Skull Quests, Necromancer Skullcap Quests,
Claw of the Spiritual Elder Quest and The Penance. Only the Shadow Knight's and the Beastlord's
pages reach the reward the game names; the other four stop earlier (the wiki's pages are
classic-era write-ups), so those quests END WITH A HAND-TICKED STEP that says the rest is not
written up yet — add the steps here when a source has them. Same transcription law as the epics:
a name goes into a matched list only when the source spells it.

The step DSL is build-epics.py's (kept in step with it by hand).
"""
import io, json, os
from collections import OrderedDict

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
ITEMS = json.load(io.open(os.path.join(ROOT, "data", "item-stats.json"), encoding="utf-8-sig"))["items"]

def item_key(n): return n.replace("'", "").replace("`", "").lower()

# Rewards the item table does not know yet. A text here is eqlwiki's own stats block; "" = no page yet.
STATS_BY_HAND = {
    "Claw of the Spiritual Elder": "LORE EQUIPPED NO TRADE QUEST PLACEABLE\nSlot: Primary Secondary\nSkill: Hand to Hand Atk Delay: 20\nDMG: 15\nAC: 5\n"
                                   "HP: +50 MANA: +40 STR: +10 STA: +10 WIS: +10 CHA: +10\nSV Magic: +5 SV Fire: +5 SV Cold: +5 SV Disease: +5 SV Poison: +5\n"
                                   "Effect: Jarsath's Frenzy (Combat, Casting Time: Instant) at Level 50\nWT: 3.5 Size: MEDIUM\nClass: BST\nRace: ALL",
    "Whistling Fists": "",
    "Skyiron Cudgel of the Ancients": "",
    "Demi-Lich Skullcap": "",
}

def reward_stats(name):
    r = ITEMS.get(item_key(name))
    if not r:
        assert name in STATS_BY_HAND, "reward not in the item table: " + name
        return STATS_BY_HAND[name]
    L = []
    if r.get("flags"): L.append(r["flags"].replace(" · ", " ").upper())
    if r.get("slot"): L.append("Slot: " + r["slot"])
    if r.get("skill"): L.append(f"Skill: {r['skill']} Atk Delay: {r.get('delay', 0)}")
    if r.get("dmg") is not None: L.append(f"DMG: {r['dmg']}")
    if r.get("ac") is not None: L.append(f"AC: {r['ac']}")
    if r.get("stats"): L.append(" ".join(f"{k}: {v}" for k, v in r["stats"]))
    if r.get("saves"): L.append(" ".join(f"{k}: {v}" for k, v in r["saves"]))
    for e in (r.get("effects") or "").split("\n"):
        if e: L.append("Effect: " + e.split(": ", 1)[1])
    if r.get("weight"): L.append(f"WT: {r['weight']} Size: {r.get('size', '')}".strip())
    if r.get("classes"): L.append("Class: " + r["classes"])
    if r.get("races"): L.append("Race: " + r["races"])
    return "\n".join(L)

# ---- the step DSL (build-epics.py's) -----------------------------------------------------
_part = {"name": "", "optional": False}
_seen = set()

def part(name, optional=False):
    _part["name"], _part["optional"] = name, optional

def step(id, title, kind, npc="", zone="", **kw):
    assert id not in _seen, "duplicate step id " + id
    _seen.add(id)
    s = OrderedDict(id=id, title=title, kind=kind, npc=npc, zone=zone)
    if _part["name"]: s["part"] = _part["name"]
    if kw.pop("optional", _part["optional"]): s["optional"] = True
    for k in ("npcs", "kill", "killAny", "loot", "get", "make"):
        v = kw.pop(k, None)
        if v: s[k] = list(v)
    for k in ("handin", "bring"):
        v = kw.pop(k, None)
        if v: s[k] = [{"name": n, "count": c} for n, c in (x if isinstance(x, tuple) else (x, 1) for x in v)]
    for k in ("coins", "say", "reply", "faction", "note", "caution", "spawned"):
        v = kw.pop(k, None)
        if v: s[k] = v
    times = kw.pop("times", 1)      # the step is done this often: prefarm counts what it consumes times this
    if times != 1: s["times"] = times
    assert not kw, f"unknown fields on {id}: {kw}"
    return s

def src(how, frm, zone="", count=0, later=""):
    """A prefarm source the steps cannot say (quest(supply={item: src(...)})): how = kill · buy · forage · ground · make · quest · bring."""
    d = OrderedDict(how=how)
    d["from"] = frm
    if zone: d["zone"] = zone
    if count: d["count"] = count
    if later: d["later"] = later
    return d

def hail(id, npc, zone, **kw):   return step(id, f"Hail {npc}", "say", npc, zone, say=f"Hail, {npc}", **kw)
def say(id, title, npc, zone, words, **kw): return step(id, title, "say", npc, zone, say=words, **kw)
def give(id, title, npc, zone, items, **kw): return step(id, title, "handin", npc, zone, handin=items, **kw)
def kill(id, title, mobs, zone, loot=(), **kw): return step(id, title, "kill", mobs[0], zone, kill=mobs, loot=loot, **kw)
def kill_any(id, title, mobs, zone, loot=(), **kw): return step(id, title, "kill", "", zone, killAny=mobs, loot=loot, **kw)
def combine(id, title, where, items, makes=(), **kw): return step(id, title, "combine", "", where, bring=items, make=makes, **kw)
def by_hand(id, title, kind, npc="", zone="", **kw): return step(id, title, kind, npc, zone, **kw)   # buy · forage · ground · talk · quest · give

def quest(key, name, cls, reward, level, start, wiki, steps, warning="", note="", supply=None):
    _seen.clear(); part("")
    q = OrderedDict(key=key, name=name, pack="cabilis", reward=reward, rewardStats=reward_stats(reward), classes=[cls],
                    minLevel=level, start=start, wiki="https://eqlwiki.com/" + wiki.replace(" ", "_"))
    if warning: q["warning"] = warning
    if note: q["note"] = note
    if supply: q["supply"] = OrderedDict(supply)   # prefarm: sources and counts the steps cannot say
    q["steps"] = steps()
    assert all(s["title"] for s in q["steps"])
    return q

CAB = "Cabilis"
SWAMP, LAKE, FOB, WW = "Swamp of No Hope", "Lake of Ill Omen", "Field of Bone", "Warsliks Woods"
FORGE = "A forge"

def penance(npc, item, answer="no"):
    """The Penance (optional): the way to the first item for a character who was not born with it."""
    part("The Penance — if you do not have your " + item, optional=True)
    return [
        step("pen-start", f"Hail {npc} and answer \"{answer}\" for a Ragged Book", "say", npc, CAB, say=f"Hail, {npc}", get=["Ragged Book"],
             note="Whoever was not created an Iksar of this class starts here. Read the book on the way."),
        give("pen-book", "Hand the Toilmaster the Ragged Book — keep the book he returns", "The Toilmaster", CAB, ["Ragged Book"], get=["Rites of Exoneration"]),
        say("pen-hammer", "Ask the Toilmaster for the hammer", "The Toilmaster", CAB, "I need the Hammer of Exoneration", get=["Hammer of Exoneration"]),
        say("pen-bag", "Ask the Toilmaster for the bag", "The Toilmaster", CAB, "I need the bag", get=["Penance Bag"]),
        say("pen-mortar", "Ask a mortician for the mortar and pestle", "a mortician", CAB, "I desire a mortar and pestle", get=["Grotesque Mortar and Pestle"],
            note="In the building by the Necromancer guild, on the west side."),
        combine("pen-bone", "Grind 8 Bone Fragments into Powdered Bone — seven times", "Grotesque Mortar and Pestle", [("Bone Fragment", 8)], ["Powdered Bone"], times=7,
                note="The hammer's Bone Shatter proc makes the fragments: 56 procs in all. Any long fight will do."),
        combine("pen-fill", "Combine 7 Powdered Bone and a Flask of Bloodwater in the Penance Bag", "Penance Bag",
                [("Powdered Bone", 7), "Flask of Bloodwater"], ["Filled Penance Bag"]),
        give("pen-end", f"Hand {npc} the filled bag and the Rites of Exoneration", npc, CAB, ["Filled Penance Bag", "Rites of Exoneration"], get=[item]),
    ]

GRUGL = "buy from Weaponsmith Grugl"
PENANCE = {"Bone Fragment": src("make", "the Hammer of Exoneration's Bone Shatter proc makes them — 56 procs", "",
                                later="only once the Toilmaster has given you the hammer")}

def not_written(id, after, reward):
    return by_hand(id, f"The road from the {after} to the {reward}", "quest",
                   note=f"Not written up yet: eqlwiki's page ends at the {after}. Tick this by hand when you hold the {reward}; the steps are added when a source has them.")

# ---- Shadow Knight: Crusader's Tests -> Greenmist ------------------------------------------
def shd():
    S = penance("Squire Gristle", "Pawn's Khukri")
    part("Test of the Pawn — Knave's Khukri")
    S += [say("pawn-ask", "Ask Lord Gikzic for the test of a pawn", "Lord Gikzic", CAB, "I wish to perform the test of a pawn", get=["Sarnak Head Pack"]),
          kill("pawn-heads", "Kill sarnak hatchlings for 4 Sarnak Whelp Heads", ["A Sarnak Hatchling"], LAKE, ["Sarnak Whelp Head"]),
          combine("pawn-pack", "Combine the 4 heads in the Sarnak Head Pack", "Sarnak Head Pack", [("Sarnak Whelp Head", 4)], ["Full Pack of Sarnak Heads"],
                  caution="Combine first — loose heads are not what he takes."),
          give("pawn-end", "Hand Lord Gikzic the full pack and your Pawn's Khukri", "Lord Gikzic", CAB, ["Full Pack of Sarnak Heads", "Pawn's Khukri"], get=["Knave's Khukri"])]
    part("Test of Pain — Squire's Khukri")
    S += [say("pain-ask", "Tell Lord Gikzic you will retrieve the tome", "Lord Gikzic", CAB, "I will retrieve the tome", get=["Page of a Tome"],
              note="He hands you page ten of 'Origins Of Pain'."),
          kill("pain-raiders", "Kill froglok raiders for the Tome Binder and pages one to nine", ["a froglok raider"], SWAMP, ["Tome Binder", "Page of a Tome"],
               note="The bandit camp east of Cabilis. The raiders are out at night (from 8pm game time). Pages are sold on the auction house too."),
          combine("pain-tome", "Combine the ten pages in the Tome Binder", "Tome Binder", [("Page of a Tome", 10), "Tome Binder"], ["Magically Locked Tome"]),
          give("pain-end", "Hand Lord Gikzic the tome and your Knave's Khukri", "Lord Gikzic", CAB, ["Magically Locked Tome", "Knave's Khukri"], get=["Squire's Khukri"])]
    part("Test of Suffering — Knight's Khukri")
    S += [say("suf-ask", "Accept Lord Korzin's calling", "Lord Korzin", CAB, "I accept the calling"),
          kill_any("suf-skull", "Loot a Glowing Skull in Kurn's Tower", ["Greater Scalebone", "Lesser Charbone Skeleton", "Lesser Icebone Skeleton"], "Kurn's Tower", ["Glowing Skull"],
                   caution="The skull is a temporary item: it is gone if you log out. Hand it in at once.",
                   spawned="a temporary item — it is gone when you log out"),
          give("suf-end", "Hand Lord Korzin the Glowing Skull and your Squire's Khukri", "Lord Korzin", CAB, ["Glowing Skull", "Squire's Khukri"], get=["Knight's Khukri"])]
    part("Test of the Zealot — Zealot's Khukri")
    S += [say("zeal-ask", "Tell Lord Qyzar you will rescue Grizzle", "Lord Qyzar", CAB, "I will rescue Grizzle",
              note="His opening question: \"The year is 371 AG and our father is Rile.\""),
          kill("zeal-giant", "Kill the forest giant that holds Grizzle, if he is not at the Cabilis gate", ["a forest giant"], WW, optional=True,
               note="The round building in the middle of the giant fort. An Iksar knight springs from the corpse and runs for Cabilis."),
          say("zeal-knight", "Ask the Iksar knight for the Chalp diagram", "an Iksar knight", WW, "Do you have the Chalp diagram?"),
          kill("zeal-scrolls", "Kill forest giant saplings for the Misscribed Gate and the Misscribed Lifetap", ["a Forest Giant Sapling"], WW, ["Misscribed Gate", "Misscribed Lifetap"]),
          by_hand("zeal-bottle", "Pick up the Scroll in a Bottle under water in the northwest corner", "ground", zone=WW, get=["Scroll in a Bottle"]),
          by_hand("zeal-shovel", "Buy a Shovel", "buy", get=["Shovel"]),
          give("zeal-give", "Hand the Iksar knight the two scrolls, the bottle and the Shovel", "an Iksar knight", WW,
               ["Misscribed Gate", "Misscribed Lifetap", "Scroll in a Bottle", "Shovel"], get=["Chalp Diagram"]),
          give("zeal-end", "Hand Lord Qyzar the Chalp Diagram and your Knight's Khukri", "Lord Qyzar", CAB, ["Chalp Diagram", "Knight's Khukri"], get=["Zealot's Khukri"])]
    part("Test of Betrayal — Crusader's Khukri")
    S += [say("bet-ask", "Ask Lord Qyzar about the matter of betrayal", "Lord Qyzar", CAB, "What matter of betrayal?"),
          say("bet-coin", "Tell the Iksar crusader you are ready to depart", "an Iksar crusader", CAB, "I am ready to depart", get=["Coin"],
              note="Bottom floor of the western tower. First: \"I have been sent to apprehend the traitor.\""),
          give("bet-azeal", "Hand Tracker Azeal the Coin once he kneels at the boulder", "Tracker Azeal", "Tomar's Terrorfields", ["Coin"],
               note="He leaves the outpost around 9pm game time. He turns into Hero Goxnok — follow him."),
          kill("bet-spy", "Kill a drachnid spy for the Charasis Tome", ["a drachnid spy"], "Tomar's Terrorfields", ["Charasis Tome"]),
          kill("bet-goxnok", "Hail Hero Goxnok, then kill him for the Charasis Tome Copy", ["Hero Goxnok"], "Tomar's Terrorfields", ["Charasis Tome Copy"],
               caution="He harm touches.", spawned="Tracker Azeal becomes Goxnok when handed the Coin"),
          give("bet-end", "Hand Lord Qyzar both tomes and your Zealot's Khukri", "Lord Qyzar", CAB, ["Charasis Tome", "Charasis Tome Copy", "Zealot's Khukri"], get=["Crusader's Khukri"])]
    part("Test of the Hero — Hero's Khukri")
    S += [say("hero-ask", "Ask Lord Qyzar about the visceral dagger", "Lord Qyzar", CAB, "What of the visceral dagger?"),
          by_hand("hero-dagger", "Do the Visceral Dagger quest in the Crypt of Dalnir", "quest", zone="Crypt of Dalnir", get=["The Visceral Dagger"],
                  note="Its own quest (level 30): eqlwiki.com/Visceral_Dagger."),
          give("hero-end", "Hand Lord Qyzar the dagger and your Crusader's Khukri", "Lord Qyzar", CAB, ["The Visceral Dagger", "Crusader's Khukri"], get=["Hero's Khukri"])]
    part("Test of the Lord — Lord of Pain's Khukri")
    S += [say("lord-ask", "Ask Arch Duke Xog where Argest is", "Arch Duke Xog", CAB, "Where is Argest?"),
          kill("lord-s1", "Kill the failed crypt raider for Illegible Scroll I", ["failed crypt raider"], "Kaesora", ["Illegible Scroll"]),
          kill("lord-s2", "Kill the Spectral Courier for Illegible Scrolls II, III and IV", ["Spectral Courier"], "City of Mist", ["Illegible Scroll"]),
          kill("lord-s5", "Kill a dark librarian for Illegible Scroll V", ["a dark librarian"], "Castle Mistmoore", ["Illegible Scroll"]),
          kill("lord-s6", "Kill a dark ass`t librarian for Illegible Scroll VI", ["a dark ass`t librarian"], "Castle Mistmoore", ["Illegible Scroll"]),
          kill_any("lord-keys", "Kill the goblin penkeeper and penmaster for a Bone Key, a Bone Necklace and a Stone Key", ["a goblin penkeeper", "a goblin penmaster"],
                   "Frontier Mountains", ["A Bone Key", "A Bone Necklace", "A Stone Key"], note="The slave caves, and their placeholders — or the Droga jail."),
          give("lord-argest", "Hand the enslaved iksar the three keys", "an enslaved iksar", "Frontier Mountains", ["A Bone Key", "A Bone Necklace", "A Stone Key"], get=["Coarse Iron Needle"]),
          combine("lord-tome", "Combine the six scrolls and the needle in the pottery wheel of the Droga jail", "Temple of Droga, Tinmizer's Stupendous Contraption",
                  [("Illegible Scroll", 6), "Coarse Iron Needle"], ["Stupendous Tome"]),
          give("lord-end", "Hand Arch Duke Xog the Stupendous Tome and your Hero's Khukri", "Arch Duke Xog", CAB, ["Stupendous Tome", "Hero's Khukri"], get=["Lord of Pain's Khukri"])]
    part("Crusaders of Greenmist")
    S += [hail("gm-zimor", "Librarian Zimor", CAB),
          kill_any("gm-history", "Loot The History of the Greenmist in the Chardok library", ["Loremaster Piza`tak", "Grand Lorekeeper Kino Shai`din", "Grand LoreMaster Di`Korr"], "Chardok", ["The History of the Greenmist"],
                   note="eqlwiki's checklist names Kino Shai`din beside Piza`tak, its walkthrough Di`Korr."),
          give("gm-history-give", "Hand Librarian Zimor the history", "Librarian Zimor", CAB, ["The History of the Greenmist"], get=["Note to Oxyn"]),
          give("gm-oxyn", "Hand Hierophant Oxyn the note", "Hierophant Oxyn", CAB, ["Note to Oxyn"], get=["Bottle of Liquid Deklium"]),
          give("gm-granika", "Hand Alchemist Granika the bottle", "Alchemist Granika", "The Overthere", ["Bottle of Liquid Deklium"]),
          kill("gm-golem", "Kill A Glowing Cliff Golem for the Chunk of Tynnonium", ["A Glowing Cliff Golem"], "The Overthere", ["Chunk of Tynnonium"], spawned="the golem appears when Alchemist Granika is handed the bottle"),
          give("gm-chunk", "Show Hierophant Oxyn the Chunk of Tynnonium", "Hierophant Oxyn", CAB, ["Chunk of Tynnonium"], get=["Note to Librarian Zimor"]),
          give("gm-notes", "Hand Librarian Zimor Oxyn's note", "Librarian Zimor", CAB, ["Note to Librarian Zimor"], get=["Notes from the Greenmist Tome"]),
          kill("gm-hammer", "Kill Weaponsmith Ko`Zirr for the Hammer of 1406", ["Weaponsmith Ko`Zirr"], LAKE, ["Hammer of 1406"]),
          kill_any("gm-shard", "Loot the Greenish Metal Shard in Chardok's lower caves", ["a Alchemist`s Acolyte", "An Apprentice Herbalist"], "Chardok", ["Greenish Metal Shard"],
                   note="eqlwiki's checklist names the acolyte, its walkthrough the herbalist."),
          by_hand("gm-blade", "Pick up Rile's Shattered Blade in Karnor's Castle", "ground", zone="Karnor's Castle", get=["Rile's Shattered Blade"],
                  note="On a large wooden box next to the jail area."),
          kill("gm-mirror", "Kill Drusella Sathir for the Mirror of Self-loathing", ["Drusella Sathir"], "Howling Stones", ["Mirror of Self-loathing"], note="Also seen on Drusella Sathir in Karnor's Castle."),
          by_hand("gm-paper", "Buy a Piece of Parchment and a Quill", "buy", get=["Piece of Parchment", "Quill"],
                  note="eqlwiki (17 Dec 2026): Visar Glolith in West Cabilis does not stock them — try Xylania Rainsparkle in Toxxulia Forest."),
          give("gm-tradesman", "Hand a tormented tradesman the mirror", "a tormented tradesman", "Crypt of Dalnir, the forge room", ["Mirror of Self-loathing"],
               note="Keep the forge room clear until he appears. Haggle Baron Dalnir takes his place."),
          give("gm-dalnir", "Hand Haggle Baron Dalnir the parchment, the quill and Rile's Shattered Blade", "Haggle Baron Dalnir", "Crypt of Dalnir",
               ["Piece of Parchment", "Quill", "Rile's Shattered Blade"], get=["Greenmist Design Pattern"]),
          combine("gm-forge1", "Forge the Greenmist Khukri Blade", "Crypt of Dalnir, the Grand Forge",
                  ["Greenmist Design Pattern", "Chunk of Tynnonium", "Hammer of 1406", "Notes from the Greenmist Tome"], ["Greenmist Khukri Blade"],
                  note="The hammer and the notes come back."),
          combine("gm-forge2", "Forge Greenmist", "Crypt of Dalnir, the Grand Forge",
                  ["Lord of Pain's Khukri", "Greenish Metal Shard", "Greenmist Khukri Blade", "Notes from the Greenmist Tome", "Hammer of 1406"], ["Greenmist"])]
    return S

# ---- Warrior: the pikes -> Pride of the Legion --------------------------------------------
def war():
    S = penance("Crusader Zixo", "Partisan's Pike")
    part("Militia's Pike")
    S += [say("mil-ask", "Tell Drill Master Vygan you want to upgrade the partisan pike", "Drill Master Vygan", CAB, "I desire to upgrade the partisan pike"),
          kill("mil-escort", "Kill a froglok escort for the fife and a Bixie Berry Pie", ["a froglok escort"], SWAMP, ["Froglok Escort Fife", "Bixie Berry Pie"]),
          say("mil-pie", "Ask Klok Unlar about the bixie berry pie", "Klok Unlar", CAB, "What bixie berry pie?", bring=["Bixie Berry Pie"],
              note="Bugrin the Gatherer appears outside the shop and runs — be quick."),
          kill("mil-bugrin", "Kill Bugrin the Gatherer for his head", ["Bugrin the Gatherer"], CAB, ["Iksar Head"], spawned="Bugrin appears when Klok Unlar is shown the pie"),
          give("mil-end", "Hand Drill Master Vygan the head, the fife and your Partisan's Pike", "Drill Master Vygan", CAB,
               ["Iksar Head", "Froglok Escort Fife", "Partisan's Pike"], get=["Militia's Pike"])]
    part("The Geozite Tool — needed from the Footman's Pike on")
    S += [say("geo-ask", "Tell Drill Master Vygan you want a geozite tool", "Drill Master Vygan", CAB, "I want a geozite tool", get=["Pincer Satchel"]),
          kill("geo-pincers", "Kill large scorpions for 2 Large Scorpion Pincers", ["a large scorpion"], FOB, ["Large Scorpion Pincer"]),
          combine("geo-satchel", "Combine the 2 pincers in the Pincer Satchel", "Pincer Satchel", [("Large Scorpion Pincer", 2)], ["Full Pincer Satchel"]),
          give("geo-give", "Hand Drill Master Vygan the full satchel for a note to a warlord", "Drill Master Vygan", CAB, ["Full Pincer Satchel"]),
          by_hand("geo-warlord", "Do the task of the warlord your note names", "quest", get=["Geozite Tool"],
                  note="One of three, at random: Warlord Hikyg (Swamp of No Hope) — 8 Busted Froglok Slave Shackles in his bag; Warlord Zyzz (Field of Bone) — charred bones; "
                       "Warlord Vyzer (Warsliks Woods) — stolen pages. Details: eqlwiki.com/Geozite_Tool_Quest.")]
    part("Footman's Pike")
    S += [say("foot-ask", "Tell Drill Master Kyg you will slay many beasts", "Drill Master Kyg", CAB, "I will slay many beasts", get=["Footman's Pack"]),
          kill("foot-frog", "Kill froglok bounders for 2 Froglok Bounder Javelins", ["a froglok bounder"], SWAMP, ["Froglok Bounder Javelin"]),
          kill("foot-gob", "Kill goblin hunters for 2 Goblin Hunter Javelins", ["a goblin hunter"], LAKE, ["Goblin Hunter Javelin"]),
          combine("foot-pack", "Combine the four javelins in the Footman's Pack", "Footman's Pack",
                  [("Froglok Bounder Javelin", 2), ("Goblin Hunter Javelin", 2)], ["Full Footman's Pack"]),
          give("foot-give", "Hand Drill Master Kyg the full pack and your Militia's Pike", "Drill Master Kyg", CAB, ["Full Footman's Pack", "Militia's Pike"], get=["Footman Head Plans"]),
          combine("foot-head", "Forge the Footman's Pike Head", FORGE, ["Raw Pike Head", "Footman Head Plans", "Petrified Redwood", "Geozite Tool"], ["Footman's Pike Head"],
                  note="Raw Pike Head from Weaponsmith Grugl. Petrified Redwood is foraged in Warsliks Woods or drops from succulents in The Overthere."),
          combine("foot-pike", "Forge the Footman's Pike", FORGE, ["Iron Rod", "Forging Hammer", "Footman's Pike Head"], ["Footman's Pike"],
                  note="Iron Rod and Forging Hammer from Weaponsmith Grugl.")]
    part("Soldier's Pike")
    S += [say("sol-ask", "Ask War Baron Eator about the memory of Sebilis", "War Baron Eator", CAB, "What memory of Sebilis?"),
          kill("sol-gems", "Kill thick boned skeletons for An Emerald, A Sapphire and the Thick Iksar Skull", ["thick boned skeleton"], "Kurn's Tower",
               ["An Emerald", "A Sapphire", "Thick Iksar Skull"], note="The basement. Each of the three spawns drops a different one."),
          combine("sol-ruby", "Break the ruby out of the skull in a forge", FORGE, ["Thick Iksar Skull", "Forging Hammer"], ["A Ruby"]),
          give("sol-give", "Hand War Baron Eator the three gems and your Footman's Pike", "War Baron Eator", CAB,
               ["An Emerald", "A Ruby", "A Sapphire", "Footman's Pike"], get=["Soldier Head Plans"]),
          combine("sol-head", "Forge the Soldier's Pike Head", FORGE, ["Raw Pike Head", "Soldier Head Plans", "Gold Nugget", "Geozite Tool"], ["Soldier's Pike Head"],
                  note="The Gold Nugget is foraged in Frontier Mountains — the one that identifies as Frontier Fool's Gold."),
          combine("sol-pike", "Forge the Soldier's Pike", FORGE, ["Iron Rod", "Forging Hammer", "Soldier's Pike Head"], ["Soldier's Pike"])]
    part("Trooper's Pike")
    S += [say("tro-ask", "Tell Drill Master Kyg you will assist Warlord Hikyg", "Drill Master Kyg", CAB, "I will assist Warlord Hikyg", get=["A Sealed Note"],
              note="First: \"What about Footman Moglok?\""),
          give("tro-moglok", "Hand Footman Moglok the note for the first head", "Footman Moglok", SWAMP, ["A Sealed Note"], get=["Froglok Head"]),
          kill("tro-heads", "Kill froglok outlanders for the other two Froglok Heads", ["a froglok outlander"], SWAMP, ["Froglok Head"],
               note="By the waterfall towards Trakanon's Teeth: the west spawn always drops Barsh's head; the one beside it is rarely an outlander with Flindle's."),
          give("tro-give", "Hand Warlord Hikyg the three heads and your Soldier's Pike", "Warlord Hikyg", SWAMP, [("Froglok Head", 3), "Soldier's Pike"], get=["Trooper Head Plans"]),
          combine("tro-head", "Forge the Trooper's Pike Head", FORGE, ["Raw Pike Head", "Trooper Head Plans", "Radiant Meteorite", "Geozite Tool"], ["Trooper's Pike Head"],
                  note="Radiant Meteorite is foraged in the Burning Woods."),
          combine("tro-pike", "Forge the Trooper's Pike", FORGE, ["Iron Rod", "Forging Hammer", "Trooper's Pike Head"], ["Trooper's Pike"])]
    part("Legionnaire's Mancatcher")
    S += [say("leg-ask", "Tell War Baron Eator you are a brave trooper of the empire", "War Baron Eator", CAB, "I am a brave trooper of the empire"),
          say("leg-geot", "Report to Warlord Geot", "Warlord Geot", LAKE, "I am a trooper reporting for duty", get=["Lake Garrison Pack"]),
          kill("leg-geot-kill", "Kill sarnak legionnaires for 4 Tattooed Sarnak Heads", ["a Sarnak legionnaire"], LAKE, ["Tattooed Sarnak Head"]),
          combine("leg-geot-pack", "Combine the 4 heads in the Lake Garrison Pack", "Lake Garrison Pack", [("Tattooed Sarnak Head", 4)], ["Four Sarnak Heads"]),
          give("leg-geot-give", "Hand Warlord Geot the pack for his recommendation", "Warlord Geot", LAKE, ["Four Sarnak Heads"], get=["Legionnaire Recommendation"]),
          say("leg-vyzer", "Report to Warlord Vyzer", "Warlord Vyzer", WW, "I am a trooper reporting for duty", get=["Woods Garrison Pack"]),
          kill("leg-vyzer-kill", "Kill goblin warlords for 4 Goblin Warlord Warbeads", ["goblin warlord"], WW, ["Goblin Warlord Warbeads"], note="Goblin warlords in Lake of Ill Omen carry them too."),
          combine("leg-vyzer-pack", "Combine the 4 warbeads in the Woods Garrison Pack", "Woods Garrison Pack", [("Goblin Warlord Warbeads", 4)], ["Four Warbeads"]),
          give("leg-vyzer-give", "Hand Warlord Vyzer the pack for his recommendation", "Warlord Vyzer", WW, ["Four Warbeads"], get=["Legionnaire Recommendation"]),
          say("leg-hikyg", "Report to Warlord Hikyg", "Warlord Hikyg", SWAMP, "I am a trooper reporting for duty", get=["Swamp Garrison Pack"]),
          kill("leg-hikyg-kill", "Kill froglok krup guards for 4 Krup Warrior Guards", ["froglok krup guard"], SWAMP, ["Krup Warrior Guard"]),
          combine("leg-hikyg-pack", "Combine the 4 shields in the Swamp Garrison Pack", "Swamp Garrison Pack", [("Krup Warrior Guard", 4)], ["Four Crushed Shields"]),
          give("leg-hikyg-give", "Hand Warlord Hikyg the pack for his recommendation", "Warlord Hikyg", SWAMP, ["Four Crushed Shields"], get=["Legionnaire Recommendation"]),
          give("leg-give", "Hand War Baron Eator the three recommendations and your Trooper's Pike", "War Baron Eator", CAB,
               [("Legionnaire Recommendation", 3), "Trooper's Pike"], get=["Legionnaire Crown Plans"]),
          combine("leg-crown", "Forge the Legionnaire's Mancatcher Crown", FORGE, ["Mancatcher Crown", "Legionnaire Crown Plans", "Peridot", "Geozite Tool"], ["Legionnaire's Mancatcher Crown"],
                  note="The raw crown from Weaponsmith Grugl, the Peridot from the gem merchants by the bank."),
          combine("leg-pike", "Forge the Legionnaire's Mancatcher", FORGE, ["Steel Rod", "Forging Hammer", "Legionnaire's Mancatcher Crown"], ["Legionnaire's Mancatcher"])]
    part("Pride of the Legion")
    S += [not_written("pride", "Legionnaire's Mancatcher", "Pride of the Legion")]
    return S

# ---- Monk: the shackles -> Whistling Fists ------------------------------------------------
def mnk():
    S = penance("Master Niska", "Shackle of Dust")
    TD = "Timorous Deep"
    part("Shackle of Clay")
    S += [say("clay-ask", "Tell Master Raska you want to earn the second shackle", "Master Raska", CAB, "I want to earn the second shackle", get=["First Rite Pack"],
              caution="Needs amiable faction."),
          by_hand("clay-items", "Collect Goblin Scout Beads, a Large Scorpion Pincer, a Skipping Stone and a Sabertooth Cub Canine", "loot",
                  note="Beads: Lake of Ill Omen or Warsliks Woods · pincer: Field of Bone · stone: Swamp of No Hope · canine: Lake of Ill Omen."),
          combine("clay-pack", "Combine the four in the First Rite Pack", "First Rite Pack",
                  ["Goblin Scout Beads", "Large Scorpion Pincer", "Skipping Stone", "Sabertooth Cub Canine"], ["Full First Rite Pack"]),
          give("clay-end", "Hand Master Raska the full pack", "Master Raska", CAB, ["Full First Rite Pack"], get=["Shackle of Clay"])]
    part("Shackle of Stone")
    S += [say("stone-ask", "Tell Master Raska you are ready for the task of cleansing", "Master Raska", CAB, "I am ready to perform the task of cleansing"),
          kill("stone-masks", "Kill Iksar bandits for 2 Iksar Bandit Masks", ["an iksar bandit"], FOB, ["Iksar Bandit Mask"], note="In and around the central pit, and by the Kaesora entrance."),
          give("stone-end", "Hand Master Raska the two masks and the shackles of dust and clay", "Master Raska", CAB,
               [("Iksar Bandit Mask", 2), "Shackle of Dust", "Shackle of Clay"], get=["Shackle of Stone"])]
    part("Shackle of Rock")
    S += [say("rock-ask", "Tell Master Niska you want the Shackle of Rock", "Master Niska", CAB, "I want the Shackle of Rock"),
          say("rock-rinmark", "Tell the Iksar master (Rinmark) you will return the hand", "an Iksar master", TD, "I will return the hand to Cabilis", get=["Tattered Sack from Rinmark"]),
          by_hand("rock-items", "Collect Excavator Claws, Intact Brutling Choppers, a Torn Sash and Goblin Sparring Gloves", "loot",
                  note="Claws: burynai in Kurn's Tower · choppers: a skulking brutling, Warsliks Woods · sash: a young ronin, Oasis of Marr · gloves: a goblin pit fighter, Warsliks Woods."),
          combine("rock-sack", "Combine the four in Rinmark's sack", "Tattered Sack from Rinmark",
                  ["Excavator Claws", "Intact Brutling Choppers", "Torn Sash", "Goblin Sparring Gloves"], ["Full Sack for Master"]),
          give("rock-right", "Hand the Iksar master the full sack for the right hand", "an Iksar master", TD, ["Full Sack for Master"], get=["Iksar Right Hand"]),
          step("rock-oowomp", "Pay The Great Oowomp 5 gold to call the dancing skeleton", "handin", "The Great Oowomp", TD, coins="5 gold"),
          say("rock-gomoz", "Tell the dancing skeleton you will return the hand", "a dancing skeleton", TD, "I will return the hand to Cabilis", get=["Hand With Only a Thumb"]),
          kill("rock-fingers", "Kill fingered skeletons for the four withered fingers", ["fingered skeleton"], "Kurn's Tower",
               ["Withered 2.5 Inch Finger", "Withered 3 Inch Finger", "Withered 3.1 Inch Finger", "Withered 4 Inch Finger"]),
          combine("rock-left", "Combine the four fingers in the hand", "Hand With Only a Thumb",
                  ["Withered 2.5 Inch Finger", "Withered 3 Inch Finger", "Withered 3.1 Inch Finger", "Withered 4 Inch Finger"], ["Iksar Left Hand"]),
          kill("rock-courier", "Kill a Sarnak courier for the other Iksar Left Hand", ["a Sarnak courier"], LAKE, ["Iksar Left Hand"]),
          give("rock-end", "Hand Master Niska the three hands", "Master Niska", CAB, ["Iksar Right Hand", ("Iksar Left Hand", 2)], get=["Shackle of Rock"],
               caution="Master Niska in Cabilis — not the Iksar master.")]
    part("Shackle of Copper")
    S += [say("cop-ask", "Ask Master Niska about the troubles with an outlander", "Master Niska", CAB, "What troubles with an outlander?"),
          kill("cop-kwinn", "Kill Kwinn the Outlander for his head", ["Kwinn the Outlander"], "Tomar's Terrorfields", ["An Outlander's Head"], note="A rare spawn; frogloks often kill him first."),
          give("cop-end", "Hand Master Niska the head and the shackles of stone and rock", "Master Niska", CAB,
               ["An Outlander's Head", "Shackle of Stone", "Shackle of Rock"], get=["Shackle of Copper"])]
    part("Shackle of Bronze")
    S += [say("bro-ask", "Tell Master Niska you will be her personal courier", "Master Niska", CAB, "I will be your personal courier", get=["Tin Box"]),
          give("bro-box", "Hand the Iksar master the Tin Box", "an Iksar master", TD, ["Tin Box"]),
          say("bro-garden", "Tell him you will help with his rock garden", "an Iksar master", TD, "I will assist old Rinmark in completing his rock garden", get=["Empty Tin Box"]),
          by_hand("bro-forage", "Forage a Radiant Meteorite, a Gold Nugget, Rile's Sand Coin and a Plains Pebble", "forage",
                  note="Meteorite: Burning Woods · nugget (Frontier Fool's Gold): Frontier Mountains · sand coin: Timorous Deep · pebble: the Karana plains."),
          by_hand("bro-loot", "Loot Petrified Redwood, A Scarlet Stone, Jade Magma, a Heart of Ice and an Unholy Coldstone", "loot",
                  note="Redwood: succulents in The Overthere (or foraged in Warsliks Woods) · scarlet stone: a drolvarg scavenger, Tomar's Terrorfields · magma: a burynai miner, Frontier Mountains · "
                       "heart: Icebone Skeleton, Swamp of No Hope or Lake of Ill Omen · coldstone: a goblin priest, Permafrost."),
          step("bro-tektite", "Bring Tektite two Carnelians for a Tektite fragment", "handin", "Tektite", "The Overthere, the outpost", handin=[("Carnelian", 2)], get=["Tektite"]),
          combine("bro-fill", "Combine the ten pebbles in the tin box", "Empty Tin Box",
                  ["Radiant Meteorite", "Gold Nugget", "Rile's Sand Coin", "Plains Pebble", "Petrified Redwood", "A Scarlet Stone", "Jade Magma", "Heart of Ice", "Unholy Coldstone", "Tektite"],
                  ["Pebble Filled Box"]),
          give("bro-end", "Hand the Iksar master the filled box", "an Iksar master", TD, ["Pebble Filled Box"], get=["Shackle of Bronze"])]
    part("Shackle of Steel")
    S += [say("steel-ask", "Ask the Iksar master where his student is", "an Iksar master", TD, "Where is your student?", get=["Part of a Large Key"]),
          kill("steel-copper", "Kill a goblin interrogator for the Copper Key", ["a goblin interrogator"], "Temple of Droga, the jail", ["Copper Key"], note="eqlwiki's checklist names a goblin penkeeper in Droga as well."),
          kill("steel-nickel", "Kill a coerced penkeeper for the Nickel Key", ["a coerced penkeeper"], "Crypt of Dalnir, third level", ["Nickel Key"]),
          combine("steel-key", "Combine the two keys in the key base", "Part of a Large Key", ["Copper Key", "Nickel Key"], ["Coppernickel Key"]),
          give("steel-end", "Hand the Iksar slave (Veltar) the key and the shackles of copper and bronze", "an Iksar slave", "Frontier Mountains, the goblin caves",
               ["Coppernickel Key", "Shackle of Copper", "Shackle of Bronze"], get=["Shackle of Steel"],
               caution="Hail him first. \"a crazed iksar slave\" stands in the same spot, attacks, and eats the items.")]
    part("Whistling Fists")
    S += [not_written("fists", "Shackle of Steel", "Whistling Fists")]
    return S

# ---- Shaman: the skulls -> Skyiron Cudgel of the Ancients ----------------------------------
def shm():
    S = penance("Hierophant Zand", "Iron Cudgel of the Petitioner", answer="yes")
    part("Iron Cudgel of the Clairvoyant")
    S += [say("cla-ask", "Ask Hierophant Oxyn about the lost skulls", "Hierophant Oxyn", CAB, "What lost skulls?"),
          kill("cla-skulls", "Kill Iksar outcasts for the Logrin, Morgl and Waz skulls", ["an iksar outcast"], "Cabilis sewers", ["Logrin Skull", "Morgl Skull", "Waz Skull"],
               note="The sewers under the east-side docks, or the Swamp of No Hope (harder at low level)."),
          give("cla-end", "Hand Hierophant Oxyn the three skulls and your Iron Cudgel of the Petitioner", "Hierophant Oxyn", CAB,
               ["Logrin Skull", "Morgl Skull", "Waz Skull", "Iron Cudgel of the Petitioner"], get=["Iron Cudgel of the Clairvoyant"])]
    part("Iron Cudgel of the Seer")
    S += [say("seer-ask", "Tell Hierophant Oxyn you will collect the ancient skulls", "Hierophant Oxyn", CAB, "I will assist in collecting the ancient skulls"),
          kill("seer-jawless", "Kill a rogue shaman in Warsliks Woods for the Jawless Skull", ["a rogue shaman"], WW, ["Jawless Skull"], note="Near the Field of Bone side."),
          kill("seer-mandible", "Kill a rogue shaman in the Field of Bone for A Mandible", ["a rogue shaman"], FOB, ["A Mandible"], note="Northeast of Kurn's Tower."),
          by_hand("seer-clay", "Forage Mendglow Clay", "forage", zone="Burning Woods", get=["Mendglow Clay"], note="Tradeable."),
          combine("seer-skull2", "Mend the skull on a pottery wheel", "A pottery wheel", ["Jawless Skull", "A Mandible", "Mendglow Clay"], ["Skull with II"],
                  caution="A failed combine returns only the Jawless Skull."),
          kill("seer-skull1", "Kill a stuffed barracuda for the Skull with I", ["a stuffed barracuda"], LAKE, ["Skull with I"], note="It swims around the dome in the middle of the lake."),
          give("seer-end", "Hand Hierophant Oxyn both skulls and your Iron Cudgel of the Clairvoyant", "Hierophant Oxyn", CAB,
               ["Skull with I", "Skull with II", "Iron Cudgel of the Clairvoyant"], get=["Iron Cudgel of the Seer"])]
    part("Iron Cudgel of the Mystic")
    S += [say("mys-ask", "Tell Hierophant Zand you are the chosen savior", "Hierophant Zand", CAB, "I am the chosen savior"),
          kill("mys-doll", "Kill A Goblin Hextracer for A Froglok Hex Doll", ["A Goblin Hextracer"], WW, ["A Froglok Hex Doll"], note="By the lake south of the giant fort."),
          give("mys-doll-give", "Hand Hierophant Zand the hex doll for a note", "Hierophant Zand", CAB, ["A Froglok Hex Doll"]),
          by_hand("mys-quarg", "Hand Crusader Quarg the note for A Skull Chest", "give", "Crusader Quarg", FOB, get=["A Skull Chest"],
                  note="He wanders the buildings by the Cabilis entrance. eqlwiki does not name the note."),
          kill("mys-skulls", "Kill the undead crusader for six Iksar Skulls with an 'X'", ["undead crusader"], "Kurn's Tower", ["Iksar Skull with an 'X'"],
               note="One leader's skull (lore) and five of the caste."),
          combine("mys-chest", "Combine the six skulls in the chest", "A Skull Chest", [("Iksar Skull with an 'X'", 6)], ["Full C.O.B.B. Chest"]),
          give("mys-end", "Hand Crusader Quarg the full chest and your Iron Cudgel of the Seer", "Crusader Quarg", FOB,
               ["Full C.O.B.B. Chest", "Iron Cudgel of the Seer"], get=["Iron Cudgel of the Mystic"])]
    part("Iron Cudgel of the Prophet")
    S += [say("pro-ask", "Tell Crusader Quarg you will collect the crusaders of Rok Nilok", "Crusader Quarg", FOB, "I will collect the crusaders of Rok Nilok", get=["A Skull Chest"]),
          kill("pro-skulls", "Kill goblin bloodtracers for six Tiny Glowing Skulls", ["a goblin bloodtracer"], WW, ["Tiny Glowing Skull"], note="One lore skull and five others."),
          combine("pro-chest", "Combine the six skulls in the chest", "A Skull Chest", [("Tiny Glowing Skull", 6)], ["Full C.O.R.N. Chest"]),
          give("pro-end", "Hand Mystic Dovan the full chest and your Iron Cudgel of the Mystic", "Mystic Dovan", SWAMP,
               ["Full C.O.R.N. Chest", "Iron Cudgel of the Mystic"], get=["Iron Cudgel of the Prophet"],
               note="He stands on the roof of Warlord Hikyg's building after 9pm; by day Captain Nedar is in his place.")]
    part("Iron Cudgel of the Channeler")
    S += [say("cha-ask", "Ask Hierophant Zand about the skulls of Di Nozok", "Hierophant Zand", CAB, "What skulls of Di Nozok?"),
          kill("cha-helm", "Kill a Sarnak adherant for the Iksar Skull Helm", ["a Sarnak adherant"], LAKE, ["Iksar Skull Helm"]),
          kill("cha-canopic", "Kill Overseer Dlubish for the Dai Nozok skull canopic", ["Overseer Dlubish"], "Mines of Nurga or Temple of Droga", ["Dai Nozok skull canopic"]),
          kill("cha-totems", "Kill Froglok Ton Warriors for a Ton Warrior Totem and the three Pieces of Totem", ["Froglok Ton Warrior"], SWAMP, ["Ton Warrior Totem", "Piece of Totem"]),
          combine("cha-totem2", "Mend the second totem on a pottery wheel", "A pottery wheel", [("Piece of Totem", 3), "Mendglow Clay"], ["Ton Warrior Totem"]),
          give("cha-galdon", "Hand Galdon Vok Nir the two totems, the canopic and 400 gold", "Galdon Vok Nir", "The Overthere",
               [("Ton Warrior Totem", 2), "Dai Nozok skull canopic"], coins="400 gold", get=["Iksar Skull"], caution="Mind your faction in the outpost."),
          give("cha-end", "Hand Hierophant Zand both skulls and your Iron Cudgel of the Prophet", "Hierophant Zand", CAB,
               ["Iksar Skull Helm", "Iksar Skull", "Iron Cudgel of the Prophet"], get=["Iron Cudgel of the Channeler"])]
    part("Skyiron Cudgel of the Ancients")
    S += [not_written("skyiron", "Iron Cudgel of the Channeler", "Skyiron Cudgel of the Ancients")]
    return S

# ---- Necromancer: the skullcaps -> Demi-Lich Skullcap -------------------------------------
def nec():
    S = penance("Nihilist Zeegarn", "Drape of the Brood")
    part("Apprentice Skullcap — 1st Rank")
    S += [kill("r1-brains", "Kill sarnak hatchlings for 4 Sarnak Hatchling Brains", ["A Sarnak Hatchling"], LAKE, ["Sarnak Hatchling Brain"],
               note="Keep the Torn Tapestry and the Ripped Tapestry they drop for the second rank."),
          give("r1-end", "Hand Master Xydoz the four brains", "Master Xydoz", CAB, [("Sarnak Hatchling Brain", 4)], get=["Apprentice Skullcap - 1st Rank"])]
    part("Apprentice Skullcap — 2nd Rank")
    S += [say("r2-ask", "Ask Master Xydoz about the second rank skullcap", "Master Xydoz", CAB, "What second rank skullcap?"),
          combine("r2-mend", "Tailor the Torn Tapestry and the Ripped Tapestry together", "A sewing kit", ["Torn Tapestry", "Ripped Tapestry"], ["Mended Tapestry"],
                  note="Both drop from sarnak hatchlings; Klok Sargin in Lake of Ill Omen often sells them."),
          give("r2-end", "Hand Master Xydoz the Mended Tapestry and your 1st rank skullcap", "Master Xydoz", CAB,
               ["Mended Tapestry", "Apprentice Skullcap - 1st Rank"], get=["Apprentice Skullcap - 2nd Rank"])]
    part("Apprentice Skullcap — 3rd Rank")
    S += [say("r3-ask", "Tell Master Rixiz you will do the bidding of the tower", "Master Rixiz", CAB, "I will do the bidding of the tower",
              note="He hands you a glass canopic."),
          combine("r3-powder", "Smith Bone Granite Powder", FORGE, [("Bone Chips", 2), "Forging Hammer", "Pile of Granite Pebbles"], ["Bone Granite Powder"],
                  caution="The powder is a temporary item."),
          combine("r3-fluid", "Brew Embalming Fluid", "A brew barrel", [("Bog Juice", 2), "Bone Granite Powder", "Rubbing Alcohol"], ["Embalming Fluid"]),
          kill("r3-brain", "Kill a Sarnak Crypt Raider for a Sarnak Raider Brain", ["Sarnak Crypt Raider"], LAKE, ["Sarnak Raider Brain"], note="Around the explorer tower; he comes as the area is cleared."),
          combine("r3-canopic", "Combine the brain and the fluid in the glass canopic", "The glass canopic", ["Sarnak Raider Brain", "Embalming Fluid"]),
          by_hand("r3-end", "Hand Master Rixiz the filled canopic and your 2nd rank skullcap", "give", "Master Rixiz", CAB, get=["Apprentice Skullcap - 3rd Rank"])]
    part("Dark Binder Skullcap")
    S += [hail("r4-ask", "Master Kyvix", CAB, get=["Brood Sack"]),
          by_hand("r4-items", "Collect a Creeper Cabbage, a Scorpion Telson, Intact Brutling Choppers and A Cracked Femur", "loot",
                  note="Cabbage: man eating creeper, Swamp of No Hope (it is food — do not eat it) · telson with the Poison Bolt charge: A Heartsting Scorpion, Field of Bone · "
                       "choppers: A Skulking Brutling, Warsliks Woods · femur: Greater Scalebone, Kurn's Tower."),
          combine("r4-sack", "Combine the four in the Brood Sack", "Brood Sack", ["Creeper Cabbage", "Scorpion Telson", "Intact Brutling Choppers", "A Cracked Femur"]),
          by_hand("r4-end", "Hand Master Kyvix the full sack and your 3rd rank skullcap", "give", "Master Kyvix", CAB, get=["Dark Binder Skullcap"])]
    part("Occultist Skullcap")
    S += [by_hand("r5-ask", "Ask Master Kyvix about the true mission", "talk", "Master Kyvix", CAB, get=["Spectacle"]),
          by_hand("r5-items", "Buy Green Death Rum; loot a Forsaken Pariah Mask and an Evergreen Ivy Ringband", "loot",
                  note="Rum: East Cabilis · mask: an Iksar pariah (Lake of Ill Omen, Warsliks Woods, Swamp of No Hope) · ringband: forest giant evergreens, Warsliks Woods."),
          give("r5-ryx", "Hand a skeleton worker (Ryx) the Spectacle, the rum, the mask and the ringband", "a skeleton worker", FOB,
               ["Spectacle", "Green Death Rum", "Forsaken Pariah Mask", "Evergreen Ivy Ringband"], get=["Journal"], note="On the eastern island at the north end of the zone."),
          give("r5-end", "Hand Master Kyvix the Journal and your Dark Binder Skullcap", "Master Kyvix", CAB, ["Journal", "Dark Binder Skullcap"], get=["Occultist Skullcap"])]
    part("Revenant Skullcap")
    S += [say("r6-ask", "Tell Keeper Rott you are the chosen occultist", "Keeper Rott", CAB, "I am the chosen occultist", caution="Needs high amiable Brood of Kotiz faction."),
          kill("r6-candle", "Kill sarnak revenants for the Stem and the Foot of Candlestick", ["A sarnak revenant"], LAKE, ["Stem of Candlestick", "Foot of Candlestick"]),
          give("r6-end", "Hand Master Kyvix both pieces and your Occultist Skullcap", "Master Kyvix", CAB,
               ["Stem of Candlestick", "Foot of Candlestick", "Occultist Skullcap"], get=["Revenant Skullcap"])]
    part("Sorcerer Skullcap")
    S += [say("r7-ask", "Tell Harbinger Glosk you are the new revenant", "Harbinger Glosk", CAB, "I am the new revenant", get=["Unfinished Sceptre"],
              caution="Needs kindly Brood of Kotiz faction; skeletal form helps."),
          kill("r7-rokgus", "Kill Chief RokGus for the Eye of RokGus", ["Chief RokGus"], "Temple of Droga", ["Eye of RokGus"]),
          kill("r7-oracle", "Kill A Sarnak gem oracle for the Gem of Yet to Come", ["A Sarnak gem oracle"], LAKE, ["Gem of Yet to Come"], note="The southwest fort — or the south ruins of The Overthere."),
          kill("r7-jack", "Kill Red Eye Jack for the Jewel of Ganak", ["Red Eye Jack"], "Tomar's Terrorfields", ["Jewel of Ganak"]),
          kill("r7-charbone", "Kill a greater charbone for the Shiny Emerald", ["greater charbone"], "Emerald Jungle", ["Shiny Emerald"]),
          kill("r7-smith", "Kill An Undead Blacksmith for the Forge Hammer of Dalnir", ["An Undead Blacksmith"], "Crypt of Dalnir, third level", ["Forge Hammer of Dalnir"]),
          combine("r7-sceptre", "Forge the sceptre in the Forge of Dalnir", "Crypt of Dalnir, the Forge of Dalnir",
                  ["Unfinished Sceptre", "Eye of RokGus", "Gem of Yet to Come", "Jewel of Ganak", "Shiny Emerald", "Forge Hammer of Dalnir"], ["Sceptre of Emperor Vekin"]),
          give("r7-end", "Hand Harbinger Glosk the sceptre and your Revenant Skullcap", "Harbinger Glosk", CAB, ["Sceptre of Emperor Vekin", "Revenant Skullcap"], get=["Sorcerer Skullcap"])]
    part("Necromancer Skullcap")
    S += [say("r8-ask", "Tell an Iksar hermit about the great sorcerer", "An Iksar hermit", CAB, "great sorcerer", get=["Flaxen Hilt"]),
          kill("r8-hair", "Kill Chief RokGus for the Flaxen Lock of Hair", ["Chief RokGus"], "Temple of Droga", ["Flaxen Lock of Hair"], note="A rare drop."),
          kill("r8-whip", "Kill A wulfware lonewolf for the Yellow Whip", ["A wulfware lonewolf"], "Dreadlands", ["Yellow Whip"]),
          by_hand("r8-bookmark", "Do The Tome Raider quest for the Large Tassel Bookmark", "quest", zone="Kaesora", get=["Large Tassel Bookmark"]),
          combine("r8-whip-make", "Combine the three in the Flaxen Hilt", "Flaxen Hilt", ["Flaxen Lock of Hair", "Yellow Whip", "Large Tassel Bookmark"], ["Barbed Scale Whip"]),
          give("r8-end", "Hand an Iksar hermit the whip and your Sorcerer Skullcap", "An Iksar hermit", CAB, ["Barbed Scale Whip", "Sorcerer Skullcap"], get=["Necromancer Skullcap"])]
    part("Demi-Lich Skullcap")
    S += [not_written("demilich", "Necromancer Skullcap", "Demi-Lich Skullcap")]
    return S

# ---- Beastlord: the claws -> Claw of the Spiritual Elder ----------------------------------
def bst():
    S = []
    part("Claw of the Cub")
    S += [say("cub-ask", "Tell Prime Patriarch Vuzx you will help aid the cause", "Prime Patriarch Vuzx", CAB, "I will help aid in our cause",
              note="No penance for beastlords. For faction, do Trooper Mozo's bone chips first."),
          by_hand("cub-items", "Collect a Sarnak Raider Brain, a Froglok Bounder Javelin, an Iksar Bandit Mask and a Mandible", "loot",
                  note="Brain: a sarnak crypt raider, Lake of Ill Omen · javelin: a froglok bounder, Swamp of No Hope · mask: an iksar bandit, the pit in Field of Bone · "
                       "mandible: a rogue shaman near Kurn's Tower."),
          give("cub-end", "Hand Prime Patriarch Vuzx the four", "Prime Patriarch Vuzx", CAB,
               ["Sarnak Raider Brain", "Froglok Bounder Javelin", "Iksar Bandit Mask", "Mandible"], get=["Claw of the Cub"])]
    part("Claw of the Scout")
    S += [say("sco-ask", "Tell Elder Patriarch Ixthal you wish to become a Patriarch", "Elder Patriarch Ixthal", CAB, "I wish to become a Patriarch of Cabilis"),
          by_hand("sco-items", "Collect a Cracked Femur, a Creeper Cabbage and Lichenclover", "loot",
                  note="Femur: skeletons in the newbie zones · cabbage: man eating creepers · lichenclover: froglok ton warriors — all in the Swamp of No Hope."),
          give("sco-end", "Hand Elder Patriarch Ixthal the three and your Claw of the Cub", "Elder Patriarch Ixthal", CAB,
               ["Cracked Femur", "Creeper Cabbage", "Lichenclover", "Claw of the Cub"], get=["Claw of the Scout"])]
    part("Claw of the Apprentice")
    S += [say("app-ask", "Ask Elder Patriarch Ixthal about the missing member", "Elder Patriarch Ixthal", CAB, "What missing member?",
              note="eqlwiki: the lead-in dialogue seems broken, this phrase skips it; level 20 may be needed."),
          say("app-welgaz", "Tell the injured traveller (Welgaz) who sent you", "an injured traveller", WW, "Elder Patriarch Ixthal sent me to find you", note="Directly north of Cabilis."),
          by_hand("app-food", "Bake Noodles and brew Legion Lager", "combine",
                  note="Noodles: Baking, trivial 31 · Legion Lager: Brewing, trivial 36 — Deadbone Barley (foraged, Field of Bone) and a Giant Blood Sac (leeches, Swamp of No Hope)."),
          give("app-give", "Hand the injured traveller the Noodles and the Legion Lager", "an injured traveller", WW, ["Noodles", "Legion Lager"], get=["Welgaz's Note"]),
          give("app-end", "Hand Elder Patriarch Ixthal the note and your Claw of the Scout", "Elder Patriarch Ixthal", CAB, ["Welgaz's Note", "Claw of the Scout"], get=["Claw of the Apprentice"])]
    part("Claw of the Young Patriarch")
    S += [say("you-ask", "Tell Elder Patriarch Ixthal you wish to aid the cause", "Elder Patriarch Ixthal", CAB, "I wish to aid the cause", get=["Spiritual Tome"]),
          kill("you-plans", "Kill kly evokers for the eight Battle Plans", ["a kly evoker"], "Crypt of Dalnir", ["Battle Plans"],
               note="Eight DIFFERENT plans that look the same — check each one's lore."),
          combine("you-tome", "Combine the eight plans in the Spiritual Tome", "Spiritual Tome", [("Battle Plans", 8)]),
          by_hand("you-end", "Hand Elder Patriarch Ixthal the tome and your Claw of the Apprentice", "give", "Elder Patriarch Ixthal", CAB, get=["Claw of the Young Patriarch"])]
    part("Claw of the Mature Patriarch")
    S += [hail("mat-zreezas", "Zreezas", CAB, optional=True, note="Downstairs from the guildmasters. His story, and the Hidden Plans from a corrupt spiritualist, are not needed for the hand-in."),
          kill("mat-symbols", "Kill the three loyal followers for a Symbol of Lativ each", ["a loyal follower"], "Dreadlands · Frontier Mountains · Burning Woods", ["Symbol of Lativ"]),
          give("mat-end", "Hand Elder Patriarch Ixthal the three symbols and your Claw of the Young Patriarch", "Elder Patriarch Ixthal", CAB,
               [("Symbol of Lativ", 3), "Claw of the Young Patriarch"], get=["Claw of the Mature Patriarch"])]
    part("Claw of the Spiritual Elder")
    S += [say("eld-ask", "Ask Zreezas where Lativ is", "Zreezas", CAB, "Where is Lativ?"),
          kill("eld-lativ", "Kill Lativ for his remains", ["Lativ"], "Trakanon's Teeth", ["Lativ's Remains"]),
          by_hand("eld-show", "Show the remains to Zreezas, then to Prime Patriarch Vuzx", "talk", "Prime Patriarch Vuzx", CAB),
          say("eld-container", "Tell Prime Patriarch Vuzx you can find the pieces of the seal", "Prime Patriarch Vuzx", CAB, "I am capable of finding the pieces of the seal", get=["Vuzx's Container"]),
          by_hand("eld-seals", "Loot the four Broken Seals from the rare spawns of the City of Mist", "loot", zone="City of Mist", get=["Broken Seal"],
                  note="Chipped, cracked, damaged and splintered."),
          by_hand("eld-kiola", "Brew Heady Kiola", "combine", get=["Heady Kiola"]),
          combine("eld-seal", "Combine the kiola, the remains and the four seals in Vuzx's Container", "Vuzx's Container",
                  ["Heady Kiola", "Lativ's Remains", ("Broken Seal", 4)], ["Seal of Choatl"]),
          by_hand("eld-spirit", "Take the seal to Lativ's spirit and hail him for the Sacred Figurine", "talk", "Lativ", "Emerald Jungle", get=["Sacred Figurine"]),
          give("eld-end", "Hand Elder Patriarch Ixthal the Sacred Figurine and your Claw of the Mature Patriarch", "Elder Patriarch Ixthal", CAB,
               ["Sacred Figurine", "Claw of the Mature Patriarch"], get=["Claw of the Spiritual Elder"],
               note="Tell Prime Patriarch Vuzx \"I have completed the mission\" first.")]
    return S

QUESTS = [
    quest("cab-war", "Trial of the Warrior", "WAR", "Pride of the Legion", 1, "Drill Master Vygan · Cabilis", "Warrior Pike Quests", war,
          note="eqlwiki's page ends at the Legionnaire's Mancatcher: the Champion's and Warlord mancatchers and the Pride of the Legion are not written up.",
          supply={**PENANCE,
                  "Raw Pike Head": src("buy", GRUGL + " — one for each of the three pike heads", CAB, count=3),
                  "Iron Rod": src("buy", GRUGL + " — one for each of the three pikes", CAB, count=3),
                  "Forging Hammer": src("buy", GRUGL + " — the guide buys a new one each tier", CAB),
                  "Mancatcher Crown": src("buy", GRUGL, CAB), "Steel Rod": src("buy", GRUGL, CAB),
                  "Peridot": src("buy", "buy from the gem merchants by the bank", CAB),
                  "Petrified Redwood": src("forage", "forage — or drops from succulents in The Overthere", WW),
                  "Gold Nugget": src("forage", "forage — the one that identifies as Frontier Fool's Gold", "Frontier Mountains"),
                  "Radiant Meteorite": src("forage", "forage — tradable", "Burning Woods")}),
    quest("cab-shd", "Trial of the Shadow Knight", "SHD", "Greenmist", 1, "Arch Duke Xog · Cabilis", "Crusader's Tests", shd,
          warning="The last test goes through Chardok's library, Karnor's Castle, Howling Stones (Drusella Sathir) and the Crypt of Dalnir — a group's work.",
          note="Crusaders of Greenmist faction carries the tests; bone chips raise it.", supply=PENANCE),
    quest("cab-mnk", "Trial of the Monk", "MNK", "Whistling Fists", 1, "Grand Master Glox · Cabilis", "Monk Shackle Quests", mnk,
          warning="Every shackle is handed in for a later one — never destroy an old shackle.",
          note="eqlwiki's page ends at the Shackle of Steel: the road to the Whistling Fists is not written up.",
          supply={**PENANCE,
                  "Goblin Scout Beads": src("kill", "drops from goblin scouts — Warsliks Woods and Lavastorm too", LAKE),
                  "Large Scorpion Pincer": src("kill", "drops from a large scorpion", FOB),
                  "Skipping Stone": src("kill", "drops from a froglok skipper", SWAMP),
                  "Sabertooth Cub Canine": src("kill", "drops from sabertooth cubs", LAKE),
                  "Excavator Claws": src("kill", "drops from burynai excavators — Field of Bone too", "Kurn's Tower"),
                  "Intact Brutling Choppers": src("kill", "drops from a skulking brutling", WW),
                  "Torn Sash": src("kill", "drops from a young ronin", "Oasis of Marr"),
                  "Goblin Sparring Gloves": src("kill", "drops from a goblin pit fighter", WW),
                  "Carnelian": src("buy", "buy from a gem vendor"),
                  "Radiant Meteorite": src("forage", "forage", "Burning Woods"),
                  "Gold Nugget": src("forage", "forage — the one that identifies as Frontier Fool's Gold", "Frontier Mountains"),
                  "Rile's Sand Coin": src("forage", "forage", "Timorous Deep"),
                  "Plains Pebble": src("forage", "forage", "the Karana plains"),
                  "Petrified Redwood": src("kill", "drops from succulents — or forage it in Warsliks Woods", "The Overthere"),
                  "A Scarlet Stone": src("kill", "drops from a drolvarg scavenger", "Tomar's Terrorfields"),
                  "Jade Magma": src("kill", "drops from a burynai miner", "Frontier Mountains"),
                  "Heart of Ice": src("kill", "drops from an Icebone Skeleton — Lake of Ill Omen too", SWAMP),
                  "Unholy Coldstone": src("kill", "drops from a goblin priest", "Permafrost")}),
    quest("cab-shm", "Trial of the Shaman", "SHM", "Skyiron Cudgel of the Ancients", 5, "Hierophant Oxyn · Cabilis", "Shaman Skull Quests", shm,
          note="eqlwiki's page ends at the Iron Cudgel of the Channeler: the later cudgels are not written up.",
          supply={**PENANCE, "Mendglow Clay": src("forage", "forage — one for each of the two mendings, tradable", "Burning Woods", count=2)}),
    quest("cab-nec", "Trial of the Necromancer", "NEC", "Demi-Lich Skullcap", 4, "Master Xydoz · Cabilis", "Necromancer Skullcap Quests", nec,
          warning="Brood of Kotiz faction gates the later ranks (high amiable for the sixth, kindly for the seventh).",
          note="eqlwiki's page ends at the Necromancer Skullcap: the road to the Demi-Lich Skullcap is not written up.",
          supply={**PENANCE,
                  "Torn Tapestry": src("kill", "drops from A Sarnak Hatchling — Klok Sargin often sells it", LAKE),
                  "Ripped Tapestry": src("kill", "drops from A Sarnak Hatchling — Klok Sargin often sells it", LAKE),
                  "Bone Chips": src("buy", "buy, or loot from skeletons"),
                  "Forging Hammer": src("buy", "buy"),
                  "Rubbing Alcohol": src("buy", "buy"),
                  "Pile of Granite Pebbles": src("quest", "the reward of the separate Granite Pebbles quest"),
                  "Bog Juice": src("make", "crafted — eqlwiki gives no recipe"),
                  "Creeper Cabbage": src("kill", "drops from a man eating creeper — it is food, do not eat it", SWAMP),
                  "Scorpion Telson": src("kill", "drops from A Heartsting Scorpion — the one with a Poison Bolt charge", FOB),
                  "Intact Brutling Choppers": src("kill", "drops from A Skulking Brutling", WW),
                  "A Cracked Femur": src("kill", "drops from Greater Scalebone — Lake of Ill Omen and Field of Bone too", "Kurn's Tower"),
                  "Green Death Rum": src("buy", "buy in East Cabilis", CAB),
                  "Forsaken Pariah Mask": src("kill", "drops from an Iksar pariah — Warsliks Woods and Swamp of No Hope too", LAKE),
                  "Evergreen Ivy Ringband": src("kill", "drops from forest giant evergreens", WW)}),
    quest("cab-bst", "Trial of the Beastlord", "BST", "Claw of the Spiritual Elder", 1, "Prime Patriarch Vuzx · Cabilis", "Claw of the Spiritual Elder Quest", bst,
          warning="Every claw is handed in for the next — keep the lower claws even if you never wear them.",
          supply={"Sarnak Raider Brain": src("kill", "drops from a sarnak crypt raider", LAKE),
                  "Froglok Bounder Javelin": src("kill", "drops from a froglok bounder", SWAMP),
                  "Iksar Bandit Mask": src("kill", "drops from an iksar bandit, in and around the pit", FOB),
                  "Mandible": src("kill", "drops from a rogue shaman near Kurn's Tower", FOB),
                  "Cracked Femur": src("kill", "drops from skeletons all over the newbie zones", SWAMP),
                  "Creeper Cabbage": src("kill", "drops from man eating creepers", SWAMP),
                  "Lichenclover": src("kill", "drops from froglok ton warriors — or forage it in Field of Bone", SWAMP),
                  "Noodles": src("make", "Baking, trivial 31 — needs eggs of any kind"),
                  "Legion Lager": src("make", "Brewing, trivial 36 — Deadbone Barley (forage, Field of Bone) and a Giant Blood Sac (leeches, Swamp of No Hope)")}),
]

DOC = OrderedDict(
    credit="Trials of Cabilis steps transcribed from eqlwiki.com's Cabilis class quest pages; step-tracking design EQL Assistant.",
    pack="cabilis",
    notice="The Trials of Cabilis are by class, not race — a non-Iksar starts with the penance and some faction work. The steps are eqlwiki's write-ups, not yet checked against the live game: "
           "a name the game spells differently will not tick by itself — tick the step by hand.",
    footer="Six class quest lines from eqlwiki. The Warrior, Monk, Shaman and Necromancer pages stop before the final reward — the missing steps are added as they are written up.",
    quests=QUESTS)

OUT = os.path.join(ROOT, "data", "cabilis-quests.json")
io.open(OUT, "w", encoding="utf-8", newline="\n").write(json.dumps(DOC, ensure_ascii=False, indent=1) + "\n")
total = 0
for q in QUESTS:
    req = [s for s in q["steps"] if not s.get("optional")]
    parts = list(OrderedDict.fromkeys(s.get("part", "") for s in q["steps"]))
    total += len(q["steps"])
    print(f"{q['name']:28s} steps {len(q['steps']):3d}  required {len(req):3d}  parts {len(parts)}  reward {q['reward']}  stats {'yes' if q['rewardStats'] else 'no'}")
print("total steps", total)
