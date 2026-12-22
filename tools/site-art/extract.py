import sys, os, UnityPy
src, out = sys.argv[1], sys.argv[2]
CARS = {"troll":"killerj","zephyr":"photon","doppler":"stingray","dirtdevil":"dirtdevil","grantorino":"metaljudge",
        "mustang":"windrider","hotrod":"wildfire","caterpillar":"rampage","martyr":"metalherald","littlemonster":"littlemonster",
        "towtruck":"clunker","blacklotus":"blacklotus","crazyhag":"artificer","biker":"vulture","icecream":"icebringer",
        "tank":"peacemaker","ufo":"stargazer","vehicle18":"calamity"}
jobs = []  # (bundle, texture name (lower), out path, max width, quality)
for k, v in CARS.items():
    jobs.append((f"{k}_skin_thumb_content.hmm", f"{k}_driver", f"cars/{v}-pilot.webp", 360, 86))
    jobs.append((f"{k}_skin_thumb_content.hmm", f"{k}_skin_00", f"cars/{v}-car.webp", 342, 86))
jobs += [
  ("arenaselector_content.hmm", "metal_god_arena_selector_texture", "arenas/metal-god.webp", 1080, 82),
  ("arenaselector_content.hmm", "temple_of_sacrifice_arena_selector_texture", "arenas/temple-of-sacrifice.webp", 1080, 82),
  ("arenaselector_content.hmm", "new_sacrifice_arena_selector_texture", "arenas/sacrifice-sanctuary.webp", 1080, 82),
  ("arenaselector_content.hmm", "pinball_arena_selector_texture", "arenas/cursed-necropolis.webp", 1080, 82),
  ("welcomebgs_content.hmm", "ranked_art_bg", "bg/ranked.webp", 1920, 80),
  ("loading_content.hmm", "metal_god_arena_bg_loading", "bg/metal-god.webp", 1920, 78),
  ("loading_content.hmm", "newsacrifice_bg_loading_red", "bg/sacrifice-red.webp", 1920, 78),
  ("loading_content.hmm", "pinball_arena_bg_loading", "bg/necropolis.webp", 1920, 78),
  ("character_selection_content.hmm", "bg_shop", "bg/garage.webp", 1920, 78),
  ("role_content.hmm", "role_icon_interceptor", "roles/interceptador.webp", 88, 90),
  ("role_content.hmm", "role_icon_support", "roles/suporte.webp", 88, 90),
  ("role_content.hmm", "role_icon_transporter", "roles/transportador.webp", 88, 90),
]
for lg in ("bronze","silver","gold","heavymetal"):
    jobs.append(("400x400_content.hmm", f"ranking_{lg}_league_icon_400", f"leagues/{lg}.webp", 400, 88))
by_bundle = {}
for j in jobs: by_bundle.setdefault(j[0], []).append(j)
done = set()
for bundle, js in by_bundle.items():
    env = UnityPy.load(os.path.join(src, bundle))
    want = {j[1]: j for j in js}
    for obj in env.objects:
        if obj.type.name != "Texture2D": continue
        d = obj.read()
        j = want.get(d.m_Name.lower())
        if not j or j[2] in done: continue
        img = d.image
        if img.width > j[3]:
            img = img.resize((j[3], round(img.height * j[3] / img.width)))
        p = os.path.join(out, j[2]); os.makedirs(os.path.dirname(p), exist_ok=True)
        img.save(p, "WEBP", quality=j[4], method=6)
        done.add(j[2])
for j in jobs:
    if j[2] not in done: print("MISSING", j[1], "in", j[0])
print(len(done), "images")
