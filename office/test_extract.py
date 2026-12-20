"""Kiểm vị trí nguồn và từ chối XML có DTD trong tài liệu Office."""

import io
import unittest
import zipfile
from pathlib import Path
from unittest.mock import patch

from extract import extract


def archive(entries):
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w") as output:
        for name, data in entries.items():
            output.writestr(name, data)
    buffer.seek(0)
    return buffer


class ExtractionTests(unittest.TestCase):
    def test_presentation_order_overrides_file_names(self):
        data = archive(
            {
                "ppt/presentation.xml": '<p xmlns:r="urn:rel"><sldIdLst><sldId r:id="b"/><sldId r:id="a"/></sldIdLst></p>',
                "ppt/_rels/presentation.xml.rels": '<rels><r Id="a" Type="x/slide" Target="slides/slide1.xml"/><r Id="b" Type="x/slide" Target="/ppt/slides/slide2.xml"/></rels>',
                "ppt/slides/slide1.xml": "<invalid>",
                "ppt/slides/slide2.xml": "<p/>",
            }
        )
        original = zipfile.ZipFile
        with patch("extract.zipfile.ZipFile", side_effect=lambda _: original(data)):
            rows, more = extract(Path("source.pptx"), 1)
        self.assertEqual(rows[0]["slide_part"], "ppt/slides/slide2.xml")
        self.assertTrue(more)

    def test_word_positions_and_limit(self):
        content = b'<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>A</w:t></w:r></w:p><w:p><w:r><w:t>B</w:t></w:r></w:p></w:body></w:document>'
        data = archive({"word/document.xml": content})
        original = zipfile.ZipFile
        with patch("extract.zipfile.ZipFile", side_effect=lambda _: original(data)):
            rows, more = extract(Path("source.docx"), 1)
        self.assertEqual(rows, [{"paragraph": 1, "text": "A"}])
        self.assertTrue(more)

    def test_powerpoint_orders_slide_parts_numerically(self):
        def slide(value):
            return f'<a:p xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><a:t>{value}</a:t></a:p>'

        data = archive({"ppt/slides/slide10.xml": slide("ten"), "ppt/slides/slide2.xml": slide("two")})
        original = zipfile.ZipFile
        with patch("extract.zipfile.ZipFile", side_effect=lambda _: original(data)):
            rows, more = extract(Path("source.pptx"), 1)
        self.assertEqual(rows[0]["text"], "two")
        self.assertTrue(more)

    def test_slide_after_limit_is_never_parsed(self):
        data = archive({"ppt/slides/slide1.xml": "<p/>", "ppt/slides/slide2.xml": "<invalid>"})
        original = zipfile.ZipFile
        with patch("extract.zipfile.ZipFile", side_effect=lambda _: original(data)):
            rows, more = extract(Path("source.pptx"), 1)
        self.assertTrue(more)
        self.assertEqual(len(rows), 1)

    def test_word_rejects_dtd(self):
        data = archive({"word/document.xml": b'<!DOCTYPE x [<!ENTITY x "value">]><x>&x;</x>'})
        original = zipfile.ZipFile
        with patch("extract.zipfile.ZipFile", side_effect=lambda _: original(data)):
            with self.assertRaises(ValueError):
                extract(Path("source.docx"), 1)


if __name__ == "__main__":
    unittest.main()
