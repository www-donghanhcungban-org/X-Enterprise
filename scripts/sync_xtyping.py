"""Chép lõi ghép chữ của X-Typing vào desktop/XTyping.Core/engine, ghim theo commit.

python scripts/sync_xtyping.py ../../X-typing/X-typing   cập nhật từ một bản clone sạch
python scripts/sync_xtyping.py --upstream                đồng bộ nhánh mặc định qua GitHub CLI
python scripts/sync_xtyping.py --check                   kiểm các tệp chưa bị sửa tay
"""

import argparse
import hashlib
import json
import re
import subprocess
from contextlib import ExitStack
from pathlib import Path

CORE = Path(__file__).resolve().parents[1] / "desktop/XTyping.Core"
SOURCE = CORE / "SOURCE.json"
REPO = "https://github.com/www-donghanhcungban-org/X-typing"
# Phần không phụ thuộc WinForms hay Windows API.
FILES = (
    "Bilingual.cs",
    "Context.cs",
    "Correction.cs",
    "Doubt.cs",
    "Foreign.cs",
    "Legacy.cs",
    "Lexicon.cs",
    "Sentence.cs",
    "Spelling.cs",
    "Suggestions.cs",
    "Telex.cs",
    "english.txt",
    "syllables.txt",
)


def normal(data: bytes) -> bytes:
    """Git trên Windows có thể đổi LF thành CRLF khi checkout."""
    return data.replace(b"\r\n", b"\n")


def digest(data: bytes) -> str:
    return hashlib.sha256(normal(data)).hexdigest()


def git_bytes(clone: Path, *args: str) -> bytes:
    return subprocess.run(  # noqa: S603 - fixed git queries on a folder the owner names
        ["git", "--no-replace-objects", "--no-lazy-fetch", "-C", str(clone), *args],  # noqa: S607 - Git trên PATH
        capture_output=True,
        check=True,
        timeout=30,
    ).stdout


def git(clone: Path, *args: str) -> str:
    return git_bytes(clone, *args).decode().strip()


def clean_pin(*, publishing: bool = False) -> bytes:
    if not publishing and (CORE / ".sync-xtyping").exists():
        raise SystemExit("Lượt đồng bộ chưa hoàn tất. Kiểm tra .sync-xtyping trước khi tiếp tục.")
    if _check_files():
        raise SystemExit("Lõi đã sửa tại máy hoặc thiếu nguồn. Dừng trước khi đồng bộ.")
    return SOURCE.read_bytes()


def confirm_pin(pin: bytes, *, publishing: bool = False) -> None:
    if clean_pin(publishing=publishing) != pin:
        raise SystemExit("Ghim X-Typing đã thay đổi trong lúc đồng bộ.")


def sync(clone: Path) -> None:
    pin = clean_pin()
    remote = git(clone, "config", "--local", "--get", "remote.origin.url").removesuffix(".git")
    if remote.lower() not in (REPO.lower(), REPO.lower().replace("https://github.com/", "git@github.com:")):
        raise SystemExit("Origin không phải repo chính X-Typing.")
    commit = git(clone, "rev-parse", "HEAD")
    if commit != git(clone, "rev-parse", "refs/remotes/origin/HEAD"):
        raise SystemExit("Cần bản clone tại đầu nhánh mặc định của origin.")
    files = {name: git_bytes(clone, "cat-file", "blob", f"{commit}:src/{name}") for name in FILES}
    if any(normal((clone / "src" / name).read_bytes()) != normal(data) for name, data in files.items()):
        raise SystemExit("Bản clone X-Typing có tệp lõi chưa commit.")
    write_core(commit, files, pin)


def write_core(commit: str, files: dict[str, bytes], pin: bytes | None = None) -> None:
    if not re.fullmatch("[0-9a-f]{40}", commit) or files.keys() != set(FILES):
        raise SystemExit("Thiếu commit hoặc tệp lõi X-Typing.")
    for data in files.values():
        if not data.strip() or len(data) > 4 * 1024 * 1024 or b"\0" in data:
            raise SystemExit("Tệp lõi X-Typing không hợp lệ.")
        data.decode("utf-8")
    engine = CORE / "engine"
    engine.mkdir(parents=True, exist_ok=True)
    if pin is None and (SOURCE.exists() or any(engine.iterdir())):
        pin = clean_pin()
    record = {"repo": REPO, "commit": commit, "sha256": {name: digest(files[name]) for name in FILES}}
    targets = {engine / name: normal(files[name]) for name in FILES}
    targets[SOURCE] = (json.dumps(record, indent=2) + "\n").encode()
    publish(targets, pin)
    print("X-Typing", commit)


def publish(targets: dict[Path, bytes], pin: bytes | None) -> None:
    # Thư mục riêng trên cùng ổ cũng là khóa giữa hai lượt đồng bộ.
    stage = CORE / ".sync-xtyping"
    try:
        stage.mkdir()
    except FileExistsError:
        raise SystemExit(f"Có lượt đồng bộ đang chạy hoặc cần phục hồi. Kiểm tra {stage}.") from None
    with ExitStack() as cleanup:
        cleanup.callback(stage.rmdir)
        changes: list[tuple[Path, Path, Path | None]] = []
        for path, data in targets.items():
            original = path.read_bytes() if pin is not None else None
            if original is not None and normal(original) == data:
                continue
            new = stage / (path.name + ".new")
            cleanup.callback(new.unlink, missing_ok=True)
            new.write_bytes(data)
            old = None
            if original is not None:
                old = stage / (path.name + ".old")
                cleanup.callback(old.unlink, missing_ok=True)
                old.write_bytes(original)
            changes.append((path, new, old))

        # Tải và chuẩn bị có thể mất nhiều giây. Không thay nếu nguồn hoặc đích vừa đổi.
        if pin is not None:
            confirm_pin(pin, publishing=True)
        applied: list[tuple[Path, Path | None]] = []
        try:
            for path, new, old in changes:
                if (old is None and path.exists()) or (
                    old is not None and path.read_bytes() != old.read_bytes()
                ):
                    raise SystemExit(f"Tệp {path.name} vừa thay đổi.")
                new.replace(path)
                applied.append((path, old))
            if _check_files():
                raise SystemExit("Lõi vừa ghi không khớp nguồn.")
        except BaseException:
            try:
                for path, old in reversed(applied):
                    if path.read_bytes() != targets[path]:
                        raise OSError(f"Tệp {path.name} đã bị sửa sau khi thay.")
                    if old is None:
                        path.unlink()
                    else:
                        old.replace(path)
            except OSError as error:
                cleanup.pop_all()
                raise SystemExit(f"Không hoàn tác được. Bản cũ còn trong {stage}.") from error
            raise


def upstream(path: str) -> bytes:
    endpoint = "repos/" + REPO.removeprefix("https://github.com/") + "/" + path
    media = (
        "application/vnd.github.raw+json" if path.startswith("contents/") else "application/vnd.github+json"
    )
    return subprocess.run(  # noqa: S603 - chỉ gọi API đọc của repo cố định
        ["gh", "api", "--hostname", "github.com", endpoint, "-H", f"Accept: {media}"],  # noqa: S607 - GitHub CLI trên PATH
        capture_output=True,
        check=True,
        timeout=60,
    ).stdout


def sync_upstream() -> None:
    pin = clean_pin()
    pinned = json.loads(pin)
    try:
        head = json.loads(upstream("commits/HEAD"))
    except ValueError:
        raise SystemExit("Không đọc được commit X-Typing.") from None
    commit = head.get("sha") if isinstance(head, dict) else None
    if not isinstance(commit, str) or not re.fullmatch("[0-9a-f]{40}", commit):
        raise SystemExit("Commit X-Typing không hợp lệ.")
    if pinned["commit"] == commit:
        confirm_pin(pin)
        print("Lõi đã ở commit", commit)
        return
    files = {name: upstream(f"contents/src/{name}?ref={commit}") for name in FILES}
    if all(digest(data) == pinned["sha256"][name] for name, data in files.items()):
        confirm_pin(pin)
        print("Không có thay đổi trong lõi X-Typing.")
        return
    write_core(commit, files, pin)


def check() -> list[str]:
    changed = _check_files()
    if (CORE / ".sync-xtyping").exists():
        changed.append(".sync-xtyping")
    return changed


def _check_files() -> list[str]:
    try:
        record = json.loads(SOURCE.read_bytes())
    except (OSError, ValueError):
        return ["SOURCE.json"]
    if (
        SOURCE.is_symlink()
        or not isinstance(record, dict)
        or record.get("repo") != REPO
        or not isinstance(record.get("commit"), str)
        or not re.fullmatch("[0-9a-f]{40}", record["commit"])
        or not isinstance(record.get("sha256"), dict)
        or set(record["sha256"]) != set(FILES)
        or not all(
            isinstance(value, str) and re.fullmatch("[0-9a-f]{64}", value)
            for value in record["sha256"].values()
        )
    ):
        return ["SOURCE.json"]
    expected = record["sha256"]
    engine = CORE / "engine"
    if not engine.is_dir() or engine.is_symlink() or engine.is_junction():
        return ["engine"]
    actual = {path.name: path for path in engine.iterdir()}
    return sorted(
        name
        for name in expected.keys() | actual.keys()
        if name not in expected
        or name not in actual
        or actual[name].is_symlink()
        or not actual[name].is_file()
        or digest(actual[name].read_bytes()) != expected[name]
    )


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("clone", type=Path, nargs="?")
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--upstream", action="store_true")
    args = parser.parse_args()
    if sum((args.check, args.upstream, args.clone is not None)) != 1:
        parser.error("Chọn một đường dẫn clone, --upstream hoặc --check.")
    if args.check:
        changed = check()
        if changed:
            raise SystemExit("Khác bản X-Typing đã ghim: " + ", ".join(changed))
        print("Lõi X-Typing khớp SOURCE.json")
    elif args.upstream:
        sync_upstream()
    elif args.clone:
        sync(args.clone)
    else:
        parser.error("Cần đường dẫn bản clone X-typing hoặc --check")


if __name__ == "__main__":
    main()
