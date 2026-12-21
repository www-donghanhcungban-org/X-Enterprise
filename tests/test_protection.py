"""Storage portability and DPAPI buffer ownership on every supported test host."""

import ctypes
import unittest
from typing import Any
from unittest.mock import Mock, patch

from xmcp import protection


class ProtectionTest(unittest.TestCase):
    def test_non_windows_reads_only_sqlite_images(self) -> None:
        data = b"SQLite format 3\x00example"
        with patch("sys.platform", "linux"):
            self.assertEqual(protection.protect(data), data)
            self.assertEqual(protection.protect(data, decrypt=True), data)
            with self.assertRaisesRegex(ValueError, "Windows"):
                protection.protect(b"unrecognized", decrypt=True)

    def test_dpapi_failure_does_not_return_input(self) -> None:
        crypt, kernel = Mock(), Mock()
        crypt.CryptUnprotectData.return_value = 0
        with (
            patch("sys.platform", "win32"),
            patch.object(ctypes, "WinDLL", create=True, side_effect=[crypt, kernel]),
            self.assertRaisesRegex(ValueError, "DPAPI"),
        ):
            protection.protect(b"damaged", decrypt=True)
        kernel.LocalFree.assert_not_called()

    def test_dpapi_copies_and_clears_native_output_before_release(self) -> None:
        crypt, kernel = Mock(), Mock()
        buffer = ctypes.create_string_buffer(b"abc")

        def transform(*args: Any) -> int:
            self.assertEqual(args[5], 1)
            out = ctypes.cast(args[6], ctypes.POINTER(protection._Blob)).contents
            out.size = 3
            out.data = ctypes.addressof(buffer)
            return 1

        def release(address: int) -> None:
            self.assertEqual(address, ctypes.addressof(buffer))
            self.assertEqual(buffer.raw, bytes(4))

        kernel.LocalFree.side_effect = release
        for decrypt in (False, True):
            buffer.value = b"abc"
            operation = crypt.CryptUnprotectData if decrypt else crypt.CryptProtectData
            operation.side_effect = transform
            with (
                self.subTest(decrypt=decrypt),
                patch("sys.platform", "win32"),
                patch.object(ctypes, "WinDLL", create=True, side_effect=[crypt, kernel]),
            ):
                self.assertEqual(protection.protect(b"input", decrypt=decrypt), b"abc")
                operation.assert_called_once()
        self.assertEqual(kernel.LocalFree.call_count, 2)
