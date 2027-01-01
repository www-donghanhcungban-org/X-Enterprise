"""Kho SQLite của hub (T-010): lược đồ mục 2.3 của kế hoạch, migration có phiên bản, WAL, FTS5.

Chỉ tiến trình hub ghi. Lõi dùng thư viện chuẩn; truy vấn luôn tham số hoá.
"""

from __future__ import annotations

import sqlite3
import unicodedata
from collections.abc import Iterator
from contextlib import closing, contextmanager
from itertools import count
from pathlib import Path

from .memory import Memory

# Mỗi phần tử là một migration; chỉ được thêm vào cuối, không sửa cái đã phát hành.
_MIGRATIONS: list[str] = [
    """
    CREATE TABLE agent (
        id         INTEGER PRIMARY KEY,
        name       TEXT NOT NULL UNIQUE,
        program    TEXT NOT NULL,
        token_hash TEXT NOT NULL,
        cad_write  INTEGER NOT NULL DEFAULT 0 CHECK (cad_write IN (0, 1)),
        last_seen  TEXT
    );
    CREATE TABLE repo (
        id             INTEGER PRIMARY KEY,
        slug           TEXT NOT NULL UNIQUE,
        path           TEXT NOT NULL,
        distro         TEXT,
        win_path       TEXT,
        remotes        TEXT NOT NULL DEFAULT '[]',
        default_branch TEXT,
        has_xt         INTEGER NOT NULL DEFAULT 0 CHECK (has_xt IN (0, 1)),
        source         TEXT NOT NULL CHECK (source IN ('ai-launch', 'thu-cong'))
    );
    CREATE TABLE message (
        id         INTEGER PRIMARY KEY,
        thread_id  INTEGER NOT NULL,
        from_agent INTEGER NOT NULL REFERENCES agent(id),
        repo_id    INTEGER REFERENCES repo(id),
        task_ref   TEXT,
        kind       TEXT NOT NULL CHECK (kind IN ('note', 'question', 'request', 'decision', 'handoff_notice')),
        importance INTEGER NOT NULL DEFAULT 0,
        body       TEXT NOT NULL,
        created_at TEXT NOT NULL
    );
    CREATE INDEX message_thread ON message(thread_id);
    CREATE TABLE delivery (
        message_id INTEGER NOT NULL REFERENCES message(id),
        to_agent   INTEGER NOT NULL REFERENCES agent(id),
        read_at    TEXT,
        ack_at     TEXT,
        PRIMARY KEY (message_id, to_agent)
    );
    CREATE TABLE handoff (
        id              INTEGER PRIMARY KEY,
        repo_id         INTEGER NOT NULL REFERENCES repo(id),
        from_agent      INTEGER NOT NULL REFERENCES agent(id),
        branch          TEXT,
        head_sha        TEXT,
        main_sha        TEXT,
        dirty           TEXT NOT NULL DEFAULT '[]',
        worktree        TEXT,
        loop_verdict    TEXT,
        progress_sha256 TEXT,
        snapshot_ref    TEXT,
        created_at      TEXT NOT NULL,
        task_ref        TEXT,
        goal            TEXT NOT NULL DEFAULT '',
        state_summary   TEXT NOT NULL DEFAULT '',
        done            TEXT NOT NULL DEFAULT '[]',
        decisions       TEXT NOT NULL DEFAULT '[]',
        next_steps      TEXT NOT NULL DEFAULT '[]',
        open_questions  TEXT NOT NULL DEFAULT '[]',
        gotchas         TEXT NOT NULL DEFAULT '[]',
        verification    TEXT NOT NULL DEFAULT '[]',
        human_questions TEXT NOT NULL DEFAULT '[]',
        to_agent        INTEGER REFERENCES agent(id),
        accepted_by     INTEGER REFERENCES agent(id),
        accepted_at     TEXT,
        supersedes      INTEGER REFERENCES handoff(id),
        status          TEXT NOT NULL DEFAULT 'open' CHECK (status IN ('open', 'accepted', 'superseded'))
    );
    CREATE TABLE claim (
        id          INTEGER PRIMARY KEY,
        repo_id     INTEGER NOT NULL REFERENCES repo(id),
        agent_id    INTEGER NOT NULL REFERENCES agent(id),
        task_ref    TEXT,
        branch      TEXT,
        worktree    TEXT,
        path_globs  TEXT NOT NULL DEFAULT '[]',
        exclusive   INTEGER NOT NULL DEFAULT 1 CHECK (exclusive IN (0, 1)),
        expires_at  TEXT NOT NULL,
        released_at TEXT
    );
    CREATE TABLE cad_op (
        id                 INTEGER PRIMARY KEY,
        agent_id           INTEGER NOT NULL REFERENCES agent(id),
        app                TEXT NOT NULL,
        command            TEXT NOT NULL,
        document_id        TEXT,
        preview_token_hash TEXT,
        job_id             TEXT,
        phase              TEXT NOT NULL CHECK (phase IN ('preview', 'commit')),
        result             TEXT,
        at                 TEXT NOT NULL
    );
    CREATE TABLE event (
        seq   INTEGER PRIMARY KEY AUTOINCREMENT,
        actor TEXT NOT NULL,
        kind  TEXT NOT NULL,
        ref   TEXT,
        ts    TEXT NOT NULL,
        body  TEXT NOT NULL DEFAULT ''
    );
    CREATE TRIGGER event_no_update BEFORE UPDATE ON event
        BEGIN SELECT RAISE(ABORT, 'event là sổ chỉ ghi thêm'); END;
    CREATE TRIGGER event_no_delete BEFORE DELETE ON event
        BEGIN SELECT RAISE(ABORT, 'event là sổ chỉ ghi thêm'); END;
    CREATE VIRTUAL TABLE search_index USING fts5(kind UNINDEXED, ref UNINDEXED, text);
    """,
    # v2 (T-050): hub nhớ cấu hình đã xem trước để cad_commit chỉ cần previewToken; mỗi token chỉ một lần ghi.
    """
    ALTER TABLE cad_op ADD COLUMN config TEXT;
    CREATE INDEX cad_op_token ON cad_op(preview_token_hash, phase);
    CREATE INDEX cad_op_job ON cad_op(job_id) WHERE job_id IS NOT NULL;
    """,
    # v3: khoá nhánh dùng chung tại một hub, độc lập với claim vùng file.
    """
    CREATE TABLE branch_lease (
        repo_id INTEGER NOT NULL REFERENCES repo(id),
        branch TEXT NOT NULL COLLATE NOCASE,
        agent_id INTEGER NOT NULL REFERENCES agent(id),
        lease_id TEXT NOT NULL,
        expires_at INTEGER NOT NULL,
        released INTEGER NOT NULL CHECK (released IN (0, 1)),
        checkpoint_sha TEXT,
        checkpoint_note TEXT,
        checkpoint_by INTEGER REFERENCES agent(id),
        PRIMARY KEY (repo_id, branch)
    );
    """,
    # v4: khoá idempotency cho thao tác ghi bị gửi lại (BASE-DATA-008); theo từng AI, hết hạn sau 7 ngày.
    """
    CREATE TABLE idempotency (
        agent_id INTEGER NOT NULL REFERENCES agent(id),
        tool TEXT NOT NULL,
        key TEXT NOT NULL,
        fingerprint TEXT NOT NULL,
        result TEXT NOT NULL,
        created_at TEXT NOT NULL,
        PRIMARY KEY (agent_id, tool, key)
    ) WITHOUT ROWID;
    CREATE INDEX idempotency_created ON idempotency(created_at);
    """,
]

SCHEMA_VERSION = len(_MIGRATIONS)


class StoreError(Exception):
    """Lỗi do kho (phiên bản lạ, dữ liệu sai)."""


class StoreLock:
    """Khoá gắn với chính tệp kho, mỗi `xmcp serve` giữ suốt đời: hub ở cổng hay địa chỉ nào cũng thấy nhau.

    Mượn khoá của SQLite trên tệp rỗng `<kho>.lock`, nên chạy như nhau ở Windows lẫn Linux và hệ điều hành tự nhả khi
    tiến trình chết. `alone` đúng khi chưa hub nào khác dùng kho: chỉ lúc đó mới được nâng lược đồ. Nâng xong gọi
    `share()` để hub khác mở được cùng kho."""

    def __init__(self, path: str | Path) -> None:
        target = ":memory:" if str(path) == ":memory:" else f"{Path(path).resolve()}.lock"
        if target != ":memory:":
            Path(target).parent.mkdir(parents=True, exist_ok=True)
        self._conn = sqlite3.connect(target, isolation_level=None, timeout=30)
        self.alone = False
        try:
            self._conn.execute("PRAGMA busy_timeout = 0")  # có hub khác thì biết ngay, không chờ
            self._conn.execute("BEGIN EXCLUSIVE")
            self.alone = True
        except sqlite3.OperationalError as exc:
            if exc.sqlite_errorcode != sqlite3.SQLITE_BUSY:
                self._conn.close()
                raise
            self.share()

    def share(self) -> None:
        """Hạ xuống khoá chung. Hub khác đang nâng kho thì chờ nó xong."""
        if self._conn.in_transaction:
            self._conn.execute("COMMIT")
        self._conn.execute("PRAGMA busy_timeout = 30000")
        self._conn.execute("BEGIN")
        self._conn.execute("SELECT COUNT(*) FROM sqlite_master").fetchone()  # đọc rồi mới thật sự giữ khoá

    def close(self) -> None:
        self._conn.close()


class Store:
    """Một kết nối SQLite tới file của hub. Dùng `Store.open(path)`."""

    def __init__(self, conn: sqlite3.Connection) -> None:
        self.restrict_xdata = False
        self.conn = conn

    @classmethod
    def open(cls, path: str | Path, *, upgrade: bool = False) -> Store:
        """Kho chưa có thì tạo. Kho lược đồ cũ chỉ được nâng khi `upgrade`, tức khi chính hub khởi động.

        Nhiều worktree dùng chung một kho: lệnh lẻ từ bản mới mà tự nâng thì hub cũ đang chạy không mở lại được.
        """
        target = str(path)
        if target != ":memory:":
            Path(target).parent.mkdir(parents=True, exist_ok=True)
        conn = sqlite3.connect(target, isolation_level=None, timeout=5)  # tự quản lý transaction
        store = cls(conn)
        try:
            conn.row_factory = sqlite3.Row
            conn.execute("PRAGMA foreign_keys = ON")
            conn.execute("PRAGMA busy_timeout = 5000")
            if target != ":memory:":
                conn.execute("PRAGMA journal_mode = WAL")
            store.migrate(upgrade=upgrade)
        except BaseException:
            conn.close()
            raise
        return store

    def close(self) -> None:
        self.conn.close()

    def memory(self, agent: str | None = None) -> Memory:
        path = self.conn.execute("PRAGMA database_list").fetchone()[2]
        if not path:
            raise ValueError("Bộ nhớ dài hạn cần hub lưu trên đĩa.")
        db = Path(path)
        return Memory(
            db.parent / ("memory" if db.name == "hub.db" else db.name + ".memory"),
            agent,
            restrict_xdata=self.restrict_xdata,
        )

    def check_version(self) -> None:
        """Gọi sau `StoreLock.share()`: lúc hạ khoá có một khe để hub mới hơn kịp nâng kho."""
        found = self.version
        if found != SCHEMA_VERSION:
            self.close()
            raise StoreError(f"kho vừa được bản xmcp khác nâng lên lược đồ {found}; hãy nâng xmcp")

    @property
    def version(self) -> int:
        return int(self.conn.execute("PRAGMA user_version").fetchone()[0])

    def migrate(self, *, upgrade: bool = False) -> None:
        if self._ready(upgrade):
            return
        with self.transaction():  # một khoá ghi cho cả bản sao lẫn mọi bước: xong trọn hoặc không đổi gì
            if self._ready(upgrade):  # xét lại trong khoá: tiến trình khác có thể vừa tạo hoặc nâng kho
                return
            current = self.version
            if current:
                self._keep_copy(current)
            for script in _MIGRATIONS[current:]:
                for statement in _split(script):
                    self.conn.execute(statement)
            # PRAGMA không tham số hoá được; SCHEMA_VERSION là số nguyên của ta.
            self.conn.execute(f"PRAGMA user_version = {SCHEMA_VERSION}")

    def _ready(self, upgrade: bool) -> bool:
        """Kho đã đúng lược đồ chưa. Kho mới hơn, hoặc kho cũ mà không được nâng, thì từ chối."""
        current = self.version
        if current > SCHEMA_VERSION:
            raise StoreError(
                f"kho ở phiên bản lược đồ {current}, mới hơn bản xmcp này ({SCHEMA_VERSION}); hãy nâng xmcp"
            )
        if 0 < current < SCHEMA_VERSION and not upgrade:
            raise StoreError(
                f"kho ở lược đồ cũ {current}, bản xmcp này cần {SCHEMA_VERSION}; dừng hub đang chạy rồi khởi động lại"
                " bằng bản này để nâng (`xmcp serve`, riêng xe.db là `python -m xmcp.xe serve`)"
            )
        return current == SCHEMA_VERSION

    def _keep_copy(self, version: int) -> None:
        """Bản sao trước khi nâng, cạnh kho: `hub.db.v3.bak`, đã có thì `hub.db.v3-2.bak`… Không bao giờ ghi đè bản cũ.

        Gọi khi đang giữ khoá ghi; không sao được thì không nâng."""
        path = self.conn.execute("PRAGMA database_list").fetchone()[2]
        if not path:
            return
        names = (Path(f"{path}.v{version}{f'-{n}' if n > 1 else ''}.bak") for n in count(1))
        copy = next(name for name in names if not name.exists())
        part = Path(f"{path}.bak.tmp")
        part.unlink(missing_ok=True)
        try:
            # VACUUM không chạy được trong giao dịch, nên đọc bằng kết nối thứ hai.
            with closing(sqlite3.connect(path, isolation_level=None, timeout=5)) as reader:
                reader.execute("VACUUM INTO ?", (str(part),))
            part.rename(copy)
        finally:
            part.unlink(missing_ok=True)

    @contextmanager
    def transaction(self) -> Iterator[None]:
        """BEGIN IMMEDIATE … COMMIT; lỗi thì ROLLBACK. Không lồng nhau."""
        self.conn.execute("BEGIN IMMEDIATE")
        try:
            yield
        except BaseException:
            self.conn.execute("ROLLBACK")
            raise
        self.conn.execute("COMMIT")

    def index_text(self, kind: str, ref: str, text: str) -> None:
        self.conn.execute("INSERT INTO search_index(kind, ref, text) VALUES (?, ?, ?)", (kind, ref, text))

    def search(self, query: str, limit: int = 20, agent_id: int | None = None) -> list[sqlite3.Row]:
        """Tìm toàn văn: phải có đủ các từ, không cần liền nhau. Có `agent_id` thì chỉ trả tin AI đó gửi hoặc nhận.

        `query` là chuỗi người dùng: mỗi từ bọc trong trích dẫn để không bị hiểu như cú pháp FTS.
        Bỏ từ trùng và chỉ lấy 16 từ đầu: thời gian tìm tăng theo bình phương số lần trúng, mà hub chạy một luồng."""
        text = unicodedata.normalize("NFC", query).replace("\0", " ")
        words = [w.replace('"', '""') for w in dict.fromkeys(text.split()) if any(map(str.isalnum, w))][:16]
        if not words:
            return []
        return self.conn.execute(
            "SELECT kind, ref, snippet(search_index, 2, '[', ']', '…', 12) AS snippet "
            "FROM search_index WHERE search_index MATCH ? AND (? IS NULL OR kind != 'message' OR EXISTS ("
            "SELECT 1 FROM message m WHERE m.id = search_index.ref AND (m.from_agent = ? OR EXISTS ("
            "SELECT 1 FROM delivery d WHERE d.message_id = m.id AND d.to_agent = ?)))) ORDER BY rank LIMIT ?",
            (" ".join(f'"{w}"' for w in words), agent_id, agent_id, agent_id, max(1, min(limit, 100))),
        ).fetchall()

    def append_event(self, actor: str, kind: str, ref: str | None, ts: str, body: str = "") -> int:
        cur = self.conn.execute(
            "INSERT INTO event(actor, kind, ref, ts, body) VALUES (?, ?, ?, ?, ?)",
            (actor, kind, ref, ts, body),
        )
        return int(cur.lastrowid or 0)


def _split(script: str) -> list[str]:
    """Tách script migration thành câu lệnh bằng `sqlite3.complete_statement` (xử lý đúng trigger)."""
    statements: list[str] = []
    buffer = ""
    for line in script.splitlines():
        buffer += line + "\n"
        if sqlite3.complete_statement(buffer):
            statements.append(buffer.strip())
            buffer = ""
    return statements
