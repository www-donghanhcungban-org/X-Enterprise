"""Protect memory contents with Windows DPAPI CurrentUser. No machine-wide keys."""

import ctypes
import sys


class _Blob(ctypes.Structure):
    _fields_ = [("size", ctypes.c_uint32), ("data", ctypes.c_void_p)]


def protect(data: bytes, *, decrypt: bool = False) -> bytes:
    if sys.platform != "win32":
        if decrypt and not data.startswith(b"SQLite format 3\x00"):
            raise ValueError("Cần tài khoản Windows tạo kho này.")
        return data
    crypt = ctypes.WinDLL("crypt32", use_last_error=True)
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    fn = crypt.CryptUnprotectData if decrypt else crypt.CryptProtectData
    blobptr = ctypes.POINTER(_Blob)
    fn.argtypes = [
        blobptr,
        ctypes.c_void_p,
        blobptr,
        ctypes.c_void_p,
        ctypes.c_void_p,
        ctypes.c_uint32,
        blobptr,
    ]
    fn.restype = ctypes.c_int
    kernel.LocalFree.argtypes = [ctypes.c_void_p]
    kernel.LocalFree.restype = ctypes.c_void_p
    buf = ctypes.create_string_buffer(data)
    source = _Blob(len(data), ctypes.addressof(buf))
    out = _Blob()
    # CRYPTPROTECT_UI_FORBIDDEN, never CRYPTPROTECT_LOCAL_MACHINE.
    if not fn(ctypes.byref(source), None, None, None, None, 1, ctypes.byref(out)):
        raise ValueError("DPAPI không xử lý được kho. Kiểm tra tài khoản Windows và tính toàn vẹn.")
    try:
        return ctypes.string_at(out.data, out.size)
    finally:
        ctypes.memset(out.data, 0, out.size)
        kernel.LocalFree(out.data)
