import sys, os, re, json, html
loc, out = sys.argv[1], sys.argv[2]
CARS = [("troll","killerj"),("zephyr","photon"),("doppler","stingray"),("dirtdevil","dirtdevil"),("grantorino","metaljudge"),
        ("mustang","windrider"),("hotrod","wildfire"),("caterpillar","rampage"),("martyr","metalherald"),("littlemonster","littlemonster"),
        ("towtruck","clunker"),("blacklotus","blacklotus"),("crazyhag","artificer"),("biker","vulture"),("icecream","icebringer"),
        ("tank","peacemaker"),("ufo","stargazer"),("vehicle18","calamity")]
ROLE = {"Interceptador":"Interceptador","Suporte":"Suporte","Transportador":"Transportador"}
def load(lang):
    d = {}
    for f in ("CharactersBaseInfo.xml","CharactersMatchInfo.xml"):
        txt = open(os.path.join(loc, lang, f), encoding="utf-8-sig").read()
        for k, v in re.findall(r'<entry name="([^"]+)">(.*?)</entry>', txt, re.S):
            d.setdefault(k, v)
    return d
def clean(s):
    s = html.unescape(s or "")
    s = re.sub(r"\[[0-9a-fA-F]{6}\]|\[-\]|\[/?[a-z]\]", "", s)
    s = re.sub(r"<[^>]+>", "", s)
    return re.sub(r"\s+", " ", s).strip()
langs = {"pt":"PT","en":"EN","es":"ES"}
data = {l: load(L) for l, L in langs.items()}
SLOTS = [("00","w1"),("01","w2"),("03","w3"),("02","special"),("PASSIVE","passive")]
res = []
for code, cid in CARS:
    K = code.upper()
    pt = data["pt"]
    m = {"id": cid, "name": clean(pt[f"{K}_NAME"]).rstrip("."), "role": ROLE[clean(pt[f"{K}_TYPE"])], "text": {}}
    for l in langs:
        d = data[l]
        m["text"][l] = {
            "description": clean(d.get(f"{K}_DESCRIPTION")),
            "weapons": [{"slot": s, "name": clean(d.get(f"{K}_GADGET_{g}_NAME")), "desc": clean(d.get(f"{K}_GADGET_{g}_DESC") or d.get(f"{K}_GADGET_{g}_BASE"))}
                        for g, s in SLOTS if clean(d.get(f"{K}_GADGET_{g}_NAME"))],
        }
    res.append(m)
with open(out, "w", encoding="utf-8") as f:
    f.write("// Generated from the game's own localization files (CharactersBaseInfo / CharactersMatchInfo).\n")
    f.write("// Images: /game/cars/<id>-car.webp and /game/cars/<id>-pilot.webp\n")
    f.write("export const MACHINES = " + json.dumps(res, ensure_ascii=False, indent=2) + ";\n")
for m in res: print(m["id"], m["name"], m["role"], len(m["text"]["pt"]["weapons"]), m["text"]["pt"]["description"][:60])
