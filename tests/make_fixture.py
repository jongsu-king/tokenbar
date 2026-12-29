"""Writes tests/home (made-up Claude Code and Codex logs) and tests/expected.txt.

The expected totals are added up here, separately from both apps, so the test
fails if either app counts a repeated response twice or misses one.
"""
import json
import pathlib
import shutil
from collections import defaultdict
from datetime import datetime, timedelta, timezone

HERE = pathlib.Path(__file__).parent
HOME = HERE / "home"
NOW = datetime(2026, 12, 15, 12, 0, tzinfo=timezone.utc)
PERIODS = ["today", "week", "month", "all"]
totals = {p: defaultdict(lambda: [0, 0, 0, 0]) for p in PERIODS}


def stamp(t):
    return t.strftime("%Y-%m-%dT%H:%M:%S.") + f"{t.microsecond // 1000:03d}Z"


def count(periods, source, model, values):
    for p in periods:
        for i, v in enumerate(values):
            totals[p][(source, model)][i] += v


def claude(t, mid, model, values, **extra):
    i, o, w, r = values
    return {"type": "assistant", "timestamp": stamp(t), "requestId": "req_" + mid, **extra,
            "message": {"id": mid, "model": model, "role": "assistant", "content": [{"type": "text", "text": "Example reply"}],
                        "usage": {"input_tokens": i, "output_tokens": o, "cache_creation_input_tokens": w,
                                  "cache_read_input_tokens": r}}}


def codex(t, rid, model, values):
    i, o, w, r = values
    usage = {"input_tokens": i + w + r, "cached_input_tokens": r, "cache_write_input_tokens": w,
             "output_tokens": o, "total_tokens": i + o + w + r}
    payload = {"response_id": rid, "usage": usage}
    if model:
        payload["model"] = model
    return {"type": "token_usage_record", "timestamp": stamp(t), "payload": payload}


def codex_limits(t, primary, secondary):
    window = lambda used, minutes, resets: {"used_percent": used, "window_minutes": minutes, "resets_at": int(resets.timestamp())}
    return {"type": "event_msg", "timestamp": stamp(t), "payload": {"type": "token_count", "info": None, "rate_limits": {
        "limit_id": "codex", "primary": window(primary[0], 300, primary[1]), "secondary": window(secondary[0], 10080, secondary[1])}}}


def write(path, rows, tail=""):
    path = HOME / path
    path.parent.mkdir(parents=True, exist_ok=True)
    text = "".join(json.dumps(r, ensure_ascii=False, separators=(",", ":")) + "\n" for r in rows)
    path.write_text(text + tail, encoding="utf-8", newline="\n")


shutil.rmtree(HOME, ignore_errors=True)
today = NOW.replace(hour=9, minute=3)
main, side, n = [], [], 0
for minutes, model, values in [
    (0, "claude-opus-5-6", (1200, 21000, 310000, 5200000)),
    (25, "claude-opus-5-6", (900, 34000, 420000, 11800000)),
    (70, "claude-sonnet-5-6", (2100, 18000, 160000, 3900000)),
    (120, "claude-opus-5-6", (800, 52000, 280000, 16400000)),
    (150, "claude-haiku-5-5", (5200, 9000, 90000, 640000)),
]:
    n += 1
    row = claude(today + timedelta(minutes=minutes), f"msg_today{n}", model, values)
    partial = claude(today + timedelta(minutes=minutes), f"msg_today{n}", model, (values[0], 5, values[2], values[3]))
    main += [partial, row, row]          # one response is logged several times
    if n < 3:
        side.append(row)                 # and copied when a conversation is resumed
    count(PERIODS, "claude", model, values)
for days, periods in [(3, PERIODS[1:]), (10, PERIODS[2:]), (25, PERIODS[3:])]:
    values = (4000, 160000, 1900000, 61000000)
    side.append(claude(NOW - timedelta(days=days), f"msg_old{days}", "claude-opus-5-5", values))
    count(periods, "claude", "claude-opus-5-5", values)

limit = lambda t, kind, resets: claude(t, "synthetic-" + kind, "<synthetic>", (0, 0, 0, 0), isApiErrorMessage=True,
                                       quotaLimits={"status": "rejected", "rateLimitType": kind, "resetsAt": int(resets.timestamp())})
side.append(limit(NOW - timedelta(days=3), "five_hour", NOW - timedelta(days=3) + timedelta(hours=2)))
side.append(limit(NOW - timedelta(days=4), "seven_day", datetime(2026, 12, 12, 15, 0, tzinfo=timezone.utc)))
main.append({"type": "user", "timestamp": stamp(NOW), "message": {"role": "user", "content": "cache_read_input_tokens, token_usage_record?"}})
unfinished = json.dumps(claude(NOW, "msg_unfinished", "claude-opus-5-6", (9, 9, 9, 9)))[:-20]
write(".claude/projects/demo/main.jsonl", main, tail=unfinished)
write(".claude/projects/demo/session/subagents/side.jsonl", side)

resets5, resets7 = NOW + timedelta(hours=3, minutes=36), NOW + timedelta(days=5, hours=4)
rows = [{"type": "turn_context", "timestamp": stamp(today), "payload": {"model": "gpt-6.3-astra"}}]
for i, values in enumerate([(41000, 6200, 0, 1900000), (28000, 8100, 0, 2700000)]):
    t = today + timedelta(minutes=40 + 10 * i)
    rows += [codex(t, f"resp_{i}", "gpt-6.3-astra", values), codex_limits(t, (12 + 3 * i, resets5), (4 + i, resets7))]
    count(PERIODS, "codex", "gpt-6.3-astra", values)
write(".codex/sessions/2026/12/15/rollout-demo.jsonl", rows)
old = (90000, 11000, 0, 4100000)          # older logs name the model only in turn_context
write(".codex/archived_sessions/rollout-old.jsonl", [
    {"type": "turn_context", "timestamp": stamp(NOW - timedelta(days=25)), "payload": {"model": "gpt-6-astra"}},
    codex(NOW - timedelta(days=25), "resp_old", None, old),
    codex_limits(NOW - timedelta(days=25), (80, NOW - timedelta(days=25)), (60, NOW - timedelta(days=20)))])
count(["all"], "codex", "gpt-6-astra", old)

lines = [" ".join([p, source, model, *map(str, v)]) for p in PERIODS for (source, model), v in sorted(totals[p].items())]
at = lambda t: str(int(t.timestamp()))
lines += [
    "limit claude 5-hour " + at(NOW.replace(hour=14, minute=0)) + " - estimated",
    "limit claude weekly " + at(datetime(2026, 12, 19, 15, 0, tzinfo=timezone.utc)) + " - estimated",
    "limit codex 5-hour " + at(resets5) + " 15 reported",
    "limit codex weekly " + at(resets7) + " 5 reported",
]
(HERE / "expected.txt").write_text("\n".join(lines) + "\n", newline="\n")
(HERE / "now.txt").write_text(at(NOW) + "\n", newline="\n")
