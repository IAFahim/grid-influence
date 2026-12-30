import collections
import hashlib
import json
import pathlib
import re
import sys
import xml.etree.ElementTree as ET

def need(ok, message):
    if not ok:
        raise SystemExit(message)

def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def identity(raw, expected, repo):
    need(raw.is_file() and raw.stat().st_size > 0, f"missing actual Area receipt {raw}")
    rows = (raw.parent / (raw.name + ".identity")).read_text(encoding="utf-8").splitlines()
    d = dict(x.split("=", 1) for x in rows[1:])
    m = re.fullmatch(r"reads=6912 positive=(\d+) negative=(\d+) partial=(\d+)", rows[0])
    need(m and all(int(x) > 0 for x in m.groups()), "missing signed and partial actual Area reads")
    engine = pathlib.Path(d["engine"]).resolve(strict=True)
    test = pathlib.Path(d["test"]).resolve(strict=True)
    root = repo.resolve(strict=True)
    need(root in engine.parents and root in test.parents, "loaded test or product outside exact checkout")
    need(expected.is_file() and sha(engine) == sha(expected) == d["engine_sha256"], "actual product target mismatch")
    need((repo / "tests/Gi.Tests/bin").resolve() in test.parents and test.name.lower() == "gi.tests.dll" and sha(test) == d["test_sha256"], "actual test DLL identity mismatch")
    if "netstandard2.1" in str(expected):
        other = repo / "src/Gi/bin/Release/net10.0/Gi.dll"
        need(other.is_file() and sha(other) != sha(engine), "cannot distinguish actual netstandard product from net10")
    print(raw.name, rows[0], "actual product", d["engine_sha256"], "test", d["test_sha256"])

def graph(repo, out):
    result = {}
    for path in sorted(repo.rglob("project.assets.json")):
        data = json.loads(path.read_text(encoding="utf-8-sig"))
        entries = {k: v.get("sha512") for k, v in data.get("libraries", {}).items() if v.get("type") == "package"}
        need(all(entries.values()), f"missing restored package content hash {path}")
        result[path.relative_to(repo).as_posix()] = entries
    need(result and any(result.values()), "no actual restored package graph")
    out.write_text(json.dumps(result, sort_keys=True, indent=2) + "\n", encoding="utf-8")

def trx(folder, require_area):
    files = list(folder.rglob("*.trx"))
    need(files, f"missing actual test receipts {folder}")
    seen = collections.Counter()
    assemblies = set()
    total = 0
    for p in files:
        root = ET.parse(p).getroot()
        ns = {"t": root.tag.split("}")[0].lstrip("{")} if "}" in root.tag else None
        def find(path):
            if ns:
                path = "/".join("t:" + x if x and x not in (".", "*") else x for x in path.split("/"))
            return root.findall(path, ns or {})
        counters = find(".//Counters")
        results = find(".//UnitTestResult")
        assemblies.update(pathlib.PurePath(x.get("storage", "")).name.lower() for x in find(".//UnitTest"))
        need(len(counters) == 1 and results, f"invalid raw TRX {p}")
        c = counters[0].attrib
        need(int(c.get("total", "-1")) == int(c.get("executed", "-2")) == int(c.get("passed", "-3")) == len(results), f"TRX nonpass/summary mismatch {p}")
        need(all(int(c.get(k, "0")) == 0 for k in ("failed", "error", "timeout", "aborted", "inconclusive", "notRunnable", "notExecuted", "disconnected", "warning")), f"unqualified cases {p}")
        for r in results:
            name = r.get("testName")
            need(bool(name) and r.get("outcome") == "Passed", f"nonpassing test {p}: {name}")
            seen[name] += 1
        total += len(results)
    if folder.name == "solution-trx":
        need({"gi.tests.dll", "gi.entities.columns.tests.dll"} <= assemblies, f"missing required solution test assembly: {assemblies}")
    elif folder.name == "jobs-trx":
        need("gi.entities.dll" in assemblies, f"missing actual Jobs test assembly: {assemblies}")
    else:
        need("gi.tests.dll" in assemblies, f"missing actual Gi test assembly: {assemblies}")
    if require_area:
        need(sum(v for k, v in seen.items() if "OrdinarySignedMovingWorldAreaReceipt" in k) == 1, f"actual signed Area test absent/duplicate: {folder}")
        need(any("LockstepRandomizedStreamMatchesEverySurface" in k for k in seen), f"ReferenceWorld named control absent: {folder}")
    print(folder.parent.name, folder.name, total, "actual tests, zero fail/skip")
    return seen

def passes(path):
    s = path.read_text(encoding="utf-8", errors="strict").splitlines()
    names = collections.Counter(x[5:] for x in s if x.startswith("PASS "))
    need(not any(x.startswith("FAIL ") for x in s), f"verification failed {path}")
    for expected in ("sense-area-matches-disk-scan", "sense-area-conserves-across-grids", "sense-exclude-matches-removal", "signed-gain-exact", "warm-sense-allocates-0-bytes", "warm-process-allocates-0-bytes", "warm-query-allocates-0-bytes"):
        need(names[expected] == 1, f"actual receipt missing/duplicate {expected}: {path}")
    need("verification: all receipts green" in s and len(names) > 6, "missing full verification")
    return names

def frame(path, precision):
    records = [json.loads(x) for x in path.read_text(encoding="utf-8").splitlines() if x.strip()]
    need(len(records) == 2 and "header" in records[0], f"actual frame header/result missing {path}")
    h, r = records[0]["header"], records[1]
    need(h["receipts"] == "green" and h["precision"] == precision and h["seed"] == 7 and
         h["warmup_frames"] == 30 and h["measure_frames"] == 12 and
         h["serial_only"] is True and h["piece_threads"] == 0, "frame header mismatch")
    need(r["frame"] == "B1-area64" and r["entities"] == 1000 and r["precision"] == precision and
         r["measure_frames"] == 12 and r["warmup_frames"] == 30 and r["ok"] is True and r["reads_complete"] is True and
         r["allocated_bytes_total"] == 0 and r["state_receipt"]["verified"] is True and r["state_receipt"]["native_heap_calls"] == 0 and
         r["checksum"] != "0"*16 and r["final_state"] != "0"*16, f"actual frame state/allocation contract failed {path}")
    return {k: r[k] for k in ("frame", "variant", "precision", "entities", "grid_cells", "checksum", "final_state", "state_receipt", "allocated_bytes_total", "reads_complete", "ok")}, {k: h[k] for k in ("cpu_model", "runtime", "architecture", "hw_intrinsics", "avx2", "serial_only", "piece_threads")}

def compare(out):
    a, b = out / "stock", out / "candidate"
    for stage in ("net10", "jobs", "hosted", "ns"):
        name = f"package-graph-{stage}.json"
        need(json.loads((a/name).read_text()) == json.loads((b/name).read_text()), f"restored package identities differ: {stage}")
    for mode in ("net10", "hosted", "ns"):
        ar, br = a/(mode+".bin"), b/(mode+".bin")
        need(ar.read_bytes() == br.read_bytes(), f"actual signed Area/derived/exclusion/moving state differs: {mode}")
        ai = (a/(mode+".bin.identity")).read_text().splitlines()
        bi = (b/(mode+".bin.identity")).read_text().splitlines()
        am, bm = (dict(x.split("=",1) for x in l[1:]) for l in (ai,bi))
        need(ai[0] == bi[0] and am["runtime"] == bm["runtime"], f"actual receipt/runtime differs: {mode}")
        # Both loaded test DLL hashes are independently verified against their exact build.
        # Separate absolute build paths may differ in deterministic PDB metadata.
        print(mode, ai[0], "actual exact receipt sha256", sha(ar))
    for stage in ("solution-trx", "hosted-trx", "ns-trx", "jobs-trx"):
        need(trx(a/stage, stage != "jobs-trx") == trx(b/stage, stage != "jobs-trx"), f"test multiset differs: {stage}")
    for mode in ("intrinsic", "scalar", "ns"):
        need(passes(a/f"verify-{mode}.log") == passes(b/f"verify-{mode}.log"), f"verification names differ: {mode}")
    for precision in ("exact", "cell"):
        ar, ah = frame(a/f"frame-{precision}.jsonl", precision)
        br, bh = frame(b/f"frame-{precision}.jsonl", precision)
        need(ar == br and ah == bh, f"actual ordered frame receipt/state differs: {precision}")
        print("B1-area64", precision, ar["checksum"], ar["final_state"], "native=0 managed=0")
    print("PASS actual hosted correctness/identity receipts; no physical performance or native Unity claim.")

mode, *args = sys.argv[1:]
if mode == "identity":
    identity(*(pathlib.Path(x) for x in args))
elif mode == "graph":
    graph(*(pathlib.Path(x) for x in args))
elif mode == "compare":
    compare(pathlib.Path(args[0]))
else:
    raise SystemExit("invalid validation phase")
