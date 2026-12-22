"""Flying plan step 5 in game (docs/flying-plan.md): a mod's warp drive, guarded by the mod.

    fly5.py [--drive=blueshift|kspie|usi] [--btw=SET] [cases...]   (default: $PG_DRIVE, else blueshift; --btw: a
            BetterTimeWarp rate set, "Hyper Warp" say, with BTW installed: warp index 7 is the set's top rate)

Runs on the drive's own install (KAB_KSP_DIR) with a dev build of the flying branch (the /fly5 and /warp routes):
  blueshift  step 5a: Blueshift 1.19.1 (`Root-1`), craft tools/ingame/craft/PG Blueshift Test.craft
  kspie      step 5b: KSP Interstellar Extended 1.29.6 (`Warp-KSPIE`), craft PG KSPIE Test.craft
  usi        step 5c: USI WarpDrive 112.0.1 (`Warp-USI`), craft PG USI Test.craft
Save: pgfly5, a fresh copy of the install's pgfly made by `setup`, with the drive's craft in its Ships/VAB. Never the owner's
saves.

How each drive is flown:
  blueshift  The test craft (a probe core, a battery, Blueshift's S1 warp core and two S1 coils) makes about 1.8 c (R21); the
             test raises Blueshift's interstellar multiplier in memory (POST /fly5/multiplier; Blueshift reads its settings
             file again at each scene load, so each leg sets it again) so it cruises at 30 c in interstellar space, and turns
             on stock's infinite propellant and electricity. Under time warp it locks its course (its speed in the orbit).
  kspie      The Alcubierre Drive (Light) under a probe core. Infinite electricity and the ignore-heat cheat; the drive is
             charged and activated through its own part actions (POST /warp/event), then the test asks for 32 c (its table's
             step nearest 30 c, POST /warp/speed) until KSPIE allows it away from bodies. Its speed is in the orbit at 1x and
             under warp; it stays on at 1x; it is charged again for each start.
  usi        The Alcubierre Drive Z-model 1.25m under a probe core, infinite propellant and electricity, its turbo at 8
             (48 c far from bodies). It moves the ship by position in real time only, so a light-year takes a week: its legs
             start in the gap a little outside the star's approach radius (POST /fly4/place) and fly at physics warp.

Cases, in order (each starts where the one before left the ship):
  setup      copy pgfly to pgfly5 with the craft, load it, find the test stars (about 3.5 ly and 100 ly from home)
  detect     the adapter bound at the main menu; the drive card and the gate row on the launch pad
  orbit      the craft launched and put in a 700 km Kerbin orbit
  near       to the star about 3.5 ly away: "Point at target", the drive on, top warp; the guard loads the star at the
             approach radius, the root moves; the drive again: stopped at the SOI edge with warp at 1x; the drive again: the
             ship flies in at 1x (FlyingIn), arrival
  savereload the drive engaged (under warp for the drives that keep their speed in the orbit): a save, then that save loaded
             straight into flight (POST /fly5/quickload, stock's F9) and into the Tracking Station: what each drive keeps
  starhop    from that star to an unloaded one with the drive engaged
  far        from orbit at home again (the reload of the orbit save) to the star about 100 ly away
  jump       a Jump refused with the drive on ("Warp drive off" row), allowed after "Disengage" (at 1x Blueshift and USI
             move the ship by position, which near a planet can take it below the warp altitude)
  ownstop    (kspie) KSPIE's own "Deactivate" with an unloaded star targeted (R30): the ship keeps its own velocity
  switch     (kspie) R34: a drive works only for the active vessel. In the gap, the ship and a copy 60 m away started in
             the same frame at KSPIE's lowest step (0.001 c; at 32 c a wobble parts them at once); the active one switched
             to the other (loaded): the one left behind is stopped (its own velocity kept), the new active one flies on;
             then back to the first, now far away (stock reloads the scene): the other one is stopped at flight start
  leave      (usi) from the 700 km orbit out of Kerbol's SOI into the gap on the drive (R31: it kept moving there)
Step 5 fixes (2026-12-10):
  notarget   R19: from the orbit save, the drive engaged pointing at an unloaded star with no target and no flight record:
             the guard finds the star on the course, loads it at the approach radius, then stops the drive at its SOI edge
             with a plain line saying why; the drive again: in. Every drive (USI from a place in the gap, real time).
  insystem   (blueshift) R26: right after that fly-in, throttle up: Blueshift's zone for the star is its SOI, so the drive
             stays at in-system speed and the ship stays in the system; then the crossing times at that speed under top
             warp (inward from the edge to a tenth of the SOI, outward back to the gap)
  anomalies  (blueshift) R24: several scene loads with Blueshift's anomaly check run each time: no NaN-orbit warnings, no
             anomaly on a parked pool slot (its orbit draw sampled), anomalies about live bodies kept across a scene change
Not in the default run:
  r41        R41 (2026-12-16): the drive card's real time against the leg's. From the orbit save toward the star about
             100 ly away (as `far`) until the drive cruises in the gap at the top rate (--btw's set: Hyper Warp's 1e7x, about
             10 s of cruise at 30 c, then the guard's slow-down); there the card is read and pictured, and the leg is timed
             from that moment to the guard's load at the approach radius, on the game's own clock (/btw/samples; BTW only)
  kbutton    (kspie) R40 (2026-12-16): KSPIE's own "increase warp speed" button under 100,000x. Its handler only picks the
             next step of its speed table; the drive sets the new velocity in its own physics step (read from its code). The
             ship placed in the gap 2e15 m outside the approach radius of the star `notarget` uses (5.2 ly out), the star
             recorded but not targeted, KSPIE at 10 c, then the button pressed five times (10 c to 32 c) in Update at the
             guard's worst moment for 10 c (or --kraise=M metres outside the approach radius): is the step after the raise
             judged at 32 c, and by which check. KSPIE caps its own speed near a body it is about to meet (the aim loads
             the star) and near a target; at the worst moment its cap holds the speed under 10 c, so the presses change
             nothing there (2026-12-16 and 2026-12-22); --kraise=1e15 raises where it still allows 32 c
  (R25, the cruise given back in the Tracking Station, is savereload's tsRoundTrip for Blueshift: saved in the gap, about
  1e-3 m/s. KSPIE's drive is taken off in the Tracking Station by R34's rule and judged there instead.)
Results in PG_TEST_OUT (fly5.json, shots/).
"""
import json, os, shutil, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.environ.get("PG_TEST_OUT", os.path.join(HERE, "out", "fly5"))
os.makedirs(OUT + "/shots", exist_ok=True)
os.environ["PG_TEST_OUT"] = OUT
sys.path.insert(0, HERE)
import p4step2 as s2   # noqa: E402

s2.OUT = OUT
s2.JSON = os.path.join(OUT, "fly5.json")
s2.R = json.load(open(s2.JSON)) if os.path.exists(s2.JSON) else {}
log, verdict, call = s2.log, s2.verdict, s2.call
ksp, pg = s2.ksp, s2.pg
R = s2.R

DRIVE = next((a.split("=", 1)[1] for a in sys.argv[1:] if a.startswith("--drive=")), os.environ.get("PG_DRIVE", "blueshift")).lower()
SAVE, SOURCE = "pgfly5", "pgfly"
s2.SAVE = SAVE
LY = 9.4607304725808e15
C = 299792458.0
SOI = 4e12
APPROACH = 10 * SOI
CASES = [a for a in sys.argv[1:] if not a.startswith("--")]
ORBIT_SAVE = "fly5-orbit"


def guard(name=None):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is " + str(st.get("save")) + ".")
    ksp.guard_save([name or SAVE])


s2.guard = guard


def f5():
    return call("/fly5")


def fw():
    return call("/warp")


def f4():
    return call("/fly4")


def shot(name, wait=1.5):
    time.sleep(wait)
    path = os.path.join(OUT, "shots", name + ".png")
    try:
        ksp.screenshot(path, width=1024)
    except Exception as e:
        print("screenshot", name, "failed:", e, flush=True)
    return path


def mark(tag):
    return ksp.mark("fly5-" + tag)


KNOWN = ("PQ.GetRightmostCornerPQ", "PQS Kerbin: Restarted")


def no_errors(key, m):
    raw = s2.errors_since(m)
    errs = [e for e in raw if ("Exception" in e or e.startswith("[EXC") or e.startswith("[ERR") or "NaN" in e or "Infinity" in e)
            and not any(k in e for k in KNOWN) and not any(k in e for k in D.known_errors)
            and not e.startswith("UnityEngine.") and not e.startswith("ModuleManager.")]
    known = [e for e in raw if any(k in e for k in KNOWN) or any(k in e for k in D.known_errors)]
    if known:
        log(key + ".knownErrors", known[:3])
    verdict(key + ".noExceptions", not errs, errs[:5])
    return errs


def wait(pred, timeout, every=1.0, fn=None, tick=None):
    fn = fn or f5
    t0, last = time.time(), None
    while time.time() - t0 < timeout:
        try:
            last = fn()
            if pred(last):
                return last, round(time.time() - t0, 1)
            if tick:
                tick(last)
        except Exception as e:
            last = {"error": str(e)}
        time.sleep(every)
    return last, None


def in_flight(st):
    return st.get("scene") == "FLIGHT" and (st.get("active") or {}).get("packed") is False


def ui(**body):
    return call("/travel/ui", body or None, method="POST" if body else None)


def drive(st):
    return st.get("drive") or {}


def rec(st):
    return st.get("record") or {}


def gstage(st):
    return (st.get("guard") or {}).get("stage")


# --btw=NAME: a BetterTimeWarp rate set (the /btw dev routes, BTW installed): index 7 is the set's top rate, a lower index
# the highest listed rate at or below stock's rate there (index 4: 100x in stock, 100x in Hyper Warp).
BTW = next((a.split("=", 1)[1] for a in sys.argv[1:] if a.startswith("--btw=")), None)
STOCK_RATES = [1, 5, 10, 50, 100, 1000, 10000, 100000]
# --kraise=M: kbutton's raise M metres outside the approach radius (default: the guard's worst moment for 10 c).
KRAISE = next((float(a.split("=", 1)[1]) for a in sys.argv[1:] if a.startswith("--kraise=")), None)


def btw_index(index):
    b = call("/btw")
    if ((b.get("currentWarp") or {}).get("name")) != BTW:
        call("/btw/select", {"name": BTW})
        b = call("/btw")
    rates = [float(x) for x in b.get("warpRates") or STOCK_RATES]
    if index >= 7:
        return max(range(len(rates)), key=lambda i: rates[i])
    ok = [i for i in range(len(rates)) if rates[i] <= STOCK_RATES[index] * 1.0001]
    return max(ok, key=lambda i: rates[i]) if ok else 0


def warp(index):
    if BTW and index > 0:
        index = btw_index(index)
    return call("/fly4/warp", {"index": index, "instant": "true"})


def physics_warp(index):
    """Physics warp (2x, 3x, 4x for index 1..3): KSP's LOW mode; index 0 sets 1x and rails mode back."""
    try:
        return ksp.warp(index=index, mode="physics" if index > 0 else "rails")
    except Exception as e:
        return {"error": str(e)}


def teleport_orbit(mna=None):
    body = {"shape": "circular", "body": "Kerbin", "altitudeM": 700000}
    if mna is not None:
        body["meanAnomalyDeg"] = mna
    tp = call("/travel/probe/teleport", body)
    wait(lambda s: in_flight(s) and (s.get("active") or {}).get("situation") == "ORBITING", 60)
    return tp


# ------------------------------------------------------------------ the drives

class Blueshift:
    """Step 5a: Blueshift's warp engine (throttle; course locked under warp; drops out by itself at 1x, R18)."""
    key = "blueshift"
    name = "Blueshift warp engine"
    type_name = "Blueshift.WBIWarpEngine"
    craft = "PG Blueshift Test"
    speed_c = 30.0
    in_real_time = False          # under time warp the drive keeps its speed (in the orbit)
    keeps_state_on_save = False   # its course lock is not saved; the mod's WARP_CRUISES gives the own velocity back
    known_errors = ()

    def adapter(self, st5, stw):
        return (st5.get("found") or {}).get(self.type_name) == "adapter" and st5.get("adapterWorking") is True

    def prepare(self):
        """Infinite propellant and electricity, Blueshift's interstellar multiplier for speed_c, the engine staged."""
        call("/fly5/cheats", {"propellant": "true", "electricity": "true"})
        ig = call("/fly5/ignite", {})
        # The base speed with the multiplier at 1 (the adapter keeps its top speed for a second), then the multiplier.
        call("/fly5/multiplier", {"value": 1})
        time.sleep(1.3)
        base = drive(f5()).get("topSpeedC")
        if base and base > 0:
            m = call("/fly5/multiplier", {"value": self.speed_c / base})
            time.sleep(1.3)
            log("drive.multiplier", {"base": base, "set": m, "top": drive(f5()).get("topSpeedC")})
        return {"ignite": ig, "baseC": base, "ok": bool(ig.get("ok")) and bool(base and base > 0.5)}

    def start(self, settle):
        call("/fly5/throttle", {"value": 1})
        time.sleep(settle)
        return f5()

    def needs_restart(self, st):
        return drive(st).get("problem") == "Needs higher altitude"

    def again(self):
        """Engaged again where it stopped (the SOI edge): throttle up."""
        self.prepare()
        call("/fly5/throttle", {"value": 1})

    def release(self):
        call("/fly5/throttle", {"value": 0})

    def tick(self, st):
        pass

    def ramp(self):
        """From the gap to top warp."""
        warp(7)
        return {"to": 7}

    def cruising(self, st):
        """The state a save under warp is made in: out of the star's SOI (R26: in-system speed up to its edge), then locked
        at interstellar speed in the gap (R25)."""
        return drive(st).get("locked") is True and (st.get("active") or {}).get("mainBody") == "PGOrigin" and (drive(st).get("speedC") or 0) > 20


class Kspie:
    """Step 5b: KSP Interstellar Extended's Alcubierre drive (charged, activated; speed in the orbit at 1x and under warp)."""
    key = "kspie"
    name = "KSPIE Alcubierre drive"
    type_name = "FNPlugin.Propulsion.AlcubierreDrive"
    craft = "PG KSPIE Test"
    speed_c = 32.0                # the speed table's step nearest 30 c
    in_real_time = False
    keeps_state_on_save = True    # IsEnabled, the speed and the warp velocity are saved with the part
    known_errors = ("TweakScaleCompanion", "ModuleManagerWatchDog", "SanityLib", "Module TweakScale threw")

    def adapter(self, st5, stw):
        return (st5.get("found") or {}).get(self.type_name) == "adapter" and (stw.get("kspie") or {}).get("working") is True

    def raw(self, stw=None):
        r = (stw or fw()).get("kspieRaw") or []
        master = [x for x in r if not x.get("slave")]
        return (master or r or [{}])[0]

    def prepare(self):
        c = call("/warp/cheats", {"electricity": "true", "heat": "true", "propellant": "true"})
        return {"cheats": c, "ok": c.get("ok") is True and self.raw().get("part") is not None}

    @staticmethod
    def charged(r):
        """Half the exotic matter KSPIE asks for is there (its own "Ready." test)."""
        need = r.get("exoticNeeded")
        if need is not None:
            return need > 0 and (r.get("exotic") or 0) >= 0.999 * 0.5 * need
        return str(r.get("status") or "").lower().startswith("ready")

    def start(self, settle):
        """Charge, then activate (KSPIE starts at 1 c or what its cap near a body allows), then ask for speed_c."""
        r = self.raw()
        if not r.get("enabled"):
            call("/warp/event", {"event": "StartCharging"})
            # Its exotic matter reading can be stale for a moment after a stop: KSPIE then refuses ("not yet fully
            # charged", once, no retry), so wait a little and press again while it refuses.
            time.sleep(1.0)
            for attempt in range(5):
                wait(lambda s: self.charged(self.raw(s)), 30, every=0.5, fn=fw)
                call("/warp/event", {"event": "ActivateWarpDrive"})
                _, took = wait(lambda s: self.raw(s).get("enabled") is True, 4, every=0.5, fn=fw)
                if took is not None:
                    break
                log("drive.activateRetry", {"attempt": attempt + 1, "raw": self.raw()})
        call("/warp/speed", {"speedC": self.speed_c})
        time.sleep(settle)
        return f5()

    def needs_restart(self, st):
        # Pointed at a body below, KSPIE refuses to start ("too close to Kerbin") and charging stays on.
        return not drive(st).get("engaged")

    def again(self):
        self.prepare()
        self.start(1.0)

    def release(self):
        call("/warp/disengage", {"why": "fly5 arrival"})

    def tick(self, st):
        """KSPIE caps the speed near bodies and, under time warp, near the target (a frame's step at most 2.5 % of the
        distance to it; at 100,000x that is 2 c at 4e13 m) and does not raise it again by itself: the test, like a player,
        asks again. Only at 1x or far from the guard's next stop: a raise under warp near a stop makes one step longer than
        the guard's tenth before it throttles (R32; 0.57 of what was left in run 2)."""
        d = drive(st)
        g = st.get("guard") or {}
        # No stop known (no record and nothing on the course yet, R19): nothing for a raise to pass.
        left = float("inf") if g.get("distanceM") is None else g["distanceM"] - (g.get("stopRadiusM") or 0)
        if d.get("engaged") and (d.get("speedC") or 0) < self.speed_c * 0.99 and ((st.get("warp") or {}).get("index") == 0 or left > 2e14):
            call("/warp/speed", {"speedC": self.speed_c})

    def ramp(self):
        """KSPIE drops out by itself under time warp when a frame's step (c x speed x 0.02 s x the warp rate) would pass
        the nearest body (for a ship in the gap: the root, on the star it left): 10,000x until that is 1e14 m behind, then
        100,000x (32 c: 1.9e13 m a frame)."""
        warp(6)
        st, took = wait(lambda s: (s.get("active") or {}).get("altitude", 0) > 1e14 or gstage(s) not in (None, "Idle", "Watching")
                        or not drive(s).get("engaged"), 600, every=1.0, tick=self.tick)
        warp(7)
        return {"to": 7, "at10000S": took, "altitude": (st.get("active") or {}).get("altitude"), "engaged": drive(st).get("engaged")}

    def cruising(self, st):
        d = drive(st)
        return d.get("engaged") is True and abs((d.get("speedC") or 0) - self.speed_c) < 0.01


class Usi:
    """Step 5c: USI's Alcubierre drive (ignite, throttle; moves the ship by position, real time only)."""
    key = "usi"
    name = "USI Alcubierre drive"
    type_name = "WarpEngine.USI_ModuleWarpEngine"
    craft = "PG USI Test"
    turbo = 8                     # TurboFactor: 6 x 8 = 48 c far from bodies
    speed_c = 48.0
    in_real_time = True
    keeps_state_on_save = True    # nothing in the orbit; the engine's ignition is saved
    known_errors = ()

    def adapter(self, st5, stw):
        return (st5.get("found") or {}).get(self.type_name) == "adapter" and (stw.get("usi") or {}).get("working") is True

    def raw(self, stw=None):
        return ((stw or fw()).get("usiRaw") or [{}])[0]

    def prepare(self):
        c = call("/warp/cheats", {"electricity": "true", "propellant": "true"})
        ig = call("/warp/ignite", {})
        t = call("/warp/set", {"field": "TurboFactor", "value": self.turbo})
        return {"cheats": c, "ignite": ig, "turbo": t, "ok": ig.get("ok") is True and t.get("ok") is True}

    def start(self, settle):
        call("/fly5/throttle", {"value": 1})
        time.sleep(settle)
        return f5()

    def needs_restart(self, st):
        return drive(st).get("problem") not in (None, "") and not drive(st).get("engaged")

    def again(self):
        self.prepare()
        call("/fly5/throttle", {"value": 1})

    def release(self):
        call("/fly5/throttle", {"value": 0})

    def tick(self, st):
        pass

    def ramp(self):
        physics_warp(3)
        return {"to": "physics 4x"}

    def cruising(self, st):
        return drive(st).get("engaged") is True


D = {"blueshift": Blueshift, "kspie": Kspie, "usi": Usi}[DRIVE]()
CRAFT = SHIP = D.craft


# ------------------------------------------------------------------ helpers

def fly_ship(name=None):
    name = name or SHIP
    for attempt in range(3):
        try:
            return s2.fly(name)
        except Exception as e:
            print("fly %s failed (%s); retrying" % (name, e), flush=True)
            time.sleep(10)
    return s2.fly(name)


def stars():
    return R.get("setup.stars") or {}


def event_real(e):
    """'UT 8508502478.4, real 317.82: ...' -> 317.82."""
    try:
        return float(e.split("real ", 1)[1].split(":", 1)[0])
    except (IndexError, ValueError):
        return None


def drop_to_load_seconds(events):
    """Real seconds from the guard's last warp drop to 1x to its approach-radius load (R18), or None."""
    load = next((e for e in reversed(events) if ": approach radius:" in e), None)
    if load is None:
        return None
    t_load = event_real(load)
    drops = [event_real(e) for e in events if "× -> 1×" in e and (event_real(e) or 1e99) <= (t_load or -1)]
    if not drops or t_load is None:
        return None
    return round(t_load - drops[-1], 2)


def engage(key, star, out, settle=3.0):
    """The drive on toward `star` (already aimed). From a low Kerbin orbit with the star below the horizon the drive may
    refuse or fail (Blueshift: its first move takes the ship under its warp altitude; KSPIE: "too close to Kerbin"):
    start again from another point of the orbit. Returns the state after the start."""
    st = D.start(settle)
    for mna in (180, 90, 270):
        if drive(st).get("engaged") or not D.needs_restart(st) or (st.get("active") or {}).get("mainBody") != "Kerbin":
            break
        D.release()
        tp = teleport_orbit(mna)
        log(key + ".restartedAt", {"meanAnomalyDeg": mna, "teleport": tp.get("message"), "drive": drive(st)})
        out["restartedAtMeanAnomalyDeg"] = mna
        D.prepare()
        call("/fly5/aim", {"star": star, "snap": "true"})
        st = D.start(settle)
    return st


def card(key, out):
    ui(open="true", mode="Jump"); time.sleep(2.5)
    u = ui()
    dcard = ((u.get("panel") or {}).get("fly") or {}).get("drive") or {}
    log(key + ".cardBefore", dcard)
    out["cardBefore"] = dcard
    shot(key + "-1-card")
    ui(open="false")
    return dcard


# ------------------------------------------------------------------ cases

def setup():
    st = ksp.state()
    if st.get("gameLoaded"):
        if st.get("scene") == "FLIGHT":
            s2.scene("TRACKSTATION", save=False); time.sleep(4)
        s2.scene("MAINMENU", save=False); time.sleep(4)
    saves = os.path.join(ksp.root, "saves")
    a, b = os.path.join(saves, SOURCE), os.path.join(saves, SAVE)
    if os.path.isdir(b):
        shutil.rmtree(b)
    shutil.copytree(a, b, ignore=shutil.ignore_patterns("*.kabbackup-*", "pg-before-trip*", "quicksave*", "Backup*", "p4-*", "p4s4-*", "pg-f9*"))
    os.makedirs(os.path.join(b, "Ships", "VAB"), exist_ok=True)
    shutil.copy(os.path.join(HERE, "craft", CRAFT + ".craft"), os.path.join(b, "Ships", "VAB", CRAFT + ".craft"))
    ksp.load_save(SAVE, scene="SPACECENTER"); time.sleep(8)
    guard()
    st = f5()
    stw = fw()
    log("setup.fly5", st)
    log("setup.warp", stw)
    near = call("/fly5/find", {"minLy": 2.5, "maxLy": 5, "max": 5})
    far = call("/fly5/find", {"minLy": 100, "maxLy": 102, "max": 5})
    log("setup.find", {"near": near, "far": far})
    ns, fs = near.get("stars") or [], far.get("stars") or []
    R["setup.stars"] = {"near": ns[0]["id"] if ns else None, "nearLy": ns[0]["ly"] if ns else None,
                        "far": fs[0]["id"] if fs else None, "farLy": fs[0]["ly"] if fs else None,
                        "hop": ns[1]["id"] if len(ns) > 1 else None, "nt": ns[2]["id"] if len(ns) > 2 else None,
                        "ntLy": ns[2]["ly"] if len(ns) > 2 else None}
    R["setup.drive"] = DRIVE
    s2.save_results()
    verdict("setup.ready", bool(ns) and bool(fs) and D.adapter(st, stw), R["setup.stars"])


def detect():
    m = mark("detect")
    st, stw = f5(), fw()
    log("detect.state", {k: st.get(k) for k in ("found", "adapterWorking", "adapterFailure", "drives", "multiplier")})
    log("detect.warp", {k: stw.get(k) for k in ("found", "drives", "kspie", "usi")})
    verdict("detect.adapter", D.adapter(st, stw), {"found": st.get("found"), "warp": {k: stw.get(k) for k in ("kspie", "usi")}})
    if DRIVE == "kspie":
        verdict("detect.stopGuardPatched", (stw.get("kspie") or {}).get("stopGuardPatched") is True, stw.get("kspie"))
    if DRIVE == "usi":
        verdict("detect.brakePatched", (stw.get("usi") or {}).get("brakePatched") is True, stw.get("usi"))
    errs = s2.errors_since(m)
    verdict("detect.noErrors", not [e for e in errs if "drive" in e.lower() or "Warp drives" in e], errs[:3])


def orbit():
    m = mark("orbit")
    r = ksp.launch_craft(CRAFT, facility="VAB")
    log("orbit.launch", r)
    st, took = wait(lambda s: in_flight(s) and (s.get("active") or {}).get("name") == SHIP, 120)
    verdict("orbit.launched", took is not None, (st.get("active") or {}))
    # The drive card on the pad: fitted, off; the gate row present.
    call("/nav", {"destination": stars()["near"]})
    ui(open="true", mode="Jump"); time.sleep(3)
    u = ui()
    panel = u.get("panel") or {}
    rows = {r.get("id"): r for r in panel.get("rows") or []}
    dcard = (panel.get("fly") or {}).get("drive") or {}
    log("orbit.padCard", {"drive": dcard, "rows": list(rows.keys())})
    verdict("orbit.cardOnPad", dcard.get("name") == D.name and dcard.get("engaged") is False, dcard)
    verdict("orbit.gateRowOff", (rows.get("WarpDriveOff") or {}).get("passed") is True, rows.get("WarpDriveOff"))
    shot("orbit-1-pad-card")
    ui(open="false")
    tp = teleport_orbit()
    log("orbit.teleport", tp)
    st = f5()
    a = st.get("active") or {}
    verdict("orbit.inOrbit", in_flight(st) and a.get("mainBody") == "Kerbin" and abs((a.get("altitude") or 0) - 7e5) < 2e4, a)
    p = D.prepare()
    st = f5()
    log("orbit.drive", {"prepare": p, "drive": drive(st), "warp": fw()})
    verdict("orbit.engineReady", p.get("ok") and drive(st).get("name") == D.name and not drive(st).get("engaged"), {"drive": drive(st), "prepare": p})
    ksp.save(ORBIT_SAVE)
    no_errors("orbit", m)


def fly_to(key, star, ly, *, leg_timeout):
    """From where the ship is to `star`: point, the drive on, top warp; the guard's approach load and root move; then the
    drive to the SOI edge; then in. Returns measurements. Drives in real time (USI) start a little outside the approach
    radius instead (`place_near`)."""
    m = mark(key)
    out = {}
    D.prepare()
    call("/nav", {"destination": star})
    if D.in_real_time:
        place_near(key, star, out)
    a = call("/fly5/aim", {"star": star, "snap": "true"})
    log(key + ".aim", a)
    st = f5()
    verdict(key + ".record", rec(st).get("star") == star, rec(st))
    aim = rec(st).get("aimErrorDeg")
    verdict(key + ".aimed", aim is not None and aim < 1, aim)   # an exact 0 is a pass
    card(key, out)
    call("/fly4/reset", {})   # the guard's worst step and events from this leg only
    st = engage(key, star, out)
    log(key + ".engaged", {"drive": drive(st), "warp": fw(), "guard": st.get("guard")})
    verdict(key + ".engaged", drive(st).get("engaged") is True, drive(st))
    t0 = time.time()
    if not D.in_real_time:
        # Out of Kerbin's SOI and Kerbol's zone at modest warp (the drive is slow there), then top warp.
        warp(4)
        st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") == "PGOrigin" or gstage(s) in ("LoadStar", "Overshoot"), 600,
                        every=1.0, tick=D.tick)
        out["toGapS"] = took
        log(key + ".inGap", {"took": took, "active": st.get("active"), "drive": drive(st), "warp": st.get("warp"), "guard": st.get("guard")})
        D.tick(f5())
        out["ramp"] = D.ramp()
    else:
        physics_warp(3)
    # The approach: the guard throttles, loads the star at the approach radius and moves the root by reload.
    st, took = wait(lambda s: (s.get("scene") == "FLIGHT" and rec(s).get("rootOn") is True) or rec(s).get("inSystem") is True,
                    leg_timeout, every=2.0, tick=D.tick)
    out["legRealS"] = round(time.time() - t0, 1)
    out["worstShareApproach"] = (st.get("guard") or {}).get("worstShare")
    log(key + ".approach", {"took": took, "record": rec(st), "guard": st.get("guard"), "drive": drive(st)})
    verdict(key + ".starLoadedRootMoved", took is not None, {"record": rec(st), "guard": (st.get("guard") or {}).get("events")})
    # The guard's warp drop to 1x and its load follow each other (R18 for drives that drop out by themselves at 1x).
    gap = drop_to_load_seconds((st.get("guard") or {}).get("events") or [])
    out["dropToLoadS"] = gap
    log(key + ".dropToLoad", gap)
    if not D.in_real_time:
        verdict(key + ".loadRightAfterDrop", gap is not None and gap < 10, gap)
    st, _ = wait(in_flight, 90)
    time.sleep(3)
    # The drive was stopped for the load: the ship moves at its own speed.
    st = f5()
    a0 = st.get("active") or {}
    out["afterLoad"] = {"distanceM": rec(st).get("distanceM"), "orbitSpeed": a0.get("orbitSpeed"), "drive": drive(st)}
    verdict(key + ".ownSpeedAfterLoad", (a0.get("orbitSpeed") or 9e99) < 1e6 and not drive(st).get("engaged"), out["afterLoad"])
    # The drive again: to the SOI edge (the guard's measures from here, for this part's worst step).
    call("/fly4/reset", {})
    D.prepare()
    call("/fly5/aim", {"star": star, "snap": "true"})
    D.start(2.0)
    if D.in_real_time:
        physics_warp(3)
    else:
        warp(7)
    st, took = wait(lambda s: gstage(s) == "StopAtSoi" or (gstage(s) == "Idle" and (rec(s).get("distanceM") or 9e99) < 1.2 * SOI), 1200,
                    every=0.5, tick=D.tick)
    time.sleep(1.5)
    st = f5()
    d = rec(st).get("distanceM") or float("nan")
    out["stop"] = {"distanceM": d, "outsideM": d - SOI, "warp": st.get("warp"), "drive": drive(st), "worstShare": (st.get("guard") or {}).get("worstShare"),
                   "events": (st.get("guard") or {}).get("events")}
    log(key + ".stop", out["stop"])
    verdict(key + ".stopAtSoiEdge", took is not None and SOI < d < SOI + 5e10, out["stop"])
    verdict(key + ".warpAt1", (st.get("warp") or {}).get("index") == 0, st.get("warp"))
    verdict(key + ".driveOff", drive(st).get("engaged") is False, drive(st))
    shot(key + "-2-soi-edge")
    # Engaged again: flies in at 1x (FlyingIn), arrives.
    D.again()
    st, took = wait(lambda s: rec(s).get("inSystem") is True or not s.get("record"), 300, every=0.5)
    st2 = f5()
    out["in"] = {"took": took, "active": st2.get("active"), "guard": st2.get("guard"), "record": st2.get("record")}
    log(key + ".in", out["in"])
    verdict(key + ".flewIn", took is not None and (st2.get("active") or {}).get("mainBody") not in (None, "PGOrigin"), out["in"])
    D.release()
    R[key + ".numbers"] = out
    s2.save_results()
    no_errors(key, m)
    return out


def place_near(key, star, out, outside=6e13):
    """Real-time drives: the ship put in the gap `outside` metres from `star` (beyond its approach radius, the star not
    loaded or the root elsewhere), at rest relative to it, before the leg."""
    call("/fly5/throttle", {"value": 0})
    # A little sideways speed: at rest about the root the orbit is degenerate ("sma 0, ecc 1") and the place is refused.
    p = call("/fly4/place", {"star": star, "distanceM": outside, "lateralMps": 1000})
    log(key + ".placed", p)
    out["placed"] = p
    wait(in_flight, 60)
    time.sleep(2)
    D.prepare()


def near():
    st = stars()
    fly_to("near", st["near"], st["nearLy"], leg_timeout=1800)


def savereload():
    m = mark("savereload")
    st = f5()
    if not in_flight(st):
        fly_ship(); wait(in_flight, 60)
    # Out of the system a little, then the drive on (under warp for drives that keep their speed in the orbit), saved.
    star = stars()["hop"] or stars()["far"]
    call("/nav", {"destination": star})
    call("/fly5/aim", {"star": star, "snap": "true"})
    D.prepare()
    D.start(2.0)
    if not D.in_real_time:
        warp(5)
    st, took = wait(lambda s: D.cruising(s), 180, every=0.5, tick=D.tick)
    time.sleep(3)
    st, stw = f5(), fw()
    own_before = (stw.get("active") or {}).get("ownMps")
    before = {"drive": drive(st), "active": st.get("active"), "ut": st.get("ut"), "ownMps": own_before, "warp": stw.get("kspieRaw") or stw.get("usiRaw")}
    log("savereload.before", before)
    verdict("savereload.cruising", took is not None and D.cruising(st), drive(st))
    ksp.save("fly5-locked")
    raw = open(os.path.join(ksp.root, "saves", SAVE, "fly5-locked.sfs")).read()
    own = saved_own(raw)
    if DRIVE == "blueshift":
        verdict("savereload.cruiseSaved", "WARP_CRUISES" in raw and own is not None, {"own": own})
        own_mps = own["mps"] if own else float("nan")
    else:
        # KSPIE keeps its own state in the part; USI has none in the orbit: no cruise of the mod's own.
        verdict("savereload.noModCruise", "WARP_CRUISES" not in raw, {"own": own})
        own_mps = own_before if own_before is not None else (st.get("active") or {}).get("orbitSpeed")
    warp(0)
    # 1. Straight back into flight (stock's F9).
    n0 = f5().get("cruisesRestored") or 0
    q = call("/fly5/quickload", {"file": "fly5-locked"})
    log("savereload.quickload", q)
    if DRIVE == "blueshift":
        st, took = wait(lambda s: (s.get("cruisesRestored") or 0) > n0 and in_flight(s), 120, every=0.5)
    else:
        time.sleep(5)
        st, took = wait(in_flight, 120, every=0.5)
    time.sleep(2)
    st, stw = f5(), fw()
    a = st.get("active") or {}
    flight = {"took": took, "drive": drive(st), "active": a, "lastRestore": st.get("lastRestore"), "offMps": st.get("lastRestoreOffMps"),
              "pending": st.get("cruisesPending"), "savedOwnMps": own_mps, "ownMps": (stw.get("active") or {}).get("ownMps"),
              "raw": stw.get("kspieRaw") or stw.get("usiRaw"), "guard": st.get("guard")}
    log("savereload.flight", flight)
    verdict("savereload.flight.shipKept", took is not None and a.get("name") == SHIP, a)
    if DRIVE == "blueshift":
        call("/fly5/throttle", {"value": 0})
        time.sleep(1)
        st = f5()
        a = st.get("active") or {}
        verdict("savereload.flight.ownVelocity", abs((a.get("orbitSpeed") or 9e99) - own_mps) < 1.0 and "own velocity" in str(st.get("lastRestore")),
                {"orbitSpeed": a.get("orbitSpeed"), "savedOwn": own_mps, "lastRestore": st.get("lastRestore")})
        verdict("savereload.flight.unlocked", drive(st).get("locked") is False, drive(st))
    else:
        if DRIVE == "kspie":
            # KSPIE's own state came back: still engaged at its speed, and the guard sees it.
            verdict("savereload.flight.stillEngaged", drive(st).get("engaged") is True and abs((drive(st).get("speedC") or 0) - (before["drive"].get("speedC") or -1)) < 0.05,
                    {"before": before["drive"], "after": drive(st)})
            verdict("savereload.flight.guarded", gstage(st) not in (None, "Idle") or rec(st).get("star") == star, {"guard": st.get("guard"), "record": rec(st)})
        else:
            # USI: the engine's ignition is saved, the throttle as stock keeps it; recorded, not judged.
            log("savereload.flight.usiAfterLoad", {"before": before["drive"], "after": drive(st), "raw": stw.get("usiRaw"), "guard": st.get("guard")})
        # Disengaged now: the ship keeps its own velocity (KSPIE's warp velocity taken off; USI had none in the orbit).
        dis = call("/warp/disengage", {"why": "fly5 savereload"})
        time.sleep(1.5)
        st = f5()
        a = st.get("active") or {}
        flight["afterDisengage"] = {"disengage": dis, "orbitSpeed": a.get("orbitSpeed"), "drive": drive(st)}
        verdict("savereload.flight.ownVelocity", abs((a.get("orbitSpeed") or 9e99) - own_mps) < max(1.0, 1e-4 * own_mps) and not drive(st).get("engaged"),
                {"orbitSpeed": a.get("orbitSpeed"), "savedOwn": own_mps, "disengage": dis})
    shot("savereload-1-flight")
    # 2. Into the Tracking Station: Blueshift's cruise is taken off there (R20); KSPIE's ship keeps warping there (its
    # warp velocity is in the orbit; nothing runs KSPIE for an unloaded ship, R34) and is stopped in flight; USI's has
    # nothing to take off. KSPIE first without the mod's saved frame (R33: recorded, not judged), then with it.
    out = {"before": before, "flight": flight}
    if DRIVE == "kspie":
        # R33 shown (recorded, not judged): the same save straight into flight again without the mod's fixed frame. Since
        # R34 the Tracking Station takes KSPIE's drive off, so only the active vessel's own load reads KSPIE's vector.
        call("/warp/fixes", {"frames": "false"})
        call("/fly5/quickload", {"file": "fly5-locked"})
        time.sleep(5)
        wait(in_flight, 120, every=0.5)
        time.sleep(2)
        stw = fw()
        dis = call("/warp/disengage", {"why": "fly5 savereload, R33 unfixed"})
        time.sleep(1.5)
        a = f5().get("active") or {}
        out["f9Unfixed"] = {"turnDeg": (stw.get("kspie") or {}).get("lastTurnDeg"), "frame": stw.get("frame"), "disengage": dis,
                            "orbitSpeed": a.get("orbitSpeed"), "offMps": (a.get("orbitSpeed") or float("nan")) - own_mps}
        call("/warp/fixes", {"frames": "true"})
        log("savereload.f9Unfixed", out["f9Unfixed"])
    out["ts"] = ts_round("ts", own_mps, judged=True, before_body=(before.get("active") or {}).get("mainBody"))
    R["savereload.numbers"] = out
    s2.save_results()
    no_errors("savereload", m)


def ts_round(tag, own_mps, judged, before_body=None):
    """The cruise save loaded into the Tracking Station, the ship flown again, the drive stopped: its own velocity.
    Blueshift: its saved cruise is taken off there (R20, R25). KSPIE: its drive is taken off there (R34: a drive works only
    for the active vessel), with the warp velocity saved in KSP's fixed frame (R33). USI: nothing in the orbit."""
    n1 = f5().get("cruisesRestored") or 0
    k1 = ((fw().get("kspie") or {}).get("offNotActive") or 0) if DRIVE == "kspie" else 0
    s2.scene("SPACECENTER", save=False); time.sleep(3)
    ksp.load_save(SAVE, scene="TRACKSTATION", file="fly5-locked"); time.sleep(8)
    guard()
    st, stw = f5(), fw()
    rows = [v for v in s2.state().get("vessels", []) if v.get("name") == SHIP]
    ts = {"restored": st.get("cruisesRestored"), "pending": st.get("cruisesPending"), "lastRestore": st.get("lastRestore"), "row": rows[:1],
          "kspie": stw.get("kspie")}
    log("savereload.%s.ts" % tag, ts)
    sma = (rows[0].get("sma") if rows else None) or 0
    if judged and DRIVE == "blueshift":
        verdict("savereload.ts.cruiseTakenOff", (st.get("cruisesRestored") or 0) > n1 and st.get("cruisesPending") == 0 and abs(sma) > 1, ts)
    elif judged and DRIVE == "kspie":
        k = stw.get("kspie") or {}
        verdict("savereload.ts.driveTakenOff", bool(rows) and (k.get("offNotActive") or 0) > k1 and SHIP in str(k.get("lastOffNotActive")), ts)
    elif judged:
        verdict("savereload.ts.listed", bool(rows), ts)
    fly_ship()
    st, _ = wait(in_flight, 90)
    time.sleep(3)
    stw = fw()
    engaged = {"drive": drive(f5()), "frame": stw.get("frame"), "kspie": stw.get("kspie"), "raw": stw.get("kspieRaw") or stw.get("usiRaw")}
    if judged and DRIVE == "kspie":
        # Taken off in the Tracking Station: off when flown again (5b, before R34: still engaged at 32 c).
        verdict("savereload.ts.offWhenFlown", engaged["drive"].get("engaged") is False, engaged["drive"])
    if DRIVE == "blueshift":
        call("/fly5/throttle", {"value": 0})
    else:
        call("/warp/disengage", {"why": "fly5 savereload after the Tracking Station"})
    time.sleep(2)
    st = f5()
    a = st.get("active") or {}
    after = {"engaged": engaged, "drive": drive(st), "active": a, "restored": st.get("cruisesRestored"), "pending": st.get("cruisesPending"),
             "offMps": (a.get("orbitSpeed") or float("nan")) - own_mps}
    log("savereload.%s.after" % tag, after)
    if judged:
        verdict("savereload.shipKept", a.get("name") == SHIP, a)
        verdict("savereload.ownVelocityAfterTs", abs((a.get("orbitSpeed") or 9e99) - own_mps) < max(1.0, 1e-3 * own_mps),
                {"orbitSpeed": a.get("orbitSpeed"), "savedOwn": own_mps, "turn": (engaged.get("kspie") or {}).get("lastTurnDeg")})
    if judged and DRIVE == "blueshift":
        # R25: the own velocity is saved relative to the nearest star too, so the Tracking Station's give-back survives the
        # carry: about 1e-3 m/s (5a: 2.1 m/s).
        err = abs((a.get("orbitSpeed") or 9e99) - own_mps)
        log("savereload.tsRoundTripErrorMps", err)
        verdict("savereload.tsRoundTrip", err < 1e-2 and "relative to" in str(ts.get("lastRestore")),
                {"errorMps": err, "orbitSpeed": a.get("orbitSpeed"), "savedOwn": own_mps, "tsRestore": ts.get("lastRestore"), "inGapAtSave": before_body})
    return {"ts": ts, "after": after}


def saved_own(raw):
    """The own velocity saved with the cruise (WARP_CRUISES/CRUISE own = x,y,z; body)."""
    i = raw.find("WARP_CRUISES")
    if i < 0:
        return None
    block = raw[i:i + 2000]
    own = body = None
    for line in block.splitlines():
        t = line.strip()
        if t.startswith("own = "):
            own = [float(x) for x in t[6:].split(",")]
        elif t.startswith("body = "):
            body = t[7:]
    if not own:
        return None
    return {"own": own, "body": body, "mps": sum(x * x for x in own) ** 0.5}


def starhop():
    st = stars()
    if not st.get("hop"):
        verdict("starhop.haveStar", False, st)
        return
    fly_to("starhop", st["hop"], None, leg_timeout=1800)


def back_to_orbit(key):
    """The orbit case's save again (through the Space Center): the craft in a 700 km Kerbin orbit, the root at home."""
    m = mark(key)
    if ksp.state().get("gameLoaded"):   # from the main menu (a run of the later cases alone) the save loads directly
        s2.scene("SPACECENTER", save=False); time.sleep(3)
    ksp.load_save(SAVE, scene="SPACECENTER", file=ORBIT_SAVE); time.sleep(6)
    guard()
    fly_ship()
    wait(in_flight, 90)
    no_errors(key, m)


def far():
    back_to_orbit("far-reload")
    st = stars()
    fly_to("far", st["far"], st["farLy"], leg_timeout=2400)


def jump():
    # From the home system: a ship in the gap cannot Jump at all ("The vessel's orbit cannot be read": the trip check
    # needs an orbit about a star), which is step 4's, not the drive's.
    back_to_orbit("jump-reload")
    m = mark("jump")
    dest = stars()["near"]
    call("/nav", {"destination": dest})
    call("/fly5/aim", {"star": dest, "snap": "true"})
    D.prepare()
    st = engage("jump", dest, {}, settle=2.0)
    verdict("jump.engaged", drive(st).get("engaged") is True, drive(st))
    ui(open="true", mode="Jump"); time.sleep(3)
    u = ui()
    panel = u.get("panel") or {}
    rows = {r.get("id"): r for r in panel.get("rows") or []}
    row = rows.get("WarpDriveOff") or {}
    caps = [b.get("caption") for b in u.get("buttons") or []]
    log("jump.refused", {"row": row, "review": panel.get("review"), "reviewEnabled": panel.get("reviewEnabled"), "buttons": caps})
    verdict("jump.rowBlocks", row.get("passed") is False and row.get("fix") == "Disengage", row)
    verdict("jump.refused", panel.get("reviewEnabled") is False, panel.get("review"))
    shot("jump-1-refused")
    ui(click="Disengage")
    time.sleep(2.5)
    u = ui()
    panel = u.get("panel") or {}
    rows = {r.get("id"): r for r in panel.get("rows") or []}
    st = f5()
    log("jump.afterDisengage", {"row": rows.get("WarpDriveOff"), "review": panel.get("review"), "reviewEnabled": panel.get("reviewEnabled"),
                                "drive": drive(st), "reasons": panel.get("reasons")})
    verdict("jump.disengaged", drive(st).get("engaged") is False, drive(st))
    verdict("jump.rowPasses", (rows.get("WarpDriveOff") or {}).get("passed") is True, rows.get("WarpDriveOff"))
    verdict("jump.allowed", panel.get("reviewEnabled") is True, {"review": panel.get("review"), "reasons": panel.get("reasons")})
    shot("jump-2-allowed")
    ui(open="false")
    no_errors("jump", m)


def ownstop():
    """KSPIE only (R30): its own "Deactivate" (the controlled stop) with an unloaded star targeted, in the gap. Without the
    mod's guard the stop zeroed the ship's velocity and threw; with it the ship keeps its own velocity."""
    if DRIVE != "kspie":
        return
    back_to_orbit("ownstop-reload")
    m = mark("ownstop")
    out = {}
    for fixed in (False, True):
        tag = "fixed" if fixed else "unfixed"
        m_half = mark("ownstop-" + tag + "-half")
        call("/warp/fixes", {"stopGuard": "true" if fixed else "false"})
        # Out to the gap toward the near star (pointing at it loads it), then pointed at the far star with the drive on: the
        # far star is not loaded while a drive is engaged, so the target is the empty point of an unloaded star.
        near_star, star = stars()["near"], stars()["far"]
        call("/nav", {"destination": near_star})
        call("/fly5/aim", {"star": near_star, "snap": "true"})
        D.prepare()
        engage("ownstop", near_star, out)
        warp(4)
        st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") == "PGOrigin", 600, every=1.0, tick=D.tick)
        warp(0)
        wait(in_flight, 30)
        call("/nav", {"destination": star})
        call("/fly5/aim", {"star": star, "snap": "true"})
        time.sleep(4)   # KSPIE turns its warp velocity with the ship after its own timeout (50 physics steps)
        stw, st = fw(), f5()
        own = (stw.get("active") or {}).get("ownMps")
        before = {"target": (st.get("active") or {}).get("target"), "drive": drive(st), "ownMps": own, "orbitSpeed": (st.get("active") or {}).get("orbitSpeed")}
        mk = mark("ownstop-" + tag)
        ev = call("/warp/event", {"event": "DeactivateWarpDrive"})
        time.sleep(3)
        stw, st = fw(), f5()
        a = st.get("active") or {}
        errs = s2.errors_since(mk)
        res = {"before": before, "event": ev, "after": {"drive": drive(st), "orbitSpeed": a.get("orbitSpeed"), "mainBody": a.get("mainBody"),
               "name": a.get("name")}, "stopsGuarded": (stw.get("kspie") or {}).get("stopsGuarded"), "errors": errs[:4]}
        log("ownstop." + tag, res)
        out[tag] = res
        if fixed:
            verdict("ownstop.fixed.keepsOwnVelocity", a.get("name") == SHIP and not drive(st).get("engaged") and own is not None
                    and abs((a.get("orbitSpeed") or 9e99) - own) < max(1.0, 1e-4 * own), res)
            verdict("ownstop.fixed.noException", not [e for e in errs if "Exception" in e], errs[:3])
        else:
            # Recorded, not judged: what KSPIE's own stop does with a target that has no orbit.
            log("ownstop.unfixed.summary", {"orbitSpeedAfter": a.get("orbitSpeed"), "own": own, "exceptions": [e for e in errs if "Exception" in e][:2]})
            back_to_orbit("ownstop-reload2")
    call("/warp/fixes", {"stopGuard": "true"})
    R["ownstop.numbers"] = out
    s2.save_results()
    no_errors("ownstop", m_half)   # the fixed half only: the unfixed one throws by design (R30)


PARTNER = "PG KSPIE Partner"
PAIR_C = 0.001   # KSPIE's lowest step: KSPIE turns its warp velocity with the ship, so two ships side by side keep together
                 # only slowly (a wobble of 1e-3 rad is 300 m/s apart at 0.001 c, 1e7 m/s at 32 c)


def kships(stw=None):
    """Every ship with a KSPIE drive (loaded or not), by name."""
    return {s.get("name"): s for s in (((stw or fw()).get("kspie") or {}).get("ships") or [])}


def kmaster(ship):
    r = (ship or {}).get("raw") or []
    return ([x for x in r if not x.get("slave")] or r or [{}])[0]


def switch():
    """KSPIE only (R34): a drive works only for the active vessel. In the gap, the ship and a copy of it 60 m away, both
    charged and started in the same frame at KSPIE's lowest step; the active one switched to the other (both loaded): the
    one left is stopped with its own velocity, the new active one flies on. Then back to the first, by then far away
    (stock saves and loads the scene again): the other is stopped at flight start, in its saved state."""
    if DRIVE != "kspie":
        return
    back_to_orbit("switch-reload")
    m = mark("switch")
    out = {}
    star = stars()["hop"] or stars()["far"]
    call("/nav", {"destination": star})
    call("/fly5/aim", {"star": star, "snap": "true"})
    D.prepare()
    st = engage("switch", star, out)
    verdict("switch.engaged", drive(st).get("engaged") is True, drive(st))
    warp(4)
    st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") == "PGOrigin", 600, every=1.0, tick=D.tick)
    warp(0)
    # Stopped in the gap, a copy alongside (spawned at the ship's own velocity, so it loads next to it).
    call("/warp/disengage", {"why": "fly5 switch: the pair starts together"})
    wait(lambda s: not drive(s).get("engaged") and in_flight(s), 30, every=0.5)
    time.sleep(2)
    sp = call("/fly4/spawn-copy", {"dx": 60, "name": PARTNER})
    ks, took = wait(lambda s: (kships(s).get(PARTNER) or {}).get("loaded") is True and (kships(s).get(PARTNER) or {}).get("packed") is False,
                    60, every=0.5, fn=fw)
    out["spawn"] = {"route": sp, "loadedAfterS": took, "partner": kships(ks).get(PARTNER)}
    log("switch.spawn", out["spawn"])
    both = SHIP + "|" + PARTNER
    call("/warp/event", {"event": "StartCharging", "vessels": both})
    time.sleep(1.0)
    ks, took = wait(lambda s: all(Kspie.charged(kmaster(kships(s).get(n))) for n in (SHIP, PARTNER)), 60, every=0.5, fn=fw)
    time.sleep(1.0)
    out["charged"] = {"took": took, "ship": kmaster(kships(ks).get(SHIP)), "partner": kmaster(kships(ks).get(PARTNER))}
    act = None
    for attempt in range(5):
        act = call("/warp/event", {"event": "ActivateWarpDrive", "vessels": both, "speedC": PAIR_C})
        ks, took = wait(lambda s: any((kships(s).get(n) or {}).get("driveOn") for n in (SHIP, PARTNER)), 4, every=0.25, fn=fw)
        if took is not None:
            break
        log("switch.activateRetry", {"attempt": attempt + 1, "ship": kmaster(kships(ks).get(SHIP))})
    time.sleep(1.0)
    ks = fw()
    a0, b0 = kships(ks).get(SHIP) or {}, kships(ks).get(PARTNER) or {}
    n0 = (ks.get("kspie") or {}).get("offNotActive") or 0
    out["before"] = {"activate": act, "ship": a0, "partner": b0}
    log("switch.before", out["before"])
    verdict("switch.pairWarping", a0.get("driveOn") is True and b0.get("driveOn") is True and b0.get("loaded") is True and
            (b0.get("distanceM") or 9e99) < 2000, {"ship": a0, "partner": b0})
    own_a = a0.get("ownMps") or float("nan")
    # 1. To the partner (loaded): the ship left behind is no longer the active vessel.
    sw = call("/warp/switch", {"name": PARTNER})
    st, took = wait(lambda s: (s.get("active") or {}).get("name") == PARTNER, 30, every=0.25)
    time.sleep(2)
    stw = fw()
    k = stw.get("kspie") or {}
    a1, b1 = kships(stw).get(SHIP) or {}, kships(stw).get(PARTNER) or {}
    out["toPartner"] = {"switch": sw, "took": took, "ship": a1, "partner": b1, "offNotActive": k.get("offNotActive"), "last": k.get("lastOffNotActive")}
    log("switch.toPartner", out["toPartner"])
    verdict("switch.leftStopped", a1.get("driveOn") is False and abs((a1.get("orbitSpeed") or 9e99) - own_a) < max(1.0, 1e-4 * own_a),
            {"ship": a1, "ownBefore": own_a, "offMps": (a1.get("orbitSpeed") or 9e99) - own_a})
    verdict("switch.newActiveFliesOn", b1.get("active") is True and b1.get("driveOn") is True, b1)
    verdict("switch.counted", (k.get("offNotActive") or 0) > n0 and SHIP in str(k.get("lastOffNotActive")), out["toPartner"])
    own_b = b1.get("ownMps") or float("nan")
    # 2. Back to the first ship, far away by now: stock saves and loads the scene; the partner is not the active vessel there.
    wait(lambda s: (kships(s).get(SHIP) or {}).get("loaded") is False, 30, every=0.5, fn=fw)
    sw = call("/warp/switch", {"name": SHIP})
    time.sleep(5)
    st, took = wait(lambda s: in_flight(s) and (s.get("active") or {}).get("name") == SHIP, 120, every=0.5)
    time.sleep(3)
    stw = fw()
    k = stw.get("kspie") or {}
    a2, b2 = kships(stw).get(SHIP) or {}, kships(stw).get(PARTNER) or {}
    out["back"] = {"switch": sw, "took": took, "ship": a2, "partner": b2, "ownPartnerBefore": own_b, "last": k.get("lastOffNotActive")}
    log("switch.back", out["back"])
    verdict("switch.backOnFirst", took is not None and a2.get("active") is True and a2.get("driveOn") is False and
            abs((a2.get("orbitSpeed") or 9e99) - own_a) < max(1.0, 1e-4 * own_a), {"ship": a2, "ownBefore": own_a})
    verdict("switch.partnerStoppedAtStart", b2.get("loaded") is False and b2.get("driveOn") is False and
            abs((b2.get("orbitSpeed") or 9e99) - own_b) < max(1.0, 1e-4 * own_b) and PARTNER in str(k.get("lastOffNotActive")),
            {"partner": b2, "ownBefore": own_b, "offMps": (b2.get("orbitSpeed") or 9e99) - own_b, "last": k.get("lastOffNotActive")})
    R["switch.numbers"] = out
    s2.save_results()
    no_errors("switch", m)


def leave():
    """USI only (R31): from the 700 km orbit out of Kerbol's SOI on the drive, and on into the gap at full speed."""
    if DRIVE != "usi":
        return
    back_to_orbit("leave-reload")
    m = mark("leave")
    star = stars()["near"]
    call("/nav", {"destination": star})
    call("/fly5/aim", {"star": star, "snap": "true"})
    D.prepare()
    out = {}
    st = engage("leave", star, out)
    verdict("leave.engaged", drive(st).get("engaged") is True, drive(st))
    physics_warp(3)
    t0 = time.time()
    st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") == "PGOrigin", 900, every=1.0)
    out["toGapS"] = took
    time.sleep(5)
    st1, w1 = f5(), fw()
    d1 = rec(st1).get("distanceM")
    time.sleep(10)
    st2, w2 = f5(), fw()
    d2 = rec(st2).get("distanceM")
    rate = (w2.get("active") or {}).get("warpRate") or 1
    moved = (d1 - d2) if d1 and d2 else None
    out.update({"inGap": {"drive": drive(st2), "raw": w2.get("usiRaw"), "rootBrakes": (w2.get("usi") or {}).get("rootBrakes")},
                "movedIn10sM": moved, "warpRate": rate, "realS": round(time.time() - t0, 1)})
    # R31 shown: the fix off for 10 s (USI's own walk throws every step), recorded, not judged; then on again.
    call("/warp/fixes", {"brake": "false"})
    time.sleep(2)
    d3 = rec(f5()).get("distanceM")
    time.sleep(10)
    w4 = fw()
    d4 = rec(f5()).get("distanceM")
    call("/warp/fixes", {"brake": "true"})
    out["unfixed"] = {"movedIn10sM": (d3 - d4) if d3 and d4 else None, "raw": w4.get("usiRaw")}
    physics_warp(0)
    log("leave.gap", out)
    verdict("leave.inGap", took is not None, {"took": took, "active": st.get("active")})
    verdict("leave.movesInGap", moved is not None and moved > 1e10 and drive(st2).get("speedC", 0) > 10, out)
    verdict("leave.brakeFixUsed", ((w2.get("usi") or {}).get("rootBrakes") or 0) > 0, w2.get("usi"))
    D.release()
    R["leave.numbers"] = out
    s2.save_results()
    no_errors("leave", m)


# ------------------------------------------------------------------ step 5 fixes (2026-12-10)

def fx():
    return call("/fly5fix")


def course(st):
    return st.get("course") or {}


def place(st):
    return st.get("place") or {}


def turn(star, clear=True):
    return call("/fly5fix/turn", {"star": star, "clear": "true" if clear else "false"})


def engage_no_target(key, star, out, settle=3.0):
    """engage() without "Point at target": the restart after a refusal or a flame-out turns the ship again with no record."""
    st = D.start(settle)
    for mna in (180, 90, 270):
        if drive(st).get("engaged") or not D.needs_restart(st) or (st.get("active") or {}).get("mainBody") != "Kerbin":
            break
        D.release()
        tp = teleport_orbit(mna)
        log(key + ".restartedAt", {"meanAnomalyDeg": mna, "teleport": tp.get("message"), "drive": drive(st)})
        out["restartedAtMeanAnomalyDeg"] = mna
        D.prepare()
        turn(star)
        st = D.start(settle)
    return st


def nt_star():
    st = stars()
    if st.get("nt"):
        return st["nt"], st.get("ntLy")
    # A star of its own (not near or hop, whose systems the earlier legs loaded): the closest other one within 8 ly.
    near = call("/fly5/find", {"minLy": 2.5, "maxLy": 8, "max": 10})
    ns = [x for x in near.get("stars") or [] if x.get("id") not in (st.get("near"), st.get("hop"))]
    log("notarget.find", ns[:3])
    pick = ns[0] if ns else None
    if pick:
        st["nt"], st["ntLy"] = pick["id"], pick["ly"]
        R["setup.stars"] = st
        s2.save_results()
        return pick["id"], pick["ly"]
    return None, None


def notarget():
    """R19: no target, no flight record, the drive pointed at an unloaded star: the guard finds it on the course. Drives
    that keep their speed in the orbit from the 700 km orbit as in 5a; USI (real time) from 6e13 m out in the gap."""
    out = {}
    star, ly = nt_star()
    if not star:
        verdict("notarget.haveStar", False, stars())
        return
    if D.in_real_time:
        if not in_flight(f5()):
            back_to_orbit("notarget-reload")
        place_near("notarget", star, out)
    else:
        back_to_orbit("notarget-reload")
    m = mark("notarget")
    call("/fly4/reset", {})
    D.prepare()
    t = turn(star)
    log("notarget.turn", t)
    st, fs = f5(), fx()
    out["start"] = {"record": fs.get("record"), "target": fs.get("target"), "loaded": (course(fs) or {}).get("loaded"), "ly": ly,
                    "aimErrorDeg": t.get("aimErrorDeg")}
    verdict("notarget.noRecordNoTarget", not st.get("record") and not fs.get("record") and not fs.get("target") and (t.get("aimErrorDeg") if t.get("aimErrorDeg") is not None else 9) < 1,
            out["start"])
    st = engage_no_target("notarget", star, out)
    verdict("notarget.engaged", drive(st).get("engaged") is True, drive(st))
    t0 = time.time()
    if D.in_real_time:
        physics_warp(3)
    else:
        warp(4)
        st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") == "PGOrigin", 600, every=1.0, tick=D.tick)
        out["toGapS"] = took
        # A player's own aim: turned once more on rails (no SAS drift while packed); the course must cross the 4e12 m SOI
        # from a few light years away, about 0.006 degrees.
        t = turn(star, clear=False)
        out["returnInGap"] = {k: t.get(k) for k in ("aimErrorDeg", "distanceM")}
        time.sleep(1.5)
        out["turnedBefore"] = fx().get("turned")
        log("notarget.inGap", out)
        out["ramp"] = D.ramp()
    # The course watch finds the star (unloaded: by the star query), then the guard takes it as the target.
    fs, took = wait(lambda s: course(s).get("held") == star, 120, every=0.5, fn=fx)
    out["found"] = {"took": took, "course": course(fs), "turned": fs.get("turned"),
                    "place": {k: place(fs).get(k) for k in ("mainBody", "warpRate", "orbitSpeed")}}
    log("notarget.found", out["found"])
    verdict("notarget.courseFound", took is not None and course(fs).get("loaded") is False, out["found"])
    # The approach: lowered warp, loaded at the approach radius, the root moved there by reload.
    st, took = wait(lambda s: s.get("scene") == "FLIGHT" and s.get("anchorStar") == star, 900, every=2.0, fn=f4)
    out["legRealS"] = round(time.time() - t0, 1)
    st, _ = wait(in_flight, 90)
    time.sleep(3)
    fs, st = fx(), f5()
    g4 = f4()
    out["approach"] = {"took": took, "anchorStar": g4.get("anchorStar"), "guardEvents": fs.get("guardEvents"), "messages": fs.get("guardMessages"),
                       "course": course(fs), "ownSpeed": (st.get("active") or {}).get("orbitSpeed"), "drive": drive(st)}
    log("notarget.approach", out["approach"])
    verdict("notarget.loadedAndRootMoved", took is not None, out["approach"])
    verdict("notarget.ownSpeedAfterLoad", ((st.get("active") or {}).get("orbitSpeed") or 9e99) < 1e6 and not drive(st).get("engaged"), out["approach"])
    gap = drop_to_load_seconds(fs.get("guardEvents") or [])
    out["dropToLoadS"] = gap
    verdict("notarget.loadRightAfterDrop", gap is not None and gap < 10, gap)
    msgs = " | ".join(fs.get("guardMessages") or [])
    verdict("notarget.loadLine", "your course crosses" in msgs and "Loading" in msgs, msgs)
    # The drive again, still no target: stopped at the SOI edge, with the line that says why.
    D.prepare()
    turn(star)
    D.start(2.0)
    if D.in_real_time:
        physics_warp(3)
    else:
        warp(7)
    fs, took = wait(lambda s: s.get("guardStage") == "StopAtSoi" or ((course(s).get("distanceM") or 9e99) < 1.2 * SOI and not drive(f5()).get("engaged")),
                    1200 if D.in_real_time else 600, every=0.5, fn=fx)
    time.sleep(1.5)
    fs, st = fx(), f5()
    d = course(fs).get("distanceM") or float("nan")
    msgs = fs.get("guardMessages") or []
    out["stop"] = {"distanceM": d, "outsideM": d - SOI, "warp": st.get("warp"), "drive": drive(st), "held": course(fs).get("held"),
                   "messages": msgs[-3:], "events": (fs.get("guardEvents") or [])[-6:]}
    log("notarget.stop", out["stop"])
    verdict("notarget.stopAtSoiEdge", took is not None and SOI < d < SOI + 5e10, out["stop"])
    verdict("notarget.warpAt1", (st.get("warp") or {}).get("index") == 0, st.get("warp"))
    verdict("notarget.driveOff", drive(st).get("engaged") is False, drive(st))
    verdict("notarget.stopLine", any(("Warp drive stopped at the edge of" in x and "your course" in x) for x in msgs), msgs)
    verdict("notarget.noRecordStill", not fs.get("record") and not fs.get("target"), {"record": fs.get("record"), "target": fs.get("target")})
    shot("notarget-1-soi-edge")
    # Engaged again: flies in at 1x, the star let go on arrival.
    D.again()
    fs, took = wait(lambda s: place(s).get("mainBody") not in (None, "PGOrigin"), 300, every=0.5, fn=fx)
    D.release()
    time.sleep(2)
    fs = fx()
    out["in"] = {"took": took, "place": {k: place(fs).get(k) for k in ("mainBody", "fromMainBodyM", "zoneM", "where")}, "held": course(fs).get("held"),
                 "events": course(fs).get("events")[-3:] if course(fs).get("events") else None}
    log("notarget.in", out["in"])
    verdict("notarget.flewIn", took is not None and not course(fs).get("held"), out["in"])
    R["notarget.numbers"] = out
    s2.save_results()
    no_errors("notarget", m)


def insystem():
    """R26: just inside a generated star's SOI, the drive runs at in-system speed and the ship stays in the system."""
    m = mark("insystem")
    out = {}
    fs = fx()
    pl = place(fs)
    star_body = pl.get("mainBody")
    shown = (pl.get("shownStars") or {}).get(star_body) or {}
    out["zone"] = {"mainBody": star_body, "zoneM": pl.get("zoneM"), "soi": pl.get("mainBodySoi"), "fromStarM": pl.get("fromMainBodyM"), "shown": shown}
    log("insystem.zone", out["zone"])
    verdict("insystem.zoneIsSoi", star_body not in (None, "PGOrigin") and pl.get("zoneM") is not None and abs(pl["zoneM"] - (pl.get("mainBodySoi") or 0)) < 1,
            out["zone"])
    star = shown.get("id")
    if not star:
        verdict("insystem.inGeneratedSystem", False, "runs right after notarget's fly-in: " + str(star_body))
        return
    D.prepare()
    if star:
        turn(star)
    call("/fly5/throttle", {"value": 1})
    time.sleep(3)
    samples = []
    t0 = time.time()
    while time.time() - t0 < 10:
        f = fx()
        samples.append({k: place(f).get(k) for k in ("mainBody", "fromMainBodyM", "where", "warpSpeedC")})
        time.sleep(1)
    out["at1x"] = samples
    log("insystem.at1x", samples)
    speeds = [x.get("warpSpeedC") or 0 for x in samples]
    verdict("insystem.inSystemSpeed", all(x.get("where") == "Interplanetary" for x in samples) and max(speeds) < 5 and max(speeds) > 0.5,
            {"where": [x.get("where") for x in samples], "speedC": speeds})
    verdict("insystem.staysInSystem", all(x.get("mainBody") == star_body for x in samples), [x.get("mainBody") for x in samples])
    in_c = max(speeds) if speeds else float("nan")
    out["inSystemSpeedC"] = in_c
    # Inward and outward at 1000x (index 5): at top warp the drive's in-system steps are about 1e12 m a frame, too coarse
    # to measure; the other rates are worked out from the measured speed. Game seconds from the UT, real from the clock.
    soi = pl.get("mainBodySoi") or SOI

    def leg(name, until, timeout=180):
        f0 = place(fx())
        warp(5)
        t = time.time()
        rates, done, f = set(), None, f0
        while time.time() - t < timeout:
            f = place(fx())
            rates.add(f.get("warpRate"))
            if until(f):
                done = round(time.time() - t, 2)
                break
            time.sleep(0.25)
        warp(0)
        call("/fly5/throttle", {"value": 0})
        time.sleep(3)
        r = {"fromM": f0.get("fromMainBodyM"), "toM": f.get("fromMainBodyM"), "realS": done, "gameS": (f.get("ut") or 0) - (f0.get("ut") or 0),
             "rates": sorted(x for x in rates if x), "where": f.get("where"), "speedC": f.get("warpSpeedC"), "mainBody": f.get("mainBody")}
        if r["gameS"] > 0 and r["fromM"] and r["toM"] is not None and f.get("mainBody") == star_body:
            r["meanSpeedC"] = abs(r["fromM"] - r["toM"]) / r["gameS"] / C
        log("insystem." + name, r)
        return r

    out["inward"] = leg("inward", lambda f: (f.get("fromMainBodyM") or 9e99) < 0.25 * soi or f.get("mainBody") != star_body)
    verdict("insystem.inwardCrossed", out["inward"]["realS"] is not None and out["inward"]["mainBody"] == star_body and
            (out["inward"]["toM"] or 9e99) < 0.3 * soi, out["inward"])
    # Outward: turned to the far star (out of the system), until the ship is in the gap.
    far = stars().get("far")
    if far:
        turn(far)
    D.prepare()
    call("/fly5/throttle", {"value": 1})
    time.sleep(2)
    out["outward"] = leg("outward", lambda f: f.get("inGap") is True)
    verdict("insystem.outwardLeft", out["outward"]["realS"] is not None, out["outward"])
    if in_c and in_c > 0:
        out["edgeToStarGameS"] = soi / (in_c * C)
        out["edgeToStarRealS"] = {str(r): soi / (in_c * C) / r for r in (1, 1000, 10000, 100000)}
        out["acrossGameS"] = 2 * soi / (in_c * C)
    R["insystem.numbers"] = out
    s2.save_results()
    no_errors("insystem", m)


def anomalies():
    """R24: Blueshift's anomalies never about a parked pool slot; no NaN-orbit warnings over several scene loads; an
    anomaly spawned by Blueshift's own spawner about a live generated body works (finite orbit, kept across scene loads)."""
    m = mark("anomalies")
    out = {"loads": []}
    # Blueshift's own expiry first (entries past their lifetime, e.g. 5a's spawns about parked slots, leave its list), then
    # one spawn by its own check with hosts limited to live generated bodies (a dev switch on the mod's postfix).
    e = call("/fly5fix/anomalies", {"expire": "true"})
    out["expired"] = e.get("expired")
    live = None
    for attempt in range(6):
        g = call("/fly5fix/anomalies", {"spawn": "true", "generatedOnly": "true"})
        rows = g.get("anomalies") or []
        live = next((r for r in rows if r.get("hostLiveGenerated") and r.get("vessel")), None)
        if live:
            break
        time.sleep(1)
    out["liveSpawn"] = {"attempts": attempt + 1, "anomaly": live, "counters": g.get("counters")}
    log("anomalies.liveSpawn", out["liveSpawn"])
    verdict("anomalies.liveSpawned", live is not None and live.get("finite") is True, out["liveSpawn"])
    # R36's regressions: Blueshift drew one at an 89.5 km semi-major axis about a 161 km moon, destroyed at the next load.
    # The draw is now refused unless the orbit is closed and its periapsis clears the host's atmosphere and terrain.
    verdict("anomalies.liveClearsHost", live is not None and live.get("orbitProblem") is None,
            live and {k: live.get(k) for k in ("mainBody", "sma", "periapsisM", "orbitProblem")})
    nan_total = 0
    for i, where in enumerate(["SPACECENTER", "TRACKSTATION", "FLIGHT", "SPACECENTER", "TRACKSTATION", "FLIGHT"]):
        mi = mark("anomalies-%d" % i)
        if where == "FLIGHT":
            fly_ship()
            wait(in_flight, 90)
        else:
            s2.scene(where, save=True)
        time.sleep(8)
        guard()
        a = call("/fly5fix/anomalies", {"sample": 300, "spawn": "true"})
        time.sleep(3)
        a2 = call("/fly5fix/anomalies", {})
        errs = s2.errors_since(mi)
        nan = [x for x in errs if "NaN" in x]
        nan_total += len(nan)
        smp = a.get("sample") or {}
        rows = a2.get("anomalies") or []
        # A parked slot as host: non-travel and not the root (an anomaly that escaped Kerbol, e.g. a "homeworld" one on a
        # hyperbolic orbit after years of game time, flies on in the gap like any vessel; its orbit is finite).
        parked = [r.get("vesselName") for r in rows if r.get("vessel") and r.get("hostNonTravel") and r.get("mainBody") != "PGOrigin"]
        entry = {"scene": where, "sample": {k: smp.get(k) for k in ("draws", "nonTravelHosts", "noOrbit", "notFinite", "notClear", "refusedOpen", "refusedLow",
                                                                    "refusedFirstPicks", "skipped", "bodies")},
                 "hosts": smp.get("hosts"), "spawned": a.get("spawned"), "anomalies": rows, "unk": a2.get("unkVessels"), "nan": nan, "parkedHosts": parked}
        out["loads"].append(entry)
        log("anomalies.load%d" % i, {"scene": where, "sample": entry["sample"], "spawned": a.get("spawned"), "n": len(rows), "nan": nan,
                                      "hosts": [(r.get("vesselName"), r.get("fixedBody"), r.get("mainBody"), r.get("vessel"), r.get("finite")) for r in rows]})
        verdict("anomalies.load%d.noParkedHost" % i, smp.get("nonTravelHosts") == 0 and smp.get("notFinite") == 0 and smp.get("notClear") == 0 and not parked,
                {"sample": entry["sample"], "parkedHosts": parked})
        if live:
            kept = next((r for r in rows if r.get("vesselId") == live.get("vesselId")), None)
            verdict("anomalies.load%d.liveKept" % i, kept is not None and kept.get("vessel") and kept.get("finite") and
                    kept.get("mainBody") == live.get("mainBody") and abs((kept.get("sma") or 0) - (live.get("sma") or 0)) < 1e-6 * abs(live.get("sma") or 1),
                    {"was": {k: live.get(k) for k in ("vesselName", "mainBody", "sma")}, "now": kept and {k: kept.get(k) for k in ("vesselName", "mainBody", "sma", "finite")}})
    verdict("anomalies.noNanWarnings", nan_total == 0, nan_total)
    verdict("anomalies.patchRefusedParkedPicks", any(((x["sample"] or {}).get("refusedFirstPicks") or 0) > 0 for x in out["loads"]),
            [(x["sample"] or {}).get("refusedFirstPicks") for x in out["loads"]])
    a = call("/fly5fix/anomalies", {})
    rows = a.get("anomalies") or []
    with_vessel = [r for r in rows if r.get("vessel")]
    out["final"] = rows
    verdict("anomalies.allFinite", all(r.get("finite") for r in with_vessel) and len(with_vessel) > 0,
            [(r.get("vesselName"), r.get("mainBody"), r.get("finite")) for r in rows])
    R["anomalies.numbers"] = {"nanTotal": nan_total, "expired": out["expired"], "liveSpawn": out["liveSpawn"],
                              "loads": [{"scene": x["scene"], "sample": x["sample"], "hosts": x["hosts"], "spawned": x["spawned"], "n": len(x["anomalies"])} for x in out["loads"]],
                              "final": [(r.get("vesselName"), r.get("spawnMode"), r.get("fixedBody"), r.get("mainBody"), r.get("finite")) for r in rows]}
    s2.save_results()
    no_errors("anomalies", m)

def r41():
    """R41: the card's real-time estimate during a cruise at the top rate, against the real time to the guard's load. The
    card is pictured, then read again; the leg is timed from that reading (the picture stalls the game). Real seconds per
    physics step are kept by rate (the estimate counts 0.02 s, KSP's 50 steps a second)."""
    key = "r41" + ("-" + BTW.split()[0].lower() if BTW else "")
    back_to_orbit(key + "-reload")
    m = mark(key)
    star = stars()["far"]
    out = {}
    D.prepare()
    call("/nav", {"destination": star})
    a = call("/fly5/aim", {"star": star, "snap": "true"})
    log(key + ".aim", a)
    call("/fly4/reset", {})
    st = engage(key, star, out)
    verdict(key + ".engaged", drive(st).get("engaged") is True, drive(st))
    warp(4)
    st, took = wait(lambda s: (s.get("active") or {}).get("mainBody") == "PGOrigin" or gstage(s) in ("LoadStar", "Overshoot"), 600,
                    every=1.0, tick=D.tick)
    D.tick(f5())
    ui(open="true", mode="Jump"); time.sleep(1.5)
    call("/btw/sample", {"steps": 5000})   # 100 s of physics steps, each with UT and the game's real clock
    D.ramp()
    time.sleep(1.5)
    st = f5()
    u = ui()
    b = call("/btw")
    panel = u.get("panel") or {}
    dcard = (panel.get("fly") or {}).get("drive") or {}
    fields = panel.get("fields") or {}
    out["card"] = {"fields": {k: fields.get(k) for k in ("driveNow", "driveTop", "driveDistance", "driveDropOut", "driveState")}, "drive": dcard,
                   "ut": b.get("ut"), "rate": b.get("rate"), "rates": b.get("warpRates")}
    log(key + ".card", out["card"])
    shot(key + "-card", wait=0.2)
    # The picture stalls the game for a second or more: the leg is timed from a second reading, after it.
    u = ui()
    b = call("/btw")
    panel = u.get("panel") or {}
    dcard = (panel.get("fly") or {}).get("drive") or {}
    fields = panel.get("fields") or {}
    out["cardTimed"] = {"fields": {k: fields.get(k) for k in ("driveNow", "driveTop")}, "drive": dcard, "ut": b.get("ut"), "rate": b.get("rate")}
    log(key + ".cardTimed", out["cardTimed"])
    st, took = wait(lambda s: gstage(s) in ("LoadStar", "Overshoot") or rec(s).get("rootOn") is True, 300, every=0.5, tick=D.tick)
    ss = call("/btw/samples").get("samples") or []
    with open(os.path.join(OUT, key + "-samples.json"), "w") as f:
        json.dump(ss, f)
    st, _ = wait(in_flight, 90)
    ev = (f5().get("guard") or {}).get("events") or []
    load = next((e for e in reversed(ev) if ": approach radius:" in e), None)
    at = min(ss, key=lambda x: abs((x.get("ut") or 0) - (b.get("ut") or 0))) if ss and b.get("ut") else None
    t_card = at.get("real") if at else None
    t_load = event_real(load) if load else None
    measured = round(t_load - t_card, 2) if t_card is not None and t_load is not None else None
    est = dcard.get("realSecondsNow")
    plain = (dcard.get("gameSecondsNow") or 0) / (dcard.get("warpRate") or 1) if dcard.get("gameSecondsNow") else None
    per_rate = {}
    for x, y in zip(ss, ss[1:]):
        if t_card is not None and x.get("real", 0) >= t_card and (t_load is None or y.get("real", 0) <= t_load):
            a_ = per_rate.setdefault(str(x.get("rate")), [0, 0.0])
            a_[0] += 1
            a_[1] += y["real"] - x["real"]
    out.update({"measuredRealS": measured, "cardRealS": est, "cardSlowDownS": dcard.get("slowDownSecondsNow"), "plainRealS": plain,
                "cardAtUt": b.get("ut"), "sampleAtCard": at, "loadEvent": load, "throttleSeconds": (f5().get("guard") or {}).get("throttleSeconds"),
                "stepsAndRealByRate": {r: [n_, round(t_, 3), round(t_ / n_, 4)] for r, (n_, t_) in per_rate.items()}})
    log(key + ".leg", {k: out[k] for k in ("measuredRealS", "cardRealS", "cardSlowDownS", "plainRealS", "loadEvent", "throttleSeconds", "stepsAndRealByRate")})
    verdict(key + ".loaded", load is not None and measured is not None, load)
    if measured is not None and est is not None:
        verdict(key + ".estimateWithin15pc", abs(est - measured) <= 0.15 * measured, {"card": est, "measured": measured, "plain": plain})
    ui(open="false")
    D.release()
    warp(0)
    R[key + ".numbers"] = out
    s2.save_results()
    no_errors(key, m)


def kbutton():
    """(kspie) R40: KSPIE's own speed button pressed under 100,000x at the worst moment for its speed."""
    if DRIVE != "kspie":
        raise SystemExit("kbutton is for --drive=kspie")
    key = "kbutton"
    back_to_orbit(key + "-reload")
    m = mark(key)
    # Not the near star, which the orbit save has loaded. The aim below loads this one too, and KSPIE's cap against the
    # body it will meet then holds its speed down as the ship closes (at the worst moment the presses change nothing).
    star = stars().get("nt") or stars()["near"]
    out = {}
    D.prepare()
    p = call("/fly4/place", {"star": star, "distanceM": APPROACH + 2e15, "lateralMps": 1000})
    log(key + ".placed", p)
    wait(in_flight, 60)
    time.sleep(2)
    call("/nav", {"destination": star})
    a = call("/fly5/aim", {"star": star, "snap": "true"})
    log(key + ".aim", a)
    st = D.start(2.0)
    v0 = 10.0
    sp = call("/warp/speed", {"speedC": v0})
    time.sleep(2.0)
    # No target: KSPIE caps its own speed near one (a step at most 2.5 % of the distance under warp). The record stays.
    call("/target", {"clear": "true"})
    time.sleep(1.0)
    st = f5()
    log(key + ".started", {"speed": sp, "drive": drive(st), "record": rec(st), "raw": D.raw()})
    verdict(key + ".engagedAt10c", drive(st).get("engaged") is True and abs((drive(st).get("speedC") or 0) - v0) < 0.5, drive(st))
    call("/fly4/reset", {})
    worst = 10 * 1e5 * v0 * C * 0.02          # what is left when 100,000x's step at 10 c is a tenth of it
    raise_at = APPROACH + (KRAISE if KRAISE else 1.11 * worst)
    call("/btw/sample", {"steps": 4000})
    pr = call("/btw/speed", {"kspieEvent": "ToggleWarpSpeedUp", "presses": 5, "atDistanceM": raise_at, "inUpdate": "true"})
    log(key + ".pending", pr)
    warp(7)
    st, took = wait(lambda s: gstage(s) in ("LoadStar", "Overshoot") or rec(s).get("rootOn") is True, 240, every=0.5)
    ss = call("/btw/samples").get("samples") or []
    with open(os.path.join(OUT, key + "-samples.json"), "w") as f:
        json.dump(ss, f)
    b = call("/btw")
    st, _ = wait(in_flight, 90)
    gd = (f4().get("guard") or {})
    i = next((j for j, x in enumerate(ss) if (x.get("speedMps") or 0) > v0 * C * 1.5), None)
    rows = ss[max(0, (i or 0) - 3):(i or 0) + 5]
    steps_ = []
    for x, y in zip(rows, rows[1:]):
        if x.get("distanceM") is None or y.get("distanceM") is None:
            continue
        left = x["distanceM"] - APPROACH
        moved = x["distanceM"] - y["distanceM"]
        steps_.append({"ut": x["ut"], "rate": x["rate"], "rateAfter": y["rate"], "speedBefore": x.get("speedMps"), "speedAfter": y.get("speedMps"),
                       "leftM": left, "movedM": moved, "share": moved / left if left > 0 else None})
    dmin = min((x["distanceM"] for x in ss if x.get("distanceM") is not None), default=None)
    passed = any(x["movedM"] < 0 for x in steps_)
    shares = [x["share"] for x in steps_ if x.get("share") is not None]
    out.update({"raised": b.get("pendingSpeedResult"), "raiseAtM": raise_at, "steps": steps_, "minSampledDistanceM": dmin, "passed": passed,
                "worstStepNearRaise": max(shares) if shares else None, "guardWorstShare": gd.get("worstShare"),
                "preStep": {x: gd.get(x) for x in ("preStepChecks", "preStepBeforeClock", "preStepAfterClock")},
                "events": (gd.get("events") or [])[:12], "loaded": took})
    log(key + ".result", out)
    verdict(key + ".pressed", "ToggleWarpSpeedUp x5" in str(out["raised"]), out["raised"])
    verdict(key + ".raisedTo32c", i is not None and max((x.get("speedMps") or 0) for x in ss) > 30 * C, i)
    verdict(key + ".notPassed", not passed and dmin is not None and dmin > SOI and took is not None, {"passed": passed, "min": dmin, "loaded": took})
    verdict(key + ".stepsUnderATenth", 0 < (gd.get("worstShare") or 0) <= 0.1 + 1e-9 and (out["worstStepNearRaise"] or 0) <= 0.1 + 1e-9,
            {"guard": gd.get("worstShare"), "nearRaise": out["worstStepNearRaise"]})
    D.release()
    warp(0)
    R[key + ".numbers"] = out
    s2.save_results()
    no_errors(key, m)


ALL = ["setup", "detect", "orbit", "near", "savereload", "starhop", "far", "jump"] + \
      (["ownstop", "switch"] if DRIVE == "kspie" else []) + (["leave"] if DRIVE == "usi" else []) + ["notarget"] + \
      (["insystem", "anomalies"] if DRIVE == "blueshift" else [])
FUNCS = {n: globals()[n] for n in ["setup", "detect", "orbit", "near", "savereload", "starhop", "far", "jump", "ownstop", "switch", "leave",
                                   "notarget", "insystem", "anomalies", "r41", "kbutton"]}

if __name__ == "__main__":
    print("drive:", DRIVE, flush=True)
    for c in CASES or ALL:
        print("=== case", c, flush=True)
        try:
            FUNCS[c]()
        except Exception as e:
            import traceback
            traceback.print_exc()
            verdict(c + ".ran", False, "%s: %s" % (type(e).__name__, e))
        s2.save_results()
    v = R.get("verdicts", {})
    p = sum(1 for x in v.values() if x.get("pass"))
    print("DONE; %d PASS, %d FAIL: %s" % (p, len(v) - p, [k for k, x in v.items() if not x.get("pass")]), flush=True)
