"""Trích chỉ mục tài liệu cục bộ, không sửa nguồn."""

import argparse
import hashlib
import json
import posixpath
import re
import sqlite3
import sys
import zipfile
import zlib
from contextlib import ExitStack, contextmanager
from pathlib import Path
from xml.etree import ElementTree

WORD = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
# Chữ của Word nằm trong w:t; các thẻ này đứng giữa hai w:t nên bỏ qua thì số và mã dính vào nhau.
# w:sym chỉ ghi mã trong phông riêng, không suy ra được ký hiệu nên để dấu thay thế.
BETWEEN = {
    WORD + "tab": " ",
    WORD + "ptab": " ",
    WORD + "br": " ",
    WORD + "cr": " ",
    WORD + "noBreakHyphen": "-",
    WORD + "sym": "\ufffd",
}
# Định dạng (w:tab ở đó là mốc căn lề), phần đã xoá và vị trí cũ của phần đã dời.
SKIPPED = {WORD + "pPr", WORD + "rPr", WORD + "del", WORD + "moveFrom"}
CHOICES = "{http://schemas.openxmlformats.org/markup-compatibility/2006}AlternateContent"
# openpyxl nạp trọn chuỗi dùng chung và kiểu ô vào bộ nhớ, còn trang tính thì đọc dần.
MOST_PART = 200_000_000
# Ô định dạng lạc ở góc cuối làm mỗi hàng rộng 16.384 ô trống.
MOST_CELLS = 5_000_000
# Số hàng tối đa của Excel. Hàng trống đếm riêng từng trang, không ăn vào trần ô của cả sổ.
MOST_ROWS = 1_048_576
MOST_ITEMS = 1_000_000


class Unreadable(ValueError):
    """Words written here. Text from a library may carry the real path, so it is never printed."""


def xml_part(archive, name):
    try:
        info = archive.getinfo(name)
    except KeyError as exc:
        raise Unreadable("Tài liệu thiếu phần XML.") from exc
    if info.file_size > 10_000_000:
        raise Unreadable(f"Phần XML quá lớn: {name}")
    data = archive.read(info)
    if b"\x00" in data or b"<!DOCTYPE" in data.upper() or b"<!ENTITY" in data.upper():
        raise Unreadable(f"Không hỗ trợ khai báo DTD/entity: {name}")
    return ElementTree.fromstring(data)  # noqa: S314 - DTD/entity bị từ chối ở trên


def slides(archive):
    index = "ppt/presentation.xml"
    if index not in archive.namelist():
        return sorted(
            (n for n in archive.namelist() if re.fullmatch(r"ppt/slides/slide\d+\.xml", n)),
            key=lambda n: int(re.search(r"slide(\d+)", n).group(1)),
        )
    try:
        order = xml_part(archive, index).findall("./{*}sldIdLst/{*}sldId")
        rels = xml_part(archive, "ppt/_rels/presentation.xml.rels")
        targets = {}
        for rel in rels:
            if not rel.get("Type", "").endswith("/slide"):
                continue
            target = posixpath.normpath(posixpath.join("ppt", rel.get("Target", ""))).removeprefix("/")
            if rel.get("TargetMode", "Internal") != "Internal" or not re.fullmatch(
                r"ppt/slides/slide\d+\.xml", target
            ):
                raise Unreadable("Liên kết slide không hợp lệ.")
            targets[rel.attrib["Id"]] = target
        return [targets[next(v for k, v in item.items() if k.endswith("}id"))] for item in order]
    except (KeyError, StopIteration) as exc:
        raise Unreadable("Thiếu liên kết slide.") from exc


def walk(node, closed=None):
    """Duyệt theo thứ tự tài liệu, chỉ lấy một nhánh khi Word lưu nhiều cách thể hiện."""
    waiting = [*reversed(node)]
    while waiting:
        part = waiting.pop()
        if part.tag == CHOICES:
            # mc:Fallback đứng cuối và dùng thẻ thường; lấy mc:Choice khi không có nó hoặc nó chỉ là ảnh.
            branches = [branch for branch in reversed(part) if len(branch)]
            worded = (
                branch for branch in branches if any((t.text or "").strip() for t in branch.iter(WORD + "t"))
            )
            waiting.extend(reversed(next(worded, branches[0] if branches else ())))
        elif part.tag not in SKIPPED:
            yield part
            if part.tag != closed:
                waiting.extend(reversed(part))


def paragraph(node):
    """Ghép chữ của một đoạn; đoạn nằm trong hộp chữ có dòng riêng nên không gộp vào."""
    return "".join(
        (part.text or "") if part.tag == WORD + "t" else BETWEEN.get(part.tag, "")
        for part in walk(node, WORD + "p")
    )


def extract(path, limit):
    suffix = path.suffix.lower()
    rows = []
    if suffix == ".pdf":
        from pypdf import PdfReader
        from pypdf.errors import PyPdfError

        try:
            reader = PdfReader(path)
            for index in range(min(len(reader.pages), limit)):
                rows.append({"page": index + 1, "text": reader.pages[index].extract_text() or ""})
            more = len(reader.pages) > limit
        except PyPdfError as exc:
            raise Unreadable("Không đọc được nội dung PDF.") from exc
    elif suffix in {".xlsx", ".xlsm"}:
        from openpyxl import load_workbook

        with zipfile.ZipFile(path) as archive:
            for part in archive.infolist():
                streamed = part.filename.startswith("xl/worksheets/") or not part.filename.endswith(".xml")
                if part.file_size > MOST_PART and not streamed:
                    raise Unreadable(f"Phần XML quá lớn: {part.filename}")
        # openpyxl để tệp mở khi sổ hỏng, nên tự giữ và tự đóng.
        raw = path.open("rb")
        try:
            book = load_workbook(raw, read_only=True, data_only=False, keep_links=False)
        except BaseException:
            raw.close()
            raise
        more = False
        seen = 0
        try:
            for sheet in book.worksheets:
                # Bỏ vùng dữ liệu ghi trong tệp, để hàng trống không bị độn cho đủ bề rộng.
                sheet.reset_dimensions()
                for number, row in enumerate(sheet.iter_rows(), 1):
                    # Hàng bị nhảy qua có độ rộng 0, mà số hàng do tệp khai, nên chặn cả theo số hàng.
                    seen += len(row)
                    if seen > MOST_CELLS or number > MOST_ROWS:
                        more = True
                        break
                    for cell in row:
                        if cell.value is None:
                            continue
                        if len(rows) == limit:
                            more = True
                            break
                        rows.append({"sheet": sheet.title, "cell": cell.coordinate, "value": cell.value})
                    if more:
                        break
                if more:
                    break
        finally:
            book.close()
            raw.close()
    elif suffix in {".docx", ".pptx"}:
        with zipfile.ZipFile(path) as archive:
            names = ["word/document.xml"] if suffix == ".docx" else slides(archive)
            for name in names[:limit]:
                root = xml_part(archive, name)
                if suffix == ".docx":
                    found = (part for part in walk(root) if part.tag == WORD + "p")
                    for number, node in enumerate(found, 1):
                        value = paragraph(node)
                        if value.strip():
                            rows.append({"paragraph": number, "text": value})
                            if len(rows) > limit:
                                break
                else:
                    value = "\n".join(
                        t.text or ""
                        for t in root.iter("{http://schemas.openxmlformats.org/drawingml/2006/main}t")
                    )
                    rows.append({"slide_part": name, "text": value})
        more = len(rows) > limit or len(names) > limit
        rows = rows[:limit]
    else:
        raise Unreadable("Chỉ hỗ trợ PDF, DOCX, XLSX, XLSM và PPTX")
    return rows, more


class Refused(Exception):
    """One answer for a missing file, a foreign path and a missing grant."""


@contextmanager
def permitted(name):
    """Yield the pinned file, its name inside x-workspaces and a check to repeat before publishing anything."""
    from xmcp import xdata
    from xmcp.config import data_dir
    from xmcp.memory import Memory

    def check():
        try:
            reader.check_read(scope)
            if xdata.configured_root() != vault or xdata.identity(root) != vault[2]:
                raise Refused
        except (OSError, ValueError, sqlite3.Error):
            raise Refused from None

    with ExitStack() as held:
        try:
            vault = xdata.configured_root()
            root = vault[0]
            if Path(name).is_absolute():
                name = str(Path(name).relative_to(root))
            names = xdata.parts(name)
            scope = xdata.scope_of(names)
            # Cùng danh tính chỉ đọc với trợ lý cục bộ, nên thu hồi một lần là đóng cả hai đường.
            reader = Memory(data_dir() / "memory", "qwen-local", restrict_xdata=True)
            check()
            path = root.joinpath(*names)
            held.enter_context(xdata.pin(path))
            if path.resolve(strict=True) != path:
                raise Refused
        except (OSError, ValueError, sqlite3.Error):
            raise Refused from None
        yield path, "/".join(names), check


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("file", help="đường dẫn trong x-workspaces, ví dụ Projects/DA01/bảng.xlsx")
    parser.add_argument("--limit", type=int, default=20)
    args = parser.parse_args()
    if not 1 <= args.limit <= MOST_ITEMS:
        parser.error(f"--limit phải từ 1 đến {MOST_ITEMS}")
    try:
        with permitted(args.file) as (path, name, check):
            with path.open("rb") as stream:
                digest = hashlib.file_digest(stream, "sha256").hexdigest()
            rows, more = extract(path, args.limit)
            with path.open("rb") as stream:
                if hashlib.file_digest(stream, "sha256").hexdigest() != digest:
                    raise Unreadable("Nguồn thay đổi khi trích xuất.")
            found = json.dumps(
                {"file": name, "sha256": digest, "truncated": more, "items": rows},
                ensure_ascii=False,
                default=str,
            )
            check()
        print(found)
        return 0
    except Refused:
        why = "tệp không có trong x-workspaces hoặc chưa được cấp quyền đọc."
    except Unreadable as exc:
        why = str(exc)
    except ImportError as exc:
        why = f"thiếu thư viện {exc.name}."
    except OSError:
        why = "không đọc được tệp."
    except KeyError:
        why = "tệp Office thiếu phần bắt buộc."
    except zlib.error:
        why = "dữ liệu nén bị hỏng."
    except RecursionError:
        why = "không đọc được nội dung tệp."
    except RuntimeError:  # zipfile báo tệp có mật khẩu và kiểu nén lạ bằng RuntimeError.
        why = "tệp có mật khẩu hoặc kiểu nén chưa hỗ trợ."
    except Exception:  # Thư viện ném đủ loại lỗi với tệp hỏng; traceback cũng có đường dẫn thật.
        why = "không đọc được nội dung tệp."
    print(f"Không thể trích xuất: {why}", file=sys.stderr)
    return 1


if __name__ == "__main__":
    # Python 3.13 trên Windows ghi ra ống bằng bảng mã của máy nên hỏng với tiếng Việt; PDF còn có thể chứa nửa ký tự.
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", errors="replace")
    raise SystemExit(main())
