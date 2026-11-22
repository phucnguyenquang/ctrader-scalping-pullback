#!/usr/bin/env python3
"""Plan, ingest, deduplicate, validate, and finalize FTMO cTrader MCP trendbar chunks."""
import argparse
import csv
import datetime as dt
import json
import pathlib
import sys
from typing import Dict, List, Tuple


SYMBOL_SPEC = {
    "symbolName": "XAUUSD",
    "description": "Gold vs US Dollar, Spot CFD",
    "brokerTitle": "FTMO Platform",
    "digits": 2,
    "pipSize": 1.0,
    "lotSize": 100.0,
    "minVolume": 1.0,
    "maxVolume": 10000000.0,
    "volumeStep": 1.0,
    "defaultFixedSpread": 0.43,
    "defaultCommissionUsdPerMillionPerSide": 30.0,
    "leverage": 30.0,
}


def parse_utc(text: str) -> dt.datetime:
    value = text.strip()
    if value.endswith("Z"):
        value = value[:-1] + "+00:00"
    parsed = dt.datetime.fromisoformat(value)
    if parsed.tzinfo is None:
        parsed = parsed.replace(tzinfo=dt.timezone.utc)
    return parsed.astimezone(dt.timezone.utc)


def format_utc(ts: dt.datetime) -> str:
    return ts.astimezone(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def generate_plan(
    htf_start: str = "2025-10-20T00:00:00Z",
    htf_end: str = "2026-11-21T00:00:00Z",
    m1_start_date: str = "2025-11-21",
    m1_end_date: str = "2026-11-20",
) -> Dict:
    start_dt = parse_utc(htf_start)
    end_dt = parse_utc(htf_end)

    chunks = []

    # H1: 40-day windows (max ~660 bars < 1000)
    cur = start_dt
    idx = 0
    while cur < end_dt:
        nxt = min(end_dt, cur + dt.timedelta(days=40))
        chunks.append({
            "id": f"h1_{idx:03d}",
            "timeframe": "h1",
            "from": format_utc(cur),
            "to": format_utc(nxt),
            "limit": 1000,
        })
        cur = nxt
        idx += 1

    # M15: 9-day windows (max ~7 weekdays * 92 = ~644 bars < 1000)
    cur = start_dt
    idx = 0
    while cur < end_dt:
        nxt = min(end_dt, cur + dt.timedelta(days=9))
        chunks.append({
            "id": f"m15_{idx:03d}",
            "timeframe": "m15",
            "from": format_utc(cur),
            "to": format_utc(nxt),
            "limit": 1000,
        })
        cur = nxt
        idx += 1

    # M5: half-week windows aligned to Mon 00:00 -> Thu 00:00 (3 trading days, <=830 bars)
    # and Thu 00:00 -> Mon 00:00 (2 trading days Thu+Fri, <=560 bars).
    cur = start_dt
    idx = 0
    while cur < end_dt:
        wd = cur.weekday()  # Mon=0 .. Sun=6
        if wd < 3:
            # Step to next Thursday 00:00 UTC
            days_to_thu = 3 - wd
            nxt = cur.replace(hour=0, minute=0, second=0, microsecond=0) + dt.timedelta(days=days_to_thu)
        else:
            # Step to next Monday 00:00 UTC
            days_to_mon = 7 - wd
            nxt = cur.replace(hour=0, minute=0, second=0, microsecond=0) + dt.timedelta(days=days_to_mon)
        if nxt <= cur:
            nxt = cur + dt.timedelta(days=3)
        nxt = min(end_dt, nxt)
        # Skip pure Sat->Mon morning intervals (wd == 5 -> Mon 00:00 covers only Sun open ~2h, still fetch to be 100% safe!)
        chunks.append({
            "id": f"m5_{idx:03d}",
            "timeframe": "m5",
            "from": format_utc(cur),
            "to": format_utc(nxt),
            "limit": 1000,
        })
        cur = nxt
        idx += 1

    # M1: every weekday from m1_start_date to m1_end_date, 01:50Z to 15:00Z (~790 bars/day < 1000)
    d = dt.date.fromisoformat(m1_start_date)
    d_end = dt.date.fromisoformat(m1_end_date)
    idx = 0
    while d <= d_end:
        if d.weekday() < 5:  # Mon..Fri
            from_ts = dt.datetime(d.year, d.month, d.day, 1, 50, 0, tzinfo=dt.timezone.utc)
            to_ts = dt.datetime(d.year, d.month, d.day, 15, 0, 0, tzinfo=dt.timezone.utc)
            chunks.append({
                "id": f"m1_{idx:03d}_{d.isoformat()}",
                "timeframe": "m1",
                "from": format_utc(from_ts),
                "to": format_utc(to_ts),
                "limit": 1000,
            })
            idx += 1
        d += dt.timedelta(days=1)

    return {
        "symbol": "XAUUSD",
        "htf_start": htf_start,
        "htf_end": htf_end,
        "m1_start_date": m1_start_date,
        "m1_end_date": m1_end_date,
        "chunks": chunks,
    }


def load_json(path: pathlib.Path, default=None):
    if not path.exists():
        return default
    return json.loads(path.read_text(encoding="utf-8"))


def save_json(path: pathlib.Path, data) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")


def extract_bars_payload(raw_text: str) -> Tuple[List[dict], bool]:
    text = raw_text.strip()
    if not text:
        return [], False
    payload = json.loads(text)
    if isinstance(payload, dict) and "bars" in payload:
        return list(payload.get("bars") or []), bool(payload.get("truncated", False))
    raise ValueError("Unrecognized trendbars payload JSON structure")


def rebuild_csv(raw_jsonl: pathlib.Path, csv_path: pathlib.Path) -> Tuple[int, str, str]:
    bars_by_ts: Dict[dt.datetime, Tuple[str, float, float, float, float, float]] = {}
    if raw_jsonl.exists():
        for line in raw_jsonl.read_text(encoding="utf-8").splitlines():
            if not line.strip():
                continue
            b = json.loads(line)
            ts = parse_utc(b["timestamp"])
            bars_by_ts[ts] = (
                format_utc(ts),
                float(b["open"]),
                float(b["high"]),
                float(b["low"]),
                float(b["close"]),
                float(b.get("volume", 0)),
            )

    sorted_items = sorted(bars_by_ts.items(), key=lambda kv: kv[0])
    csv_path.parent.mkdir(parents=True, exist_ok=True)
    with csv_path.open("w", newline="", encoding="utf-8") as f:
        writer = csv.writer(f)
        writer.writerow(["timestamp_utc", "open", "high", "low", "close", "volume"])
        for _, row in sorted_items:
            writer.writerow([row[0], f"{row[1]:.5g}" if False else repr(row[1]), repr(row[2]), repr(row[3]), repr(row[4]), int(row[5]) if float(row[5]).is_integer() else row[5]])

    if not sorted_items:
        return 0, "", ""
    return len(sorted_items), sorted_items[0][1][0], sorted_items[-1][1][0]


def cmd_plan(args) -> int:
    data_dir = pathlib.Path(args.data_dir)
    plan = generate_plan()
    plan_path = data_dir / "fetch_plan.json"
    save_json(plan_path, plan)

    state_path = data_dir / "fetch_state.json"
    if not state_path.exists():
        save_json(state_path, {"completed": {}, "truncated_splits": []})

    counts = {}
    for ch in plan["chunks"]:
        counts[ch["timeframe"]] = counts.get(ch["timeframe"], 0) + 1
    print(json.dumps({"plan_path": str(plan_path), "total_chunks": len(plan["chunks"]), "by_timeframe": counts}, indent=2))
    return 0


def ingest_one(data_dir: pathlib.Path, chunk_id: str, tf: str, payload_text: str, allow_truncated: bool = False) -> int:
    bars, truncated = extract_bars_payload(payload_text)
    if truncated and len(bars) >= 1000 and not allow_truncated:
        raise RuntimeError(
            f"Chunk {chunk_id} ({tf}) returned {len(bars)} bars with truncated=True! "
            "Must split time range into smaller chunks so earlier bars are not dropped."
        )

    raw_dir = data_dir / "raw"
    raw_dir.mkdir(parents=True, exist_ok=True)
    raw_jsonl = raw_dir / f"{tf}.jsonl"
    with raw_jsonl.open("a", encoding="utf-8") as f:
        for b in bars:
            f.write(json.dumps(b) + "\n")

    state_path = data_dir / "fetch_state.json"
    state = load_json(state_path, {"completed": {}, "truncated_splits": []})
    state["completed"][chunk_id] = {
        "timeframe": tf,
        "bars": len(bars),
        "truncated": truncated,
        "first": bars[0]["timestamp"] if bars else None,
        "last": bars[-1]["timestamp"] if bars else None,
    }
    save_json(state_path, state)
    return len(bars)


def cmd_ingest(args) -> int:
    data_dir = pathlib.Path(args.data_dir)
    tfs_touched = set()

    if args.batch:
        spec = json.loads(pathlib.Path(args.batch).read_text(encoding="utf-8"))
        for item in spec:
            chunk_id = item["chunk_id"]
            tf = item["timeframe"]
            if item.get("empty"):
                payload_text = '{"bars": [], "truncated": false}'
            elif "file" in item and item["file"]:
                payload_text = pathlib.Path(item["file"]).read_text(encoding="utf-8")
            elif "json" in item:
                payload_text = item["json"] if isinstance(item["json"], str) else json.dumps(item["json"])
            else:
                raise ValueError(f"Batch item {chunk_id} missing file/json/empty")
            count = ingest_one(data_dir, chunk_id, tf, payload_text, allow_truncated=args.allow_truncated)
            tfs_touched.add(tf)
            print(f"ingested {chunk_id} ({tf}): {count} bars")
    else:
        if not args.chunk_id or not args.tf:
            raise ValueError("--chunk-id and --tf are required when --batch is not provided")
        if args.empty:
            payload_text = '{"bars": [], "truncated": false}'
        elif args.file:
            payload_text = pathlib.Path(args.file).read_text(encoding="utf-8")
        else:
            payload_text = sys.stdin.read()
        count = ingest_one(data_dir, args.chunk_id, args.tf, payload_text, allow_truncated=args.allow_truncated)
        tfs_touched.add(args.tf)
        print(f"ingested {args.chunk_id} ({args.tf}): {count} bars")

    if not args.skip_rebuild:
        for tf in sorted(tfs_touched):
            total, first, last = rebuild_csv(data_dir / "raw" / f"{tf}.jsonl", data_dir / f"ftmo_xauusd_{tf}.csv")
            print(f"rebuilt {tf}: {total} unique bars [{first} .. {last}]")
    return 0


def cmd_rebuild(args) -> int:
    data_dir = pathlib.Path(args.data_dir)
    tfs = [args.tf] if args.tf else ["h1", "m15", "m5", "m1"]
    for tf in tfs:
        raw_jsonl = data_dir / "raw" / f"{tf}.jsonl"
        if not raw_jsonl.exists():
            continue
        total, first, last = rebuild_csv(raw_jsonl, data_dir / f"ftmo_xauusd_{tf}.csv")
        print(f"rebuilt {tf}: {total} unique bars [{first} .. {last}]")
    return 0


def cmd_status(args) -> int:
    data_dir = pathlib.Path(args.data_dir)
    plan = load_json(data_dir / "fetch_plan.json")
    state = load_json(data_dir / "fetch_state.json", {"completed": {}})
    if not plan:
        print("No fetch_plan.json found. Run 'plan' first.", file=sys.stderr)
        return 1

    completed = state.get("completed", {})
    by_tf: Dict[str, Dict[str, int]] = {}
    pending = []
    for ch in plan["chunks"]:
        tf = ch["timeframe"]
        entry = by_tf.setdefault(tf, {"total": 0, "done": 0, "remaining": 0, "bars": 0})
        entry["total"] += 1
        if ch["id"] in completed:
            entry["done"] += 1
            entry["bars"] += int(completed[ch["id"]].get("bars", 0))
        else:
            entry["remaining"] += 1
            if not args.tf or args.tf == tf:
                pending.append(ch)

    result = {
        "by_timeframe": by_tf,
        "next_batch": pending[: args.next],
    }
    print(json.dumps(result, indent=2))
    return 0


def check_csv_continuity(csv_path: pathlib.Path, tf: str) -> Dict:
    if not csv_path.exists():
        return {"exists": False, "bars": 0}
    timestamps: List[dt.datetime] = []
    with csv_path.open("r", encoding="utf-8") as f:
        reader = csv.DictReader(f)
        for row in reader:
            timestamps.append(parse_utc(row["timestamp_utc"]))
    if not timestamps:
        return {"exists": True, "bars": 0}

    for i in range(1, len(timestamps)):
        if timestamps[i] <= timestamps[i - 1]:
            raise ValueError(f"{csv_path} is not strictly ascending at index {i}: {timestamps[i-1]} -> {timestamps[i]}")

    expected_step = {"h1": 3600, "m15": 900, "m5": 300, "m1": 60}[tf]
    large_gaps = []
    for i in range(1, len(timestamps)):
        gap_s = (timestamps[i] - timestamps[i - 1]).total_seconds()
        # Flag gaps > 4h inside Mon..Fri (unless spanning daily rollover 20:55-23:05 UTC or Fri->Sun weekend)
        if tf != "m1" and gap_s > max(expected_step * 4, 14400):
            # Ignore normal weekend Fri >=20Z -> Sun >=21Z
            prev, curr = timestamps[i - 1], timestamps[i]
            is_weekend = prev.weekday() == 4 and curr.weekday() in (6, 0) and gap_s <= 54 * 3600
            if not is_weekend:
                large_gaps.append({
                    "from": format_utc(prev),
                    "to": format_utc(curr),
                    "hours": round(gap_s / 3600.0, 2),
                })

    return {
        "exists": True,
        "file": str(csv_path),
        "bars": len(timestamps),
        "start_utc": format_utc(timestamps[0]),
        "end_utc": format_utc(timestamps[-1]),
        "unexpected_gaps": large_gaps,
    }


def cmd_finalize(args) -> int:
    data_dir = pathlib.Path(args.data_dir)
    cmd_rebuild(argparse.Namespace(data_dir=args.data_dir, tf=None))
    tf_stats = {}
    for tf in ["h1", "m15", "m5", "m1"]:
        tf_stats[tf] = check_csv_continuity(data_dir / f"ftmo_xauusd_{tf}.csv", tf)

    manifest = {
        "generated_utc": format_utc(dt.datetime.now(dt.timezone.utc)),
        "symbol_spec": SYMBOL_SPEC,
        "timeframes": tf_stats,
    }
    save_json(data_dir / "manifest.json", manifest)
    print(json.dumps(manifest, indent=2))
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data-dir", default="data")
    sub = parser.add_subparsers(dest="cmd", required=True)

    p_plan = sub.add_parser("plan")
    p_plan.set_defaults(func=cmd_plan)

    p_ingest = sub.add_parser("ingest")
    p_ingest.add_argument("--chunk-id")
    p_ingest.add_argument("--tf", choices=["h1", "m15", "m5", "m1"])
    p_ingest.add_argument("--file")
    p_ingest.add_argument("--empty", action="store_true")
    p_ingest.add_argument("--batch")
    p_ingest.add_argument("--allow-truncated", action="store_true")
    p_ingest.add_argument("--skip-rebuild", action="store_true")
    p_ingest.set_defaults(func=cmd_ingest)

    p_rebuild = sub.add_parser("rebuild")
    p_rebuild.add_argument("--tf", choices=["h1", "m15", "m5", "m1"])
    p_rebuild.set_defaults(func=cmd_rebuild)

    p_status = sub.add_parser("status")
    p_status.add_argument("--tf", choices=["h1", "m15", "m5", "m1"])
    p_status.add_argument("--next", type=int, default=15)
    p_status.set_defaults(func=cmd_status)

    p_fin = sub.add_parser("finalize")
    p_fin.set_defaults(func=cmd_finalize)

    args = parser.parse_args()
    return args.func(args)


if __name__ == "__main__":
    raise SystemExit(main())
