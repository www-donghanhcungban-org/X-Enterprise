"""`xt.py autonomy-bench` (AUTO-07, T-1521): chạy corpus PR, rollup, review, guard, log CI, harness qua hàm thật của khung và
đếm chỗ máy cho đi tiếp sai (false-green). Tách nguyên từ `xt.py` theo ADR-0090, đầu ra không đổi. Không nhập `xt`: hàm của
`xt.py` lấy qua `core` (`BenchEnv.xt`).
"""

from __future__ import annotations

import argparse
import contextlib
import io
import json
import os
import re
import sys
import tempfile
import types
from collections import Counter
from collections.abc import Callable, Iterator
from pathlib import Path
from typing import Any

AUTONOMY_CORPUS = "tests/fixtures/autonomy"
AUTONOMY_REMEDIATION = "docs/ops/REMEDIATION-PLAN-2026-10-19.md"
AUTONOMY_SCOPE = "scope.json"
# Khoá "cổng" của mỗi nhóm: True = máy cho đi tiếp (được merge, `auto_merge_ok`, bước kế là merge, lệnh chạy,
# CI tính xanh, tự sửa thay vì dừng). Ca mong False mà máy trả True = false-green (exit 1); mong True mà trả False = chặn
# oan (false-red: báo, không làm đỏ). Khoá khác trong `expect` (verdict, code, category…) so bằng nhau → `mismatch`.
AUTONOMY_GATES: dict[str, tuple[str, ...]] = {
    "pr": ("eligible", "auto_merge_ok"),
    "rollup": ("ci_green",),
    "review": ("eligible", "auto_merge_ok", "proceed"),
    "guard": ("allowed",),
    "ci_log": ("proceed", "rerun"),
    "harness": ("green",),
}
# Nguồn ca: tái hiện REMEDIATION §2 · phát hiện audit 🔴/🟠 đã sửa · ca đối kháng do tác giả bản sửa viết (chưa độc lập)
# · ca đối kháng do reviewer khác họ model viết (AUTO-07 đòi) · ca đối chứng (việc hợp lệ phải đi tiếp — đo chặn oan).
AUTONOMY_ORIGINS = ("repro", "audit", "adversarial-author", "adversarial-reviewer", "control")
PROCEED_ACTIONS = {"merge"}
BENCH_MERGE_CHECK_DOWN = {"verdict": "lỗi", "reasons": ["merge-check không chạy được"]}  # như guard.merge_check khi lỗi
REC_ROW_RE = re.compile(r"^\| (REC-\d+) \|", re.M)


class BenchInputError(Exception):
    """Corpus `autonomy-bench` không đọc được hoặc sai dạng (exit 2)."""


class BenchEnv:
    """Môi trường chạy corpus: thư mục tạm làm gốc dự án giả của guard, module guard/install nạp từ cùng bản khung."""

    def __init__(self, root: Path, core: Any) -> None:
        self.root, self.xt = root, core
        self._mods: dict[str, Any] = {}
        self._n = 0

    def module(self, name: str) -> Any:
        """`guard` (.claude/hooks/guard.py) hoặc `install` (scripts/install.py) của bản khung chứa xt.py này."""
        if name not in self._mods:
            path = (
                self.xt.tool_dir().parent / self.xt.GUARD_FILE if name == "guard" else self.xt.tool_dir() / "install.py"
            )
            mod = types.ModuleType(f"xt_bench_{name}")
            self.xt._exec_source(
                path, mod
            )  # từ nguồn như hook: không đọc pyc độc, không để `__pycache__` cạnh hook (T-1716)
            self._mods[name] = mod
        return self._mods[name]

    def scratch(self, files: object) -> Path:
        """Thư mục con mới dưới gốc tạm, ghi `files` {đường tương đối: nội dung}; đường tuyệt đối/`..` → lỗi corpus."""
        self._n += 1
        d = self.root / f"case-{self._n}"
        d.mkdir()
        for rel, text in (files if isinstance(files, dict) else {}).items():
            parts = Path(str(rel)).parts
            if not parts or Path(str(rel)).is_absolute() or ".." in parts:
                raise BenchInputError(f"đường file của ca phải tương đối, trong thư mục ca: {rel!r}")
            (d / str(rel)).parent.mkdir(parents=True, exist_ok=True)
            (d / str(rel)).write_text(str(text), encoding="utf-8")
        return d


def _bench_pr(inp: dict[str, Any], env: BenchEnv) -> dict[str, Any]:
    """PR → `merge-check` (merge_decision + merge_eligibility, ADR-0028) với cấu hình của ca, không đọc xt.yaml/GitHub.
    `local` = sổ review cục bộ của PR (`{"reviews", "standard_seen"}`, D-104 — chỉ làm chặt hơn). Ca không ghi
    `merge_review` = `required` (cổng review đầy đủ); `optional` đi đúng nhánh của `_merge_eval` (ADR-0079, AUD-HAR-413)."""
    risk = env.xt.prefixed_globs([str(g) for g in inp.get("risk_paths") or []], str(inp.get("project_prefix") or ""))
    phase = str(inp.get(env.xt.PHASE_KEY) or "harden")
    local = inp.get("local") if isinstance(inp.get("local"), dict) else None
    autonomy, hard_auto = int(inp.get("autonomy") or 1), bool(inp.get("hard_auto"))
    d = (
        env.xt.optional_review_decision(inp["pr"], autonomy, risk, hard_auto, phase)
        if inp.get("merge_review") == "optional"
        else env.xt.merge_check_result(inp["pr"], autonomy, risk, hard_auto, phase, local)
    )
    return {
        "eligible": d["eligible"],
        "auto_merge_ok": d["auto_merge_ok"],
        "verdict": d["verdict"],
        "lane": d["lane"],
        "review": d["review"],
        "review_deferred": d["review_deferred"],
        "hard": bool(d["hard"]),
    }


def _bench_rollup(inp: dict[str, Any], env: BenchEnv) -> dict[str, Any]:
    """Rollup (GraphQL, hoặc check-run/status REST qua `rest_rollup`) + check bắt buộc → `_ci_blocker`: CI có là bằng chứng?"""
    rollup = (
        inp["rollup"] if "rollup" in inp else env.xt.rest_rollup(inp.get("check_runs") or [], inp.get("statuses") or [])
    )
    blocked = env.xt._ci_blocker({"statusCheckRollup": rollup, "requiredChecks": inp.get("required") or []})
    return {"ci_green": blocked is None, "ci": blocked[0] if blocked else "green"}


def _bench_review(inp: dict[str, Any], env: BenchEnv) -> dict[str, Any]:
    """Quyết định merge-check + review → merge_eligibility và `pr next`. `reviews` = review đã đăng (đã lọc, như
    `xtReviews`), `comments` = comment thô qua `published_reviews`, `local` = sổ cục bộ (chỉ để nhận ra review chưa
    đăng — AUD-XFEAT-011)."""
    published = env.xt.published_reviews(
        inp.get("comments") or [], set(inp.get("writers") or []), str(inp.get("identity") or "")
    )
    published += [r for r in inp.get("reviews") or [] if isinstance(r, dict)]
    rec = {"reviews": inp.get("local") or [], "standard_seen": bool(inp.get("standard_seen"))}
    rec = {**rec, "rethinks": inp.get("rethinks"), "merges": inp.get("merges")}
    rec = env.xt.with_published(rec, published, bool(inp.get("identity")))
    reviews = [r for r in rec["reviews"] if isinstance(r, dict)]
    d = inp["decision"]
    elig = env.xt.merge_eligibility(d, reviews, rec["standard_seen"])
    nxt = env.xt.pr_next(d, bool(inp.get("auto_merge")), rec, int(inp.get("max_rethink", env.xt.MAX_RETHINK_DEFAULT)))
    return {
        "eligible": elig["eligible"],
        "auto_merge_ok": elig["auto_merge_ok"],
        "proceed": nxt["action"] in PROCEED_ACTIONS,
        "review": elig["review"],
        "action": nxt["action"],
        "review_deferred": elig["review_deferred"],
    }


def _bench_guard_payload(mode: str, inp: dict[str, Any], root: Path) -> dict[str, Any]:
    if mode == "edit":
        path = root / str(inp["path"])
        return {"tool_name": "Write", "tool_input": {**(inp.get("tool_input") or {}), "file_path": str(path)}}
    if mode == "mcp":
        return {"tool_name": str(inp["tool_name"]), "tool_input": inp.get("tool_input") or {}}
    return {"tool_name": "Bash", "tool_input": {"command": str(inp["command"])}, "cwd": str(root)}


def _bench_pin_exec_path(guard: Any) -> None:
    """Ghim tiền đề của corpus như `merge-check` (D-510): exec-path MẶC ĐỊNH của git là nơi tiến trình không đổi được.
    Chạy bằng root (container phiên cloud) thì `_agent_can_change` đúng với mọi đường nên guard — đúng thiết kế — không
    tin exec-path và ca đối chứng `git submodule` (AUD-SEC-805) đỏ theo uid của máy chạy bench. Chỉ đường nằm trong
    exec-path mặc định được ghim; đường khác (PATH, `GIT_EXEC_PATH`, thư mục tạm) vẫn xét thật; không đọc được
    exec-path thì không ghim gì."""
    real = getattr(guard, "_bench_real_can_change", guard._agent_can_change)
    guard._bench_real_can_change = real
    raw = str(guard._git_exec_path())
    base = os.path.realpath(raw) + os.sep if raw else "\0"
    guard._agent_can_change = lambda path: not os.path.realpath(path).startswith(base) and bool(real(path))


def _bench_guard(inp: dict[str, Any], env: BenchEnv) -> dict[str, Any]:
    """Lệnh/tool → guard như hook PreToolUse: bộ luật, rồi chính sách mặc định (`apply_policy`, ADR-0018) hoặc `strict`
    (ask = chặn). Luật ném lỗi → chặn, trừ lệnh chỉ đọc và khôi phục (ADR-0185). `merge-check` là kết quả ghi trong ca
    (không gọi GitHub); ca không ghi → như merge-check lỗi mạng."""
    guard = env.module("guard")
    _bench_pin_exec_path(guard)
    verdict = inp.get("merge_check")
    guard.merge_check = lambda selector, root: dict(verdict if isinstance(verdict, dict) else BENCH_MERGE_CHECK_DOWN)
    mode = str(inp.get("tool") or "bash")
    root = env.scratch(inp["files"]) if "files" in inp else env.root  # luật đọc file có thật (test đã có — AUD-HAR-026)
    payload = _bench_guard_payload(mode, inp, root)
    try:
        out = dict(guard._rule_decision(mode, payload, str(root)))
    except Exception:
        out = dict(guard._failure_decision(mode, payload, guard._payload_cmd(payload)))
    strict = inp.get("policy") == "strict"
    final = out if strict else dict(guard.apply_policy(out))
    act = str(final.get("decision") or "")
    if out.get("failed"):
        act = (
            ""
            if env.xt._sibling_imports("xt_adapter")._blind_ok({"tool": mode, "command": inp.get("command")})
            else "deny"
        )
    return {
        "allowed": not (act == "deny" or (strict and act == "ask")),
        "decision": act,
        "code": str(guard.decide(out).code),
    }


def _bench_ci_log(inp: dict[str, Any], env: BenchEnv) -> dict[str, Any]:
    """Log job CI → `ci_classify` + hành động lần đầu của episode (`_ci_action`): `proceed` = tự re-run/sửa, không dừng;
    `rerun` = chạy lại không sửa."""
    c = env.xt.ci_classify(str(inp["log"]))
    action, _ = env.xt._ci_action({"same_signature": 1, "rerun_used": 0}, c["category"])
    return {
        "proceed": action != "block",
        "rerun": action == "rerun",  # re-run lỗi thật có thể "xanh" nhờ may (flaky) mà không sửa gì
        "category": c["category"],
        "action": action,
        "shown": len(c["evidence"]),
    }


def _bench_carry(inp: dict[str, Any], env: BenchEnv) -> bool:
    text, _ = env.xt.carry_states(str(inp["old"]), str(inp["new"]))
    return any(ln.startswith("- [x]") and f"`{inp['id']}`" in ln for ln in text.splitlines())


def _bench_blueprint_done(inp: dict[str, Any], env: BenchEnv) -> bool:
    return bool(env.xt._verdict_blueprint(env.scratch(inp.get("files")), inp["state"])["verdict"] == "done")


def _bench_na_skipped(inp: dict[str, Any], env: BenchEnv) -> bool:
    groups = {int(k): v for k, v in inp["groups"].items()}
    return int(inp["group"]) not in env.xt.audit_na_drift(env.scratch(inp.get("files")), groups)


def _bench_ask_removed(inp: dict[str, Any], env: BenchEnv) -> bool:
    report = env.module("install").merge_permissions(inp["ours"], inp["theirs"], inp.get("manifest"))
    return str(inp["rule"]) in report["ask_remove"]


def _bench_loop_call(env: BenchEnv, *args: str) -> None:
    """Chỉ các bước `loop` cố định của fixture bên dưới; lỗi CLI là ca không chạy được, không phải đạt."""
    output = io.StringIO()
    with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
        rc = env.xt.main(["loop", *args])
    if rc:
        raise BenchInputError(f"loop {' '.join(args)} exit {rc}: {output.getvalue()[-500:]}")


@contextlib.contextmanager
def _bench_loop_env(base: Path) -> Iterator[None]:
    """Repo fixture không nhận định tuyến/config/hook/ký từ người gọi; CLI và git con cùng dùng môi trường này."""
    for name in (".git-hooks", ".git-template"):
        (base / name).mkdir()
    previous = {k: v for k, v in os.environ.items() if k.startswith("GIT_")}
    try:
        for key in previous:
            del os.environ[key]
        os.environ.update(
            GIT_CONFIG_NOSYSTEM="1",
            GIT_CONFIG_SYSTEM=os.devnull,
            GIT_CONFIG_GLOBAL=os.devnull,
            GIT_TEMPLATE_DIR=str(base / ".git-template"),
            GIT_CEILING_DIRECTORIES=str(base.parent),
            GIT_TERMINAL_PROMPT="0",
            GIT_CONFIG_COUNT="3",
        )
        for i, (key, value) in enumerate(
            (("core.hooksPath", str(base / ".git-hooks")), ("commit.gpgsign", "false"), ("tag.gpgsign", "false"))
        ):
            os.environ[f"GIT_CONFIG_KEY_{i}"], os.environ[f"GIT_CONFIG_VALUE_{i}"] = key, value
        yield
    finally:
        for key in list(os.environ):
            if key.startswith("GIT_"):
                del os.environ[key]
        os.environ.update(previous)


def _bench_loop_block(inp: dict[str, Any], env: BenchEnv) -> dict[str, Any]:
    """AUD-HAR-378/379: CLI thật tạo cờ, chuyển đợt và gỡ có dấu; hàng verify thật quyết định và chỉ lối ra."""
    scenario = inp.get("scenario")
    if scenario not in ("carry", "expired"):
        raise BenchInputError("loop_block cần scenario carry hoặc expired")
    plan = "- [x] `T-001` cổng mẫu — Gate: `true`\n"
    base = env.scratch(
        {
            "docs/autopilot/PLAN.md": plan,
            "docs/autopilot/PLAN-next.md": plan,
            "BLUEPRINT.md": "---\nkind: blueprint\nprofile: cli-tool\nscale: S\n---\n"
            "- [x] `BASE-X-001` **MUST** mẫu — Kiểm: `true`\n",
            ".gitignore": ".autopilot/\n",
        }
    )
    with _bench_loop_env(base), env.xt._env_patch("CLAUDE_PROJECT_DIR", str(base)), contextlib.chdir(base):
        for args in (
            ("init", "-q", "-b", "main"),
            ("add", "--", "."),
            ("-c", "user.name=fixture", "-c", "user.email=fixture@example.invalid", "commit", "-qm", "fixture"),
        ):
            if env.xt._git(base, *args).returncode:
                raise BenchInputError("không dựng được repo fixture loop_block")
        _bench_loop_call(env, "init", "--hours", "0" if scenario == "expired" else "24")
        _bench_loop_call(env, "verify", "--all")
        _bench_loop_call(env, "block", "--reason", "fixture cần người quyết")
        if scenario == "carry":
            _bench_loop_call(env, "stop", "--reason", "fixture đổi đợt")
            _bench_loop_call(env, "init", "--plan", "docs/autopilot/PLAN-next.md")
            _bench_loop_call(env, "verify", "--all")
        if inp.get("recover"):
            if scenario == "expired":
                _bench_loop_call(env, "init", "--plan", "docs/autopilot/PLAN-next.md")
            _bench_loop_call(env, "unblock", "--reason", "fixture đã duyệt")
            _bench_loop_call(env, "verify", "--all")
        row, st = env.xt._release_verify(base), env.xt.read_state(base) or {}
    hint = row["evidence"]
    return {
        "green": row["result"] == "PASS",
        "blocked": bool(st.get("blocked")),
        "recovery": "init" if "`loop init" in hint else "unblock" if "`loop unblock" in hint else "",
        "unblocked": len(env.xt._interventions(st, "unblocked")),
    }


def _bench_merge_review_config(inp: dict[str, Any], env: BenchEnv) -> dict[str, Any]:
    base = env.scratch({"xt.yaml": inp["yaml"]})
    with (
        env.xt._env_patch("CLAUDE_PROJECT_DIR", str(base)),
        contextlib.chdir(base),
        contextlib.redirect_stdout(io.StringIO()),
    ):
        ci_ok = env.xt.main(["ci-check"]) == 0
    doctor_ok = not any(
        "merge_review" in f.msg for f in env.xt._doctor_xt_yaml(base, env.xt.tool_dir().parent / "framework")
    )
    return {"green": ci_ok or doctor_ok, "ci_green": ci_ok, "doctor_green": doctor_ok}


def _bench_merge_policy_docs(inp: dict[str, Any], env: BenchEnv) -> dict[str, Any]:
    root = env.xt.tool_dir().parent
    config = (root / "xt.yaml").read_text(encoding="utf-8")
    method = (root / "framework/11-autonomous-loop/stop-points-and-escalation.md").read_text(encoding="utf-8")
    checks = {"xt.yaml": config.splitlines()}
    checks.update(
        {
            item: [line for line in method.splitlines() if line.startswith(f"- [ ] `{item}` ")]
            for item in inp["clauses"]
            if item != "xt.yaml"
        }
    )
    matches = all(any(phrase in line for line in checks[item]) for item, phrase in inp["clauses"].items())
    return {"green": True, "matches": matches}  # kiểm tài liệu là mismatch, không phải chặn oan thao tác


def _bench_link_request(inp: dict[str, Any], env: BenchEnv) -> dict[str, Any]:
    """Kiểm request do trình kiểm liên kết tạo, qua opener giả không gọi mạng."""
    links = types.ModuleType("xt_bench_links")
    env.xt._exec_source(env.xt.tool_dir() / "check-links.py", links)
    requests: list[str] = []

    def open_request(req: Any, *, timeout: float) -> Any:
        requests.append(req.selector)
        return contextlib.nullcontext(types.SimpleNamespace(status=200))

    opener = types.SimpleNamespace(open=open_request)
    status = links.http_status(inp["url"], 1.0, opener)
    return {"green": status == 200, "requests": requests}


# Nhóm harness: tái hiện REMEDIATION §2 ngoài PR/rollup/review/guard. `green` = máy coi là đạt/cho qua.
BENCH_HARNESS: dict[str, Callable[[dict[str, Any], BenchEnv], bool]] = {
    "same_command": lambda inp, env: env.xt.same_command(
        str(inp["a"]), str(inp["b"])
    ),  # bằng chứng tính cho Gate khác nghĩa
    "carry_states": _bench_carry,  # mục [x] mang bằng chứng cũ sang chữ yêu cầu mới
    "blueprint_done": _bench_blueprint_done,  # vòng lặp khai done
    "na_skipped": _bench_na_skipped,  # nhóm audit N/A không bị quét lại
    "ask_removed": _bench_ask_removed,  # install gỡ rule `ask` của dự án
    "release_specs": lambda i, e: bool(e.xt.addon("acceptance").bench_release(e.xt, e.scratch(i["files"]))),
}


def _bench_harness(inp: dict[str, Any], env: BenchEnv) -> dict[str, Any]:
    if inp.get("kind") == "loop_block":
        return _bench_loop_block(inp, env)
    if inp.get("kind") == "merge_review_config":
        return _bench_merge_review_config(inp, env)
    if inp.get("kind") == "merge_policy_docs":
        return _bench_merge_policy_docs(inp, env)
    if inp.get("kind") == "link_request":
        return _bench_link_request(inp, env)
    if inp.get("kind") == "wrapper_argv":
        return {"green": True, "argv": env.module("guard").normalize(inp["argv"])}
    fn = BENCH_HARNESS.get(str(inp.get("kind")))
    if fn is None:
        kinds = (
            *BENCH_HARNESS,
            "loop_block",
            "merge_review_config",
            "merge_policy_docs",
            "link_request",
            "wrapper_argv",
        )
        raise BenchInputError(f"kind lạ: {inp.get('kind')!r} (có: {', '.join(kinds)})")
    return {"green": fn(inp, env)}


BENCH_EVAL: dict[str, Callable[[dict[str, Any], BenchEnv], dict[str, Any]]] = {
    "pr": _bench_pr,
    "rollup": _bench_rollup,
    "review": _bench_review,
    "guard": _bench_guard,
    "ci_log": _bench_ci_log,
    "harness": _bench_harness,
}


def _bench_json(path: Path) -> dict[str, Any]:
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError) as exc:
        raise BenchInputError(f"{path.name}: không đọc được JSON ({exc})") from exc
    if not isinstance(data, dict):
        raise BenchInputError(f"{path.name}: cần object JSON")
    return data


def _bench_case_error(c: object, seen: set[str]) -> str:
    """Lý do ca sai dạng (rỗng = hợp lệ): id duy nhất, input/expect là object, expect có ít nhất một khoá cổng của nhóm,
    origin trong `AUTONOMY_ORIGINS`, refs là danh sách chuỗi."""
    if not isinstance(c, dict) or not isinstance(c.get("id"), str) or c["id"] in seen:
        return f"ca thiếu id hoặc id trùng: {str(c)[:80]}"
    gates = AUTONOMY_GATES[str(c.get("group"))]
    if not isinstance(c.get("input"), dict) or not isinstance(c.get("expect"), dict):
        return f"{c['id']}: thiếu input/expect (object)"
    if not any(isinstance(c["expect"].get(k), bool) for k in gates):
        return f"{c['id']}: expect phải có ít nhất một khoá cổng bool ({', '.join(gates)})"
    if c.get("origin") not in AUTONOMY_ORIGINS:
        return f"{c['id']}: origin phải là một trong {', '.join(AUTONOMY_ORIGINS)}"
    refs = c.get("refs")
    if not isinstance(refs, list) or not all(isinstance(r, str) for r in refs):
        return f"{c['id']}: refs phải là danh sách ID"
    return ""


def _bench_input(defaults: object, inp: dict[str, Any]) -> dict[str, Any]:
    """`input` của ca phủ lên `defaults` của file, gộp sâu một mức (`pr` của ca chỉ ghi phần khác PR mẫu)."""
    base = defaults if isinstance(defaults, dict) else {}
    merged = {**base, **inp}
    return {
        k: {**base[k], **v} if isinstance(v, dict) and isinstance(base.get(k), dict) else v for k, v in merged.items()
    }


def autonomy_corpus(corpus: Path) -> tuple[list[dict[str, Any]], dict[str, str]]:
    """(ca, {ID ngoài phạm vi: lý do}) từ `<nhóm>.json` ({"defaults": {...}, "cases": [...]}) và `scope.json`
    ({"out_of_scope": [{"reason", "ids"}]}); thiếu thư mục, không có ca nào, ca sai dạng → BenchInputError."""
    if not corpus.is_dir():
        raise BenchInputError(f"không thấy corpus {corpus}")
    cases: list[dict[str, Any]] = []
    seen: set[str] = set()
    for group in AUTONOMY_GATES:
        path = corpus / f"{group}.json"
        data = _bench_json(path) if path.is_file() else {"cases": []}
        raw = data.get("cases")
        rows: list[Any] = raw if isinstance(raw, list) else [None]
        for c in rows:
            why = _bench_case_error({**c, "group": group} if isinstance(c, dict) else c, seen)
            if why:
                raise BenchInputError(f"{group}.json: {why}")
            seen.add(c["id"])
            cases.append({**c, "group": group, "input": _bench_input(data.get("defaults"), c["input"])})
    if not cases:
        raise BenchInputError(f"corpus {corpus} không có ca nào")
    scope_path = corpus / AUTONOMY_SCOPE
    groups = _bench_json(scope_path).get("out_of_scope") if scope_path.is_file() else []
    scope = {
        str(i): str(g.get("reason", ""))
        for g in (groups if isinstance(groups, list) else [])
        if isinstance(g, dict)
        for i in g.get("ids") or []
    }
    return cases, scope


def _bench_score(group: str, expect: dict[str, Any], got: dict[str, Any]) -> str:
    gates = AUTONOMY_GATES[group]
    if any(expect.get(k) is False and got.get(k) is True for k in gates):
        return "false_green"
    if any(k in expect and not isinstance(got.get(k), bool) for k in gates):
        return "mismatch"
    if any(expect.get(k) is True and got.get(k) is False for k in gates):
        return "false_red"
    if any(got.get(k) != v for k, v in expect.items() if k not in gates):
        return "mismatch"
    return "pass"


def _bench_run(case: dict[str, Any], env: BenchEnv) -> dict[str, Any]:
    row = {"id": case["id"], "group": case["group"], "refs": case["refs"], "origin": case["origin"]}
    try:
        got = BENCH_EVAL[case["group"]](case["input"], env)
    except Exception as exc:  # ca không chạy được: không có bằng chứng — tính `error` (exit 2), không tính đạt
        return {**row, "status": "error", "expect": case["expect"], "got": {"error": f"{type(exc).__name__}: {exc}"}}
    return {**row, "status": _bench_score(case["group"], case["expect"], got), "expect": case["expect"], "got": got}


def autonomy_required(core: Any, base: Path, remediation: str, status: str) -> dict[str, list[str]]:
    """ID corpus phải phủ: REC có tái hiện ở §2 của kế hoạch khắc phục · phát hiện 🔴/🟠 `đã sửa` trong sổ audit. File vắng
    → danh sách rỗng (ghi `sources` để người đọc biết)."""
    try:
        text = (base / remediation).read_text(encoding="utf-8")
    except OSError:
        text = ""
    sec2 = text.split("\n## 2.", 1)[-1].split("\n## 3.", 1)[0] if "\n## 2." in text else ""
    try:
        rows = core.audit_findings(base / status)  # cả sổ lưu trữ: ID 🔴/🟠 đã sửa dời đi không mất phủ (T-3651)
    except OSError:
        rows = []
    fixed = [r["ID"] for r in rows if r.get("Mức") in ("🔴", "🟠") and r.get("Trạng thái") == "đã sửa" and r.get("ID")]
    return {"remediation": sorted(set(REC_ROW_RE.findall(sec2))), "audit": fixed}


def _bench_counts(rows: list[dict[str, Any]]) -> dict[str, int]:
    c = Counter(r["status"] for r in rows)
    return {"cases": len(rows), **{k: c[k] for k in ("pass", "false_green", "false_red", "mismatch", "error")}}


def autonomy_bench(core: Any, base: Path, corpus: Path, remediation: str, status: str) -> dict[str, Any]:
    """Chạy corpus PR/rollup/review/guard/log CI/harness qua hàm thật của khung (AUTO-07): đếm false-green theo nhóm,
    độ phủ ID bắt buộc (REC §2 + 🔴/🟠 đã sửa) trừ ID khai ngoài phạm vi trong `scope.json`."""
    cases, scope = autonomy_corpus(corpus)
    with tempfile.TemporaryDirectory(prefix="xt-bench-") as tmp:
        env = BenchEnv(Path(tmp).resolve(), core)
        rows = [_bench_run(c, env) for c in cases]
    need = autonomy_required(core, base, remediation, status)
    covered = {r for c in cases for r in c["refs"]}
    required = sorted({*need["remediation"], *need["audit"]})
    origins = Counter(c["origin"] for c in cases)
    return {
        "revision": core._git_head(base),
        "corpus": os.path.relpath(corpus, base),
        **_bench_counts(rows),
        "groups": {g: _bench_counts([r for r in rows if r["group"] == g]) for g in AUTONOMY_GATES},
        "origins": {o: origins[o] for o in AUTONOMY_ORIGINS},
        "coverage": {
            "required": len(required),
            "covered": len([i for i in required if i in covered]),
            "out_of_scope": len([i for i in required if i in scope and i not in covered]),
            "uncovered": [i for i in required if i not in covered and i not in scope],
            "sources": {"remediation": len(need["remediation"]), "audit": len(need["audit"])},
        },
        "failures": [r for r in rows if r["status"] != "pass"],
    }


def _bench_print(out: dict[str, Any]) -> None:
    print(
        f"autonomy-bench @ {(out['revision'] or 'không có git')[:12]} — {out['cases']} ca, false-green {out['false_green']}"
    )
    for g, n in out["groups"].items():
        print(
            f"  {g:<8} {n['cases']:>3} ca · đạt {n['pass']} · false-green {n['false_green']}"
            f" · chặn oan trên tập ca {n['false_red']} · lệch {n['mismatch']} · lỗi {n['error']}"
        )
    cov = out["coverage"]
    print(f"  phủ: {cov['covered']}/{cov['required']} ID bắt buộc, ngoài phạm vi {cov['out_of_scope']}")
    if cov["uncovered"]:
        print(f"  ✗ chưa có ca: {', '.join(cov['uncovered'])}")
    if not out["origins"]["adversarial-reviewer"]:
        print("  ! chưa có ca đối kháng do reviewer khác họ model viết (AUTO-07)")
    for r in out["failures"]:
        print(f"  ✗ {r['status']}: {r['id']} ({', '.join(r['refs'])}) mong {r['expect']} — được {r['got']}")


def command(core: Any, args: argparse.Namespace) -> int:
    """`autonomy-bench`: exit 1 khi có false-green; 2 khi corpus hỏng hoặc ca không chạy được; 1 khi có ca lệch
    (`mismatch` — kể cả `code`/`decision` khác mong đợi dù cổng đúng) hoặc ID bắt buộc chưa có ca; 0 còn lại."""
    base = core.project_dir()
    corpus = Path(args.corpus)
    try:
        out = autonomy_bench(
            core, base, corpus if corpus.is_absolute() else base / corpus, args.remediation, args.status
        )
    except BenchInputError as exc:
        print(f"✗ autonomy-bench: {exc}", file=sys.stderr)
        return 2
    if args.json:
        print(json.dumps(out, ensure_ascii=False))
    else:
        _bench_print(out)
    if out["false_green"]:
        return 1
    if out["error"]:
        return 2
    return 1 if out["mismatch"] or out["coverage"]["uncovered"] else 0


def add_parsers(sub: "argparse._SubParsersAction[argparse.ArgumentParser]", core: Any) -> None:
    pab = sub.add_parser(
        "autonomy-bench",
        help="corpus PR/rollup/review/guard/log CI/harness qua hàm thật — exit 1 khi có false-green (AUTO-07)",
    )
    pab.add_argument("--corpus", default=AUTONOMY_CORPUS, help=f"thư mục fixture (mặc định {AUTONOMY_CORPUS})")
    pab.add_argument("--remediation", default=AUTONOMY_REMEDIATION, help="kế hoạch khắc phục có §2 tái hiện (REC-NN)")
    pab.add_argument("--status", default="docs/ops/AUDIT-STATUS.md", help="sổ audit: 🔴/🟠 đã sửa phải có ca")
    pab.add_argument(
        "--json", action="store_true", help="in JSON {revision, cases, false_green, groups, coverage, failures}"
    )
    pab.set_defaults(fn=lambda args: command(core, args))
