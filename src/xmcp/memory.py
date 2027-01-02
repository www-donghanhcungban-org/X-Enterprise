"""Scoped long-term memory. Only the local operator reviews and grants access."""

from __future__ import annotations

import hashlib
import re
import sqlite3
import tempfile
import unicodedata
from collections.abc import Iterator
from contextlib import ExitStack, closing, contextmanager
from datetime import UTC, datetime
from pathlib import Path
from uuid import uuid4

from .inputs import check_text
from .protection import protect
from .xdata import binding, moved, pin, plain

CATALOG = """
CREATE TABLE IF NOT EXISTS scopes(name TEXT PRIMARY KEY COLLATE NOCASE, uid TEXT UNIQUE, folder TEXT, marker TEXT);
CREATE TABLE IF NOT EXISTS access(uid TEXT, agent TEXT, role TEXT, PRIMARY KEY(uid,agent));
CREATE TABLE IF NOT EXISTS copies(uid TEXT, marker TEXT, sha TEXT, PRIMARY KEY(uid,marker,sha));
CREATE TABLE IF NOT EXISTS xdata_bindings(uid TEXT PRIMARY KEY, stamp TEXT NOT NULL);
"""
SCHEMA = (
    """CREATE TABLE fact(
        id INTEGER PRIMARY KEY, topic TEXT, body TEXT, source TEXT, digest TEXT, author TEXT,
        base INTEGER, state TEXT, created TEXT, expires TEXT, approved TEXT, closed TEXT)""",
    "CREATE UNIQUE INDEX one_current ON fact(topic) WHERE state='active'",
    "CREATE VIRTUAL TABLE live USING fts5(words)",
)

_SCOPE = re.compile(r"global|office|projects/[\w-]{1,64}")


def normalize(text: str) -> str:
    text = text.casefold().replace("đ", "d").replace("ø", "d").replace("φ", "d")
    folded = "".join(c for c in unicodedata.normalize("NFD", text) if not unicodedata.combining(c))
    return folded.replace("cach nhiet", "bao on")


class ScopeUnavailable(ValueError):
    """Missing and unauthorized scopes have the same public response."""


def identifiers(text: str) -> set[str]:
    folded = re.sub(r"\.(?:pdf|xlsx|xlsm|docx|pptx|dwg|rvt|dxf|png|jpe?g|csv|md)\b", " ", normalize(text))
    return {m.replace(",", ".") for m in re.findall(r"\bdn?\d+(?:[.,]\d+)?(?:[-.]\w+)*\b", folded)}


def now() -> str:
    return datetime.now(UTC).isoformat()


def digest(folder: str, source: str) -> str:
    if not source.startswith("file:"):
        return ""
    name = source[5:].split("#", 1)[0]
    if not folder or not re.fullmatch(r"DU-AN\.md|[\w .-]+ - Tra cứu [\w .-]+\.xlsx", name):
        raise ValueError("Nguồn file phải là DU-AN.md hoặc bảng tra cứu trong đúng dự án.")
    path = Path(folder) / name
    if not plain(path) or path.resolve() != path.absolute():
        return "missing"
    try:
        with pin(path), path.open("rb") as f:
            return hashlib.file_digest(f, "sha256").hexdigest()
    except (OSError, ValueError):  # đang được ghi: chỉ dữ kiện của nguồn này chưa dùng được
        return "missing"


class Memory:
    def __init__(self, root: Path, agent: str | None = None, *, restrict_xdata: bool = False):
        self.restrict_xdata = restrict_xdata
        self.root = root
        self.agent = agent
        self.catalog = root / "catalog.sqlite"

    def owner(self) -> None:
        if self.agent is not None:
            raise ValueError("Chỉ chủ máy được quản lý bộ nhớ.")

    def _unavailable(self) -> ScopeUnavailable:
        """AI nhận một câu chung cho mọi trường hợp, để không dò được mã dự án nào có thật."""
        if self.agent is not None:
            return ScopeUnavailable("Phạm vi chưa đăng ký hoặc bạn không có quyền.")
        return ScopeUnavailable("Chưa đăng ký phạm vi.")

    def _unbound(self) -> ValueError:
        """Phạm vi có thật nhưng không gắn với kho hiện tại. Chỉ chủ máy được biết điều đó."""
        if self.agent is not None:
            return self._unavailable()
        return ValueError(
            "Phạm vi đã đăng ký từ trước khi có kho x-workspaces hoặc trước khi đổi kho nên không mở được. Cần chuyển phạm vi, xem docs/ops/RUNBOOK.md."
        )

    def _away(self) -> ValueError:
        """Kho đã gắn nhưng lúc này không mở được: bị dời, đổi tên, ngắt ổ hoặc thư mục đang bận."""
        if self.agent is not None:
            return self._unavailable()
        return ValueError(
            "Kho x-workspaces tạm thời không mở được. Dữ liệu nhớ vẫn còn. Đưa kho về đúng chỗ đã kết nối rồi thử lại."
        )

    def register(self, scope: str, folder: Path | None = None) -> None:
        self.owner()
        if not _SCOPE.fullmatch(scope):
            raise ValueError("Phạm vi phải là global, office hoặc projects/<mã>.")
        stamp = binding(scope, folder) if self.restrict_xdata else ""
        if folder and (
            not folder.is_dir()
            or folder.resolve() != folder.absolute()
            or folder.name.casefold() != scope.split("/")[-1].casefold()
        ):
            raise ValueError("Sai thư mục hoặc dùng liên kết.")
        self.root.mkdir(parents=True, exist_ok=True)
        with closing(sqlite3.connect(self.catalog, timeout=5)) as db:
            db.executescript(CATALOG)
            db.execute("BEGIN IMMEDIATE")
            old = db.execute("SELECT folder,uid FROM scopes WHERE name=?", (scope,)).fetchone()
            location = str(folder.absolute()) if folder else ""
            if old:
                if (
                    stamp
                    and not db.execute(
                        "SELECT 1 FROM xdata_bindings WHERE uid=? AND stamp=?", (old[1], stamp)
                    ).fetchone()
                ):
                    raise self._unbound()
                # So bằng Path: trên Windows `projects\A` và `Projects\A` là một thư mục.
                if location and (not old[0] or Path(old[0]) != Path(location)):
                    raise ValueError("Phạm vi đã gắn với nơi khác.")
                return
            uid = uuid4().hex
            marker = uuid4().hex
            db.execute("INSERT INTO scopes VALUES (?,?,?,?)", (scope, uid, location, marker))
            if stamp:
                db.execute("INSERT INTO xdata_bindings VALUES (?,?)", (uid, stamp))
            db.execute("ATTACH ? AS setup", (str(self.root / (uid + ".sqlite")),))
            db.execute("CREATE TABLE setup.vault(marker TEXT, payload BLOB)")
            with closing(sqlite3.connect(":memory:", timeout=5)) as plain:
                for statement in SCHEMA:
                    plain.execute(statement)
                db.execute("INSERT INTO setup.vault VALUES (?,?)", (marker, protect(plain.serialize())))
            db.commit()

    def grant(self, scope: str, agent: str, role: str) -> None:
        self.owner()
        if role not in {"read", "propose", "none"}:
            raise ValueError("Quyền không hợp lệ.")
        with self._disk(scope, write=True) as (db, row):
            db.execute(
                "INSERT INTO access VALUES (?,?,?) ON CONFLICT(uid,agent) DO UPDATE SET role=excluded.role "
                "WHERE access.role != excluded.role",
                (row["uid"], agent, role),
            )

    @contextmanager
    def _disk(self, scope: str, *, write: bool = False) -> Iterator[tuple[sqlite3.Connection, sqlite3.Row]]:
        if not _SCOPE.fullmatch(scope.casefold()):
            raise ValueError("Phạm vi phải là global, office hoặc projects/<mã>.")
        if not self.catalog.is_file():
            raise self._unavailable()
        with closing(sqlite3.connect(self.catalog, timeout=5)) as db, ExitStack() as handles:
            db.row_factory = sqlite3.Row
            db.execute("BEGIN IMMEDIATE" if write else "BEGIN")
            row = db.execute("SELECT * FROM scopes WHERE name=?", (scope,)).fetchone()
            if not row:
                raise self._unavailable()
            if self.agent is not None:
                auth = db.execute(
                    "SELECT role FROM access WHERE uid=? AND agent=?", (row["uid"], self.agent)
                ).fetchone()
                if not auth or auth[0] not in ({"propose"} if write else {"read", "propose"}):
                    raise self._unavailable()

            def verify_binding() -> None:
                if not self.restrict_xdata or (scope == "global" and not row["folder"]):
                    return
                try:
                    bound = db.execute(
                        "SELECT stamp FROM xdata_bindings WHERE uid=?", (row["uid"],)
                    ).fetchone()
                except sqlite3.OperationalError:  # danh mục có từ trước khi có bảng này
                    bound = None
                if not bound:
                    raise self._unbound()
                try:
                    stamp = binding(scope, Path(row["folder"]) if row["folder"] else None)
                except ValueError:
                    raise (self._unbound() if moved(bound[0]) else self._away()) from None
                if stamp != bound[0]:
                    raise self._unbound()

            verify_binding()
            if self.restrict_xdata and row["folder"]:
                try:
                    handles.enter_context(pin(Path(row["folder"]), directory=True))
                except ValueError:
                    raise self._away() from None
                verify_binding()
            file = self.root / (row["uid"] + ".sqlite")
            if not file.is_file() or file.is_symlink():
                raise ValueError("Thiếu kho nhớ.")
            db.execute("ATTACH ? AS v", (str(file),))
            if db.execute("SELECT marker FROM v.vault").fetchone()[0] != row["marker"]:
                raise ValueError("Phiên bản kho không khớp. Cần rà bản phục hồi.")
            yield db, row
            verify_binding()
            if write and db.total_changes:
                marker = uuid4().hex
                db.execute("UPDATE v.vault SET marker=?", (marker,))
                db.execute("UPDATE scopes SET marker=? WHERE uid=?", (marker, row["uid"]))
            db.commit()

    def check_read(self, scope: str) -> None:
        """Đọc lại quyền hiện tại sau khi truy vấn đã nhả khóa kho."""
        with self._disk(scope):
            pass

    @contextmanager
    def open(self, scope: str, *, write: bool = False) -> Iterator[tuple[sqlite3.Connection, sqlite3.Row]]:
        with (
            self._disk(scope, write=write) as (disk, row),
            closing(sqlite3.connect(":memory:", timeout=5)) as db,
        ):
            payload = disk.execute("SELECT payload FROM v.vault").fetchone()[0]
            db.deserialize(protect(payload, decrypt=True))
            db.execute("PRAGMA temp_store=MEMORY")
            db.create_function("topic_key", 1, lambda text: unicodedata.normalize("NFC", text.casefold()))
            db.row_factory = sqlite3.Row
            yield db, row
            if write and db.total_changes:
                db.commit()
                disk.execute("UPDATE v.vault SET payload=?", (protect(db.serialize()),))

    def propose(
        self, scope: str, topic: str, body: str, source: str, base: int = 0, expires: str = ""
    ) -> int:
        topic, body, source = (check_text(" ".join(s.split())) for s in (topic, body, source))
        topic = unicodedata.normalize("NFC", topic)
        body = unicodedata.normalize("NFC", body)
        if not source.startswith("file:"):
            source = unicodedata.normalize("NFC", source)
        if (
            not topic
            or len(topic) > 90
            or not body
            or len(body) > 800
            or not source
            or len(source) > 240
            or type(base) is not int
            or not 0 <= base < 2**63
        ):
            raise ValueError("Cần khóa, nội dung và căn cứ hợp lệ.")
        if re.search(
            r"(?i)xmcp_|bearer\s|private key|(?:password|token|api[_-]?key|mật khẩu)\s*[:=]|<\|",
            topic + body + source,
        ):
            raise ValueError("Không lưu thông tin xác thực hoặc token điều khiển.")
        if expires:
            wrong = "Cần mốc hết hạn trong tương lai có múi giờ."
            try:
                end = datetime.fromisoformat(expires)
                if not end.tzinfo or end <= datetime.now(UTC):
                    raise ValueError(wrong)
                expires = end.astimezone(UTC).isoformat()
            except OverflowError as exc:  # sát năm 9999: đổi sang UTC là quá trần
                raise ValueError(wrong) from exc
        with self.open(scope, write=True) as (db, row):
            sha = digest(row["folder"], source)
            if sha == "missing":
                raise ValueError("Không đọc được nguồn.")
            values = (topic, body, source, sha, self.agent or "local", base, expires)
            same = db.execute(
                """SELECT id FROM fact WHERE topic_key(topic)=topic_key(?) AND body=? AND source=? AND digest=? AND author=? AND base=? AND expires=? AND state IN ('draft','active')""",
                values,
            ).fetchone()
            if same:
                return int(same[0])
            self.check_base(db, topic, base)
            result = db.execute(
                """INSERT INTO fact(topic,body,source,digest,author,base,expires,created,state) VALUES(?,?,?,?,?,?,?,?,'draft')""",
                (*values, now()),
            )
            return int(result.lastrowid or 0)

    @staticmethod
    def check_base(db: sqlite3.Connection, topic: str, base: int) -> None:
        current = db.execute(
            "SELECT COALESCE(MAX(id),0) FROM fact WHERE topic_key(topic)=topic_key(?) AND approved IS NOT NULL",
            (topic,),
        ).fetchone()[0]
        if current != base:
            # Nguồn đã đổi thì dữ kiện không còn trong `recall`: đây là chỗ duy nhất người gọi biết được bản nền.
            hint = f"Bản nền hiện tại là #{current}" if current else "Chủ đề này chưa có bản nền, dùng base=0"
            raise ValueError(f"Xung đột phiên bản. {hint}.")

    def review(self, scope: str, number: int, action: str) -> None:
        self.owner()
        if type(number) is not int or not 0 < number < 2**63:
            raise ValueError("Sai mã.")
        with self.open(scope, write=True) as (db, scope_row):
            item = db.execute("SELECT * FROM fact WHERE id=?", (number,)).fetchone()
            if (
                not item
                or action not in {"withdraw", "approve", "reject"}
                or item["state"] != ("active" if action == "withdraw" else "draft")
            ):
                raise ValueError("Sai mã hoặc trạng thái.")
            stamp = now()
            if action == "approve":
                self.check_base(db, item["topic"], item["base"])
                if (item["expires"] and item["expires"] <= stamp) or digest(
                    scope_row["folder"], item["source"]
                ) != item["digest"]:
                    raise ValueError("Hết hạn hoặc nguồn đã thay đổi.")
                db.execute(
                    "UPDATE fact SET state='superseded',closed=? WHERE topic_key(topic)=topic_key(?) AND state='active'",
                    (stamp, item["topic"]),
                )
                db.execute("DELETE FROM live WHERE rowid IN (SELECT id FROM fact WHERE state='superseded')")
                db.execute("UPDATE fact SET state='active',approved=? WHERE id=?", (stamp, number))
                db.execute(
                    "INSERT INTO live(rowid,words) VALUES(?,?)",
                    (number, normalize(" ".join(item[k] for k in ("topic", "body", "source")))),
                )
            else:
                db.execute("DELETE FROM live WHERE rowid=?", (number,))
                db.execute(
                    "UPDATE fact SET state=?, closed=? WHERE id=?",
                    ("withdrawn" if action == "withdraw" else "rejected", stamp, number),
                )

    def history(self, scope: str) -> list[dict[str, object]]:
        self.owner()
        with self.open(scope) as (db, _):
            return [dict(r) for r in db.execute("SELECT * FROM fact ORDER BY id DESC")]

    def backup(self, scope: str, directory: Path) -> Path:
        self.owner()
        directory.mkdir(parents=True, exist_ok=True)
        with self._disk(scope) as (db, row):
            target = directory / f"{row['uid']}-{uuid4().hex}.sqlite"
            with closing(sqlite3.connect(target, timeout=5)) as dest:
                db.backup(dest, name="v")
            with target.open("rb") as stream:
                sha = hashlib.file_digest(stream, "sha256").hexdigest()
            db.execute("INSERT OR IGNORE INTO copies VALUES (?,?,?)", (row["uid"], row["marker"], sha))
            return target

    def restore(self, scope: str, path: Path) -> None:
        self.owner()
        # Restore only a verified snapshot of the current generation, never older permissions or content.
        data = path.read_bytes()
        sha = hashlib.sha256(data).hexdigest()
        with closing(sqlite3.connect(self.catalog.as_uri() + "?mode=rw", uri=True, timeout=5)) as db:
            db.execute("BEGIN EXCLUSIVE")
            row = db.execute(
                "SELECT uid FROM scopes JOIN copies USING(uid,marker) WHERE name=? AND sha=?", (scope, sha)
            ).fetchone()
            if not row:
                raise ValueError("Bản sao sai phạm vi, bị sửa hoặc đã lỗi thời.")
            target = self.root / (row[0] + ".sqlite")
            if target.is_symlink() or target.resolve() != target.absolute():
                raise ValueError("Đường dẫn không hợp lệ.")
            if any(Path(str(target) + suffix).exists() for suffix in ("-wal", "-shm", "-journal")):
                raise ValueError("Kho còn nhật ký SQLite. Cần kiểm tra trước khi phục hồi.")
            # Exclusive catalog lock keeps other hub readers out through the atomic replacement.
            with tempfile.TemporaryDirectory(dir=self.root) as directory:
                candidate = Path(directory) / "restore.sqlite"
                candidate.write_bytes(data)
                with closing(sqlite3.connect(candidate.as_uri() + "?mode=ro", uri=True, timeout=5)) as snap:
                    if snap.execute("PRAGMA quick_check").fetchall() != [("ok",)]:
                        raise ValueError("Bản sao bị hỏng.")
                    protect(snap.execute("SELECT payload FROM vault").fetchone()[0], decrypt=True)
                candidate.replace(target)

    def recall(self, scope: str, query: str = "", limit: int = 5) -> list[str]:
        words = re.findall(r"\w+", normalize(query))
        if len(query) > 300 or (query and not words) or not 1 <= limit <= 20:
            raise ValueError("Truy vấn không hợp lệ.")
        match = " AND ".join(f'"{w}"' for w in words)
        codes = identifiers(query)
        sql = """SELECT f.* FROM fact f JOIN live ON f.id=live.rowid
            WHERE state='active' AND (expires='' OR expires>?)"""
        args = [now()]
        if words:
            sql += " AND live MATCH ? ORDER BY rank, f.id DESC"
            args.append(match)
        else:
            sql += " ORDER BY approved DESC"
        result = []
        try:
            with self.open(scope) as (db, row):
                for item in db.execute(sql, args):
                    if codes and not codes.issubset(
                        identifiers(" ".join(item[k] for k in ("topic", "body", "source")))
                    ):
                        continue
                    if digest(row["folder"], item["source"]) != item["digest"]:
                        continue
                    result.append(
                        f"[{row['name']} #{item['id']}] {item['topic']} • {item['body']} • {item['source']}"
                    )
                    if len(result) >= limit:
                        break
        except ScopeUnavailable:
            if self.agent is None:
                raise
            return []
        return result

    def context(self, scope: str = "global", *, office: bool = False) -> list[str]:
        scopes = [scope] + (["office"] if office else []) + ["global"]
        return [s for name in dict.fromkeys(scopes) for s in self.recall(name, limit=3)]
