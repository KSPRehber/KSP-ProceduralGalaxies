"""Hiding non-travel bodies (owner, 2026-12-08): the root and parked pool slots are kept out of the cheat menu's body
pickers, Blueshift's star and planet lists and MechJeb's TWR body picker, and parked slots read "PG unused slot NN".
Routes: Dev/HideProbe.cs (GET /hide, POST /hide/cheat, /hide/set-orbit, /hide/blueshift); travel helpers from
p4step2.py. Saves: a copy of pgtravel (default pghide); never pgtest or pgrings.

Writes hide.json and shots/ to PG_TEST_OUT. Each check prints PASS or FAIL.

Usage: python3 hide.py <case> [<case> ...]   (env: KAB_KSP_DIR etc. for the install under test; HIDE_SAVE=<save>)
  names      in the Tracking Station: the non-travel list (root + parked slots), parked slots named "PG unused slot NN",
             shown slots not; then a system loaded into group 1 and unloaded again: its slots get body names, then
             "PG unused slot NN" back
  cheat      in flight: the Set Orbit picker stepped forward and back through every body, and Set Position likewise, never
             shows a non-travel body and reaches every travel body; Set Orbit to a shown generated planet still works
  mechjeb    (MechJeb2 installed) the patch applied, and the TWR picker's rows hold every travel body and no other
  blueshift  (Blueshift installed) its stars and planets hold no non-travel body, a ship orbiting the root reads
             Interstellar; with the filter switched off (dev switch) and the scene reloaded, the old behaviour comes back
"""
import json, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import p4step2 as s2  # noqa: E402
from pgtest import ksp, pg  # noqa: E402

SAVE = os.environ.get("HIDE_SAVE", "pghide")
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "hide"))
os.makedirs(OUT + "/shots", exist_ok=True)
s2.SAVE = SAVE
s2.OUT = OUT

def guard(name=SAVE):
    st = ksp.state()
    if st.get("save") in ("pgtest", "pgrings"):
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name])

s2.guard = guard

R = {}
JSON = os.path.join(OUT, "hide.json")
if os.path.exists(JSON):
    R = json.load(open(JSON))

def save_results():
    json.dump(R, open(JSON, "w"), indent=1, default=str)

def log(key, value):
    R[key] = value
    print(key, json.dumps(value, default=str)[:900], flush=True)
    save_results()

def verdict(key, ok, detail=""):
    R.setdefault("verdicts", {})[key] = {"pass": bool(ok), "detail": str(detail)[:400], "at": time.strftime("%Y-%m-%d %H:%M:%S")}
    print(("PASS " if ok else "FAIL ") + key + (": " + str(detail)[:300] if detail != "" else ""), flush=True)
    save_results()

def shot(name):
    try:
        ksp.screenshot(f"{OUT}/shots/{name}.png", width=1024)
    except Exception as e:
        print("screenshot", name, "failed:", e, flush=True)

def call(path, body=None, method=None):
    r = s2.call(path, body, method)
    for _ in range(8):  # the debug screen's Cheats tab is built a frame or more after it is opened
        if not (isinstance(r, dict) and str(r.get("reason", "")).startswith("opening the Cheats tab")):
            break
        time.sleep(1.5)
        r = s2.call(path, body, method)
    return r

def hide():
    return call("/hide", method="GET")

def ensure_ts():
    st = ksp.state()
    if st.get("save") != SAVE or not st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            s2.scene("TRACKSTATION", save=False); time.sleep(4)
        ksp.load_save(SAVE, scene="TRACKSTATION"); time.sleep(8)
    elif st.get("scene") != "TRACKSTATION":
        s2.scene("TRACKSTATION", save=True); time.sleep(5)
    guard()

def no_exceptions(key, mark):
    errs = s2.errors_since(mark)
    exc = s2.exceptions(errs)
    verdict(key + ".noExceptions", not exc, exc[:4])

def names_ok(h, key):
    non = h.get("nonTravel") or []
    slots = h.get("slots") or []
    parked = [s for s in slots if s.get("parked")]
    shown = [s for s in slots if not s.get("parked")]
    names = {n["bodyName"] for n in non}
    verdict(key + ".rootListed", "PGOrigin" in names, sorted(names)[:6])
    verdict(key + ".parkedAreNonTravel", all(s["slot"] in names for s in parked), "%d parked, %d non-travel" % (len(parked), len(non)))
    verdict(key + ".shownAreTravel", not any(s["slot"] in names for s in shown), [s["slot"] for s in shown][:8])
    bad = [s for s in parked if not str(s.get("displayName", "")).startswith("PG unused slot " + s["slot"][-2:])]
    verdict(key + ".parkedNamed", not bad, bad[:3] or "%d parked slots named PG unused slot NN" % len(parked))
    badshown = [s for s in shown if str(s.get("displayName", "")).startswith("PG unused slot")]
    verdict(key + ".shownNamed", not badshown, badshown[:3] or [s["displayName"] for s in shown][:4])
    reach = {r["bodyName"] for r in h.get("cheatReachable") or []}
    verdict(key + ".cheatReachable", not (reach & names) and len(reach) == h.get("bodies", 0) - len(non),
            "%d reachable of %d bodies" % (len(reach), h.get("bodies", 0)))

# ------------------------------------------------------------------ cases

def case_names():
    ensure_ts()
    mark = ksp.mark("hide-names")
    h = hide(); log("names.before", {k: h.get(k) for k in ("bodies", "nonTravel")})
    verdict("names.root", any(n["bodyName"] == "PGOrigin" and n["displayName"].startswith("Deep space") for n in h.get("nonTravel") or []),
            [n for n in h.get("nonTravel") or [] if n["bodyName"] == "PGOrigin"])
    names_ok(h, "names.before")
    g = call("/gmap/load", {"star": s2.G, "group": 1}); log("names.load", g); time.sleep(6)
    h = hide(); names_ok(h, "names.loaded")
    group1 = [s for s in h.get("slots") or [] if int(s["slot"][-2:]) >= 40 and not s.get("parked")]
    verdict("names.loadedGroup1Shown", len(group1) > 0, [s["displayName"] for s in group1][:5])
    u = call("/gmap/unload", {"group": 1}); log("names.unload", u); time.sleep(5)
    h = hide(); names_ok(h, "names.unloaded")
    group1 = [s for s in h.get("slots") or [] if int(s["slot"][-2:]) >= 40]
    verdict("names.unloadedGroup1Parked", all(s.get("parked") for s in group1), len(group1))
    no_exceptions("names", mark)

def flight():
    ensure_ts()
    for name in ("P4T2-home", "P4T2-trav"):
        pid, where = s2.find(name)
        if pid and where == "flight":
            s2.fly(name); time.sleep(8)
            return name
    raise RuntimeError("no test vessel in the flight state")

def case_cheat():
    name = flight()
    mark = ksp.mark("hide-cheat")
    h = hide()
    non = {n["bodyName"] for n in h.get("nonTravel") or []}
    total = h.get("bodies", 0)
    travel = total - len(non)
    for screen in ("orbit", "position"):
        for d in (1, -1):
            r = call("/hide/cheat", {"screen": screen, "dir": d, "clicks": total + 2})
            if not r.get("ok"):
                verdict("cheat.%s.%s" % (screen, "fwd" if d > 0 else "back"), False, r.get("reason")); continue
            seen = [x["bodyName"] for x in r.get("shown") or []]
            bad = [b for b in seen if b in non]
            verdict("cheat.%s.%s.noNonTravel" % (screen, "fwd" if d > 0 else "back"), not bad, bad[:4] or "%d clicks" % len(seen))
            verdict("cheat.%s.%s.reachesAll" % (screen, "fwd" if d > 0 else "back"), len(set(seen)) == travel,
                    "%d distinct of %d travel bodies" % (len(set(seen)), travel))
            if screen == "orbit" and d > 0:
                log("cheat.orbit.sample", [x.get("text") for x in (r.get("shown") or [])][:12])
    shot("cheat-set-orbit")
    target = next((s["slot"] for s in h.get("slots") or [] if not s.get("parked") and s["slot"] not in ("PGSlot00", "PGSlot40")), None)
    if target:
        r = call("/hide/set-orbit", {"body": target, "altitude": 250000}); log("cheat.setOrbit", r); time.sleep(5)
        st = s2.active()
        verdict("cheat.setOrbit.works", r.get("ok") and st.get("mainBody") == target, "%s -> mainBody %s" % (target, st.get("mainBody")))
        r = call("/hide/set-orbit", {"body": "Kerbin", "altitude": 300000}); time.sleep(5)
    no_exceptions("cheat", mark)

def case_mechjeb():
    ensure_ts()
    h = hide(); m = h.get("mechjeb") or {}
    log("mechjeb.state", m)
    verdict("mechjeb.present", m.get("present"), m)
    verdict("mechjeb.patched", m.get("patched") and not m.get("failure"), m.get("failure"))
    non = h.get("nonTravel") or []
    prev = m.get("preview") or []
    verdict("mechjeb.rows", len(prev) == h.get("bodies", 0) - len(non) and not any(x.startswith("PG unused") or x.startswith("Deep space") for x in prev),
            "%d rows of %d bodies: %s" % (len(prev), h.get("bodies", 0), prev[:10]))

def case_blueshift():
    ensure_ts()
    mark = ksp.mark("hide-blueshift")
    call("/hide/blueshift", {"enabled": "true"})
    s2.scene("SPACECENTER", save=True); time.sleep(4); s2.scene("TRACKSTATION", save=True); time.sleep(5)
    h = hide(); b = h.get("blueshift") or {}
    non = {n["bodyName"] for n in h.get("nonTravel") or []}
    log("blueshift.on", b)
    verdict("blueshift.patched", b.get("present") and b.get("patched"), b.get("failure"))
    for k in ("stars", "planets", "isAStar"):
        bad = sorted(set(b.get(k) or []) & non)
        verdict("blueshift.on." + k, not bad and b.get("scenario"), bad or (b.get(k) or [])[:8])
    call("/hide/blueshift", {"enabled": "false"})
    s2.scene("SPACECENTER", save=True); time.sleep(4); s2.scene("TRACKSTATION", save=True); time.sleep(5)
    b = (hide().get("blueshift") or {}); log("blueshift.off", b)
    verdict("blueshift.off.oldBehaviour", bool(set(b.get("stars") or []) & non), sorted(set(b.get("stars") or []) & non))
    call("/hide/blueshift", {"enabled": "true"})
    s2.scene("SPACECENTER", save=True); time.sleep(4); s2.scene("TRACKSTATION", save=True); time.sleep(4)
    no_exceptions("blueshift", mark)

CASES = {"names": case_names, "cheat": case_cheat, "mechjeb": case_mechjeb, "blueshift": case_blueshift}

if __name__ == "__main__":
    wanted = [a for a in sys.argv[1:] if not a.startswith("--")] or ["names", "cheat"]
    for c in wanted:
        print("=== case", c, flush=True)
        try:
            CASES[c]()
        except Exception as e:
            import traceback; traceback.print_exc()
            verdict(c + ".error", False, repr(e))
    v = R.get("verdicts", {})
    fails = [k for k, x in v.items() if not x["pass"]]
    print("DONE; %d PASS, %d FAIL: %s" % (len(v) - len(fails), len(fails), ", ".join(fails[:12])), flush=True)
