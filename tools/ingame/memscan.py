"""P4-1: where Mono's heap grows per trip. Heap censuses (POST /heap-census, Dev/MemProbe.cs and
Diagnostics/HeapCensus.cs) between re-skin trips by reload, the same trips as p4exit.py's `repeat` (BIG_X <-> BIG_Y with
slot group 0 pinned), and diffs of two censuses. Run it in a session kept for scans: a census leaves some hundreds of MB
in Mono's heap size, so measure growth (p4exit.py repeat) in another session.

Save: pgexit (p4exit.py setup makes it from pgtravel). Never loads pgtest or pgrings.
Writes census-<label>.json, leaks-<label>.json and memscan.json to PG_TEST_OUT (default tools/ingame/out/memscan).

Usage: python3 memscan.py <step> [<step> ...]
  setup           p4exit.py setup (a fresh pgexit)
  home            the traveller at Kerbin, L in group 0, then the first trip to X (as repeat's trip 00)
  trips:N         N more re-skin trips by reload (X <-> Y), Mono after a GC after each
  census:LABEL[:FLAGS]  a heap census (and GET /leaks) labelled LABEL; FLAGS: heap (scan the collector's blocks), holders
                  (search the words keeping unreached large objects), all (every reached object's address), comma-separated
  diff:A:B        compares census-A.json with census-B.json (offline)
Example: memscan.py setup home census:t00 trips:6 census:t06 trips:6 census:t12 diff:t00:t06 diff:t06:t12
"""
import json, os, sys, time

HERE = os.path.dirname(os.path.abspath(__file__))
os.environ.setdefault("PG_TEST_OUT", os.path.join(HERE, "out", "memscan"))
OUT = os.environ["PG_TEST_OUT"]
sys.path.insert(0, HERE)
import p4exit as px  # noqa: E402

s2 = px.s2
pg, ksp, log = px.pg, px.ksp, px.log
STATE_FILE = os.path.join(OUT, "memscan-state.json")
STATE = json.load(open(STATE_FILE)) if os.path.exists(STATE_FILE) else {"trip": 0, "mem": []}
MEM = STATE["mem"]


def save_state():
    json.dump(STATE, open(STATE_FILE, "w"), default=str)


def census(label, flags="", timeout=1500):
    st = ksp.state()
    if st.get("save") in s2.FORBIDDEN:
        raise SystemExit("Refusing: the loaded save is %s." % st.get("save"))
    leaks = pg("/leaks")
    body = {"bigMb": "1"}
    for f in filter(None, flags.split(",")):
        body["allAddresses" if f == "all" else f] = "true"
    pg("/heap-census", body)
    t0 = time.time()
    c = {}
    while time.time() - t0 < timeout:
        time.sleep(5)
        try:
            c = pg("/heap-census", method="GET")
        except Exception as e:
            print("  poll:", str(e)[:120], flush=True)
            continue
        if not c.get("pending") and ("reachedMb" in c or c.get("ok") is False):
            break
    c["trip"] = STATE["trip"]
    c["at"] = time.strftime("%Y-%m-%d %H:%M:%S")
    c["rssMb"] = px.rss_mb()
    json.dump(c, open(os.path.join(OUT, "census-%s.json" % label), "w"), indent=1, default=str)
    json.dump(leaks, open(os.path.join(OUT, "leaks-%s.json" % label), "w"), indent=1, default=str)
    if c.get("ok") is False:
        print("census %s failed: %s" % (label, str(c.get("reason"))[:1500]), flush=True)
        return c
    print("census %s (trip %s): mono used %s MB (heap %s), reached %s MB in %s objects, unreached %s MB; %s big arrays %s MB; %s ms; handles %s (%s)" % (
        label, STATE["trip"], c.get("monoUsedMb"), c.get("monoHeapMb"), c.get("reachedMb"), c.get("reachedObjects"), c.get("unreachedMb"),
        c.get("bigArrays"), c.get("bigArraysMb"), c.get("ms"), c.get("handleRoots"), c.get("handleError")), flush=True)
    tags = leaks.get("tags") or {}
    print("  old vessels %s, old protos %s, partSets %s, networks %s" % (
        (tags.get("scene.vessel") or {}).get("fromEarlierScenes"), (tags.get("scene.proto") or {}).get("fromEarlierScenes"),
        (tags.get("stock.partSet") or {}).get("fromEarlierScenes"), (tags.get("commnet.network") or {}).get("alive")), flush=True)
    for r in (c.get("types") or [])[:25]:
        print("  type %8.1f MB %9d  %s" % (r[2], r[1], r[0]), flush=True)
    for r in (c.get("roots") or [])[:20]:
        print("  root %8.1f MB %9d  %s (x%s)" % (r[3], r[2], r[0], r[1]), flush=True)
    for r in (c.get("big") or [])[:20]:
        print("  big  %8.1f MB %4d  %s" % (r[1], r[0], r[2][:220]), flush=True)
    h = c.get("heap")
    if h:
        if h.get("ok") is False:
            print("  heap scan failed: %s" % str(h.get("reason"))[:1500], flush=True)
            return c
        print("  heap: %s chunks %s MB in %s ms (holders %s ms); %s vtables; reached large objects aligned 4k %s 8k %s (%s)" % (
            h.get("chunks"), h.get("chunkMb"), h.get("ms"), h.get("holderMs"), h.get("vtables"), h.get("aligned4k"), h.get("aligned8k"), h.get("reachedLarge")), flush=True)
        print("  heap: large %s MB (reached %s, unreached %s MB in %s); small objects %s MB; %s blocks (%s MB) of unknown content (first words %s)" % (
            h.get("largeMb"), h.get("largeReachedMb"), h.get("largeUnreachedMb"), h.get("largeUnreachedCount"), h.get("smallFoundMb"),
            h.get("unknownBlocks"), h.get("unknownBlocksMb"), (h.get("unknownFirstWords") or [])[:5]), flush=True)
        for r in (h.get("unreachedSamples") or [])[:12]:
            print("  unreached sample %s %8.3f MB  %s  %s" % (r[0], r[2], r[1], r[3]), flush=True)
        for r in (h.get("unreachedLarge") or [])[:25]:
            print("  unreached large %4d %8.1f MB  %s" % (r[0], r[1], r[2]), flush=True)
        for r in (h.get("smallTypes") or [])[:25]:
            print("  small in heap %9d %8.1f MB  reached %9d %8.1f MB  %s" % (r[1], r[2], r[3], r[4], r[0]), flush=True)
        for r in (h.get("holders") or [])[:30]:
            print("  holder %7d words %8.1f MB  %s" % (r[0], r[1], r[2]), flush=True)
    return c


def home():
    s2.guard = px.guard
    px.use(px.SAVE)
    s2.pin_group0()
    px.settings(reset=True)
    px.at_home()
    px.trip("memscan.00.homeToX", px.BIG_X, "ReskinInsert", "scene")
    STATE["trip"] = 0
    del MEM[:]
    MEM.append({"after": 0, **px.gc()})
    log("memscan.memory", MEM)
    save_state()


def trips(n):
    px.use(px.SAVE)
    s2.pin_group0()
    for _ in range(n):
        STATE["trip"] += 1
        i = STATE["trip"]
        dest = px.BIG_Y if i % 2 else px.BIG_X
        px.trip("memscan.%02d" % i, dest, "ReskinInsert", "reload")
        MEM.append({"after": i, **px.gc()})
        log("memscan.memory", MEM)
        save_state()
        print("  trip %d: mono used %s MB, heap %s MB, rss %s MB" % (i, MEM[-1].get("monoUsed"), MEM[-1].get("monoHeap"), MEM[-1].get("rssMb")), flush=True)


def _rows(c, key, name_i, mb_i, n_i):
    return {r[name_i]: (r[mb_i], r[n_i]) for r in (c.get(key) or [])}


def diff(a, b):
    ca = json.load(open(os.path.join(OUT, "census-%s.json" % a)))
    cb = json.load(open(os.path.join(OUT, "census-%s.json" % b)))
    trips_ = (cb.get("trip") or 0) - (ca.get("trip") or 0)
    print("diff %s -> %s (%s trips): mono used %s -> %s MB (%+.1f), reached %s -> %s MB (%+.1f), unreached %s -> %s MB (%+.1f)" % (
        a, b, trips_, ca.get("monoUsedMb"), cb.get("monoUsedMb"), (cb.get("monoUsedMb") or 0) - (ca.get("monoUsedMb") or 0),
        ca.get("reachedMb"), cb.get("reachedMb"), (cb.get("reachedMb") or 0) - (ca.get("reachedMb") or 0),
        ca.get("unreachedMb"), cb.get("unreachedMb"), (cb.get("unreachedMb") or 0) - (ca.get("unreachedMb") or 0)), flush=True)
    out = {"a": a, "b": b, "trips": trips_}
    for key, name_i, mb_i, n_i in (("types", 0, 2, 1), ("roots", 0, 3, 2), ("big", 2, 1, 0)):
        ra, rb = _rows(ca, key, name_i, mb_i, n_i), _rows(cb, key, name_i, mb_i, n_i)
        rows = []
        for k in set(ra) | set(rb):
            ma, na = ra.get(k, (0, 0))
            mb, nb = rb.get(k, (0, 0))
            rows.append((mb - ma, nb - na, k, mb))
        rows.sort(key=lambda r: -abs(r[0]))
        out[key] = rows[:60]
        for r in rows[:25]:
            print("  %-5s %+9.2f MB %+8d  (now %8.1f MB)  %s" % (key, r[0], r[1], r[3], r[2][:200]), flush=True)
    json.dump(out, open(os.path.join(OUT, "diff-%s-%s.json" % (a, b)), "w"), indent=1, default=str)


if __name__ == "__main__":
    steps = [a for a in sys.argv[1:] if not a.startswith("--")]
    if not steps:
        print(__doc__)
        sys.exit(2)
    for s in steps:
        print("=== " + s, flush=True)
        if s == "setup":
            px.setup()
        elif s == "home":
            home()
        elif s.startswith("trips:"):
            trips(int(s.split(":", 1)[1]))
        elif s.startswith("census:"):
            parts = s.split(":")
            census(parts[1], parts[2] if len(parts) > 2 else "")
        elif s.startswith("diff:"):
            _, a, b = s.split(":")
            diff(a, b)
        else:
            print(__doc__)
            sys.exit(2)
