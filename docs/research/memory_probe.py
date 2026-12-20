"""Synthetic, offline research probe. No hub access or project files."""

import sqlite3
import sys
import tempfile
import unicodedata
from contextlib import closing
from pathlib import Path


def fold(text):
    text = text.casefold().replace("đ", "d").replace("ø", "d")
    return "".join(c for c in unicodedata.normalize("NFD", text) if not unicodedata.combining(c))


def phrase(text):
    return '"' + text.replace('"', '""') + '"'


def check(label, actual, expected):
    if actual != expected:
        raise RuntimeError(f"{label}: expected {expected!r}, got {actual!r}")
    print(label, actual)


def language(db):
    sample = "Bảo ôn nước ngưng Ø21 âm tường đệ trình XN-18"
    queries = ["bao on", "nuoc ngung", "am tuong", "de trinh", "D21", "XN-18", "cach nhiet"]
    for name, tokenizer, normalize in (
        ("default", "unicode61", str),
        ("diacritics2", "unicode61 remove_diacritics 2", str),
        ("fold", "unicode61", fold),
        ("alias", "unicode61", lambda s: fold(s).replace("cach nhiet", "bao on")),
    ):
        # Only the hardcoded tokenizer expressions above enter the DDL.
        db.execute(f"CREATE VIRTUAL TABLE idx USING fts5(body, tokenize='{tokenizer}')")
        db.execute("INSERT INTO idx VALUES (?)", (normalize(sample),))
        hits = [
            q
            for q in queries
            if db.execute("SELECT 1 FROM idx WHERE idx MATCH ?", (phrase(normalize(q)),)).fetchone()
        ]
        print(name, len(hits), "/", len(queries), hits)
        if name == "alias":
            check(
                "unmatched DN21",
                db.execute("SELECT count(*) FROM idx WHERE idx MATCH 'dn21'").fetchone()[0],
                0,
            )
        db.execute("DROP TABLE idx")


def ranking(db):
    db.execute("CREATE VIRTUAL TABLE pool USING fts5(scope UNINDEXED, body)")
    db.executemany("INSERT INTO pool VALUES ('B', ?)", [("test",)] * 100)
    db.execute("INSERT INTO pool VALUES ('A', 'test longer authorized record')")
    sql = "SELECT scope FROM pool WHERE pool MATCH 'test'"
    hits = db.execute(sql + " ORDER BY rank LIMIT 100").fetchall()
    check("A after top100", hits.count(("A",)), 0)
    check("A before top100", db.execute(sql + " AND scope='A' ORDER BY rank LIMIT 100").fetchall(), [("A",)])


def lifecycle(path):
    with closing(sqlite3.connect(path)) as db, db:
        db.execute("CREATE TABLE fact(id INTEGER PRIMARY KEY, state TEXT, body TEXT, source_rev TEXT)")
        db.execute("CREATE VIRTUAL TABLE live USING fts5(body)")
        db.execute("INSERT INTO fact VALUES(1,'active','D42 10 mm','r1')")
        db.execute("INSERT INTO live(rowid,body) SELECT id,body FROM fact")
    with closing(sqlite3.connect(path)) as db:

        def recall(current):
            sql = """SELECT f.body FROM live JOIN fact f ON f.id=live.rowid
                     WHERE live MATCH 'D42' AND state='active' AND source_rev=?"""
            return [r[0] for r in db.execute(sql, (current,))]

        check("reopen", recall("r1"), ["D42 10 mm"])
        check("changed source", recall("r2"), [])
        with db:
            db.execute("UPDATE fact SET state='superseded' WHERE id=1")
            db.execute("DELETE FROM live WHERE rowid=1")
            db.execute("INSERT INTO fact VALUES(2,'active','D42 13 mm','r2')")
            db.execute("INSERT INTO live(rowid,body) SELECT id,body FROM fact WHERE state='active'")
        check("replace", recall("r2"), ["D42 13 mm"])
        check("retired", recall("r1"), [])
        with closing(sqlite3.connect(":memory:")) as backup:
            db.backup(backup)
            with db:
                db.execute("DELETE FROM live")
                db.execute("UPDATE fact SET state='withdrawn' WHERE id=2")
            check("withdraw", recall("r2"), [])
            check(
                "pre-withdrawal backup still active",
                backup.execute("SELECT count(*) FROM fact WHERE state='active'").fetchone()[0],
                1,
            )


if __name__ == "__main__":
    print(sys.version.split()[0], sqlite3.sqlite_version)
    with closing(sqlite3.connect(":memory:")) as db:
        language(db)
        ranking(db)
    with tempfile.TemporaryDirectory() as folder:
        lifecycle(Path(folder) / "synthetic.db")
