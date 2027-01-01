"""Local desktop binding for project data. Never accept a root from a client."""

import ctypes
import json
import os
import re
import stat
import sys
from collections.abc import Iterator
from contextlib import ExitStack, contextmanager
from pathlib import Path
from uuid import UUID


def location_file() -> Path:
    if sys.platform != "win32":
        raise ValueError("X-Data cần tài khoản Windows.")
    folder = ctypes.create_unicode_buffer(260)
    if ctypes.WinDLL("shell32").SHGetFolderPathW(None, 28, None, 0, folder) or not folder.value:
        raise ValueError("Không có cấu hình X-Data.")
    return Path(folder.value) / "X-Enterprise" / "XData" / "xdata-location.json"


def identity(path: Path) -> str:
    info = path.lstat()
    # Desktop uses BY_HANDLE_FILE_INFORMATION: DWORD volume and two DWORD file index fields.
    return f"{info.st_dev & 0xFFFFFFFF:08X}-{info.st_ino & 0xFFFFFFFFFFFFFFFF:016X}"


def unique_keys(pairs: list[tuple[str, object]]) -> dict[str, object]:
    result = dict(pairs)
    if len(result) != len(pairs):
        raise ValueError
    return result


def plain(path: Path, *, directory: bool = False) -> bool:
    try:
        info = path.lstat()
    except OSError:
        return False
    if getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT:
        return False
    if directory:
        return stat.S_ISDIR(info.st_mode)
    return stat.S_ISREG(info.st_mode) and info.st_nlink == 1


@contextmanager
def pin(path: Path, *, directory: bool = False) -> Iterator[None]:
    """Hold each component without sharing write/delete while consuming it."""
    with ExitStack() as stack:
        for component in [*reversed(path.parents), path]:
            if sys.platform == "win32":
                kernel = ctypes.WinDLL("kernel32", use_last_error=True)
                create = kernel.CreateFileW
                create.argtypes = [
                    ctypes.c_wchar_p,
                    ctypes.c_uint32,
                    ctypes.c_uint32,
                    ctypes.c_void_p,
                    ctypes.c_uint32,
                    ctypes.c_uint32,
                    ctypes.c_void_p,
                ]
                create.restype = ctypes.c_void_p
                # FILE_READ_ATTRIBUTES, FILE_SHARE_READ, OPEN_EXISTING, no reparse traversal.
                handle = create(str(component), 0x80, 1, None, 3, 0x02200000, None)
                if handle == ctypes.c_void_p(-1).value:
                    raise ValueError("Không thể giữ phạm vi X-Data.")
                stack.callback(kernel.CloseHandle, ctypes.c_void_p(handle))
            if not plain(component, directory=directory or component != path):
                raise ValueError("Không thể giữ phạm vi X-Data.")
        yield


def walk(root: Path, depth: int = 0) -> Iterator[tuple[Path, list[str], list[str]]]:
    """Keep parents pinned across descent and never enumerate a redirected child."""
    with pin(root, directory=True):
        folders, files = [], []
        for child in root.iterdir():
            if child.name.startswith("."):
                continue
            if depth < 10 and plain(child, directory=True):
                folders.append(child.name)
            elif plain(child):
                files.append(child.name)
        yield root, folders, files
        for name in folders:
            yield from walk(root / name, depth + 1)


def configured_root() -> tuple[Path, str, str]:
    try:
        config = location_file()
        with pin(config):
            if config.stat().st_size > 65536:
                raise ValueError
            data = json.loads(config.read_text(encoding="utf8"), object_pairs_hook=unique_keys)
        root = Path(data["Path"])
        generation = data["Generation"]
        uid = UUID(data["Id"])
        schema = data.get("Schema", 1)
        if (
            type(schema) is not int
            or schema != 1
            or type(generation) is not int
            or not 1 <= generation <= 2147483647
            or not uid.int
            or not root.is_absolute()
            or root.name.casefold() != "x-data"
            or ".." in root.parts
            or (os.name == "nt" and len(root.drive) != 2)
        ):
            raise ValueError
        if sys.platform == "win32":
            kernel = ctypes.WinDLL("kernel32", use_last_error=True)
            fs = ctypes.create_unicode_buffer(32)
            if (
                kernel.GetDriveTypeW(root.anchor) != 3
                or not kernel.GetVolumeInformationW(root.anchor, None, 0, None, None, None, fs, len(fs))
                or fs.value != "NTFS"
            ):
                raise ValueError
        return root, f"{uid.hex}:{generation}", str(data["Identity"])
    except (OSError, ValueError, KeyError, TypeError, AttributeError, RecursionError):
        raise ValueError("Phạm vi X-Data không khả dụng.") from None


@contextmanager
def project_root() -> Iterator[Path]:
    with pin(location_file()):
        root, stamp, expected = configured_root()
        projects = root / "Projects"
        with pin(projects, directory=True):
            if identity(root) != expected or projects.resolve(strict=True) != projects:
                raise ValueError("Kho X-Data không khớp.")
            yield projects
            if configured_root() != (root, stamp, expected):
                raise ValueError("Kho X-Data đã thay đổi.")


def binding(scope: str, folder: Path | None) -> str:
    """Only the exact registered project or office directory can back a scope."""
    if scope == "global" and folder is None:
        return ""
    try:
        root, stamp, root_id = configured_root()
        if scope == "office":
            expected = root / "Office"
        elif re.fullmatch(r"projects/[\w-]{1,64}", scope):
            expected = root / "Projects" / scope[9:]
        else:
            raise ValueError
        if folder != expected or any(
            not plain(p, directory=True) for p in [*reversed(expected.parents), expected]
        ):
            raise ValueError
        if identity(root) != root_id or folder.resolve(strict=True) != expected:
            raise ValueError
        return f"{stamp}:{identity(root)}:{identity(expected)}"
    except (OSError, ValueError, KeyError, TypeError, AttributeError, RecursionError):
        raise ValueError("Phạm vi X-Data không khả dụng.") from None
