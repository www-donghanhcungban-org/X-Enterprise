"""Trích chỉ mục tài liệu cục bộ, không sửa nguồn."""

import argparse
import hashlib
import json
import posixpath
import re
import sys
import zipfile
from pathlib import Path
from xml.etree import ElementTree


def xml_part(archive, name):
    try:
        info = archive.getinfo(name)
    except KeyError as exc:
        raise ValueError("Tài liệu thiếu phần XML.") from exc
    if info.file_size > 10_000_000:
        raise ValueError(f"Phần XML quá lớn: {name}")
    data = archive.read(info)
    if b"\x00" in data or b"<!DOCTYPE" in data.upper() or b"<!ENTITY" in data.upper():
        raise ValueError(f"Không hỗ trợ khai báo DTD/entity: {name}")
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
                raise ValueError("Liên kết slide không hợp lệ.")
            targets[rel.attrib["Id"]] = target
        return [targets[next(v for k, v in item.items() if k.endswith("}id"))] for item in order]
    except (KeyError, StopIteration) as exc:
        raise ValueError("Thiếu liên kết slide.") from exc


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
            raise ValueError("Không đọc được nội dung PDF.") from exc
    elif suffix in {".xlsx", ".xlsm"}:
        from openpyxl import load_workbook

        book = load_workbook(path, read_only=True, data_only=False, keep_links=False)
        more = False
        try:
            for sheet in book.worksheets:
                for row in sheet.iter_rows():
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
    elif suffix in {".docx", ".pptx"}:
        with zipfile.ZipFile(path) as archive:
            names = ["word/document.xml"] if suffix == ".docx" else slides(archive)
            for name in names[:limit]:
                root = xml_part(archive, name)
                if suffix == ".docx":
                    paragraphs = root.findall(
                        ".//{http://schemas.openxmlformats.org/wordprocessingml/2006/main}p"
                    )
                    for number, p in enumerate(paragraphs, 1):
                        value = "".join(
                            t.text or ""
                            for t in p.iter("{http://schemas.openxmlformats.org/wordprocessingml/2006/main}t")
                        )
                        if value:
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
        raise ValueError("Chỉ hỗ trợ PDF, DOCX, XLSX, XLSM và PPTX")
    return rows, more


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("file", type=Path)
    parser.add_argument("--limit", type=int, default=20)
    args = parser.parse_args()
    if args.limit < 1:
        parser.error("--limit phải lớn hơn 0")
    try:
        with args.file.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        rows, more = extract(args.file, args.limit)
        with args.file.open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != digest:
                raise ValueError("Nguồn thay đổi khi trích xuất")
        print(
            json.dumps(
                {"file": str(args.file), "sha256": digest, "truncated": more, "items": rows},
                ensure_ascii=False,
                default=str,
            )
        )
    except (OSError, ValueError, ImportError, zipfile.BadZipFile, ElementTree.ParseError) as exc:
        print(f"Không thể trích xuất: {exc}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
