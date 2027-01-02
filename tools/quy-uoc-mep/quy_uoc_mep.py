"""Quy ước MEP: bản chung (trong repo) + phần riêng của từng dự án (ngoài repo).

    python quy_uoc_mep.py tao --ma DA01 --dich D:\\DuAn\\DA01 [--che-do ke-thua|sao-chep]
    python quy_uoc_mep.py gop --du-an D:\\DuAn\\DA01\\du-an.json     # in quy tắc nhận diện sau khi gộp
    python quy_uoc_mep.py tien-do|xong|xong-nhom|cong ...                 # cổng kiểm trước khi bóc (QUY-TRINH-BOC-KL.md)
    python quy_uoc_mep.py kiem [--du-an D:\\DuAn\\DA01\\du-an.json]  # kiểm tên hệ, tên layer, khóa lạ

Không cần AutoCAD; chỉ dùng thư viện chuẩn (Python >= 3.9). Giải thích ở README.md cùng thư mục.
"""
import argparse
import copy
import datetime
import glob
import hashlib
import json
import math
import os
import re
import shutil
import subprocess
import sys

GOC = os.path.dirname(os.path.abspath(__file__))
CHUNG = os.path.join(GOC, "chung")
KHO = os.path.join(os.path.dirname(os.path.dirname(GOC)), "src", "xmcp", "data", "kho_block_mep")
QUY_TAC_CHUNG = os.path.join(KHO, "quy-tac.json")
MAU = os.path.join(GOC, "mau")
THU_VIEN = os.path.join(CHUNG, "thu-vien-hvac.json")
FILE_CHUNG = ("QUY-UOC.md", "QUY-TRINH-BOC-KL.md", "he-thong.json", "loai-phu-kien.json",
              "thu-vien-hvac.json", "quy-trinh-boc.json")
FILE_TIEN_DO = "tien-do-boc.json"
KHOA_DU_AN = {"_ghi_chu", "ma_du_an", "ten", "ke_thua", "he_thong_dung", "cao_do_tang",
              "quy_uoc_rieng", "ghi_de", "dwg", "nhom_boc"}
KHOA_GHI_DE = {"quy_tac", "he_thong", "loai"}


def doc_json(path):
    with open(path, encoding="utf8") as f:
        return json.load(f)


def ghi_json(path, data):
    with open(path, "w", encoding="utf8") as f:
        json.dump(data, f, ensure_ascii=False, indent=2)
        f.write("\n")


def gop(goc, ghi_de):
    """Trộn `ghi_de` lên bản sao của `goc`.

    - dict: trộn sâu.
    - khóa "+x" với danh sách: nối thêm vào `x` (bỏ trùng).
    - khóa "-x" với danh sách: bỏ các phần tử/khóa đó khỏi `x` (x là danh sách hoặc dict).
    - còn lại: giá trị mới thay giá trị cũ.
    """
    kq = copy.deepcopy(goc)
    for k, v in ghi_de.items():
        if k.startswith("_"):
            continue
        if k.startswith("+") and isinstance(v, list):
            cu = kq.setdefault(k[1:], [])
            kq[k[1:]] = cu + [x for x in v if x not in cu]
        elif k.startswith("-") and isinstance(v, list):
            cu = kq.get(k[1:])
            if isinstance(cu, list):
                kq[k[1:]] = [x for x in cu if x not in v]
            elif isinstance(cu, dict):
                kq[k[1:]] = {a: b for a, b in cu.items() if a not in v}
        elif isinstance(v, dict) and isinstance(kq.get(k), dict):
            kq[k] = gop(kq[k], v)
        else:
            kq[k] = copy.deepcopy(v)
    return kq


def phien_ban(thu_muc, quy_tac):
    """Mã ngắn của nội dung bản chung, để biết dự án đang theo phiên bản nào."""
    h = hashlib.sha256()
    for ten in FILE_CHUNG:
        with open(os.path.join(thu_muc, ten), "rb") as f:
            h.update(f.read().replace(b"\r\n", b"\n"))
    with open(quy_tac, "rb") as f:
        h.update(f.read().replace(b"\r\n", b"\n"))
    return h.hexdigest()[:12]


def bo_chung(du_an=None, du_an_path=None):
    """Đường dẫn các file chung mà dự án đang dùng. Mặc định là bản trong repo."""
    thu_muc, quy_tac = CHUNG, QUY_TAC_CHUNG
    if du_an:
        p = (du_an.get("ke_thua") or {}).get("chung")
        if p and du_an_path and not os.path.isabs(p):
            p = os.path.join(os.path.dirname(os.path.abspath(du_an_path)), p)
        if p and os.path.isdir(p):
            thu_muc = p
            snap = os.path.join(p, "quy-tac.json")
            quy_tac = snap if os.path.isfile(snap) else QUY_TAC_CHUNG
    return {"thu_muc": thu_muc, "quy_tac": quy_tac,
            "he_thong": os.path.join(thu_muc, "he-thong.json"),
            "loai": os.path.join(thu_muc, "loai-phu-kien.json"),
            "quy_trinh": os.path.join(thu_muc, "quy-trinh-boc.json")}


def tai_du_an(path):
    du_an = doc_json(path)
    return du_an, bo_chung(du_an, path)


def gop_quy_tac(du_an_path=None):
    """Quy tắc nhận diện đã gộp: bản chung + ghi đè của dự án (nếu có)."""
    if not du_an_path:
        return doc_json(QUY_TAC_CHUNG)
    du_an, chung = tai_du_an(du_an_path)
    return gop(doc_json(chung["quy_tac"]), (du_an.get("ghi_de") or {}).get("quy_tac") or {})


def ten_layer_hop_le(ten, ma_he):
    """Tên layer/block theo quy ước: Hệ-PK-Loại[-Cỡ], Hệ-ONG-Cỡ hoặc ống kéo giãn Hệ-ONG-Kiểu-KEO."""
    he = "|".join(sorted(ma_he))
    m = re.match(r"^(%s)-(PK|ONG)((?:-[A-Za-z0-9.]+)+)$" % he, ten)
    if not m:
        return False
    doan = m.group(3).split("-")[1:]
    return m.group(2) != "ONG" or len(doan) == 1 or (len(doan) == 2 and doan[1] == "KEO")


def goi_y_ten(ten, thu_vien=None):
    """Gợi ý loại cho một tên block lạ, theo thư viện từ vựng (thu-vien-hvac.json).

    Trả về dòng từ vựng đầu tiên khớp (dict có he, loai, nhom, mo_ta, ghi_chu) hoặc None.
    Đây chỉ là gợi ý theo tên; cỡ và góc vẫn phải đọc từ hình học.
    """
    tv = thu_vien if thu_vien is not None else doc_json(THU_VIEN)
    for r in tv["ten_block"]:
        if re.search(r["mau"], ten, re.IGNORECASE):
            return r
    return None


def kiem(du_an_path=None):
    """Danh sách lỗi/cảnh báo (rỗng là sạch)."""
    loi = []
    du_an, chung = (tai_du_an(du_an_path) if du_an_path else ({}, bo_chung()))
    he = doc_json(chung["he_thong"])["he_thong"]
    loai = doc_json(chung["loai"])["loai"]
    for ma, v in he.items():
        if not re.match(r"^[A-Z]{2}$", ma):
            loi.append("hệ '%s' phải là 2 chữ HOA" % ma)
        if v.get("trang_thai") not in ("dang-dung", "du-phong"):
            loi.append("hệ %s: trang_thai phải là dang-dung hoặc du-phong" % ma)
    for ma, v in loai.items():
        if not re.match(r"^[A-Z0-9]+(-[A-Z0-9]+)*$", ma):
            loi.append("loại '%s' sai mẫu tên" % ma)
        if not v.get("ten") or not v.get("dvt"):
            loi.append("loại %s thiếu ten hoặc dvt" % ma)
    if os.path.isfile(chung["quy_trinh"]):
        loi += kiem_quy_trinh(doc_json(chung["quy_trinh"]))
    if os.path.isfile(THU_VIEN):
        for i, r in enumerate(doc_json(THU_VIEN)["ten_block"]):
            try:
                re.compile(r["mau"])
            except re.error:
                loi.append("thu-vien-hvac: dòng %d có regex hỏng: %s" % (i + 1, r["mau"]))
            if r.get("loai") and r["loai"] not in loai:
                loi.append("thu-vien-hvac: loại '%s' không có trong loai-phu-kien.json" % r["loai"])
            if r.get("he") and r["he"] not in he:
                loi.append("thu-vien-hvac: hệ '%s' không có trong he-thong.json" % r["he"])
    # Mọi layer trong danh mục kho phải theo quy ước và dùng hệ có thật.
    dm = os.path.join(KHO, "danh-muc.json")
    if os.path.isfile(dm):
        for r in doc_json(dm)["danh_muc"]:
            if not ten_layer_hop_le(r["ma"], he):
                loi.append("danh mục: '%s' không theo quy ước tên" % r["ma"])
    if du_an_path:
        for k in du_an:
            if k not in KHOA_DU_AN:
                loi.append("du-an.json: khóa lạ '%s'" % k)
        for k in ("ma_du_an", "ke_thua"):
            if not du_an.get(k):
                loi.append("du-an.json: thiếu '%s'" % k)
        for ma in du_an.get("he_thong_dung") or []:
            if ma not in he:
                loi.append("du-an.json: hệ '%s' không có trong he-thong.json" % ma)
        for ma in (du_an.get("nhom_boc") or {}):
            if not ma.startswith("_") and ma not in (du_an.get("he_thong_dung") or []):
                loi.append("du-an.json: nhom_boc có hệ '%s' không nằm trong he_thong_dung" % ma)
        gd = du_an.get("ghi_de") or {}
        for k in gd:
            if k not in KHOA_GHI_DE and not k.startswith("_"):
                loi.append("ghi_de: khóa lạ '%s'" % k)
        qt = (gd.get("quy_tac") or {})
        for ten in (qt.get("theo_ten") or {}).values():
            if not ten_layer_hop_le(ten, he):
                loi.append("ghi_de.quy_tac.theo_ten: '%s' không theo quy ước tên" % ten)
        p = (du_an.get("ke_thua") or {}).get("chung")
        if p and not os.path.isdir(p if os.path.isabs(p) else os.path.join(
                os.path.dirname(os.path.abspath(du_an_path)), p)):
            loi.append("ke_thua.chung: không thấy thư mục '%s' (đang dùng bản trong repo)" % p)
    return loi


def goc_git(duong_dan):
    """Gốc của kho git gần nhất chứa thư mục, None khi không nằm trong kho git nào."""
    p = os.path.abspath(duong_dan)
    while True:
        if os.path.exists(os.path.join(p, ".git")):
            return p
        cha = os.path.dirname(p)
        if cha == p:
            return None
        p = cha


def trong_repo(duong_dan):
    """Thư mục có nằm trong một kho git không, kể cả khi tới đó qua liên kết (dữ liệu dự án thật không được để ở đó)."""
    return bool(goc_git(duong_dan) or goc_git(os.path.realpath(duong_dan)))


def trong_kho_duoc_che(duong_dan, ten_tep):
    """ADR-0013: thư mục thật nằm ở x-workspaces/projects/<mã> của clone và git bỏ qua mọi tệp sắp tạo."""
    that = os.path.realpath(duong_dan)
    goc = goc_git(that)
    di_qua = goc_git(duong_dan)
    if not goc or (di_qua and os.path.realpath(di_qua) != goc):  # liên kết từ kho git khác
        return False
    phan = os.path.relpath(that, goc).replace("\\", "/").split("/")
    if len(phan) < 3 or [p.casefold() for p in phan[:2]] != ["x-workspaces", "projects"]:
        return False
    # Cổng commit đặt GIT_DIR, GIT_INDEX_FILE cho kho của nó, không phải kho đang hỏi.
    moi_truong = {k: v for k, v in os.environ.items() if not k.upper().startswith("GIT_")}
    hoi = ["/".join(phan + [ten]) for ten in ten_tep]
    try:
        tra = subprocess.run(
            ["git", "-C", goc, "check-ignore", "-z", "--stdin"], input="\0".join(hoi).encode("utf8"),
            capture_output=True, env=moi_truong, timeout=30, check=False,
        ).stdout.decode("utf8", "replace")
    except (OSError, subprocess.TimeoutExpired):
        return False  # không hỏi được git thì không đoán
    return set(hoi) <= set(tra.split("\0"))


def tao_du_an(ma, dich, che_do="ke-thua", cho_phep_trong_repo=False, ten=None, hom_nay=None):
    """Tạo thư mục quy ước riêng cho dự án. Trả về danh sách file đã ghi."""
    if che_do not in ("ke-thua", "sao-chep"):
        raise ValueError("che_do phải là ke-thua hoặc sao-chep")
    if not re.match(r"^[A-Za-z0-9][A-Za-z0-9_-]*$", ma):
        raise ValueError("mã dự án chỉ gồm chữ, số, '-' và '_'")
    dich = os.path.abspath(dich)
    ban_chup = "quy-uoc-chung-%s" % phien_ban(CHUNG, QUY_TAC_CHUNG)
    se_tao = ["du-an.json", "%s.md" % ma, FILE_TIEN_DO]
    se_tao += ["%s/%s" % (ban_chup, t) for t in FILE_CHUNG + ("quy-tac.json",)]
    if trong_repo(dich) and not cho_phep_trong_repo and not trong_kho_duoc_che(dich, se_tao):
        raise ValueError("'%s' nằm trong một kho git; dữ liệu dự án thật phải để ngoài repo, hoặc trong "
                         "x-workspaces/projects/<mã> khi git bỏ qua thư mục đó "
                         "(thêm --cho-phep-trong-repo nếu đây chỉ là dự án mẫu)" % dich)
    f_du_an = os.path.join(dich, "du-an.json")
    if os.path.exists(f_du_an):
        raise ValueError("đã có %s, không ghi đè" % f_du_an)
    os.makedirs(dich, exist_ok=True)
    da = doc_json(os.path.join(MAU, "du-an.sample.json"))
    da["ma_du_an"] = ma
    da["ten"] = ten or ma
    ngay = (hom_nay or datetime.date.today()).isoformat()
    da["ke_thua"] = {"che_do": che_do, "chung": CHUNG, "phien_ban": phien_ban(CHUNG, QUY_TAC_CHUNG), "ngay": ngay}
    da.pop("_ghi_chu", None)
    ghi = []
    if che_do == "sao-chep":
        snap = os.path.join(dich, "quy-uoc-chung-%s" % da["ke_thua"]["phien_ban"])
        os.makedirs(snap, exist_ok=True)
        for ten_f in FILE_CHUNG:
            shutil.copyfile(os.path.join(CHUNG, ten_f), os.path.join(snap, ten_f))
        shutil.copyfile(QUY_TAC_CHUNG, os.path.join(snap, "quy-tac.json"))
        da["ke_thua"]["chung"] = os.path.basename(snap)
        ghi.append(snap)
    ghi_json(f_du_an, da)
    ghi.append(f_du_an)
    with open(os.path.join(MAU, "DU-AN.sample.md"), encoding="utf8") as f:
        md = f.read().replace("{{MA}}", ma).replace("{{TEN}}", ten or ma).replace("{{NGAY}}", ngay)
    f_md = os.path.join(dich, "%s.md" % ma)
    with open(f_md, "w", encoding="utf8") as f:
        f.write(md)
    ghi.append(f_md)
    return ghi


# ---------------------------------------------------------------- cổng kiểm trước khi bóc

def sha256_tep(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for khoi in iter(lambda: f.read(1 << 20), b""):
            h.update(khoi)
    return h.hexdigest()


def _so(v):
    """Chuỗi -> số nếu được (giữ nguyên nếu không)."""
    if isinstance(v, (int, float)):
        return v
    try:
        f = float(str(v).replace(",", "."))
    except ValueError:
        return v
    if not math.isfinite(f):
        return v  # nan, inf không đổi sang số nguyên được; _loi_vo_han báo cho người dùng
    return int(f) if f == int(f) else f


def _loi_vo_han(so_lieu):
    """Số liệu ghi là nan hoặc inf: so sánh với chúng không có nghĩa."""
    loi = []
    for k, v in so_lieu.items():
        try:
            f = float(str(v).replace(",", "."))
        except ValueError:
            continue
        if not math.isfinite(f):
            loi.append("số liệu '%s' phải là số hữu hạn, đang là '%s'" % (k, v))
    return loi


def doc_quy_trinh(du_an_path=None):
    chung = bo_chung(*(tai_du_an(du_an_path) if du_an_path else (None, None)))
    return doc_json(chung["quy_trinh"])


def duong_dan_tien_do(du_an_path):
    return os.path.join(os.path.dirname(os.path.abspath(du_an_path)), FILE_TIEN_DO)


def tai_tien_do(du_an_path):
    f = duong_dan_tien_do(du_an_path)
    if os.path.isfile(f):
        return doc_json(f)
    return {"he": {}, "chung": {}, "dwg": {}}


def khoi_tao_tien_do(du_an_path, dwg=None):
    """Tạo (hoặc cập nhật) file tiến độ; ghi đường dẫn bản vẽ nếu có."""
    td = tai_tien_do(du_an_path)
    if dwg:
        if not os.path.isfile(dwg):
            raise ValueError("không thấy bản vẽ '%s'" % dwg)
        td["dwg"] = {"duong_dan": os.path.abspath(dwg)}
    ghi_json(duong_dan_tien_do(du_an_path), td)
    return td


def _ban_ghi(td, he, spec):
    if spec["pham_vi"] == "chung":
        return td.setdefault("chung", {})
    return td.setdefault("he", {}).setdefault(he, {})


def _tra(td, he, ref, so_lieu):
    """Giá trị của một toán hạng: số hằng, khóa trong số liệu bước này, hoặc 'Bn.khóa' của bước khác."""
    if isinstance(ref, (int, float)):
        return ref
    if ref in so_lieu:
        return _so(so_lieu[ref])
    if "." in ref:
        b, k = ref.split(".", 1)
        for kho in (td.get("he", {}).get(he, {}), td.get("chung", {})):
            if b in kho and k in kho[b].get("so_lieu", {}):
                return _so(kho[b]["so_lieu"][k])
    return _so(ref)


def _so_sanh(a, op, b):
    if not isinstance(a, (int, float)) or not isinstance(b, (int, float)):
        return op == "==" and a == b
    return {"==": a == b, "<=": a <= b, ">=": a >= b, "<": a < b, ">": a > b}[op]


def kiem_ban_ghi(spec, ban_ghi, td, he, thu_muc):
    """Lỗi của một bản ghi bước so với yêu cầu (rỗng là đạt). Kiểm lại file ảnh còn nguyên."""
    loi = []
    sl = ban_ghi.get("so_lieu", {})
    for k in spec.get("so_lieu", []):
        if k not in sl or sl[k] == "":
            loi.append("%s: thiếu số liệu '%s'" % (spec["id"], k))
    loi += ["%s: %s" % (spec["id"], x) for x in _loi_vo_han(sl)]
    if loi:
        return loi
    for dc in spec.get("doi_chieu", []):
        a, b = _tra(td, he, dc["a"], sl), _tra(td, he, dc["b"], sl)
        if not _so_sanh(a, dc["op"], b):
            if dc.get("hoac_ghi_chu") and (ban_ghi.get("ghi_chu") or "").strip():
                continue
            loi.append("%s: %s %s %s không đạt (%s %s %s)%s" % (
                spec["id"], dc["a"], dc["op"], dc["b"], a, dc["op"], b,
                "; ghi lý do vào --ghi-chu nếu chấp nhận" if dc.get("hoac_ghi_chu") else ""))
    anh = ban_ghi.get("anh", [])
    yc = spec.get("anh", {})
    can = yc.get("toi_thieu", 0)
    if yc.get("theo"):
        n = _tra(td, he, yc["theo"], sl)
        if isinstance(n, (int, float)) and not isinstance(n, bool) and n >= 1 and n == int(n):
            can = int(n * yc.get("he_so", 1))
        else:
            # Không đọc được số thì không biết cần mấy ảnh, cho qua là bỏ trống cổng
            loi.append("%s: '%s' phải là số nguyên từ 1 trở lên, đang là %r" % (spec["id"], yc["theo"], n))
    if len(anh) < can:
        loi.append("%s: cần ít nhất %d ảnh bằng chứng, mới có %d" % (spec["id"], can, len(anh)))
    for a in anh:
        p = a["duong_dan"] if os.path.isabs(a["duong_dan"]) else os.path.join(thu_muc, a["duong_dan"])
        if not os.path.isfile(p):
            loi.append("%s: ảnh '%s' không còn" % (spec["id"], a["duong_dan"]))
        elif sha256_tep(p) != a["sha256"]:
            loi.append("%s: ảnh '%s' đã bị thay sau khi ghi" % (spec["id"], a["duong_dan"]))
    if spec.get("chu_ky") and not (ban_ghi.get("nguoi") or "").strip():
        loi.append("%s: cần tên người xác nhận (--nguoi)" % spec["id"])
    return loi


def _them_anh(thu_muc, ds):
    out = []
    mo_rong = []
    for p in ds or []:  # PowerShell không tự mở rộng dấu * cho chương trình ngoài
        mo_rong += sorted(glob.glob(p)) if any(c in p for c in "*?") else [p]
    for p in mo_rong:
        full = p if os.path.isabs(p) else os.path.join(os.getcwd(), p)
        if not os.path.isfile(full) or os.path.getsize(full) == 0:
            raise ValueError("ảnh '%s' không có hoặc rỗng" % p)
        try:
            rel = os.path.relpath(full, thu_muc)
        except ValueError:  # khác ổ đĩa
            rel = full
        out.append({"duong_dan": rel, "sha256": sha256_tep(full)})
    return out


def _tim_buoc(qt, ma):
    for s in qt["buoc"]:
        if s["id"] == ma:
            return s
    raise ValueError("không có bước '%s' (có: %s)" % (ma, ", ".join(s["id"] for s in qt["buoc"])))


def _dung_he(he, du_an, qt):
    ds = du_an.get("he_thong_dung") or []
    if he not in ds:
        raise ValueError("hệ '%s' không nằm trong he_thong_dung của dự án (%s)" % (he, ", ".join(ds)))


def cac_buoc_truoc(qt, ma):
    """Các bước phải xong trước bước `ma`, theo thứ tự quy trình."""
    ids = [s["id"] for s in qt["buoc"]]
    return ids[:ids.index(ma)]


def kiem_cong(du_an_path, he, buoc, giao=False):
    """Cổng kiểm: danh sách lỗi cản việc làm `buoc` cho hệ `he` (rỗng là được qua).

    giao=True là cổng giao khối lượng: mọi bước đã xong và bản vẽ chưa đổi từ lúc xác nhận (B5).
    """
    du_an = doc_json(du_an_path)
    qt = doc_quy_trinh(du_an_path)
    _dung_he(he, du_an, qt)
    td = tai_tien_do(du_an_path)
    thu_muc = os.path.dirname(os.path.abspath(du_an_path))
    loi = []
    dich = qt["buoc"][-1]["id"] if giao else buoc
    truoc = [s["id"] for s in qt["buoc"]] if giao else cac_buoc_truoc(qt, buoc)
    for ma in truoc:
        spec = _tim_buoc(qt, ma)
        br = _ban_ghi(td, he, spec).get(ma)
        if not br or not br.get("xong"):
            loi.append("%s chưa xong: %s" % (ma, spec["ten"]))
            continue
        loi += kiem_ban_ghi(spec, br, td, he, thu_muc)
        if spec.get("theo_nhom"):
            loi += _loi_nhom(du_an, td, he, spec, thu_muc, can_xong=True)
    if giao and not loi:
        br = td["he"][he][dich]
        duong = (td.get("dwg") or {}).get("duong_dan") or du_an.get("dwg")
        if not duong or not os.path.isfile(duong):
            loi.append("không đọc được bản vẽ để so dấu SHA-256 (khai --dwg ở lệnh tien-do)")
        elif br.get("dwg_sha256") != sha256_tep(duong):
            loi.append("BẢN VẼ ĐÃ ĐỔI sau khi xác nhận %s; phải kiểm lại các bước liên quan" % dich)
    return loi


def _loi_nhom(du_an, td, he, spec, thu_muc, can_xong):
    ds = (du_an.get("nhom_boc") or {}).get(he) or []
    loi = []
    if not ds:
        return ["%s: du-an.json chưa khai nhom_boc cho hệ %s" % (spec["id"], he)]
    nh = td.get("he", {}).get(he, {}).get("nhom", {})
    dang_thieu = False
    for ten in ds:
        r = nh.get(ten)
        if not r or not r.get("xong"):
            dang_thieu = True
            if can_xong:
                loi.append("%s: nhóm %s chưa bóc xong" % (spec["id"], ten))
        elif dang_thieu:
            loi.append("%s: nhóm %s bóc trước khi xong nhóm đứng trước" % (spec["id"], ten))
    return loi


def ghi_nhom(du_an_path, he, nhom, so_lieu, anh=None, ghi_chu="", nguoi=""):
    """Ghi một nhóm của B4 là đã bóc xong. Trả về danh sách lỗi (rỗng là đã ghi)."""
    du_an = doc_json(du_an_path)
    qt = doc_quy_trinh(du_an_path)
    _dung_he(he, du_an, qt)
    ds = (du_an.get("nhom_boc") or {}).get(he) or []
    if nhom not in ds:
        raise ValueError("nhóm '%s' không có trong nhom_boc[%s] (%s)" % (nhom, he, ", ".join(ds) or "chưa khai"))
    loi = kiem_cong(du_an_path, he, "B4")
    if loi:
        return ["chưa được bóc: " + x for x in loi]
    td = tai_tien_do(du_an_path)
    thu_muc = os.path.dirname(os.path.abspath(du_an_path))
    nh = td.setdefault("he", {}).setdefault(he, {}).setdefault("nhom", {})
    for ten in ds[:ds.index(nhom)]:
        if not nh.get(ten, {}).get("xong"):
            return ["phải bóc xong nhóm %s trước nhóm %s" % (ten, nhom)]
    for k in ("tong", "don_vi", "so_dong", "da_danh_dau"):
        if k not in so_lieu or so_lieu[k] == "":
            return ["thiếu số liệu '%s'" % k]
    if loi := _loi_vo_han(so_lieu):
        return loi
    anh_ghi = _them_anh(thu_muc, anh)
    if not anh_ghi:
        return ["cần ít nhất 1 ảnh bằng chứng (ảnh nhóm đã tô màu 'đã bóc')"]
    nh[nhom] = {"xong": True, "ngay": datetime.date.today().isoformat(), "so_lieu": so_lieu,
                "anh": anh_ghi, "ghi_chu": ghi_chu, "nguoi": nguoi}
    ghi_json(duong_dan_tien_do(du_an_path), td)
    return []


def ghi_buoc(du_an_path, he, buoc, so_lieu, anh=None, ghi_chu="", nguoi=""):
    """Ghi một bước là đã xong, nếu đủ số liệu và bằng chứng. Trả về danh sách lỗi (rỗng là đã ghi)."""
    du_an = doc_json(du_an_path)
    qt = doc_quy_trinh(du_an_path)
    spec = _tim_buoc(qt, buoc)
    if spec["pham_vi"] == "he":
        _dung_he(he, du_an, qt)
    loi = kiem_cong(du_an_path, he or "", buoc) if spec["pham_vi"] == "he" else _loi_buoc_truoc_chung(du_an_path, qt, buoc)
    if loi:
        return ["chưa được làm bước %s: %s" % (buoc, x) for x in loi]
    td = tai_tien_do(du_an_path)
    thu_muc = os.path.dirname(os.path.abspath(du_an_path))
    br = {"xong": True, "ngay": datetime.date.today().isoformat(), "so_lieu": so_lieu,
          "anh": _them_anh(thu_muc, anh), "ghi_chu": ghi_chu, "nguoi": nguoi}
    duong = (td.get("dwg") or {}).get("duong_dan") or du_an.get("dwg")
    if duong and os.path.isfile(duong):
        br["dwg_sha256"] = sha256_tep(duong)
    loi = kiem_ban_ghi(spec, br, td, he, thu_muc)
    if not loi and spec.get("theo_nhom"):
        loi = _loi_nhom(du_an, td, he, spec, thu_muc, can_xong=True)
    if loi:
        return loi
    _ban_ghi(td, he, spec)[buoc] = br
    ghi_json(duong_dan_tien_do(du_an_path), td)
    return []


def _loi_buoc_truoc_chung(du_an_path, qt, buoc):
    td = tai_tien_do(du_an_path)
    thu_muc = os.path.dirname(os.path.abspath(du_an_path))
    loi = []
    for ma in cac_buoc_truoc(qt, buoc):
        spec = _tim_buoc(qt, ma)
        if spec["pham_vi"] != "chung":
            continue
        br = td.get("chung", {}).get(ma)
        if not br or not br.get("xong"):
            loi.append("%s chưa xong: %s" % (ma, spec["ten"]))
        else:
            loi += kiem_ban_ghi(spec, br, td, "", thu_muc)
    return loi


def bang_tien_do(du_an_path):
    """Bảng tiến độ dạng chữ: mỗi hệ một dòng, mỗi bước một ô (v = xong, . = chưa)."""
    du_an = doc_json(du_an_path)
    qt = doc_quy_trinh(du_an_path)
    td = tai_tien_do(du_an_path)
    ids = [s["id"] for s in qt["buoc"]]
    dong = ["%-6s %s" % ("Hệ", "  ".join(ids))]
    b0 = td.get("chung", {}).get("B0", {}).get("xong")
    for he in du_an.get("he_thong_dung") or []:
        o = []
        for s in qt["buoc"]:
            kho = td.get("chung", {}) if s["pham_vi"] == "chung" else td.get("he", {}).get(he, {})
            o.append(" v" if kho.get(s["id"], {}).get("xong") else " .")
        dong.append("%-6s %s" % (he, " ".join(o)))
    dong.append("(B0 dùng chung: %s)" % ("xong" if b0 else "chưa"))
    return "\n".join(dong)


def _doc_so_lieu(ds):
    out = {}
    for x in ds or []:
        if "=" not in x:
            raise ValueError("số liệu phải dạng khoá=giá_trị, gặp '%s'" % x)
        k, v = x.split("=", 1)
        out[k.strip()] = _so(v.strip())
    return out


def kiem_quy_trinh(qt):
    """Lỗi cấu trúc của quy-trinh-boc.json."""
    loi = []
    ids = [s["id"] for s in qt.get("buoc", [])]
    if len(set(ids)) != len(ids):
        loi.append("quy-trinh-boc: id bước bị trùng")
    for s in qt.get("buoc", []):
        for k in ("id", "ten", "pham_vi", "viec"):
            if k not in s:
                loi.append("quy-trinh-boc: bước %s thiếu '%s'" % (s.get("id", "?"), k))
        if s.get("pham_vi") not in ("chung", "he"):
            loi.append("quy-trinh-boc: %s có pham_vi lạ" % s.get("id"))
        for dc in s.get("doi_chieu", []):
            if dc.get("op") not in qt.get("doi_chieu_toan_tu", []):
                loi.append("quy-trinh-boc: %s có toán tử lạ '%s'" % (s.get("id"), dc.get("op")))
    return loi


def _lenh_cong(a):
    try:
        if a.lenh == "tien-do":
            khoi_tao_tien_do(a.du_an, a.dwg)
            print(bang_tien_do(a.du_an))
            return 0
        if a.lenh == "xong":
            loi = ghi_buoc(a.du_an, a.he, a.buoc, _doc_so_lieu(a.so_lieu), a.anh, a.ghi_chu, a.nguoi)
        elif a.lenh == "xong-nhom":
            loi = ghi_nhom(a.du_an, a.he, a.nhom, _doc_so_lieu(a.so_lieu), a.anh, a.ghi_chu)
        else:
            loi = kiem_cong(a.du_an, a.he, a.buoc, a.giao)
    except (ValueError, KeyError, OSError) as e:
        print("Lỗi:", e, file=sys.stderr)
        return 2
    for x in loi:
        print("-", x)
    if loi:
        print("CHƯA ĐƯỢC QUA (%d vấn đề)." % len(loi))
        return 1
    print("Đã ghi." if a.lenh in ("xong", "xong-nhom") else "ĐƯỢC QUA.")
    return 0


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    sub = ap.add_subparsers(dest="lenh", required=True)
    t = sub.add_parser("tao", help="tạo quy ước riêng cho dự án mới")
    t.add_argument("--ma", required=True)
    t.add_argument("--dich", required=True, help="thư mục dự án (ngoài repo)")
    t.add_argument("--ten")
    t.add_argument("--che-do", default="ke-thua", choices=("ke-thua", "sao-chep"))
    t.add_argument("--cho-phep-trong-repo", action="store_true")
    g = sub.add_parser("gop", help="in quy tắc nhận diện sau khi gộp chung + riêng")
    g.add_argument("--du-an")
    k = sub.add_parser("kiem", help="kiểm tên hệ, tên layer và du-an.json")
    k.add_argument("--du-an")
    td = sub.add_parser("tien-do", help="tạo/xem bảng tiến độ các bước trước khi bóc")
    td.add_argument("--du-an", required=True)
    td.add_argument("--dwg", help="đường dẫn bản vẽ (để đóng dấu SHA-256)")
    x = sub.add_parser("xong", help="ghi một bước là đã xong, kèm số liệu và ảnh bằng chứng")
    x.add_argument("--du-an", required=True)
    x.add_argument("--he", help="mã hệ (bước dùng chung như B0 thì bỏ qua)")
    x.add_argument("--buoc", required=True)
    x.add_argument("--so-lieu", nargs="*", default=[], metavar="KHOA=GIATRI")
    x.add_argument("--anh", nargs="*", default=[])
    x.add_argument("--ghi-chu", default="")
    x.add_argument("--nguoi", default="")
    xn = sub.add_parser("xong-nhom", help="ghi một nhóm của bước B4 là đã bóc xong")
    xn.add_argument("--du-an", required=True)
    xn.add_argument("--he", required=True)
    xn.add_argument("--nhom", required=True)
    xn.add_argument("--so-lieu", nargs="*", default=[], metavar="KHOA=GIATRI")
    xn.add_argument("--anh", nargs="*", default=[])
    xn.add_argument("--ghi-chu", default="")
    c = sub.add_parser("cong", help="cổng kiểm: đã đủ các bước trước chưa (mã thoát 0 đủ, 1 thiếu)")
    c.add_argument("--du-an", required=True)
    c.add_argument("--he", required=True)
    c.add_argument("--buoc", help="bước định làm (mặc định B4: bắt đầu bóc)", default="B4")
    c.add_argument("--giao", action="store_true", help="cổng giao khối lượng: đủ B0–B5 và bản vẽ chưa đổi")
    a = ap.parse_args(argv)
    if a.lenh in ("tien-do", "xong", "xong-nhom", "cong"):
        return _lenh_cong(a)
    if a.lenh == "tao":
        try:
            for p in tao_du_an(a.ma, a.dich, a.che_do, a.cho_phep_trong_repo, a.ten):
                print("đã tạo:", p)
        except ValueError as e:
            print("Lỗi:", e, file=sys.stderr)
            return 2
        return 0
    if a.lenh == "gop":
        print(json.dumps(gop_quy_tac(a.du_an), ensure_ascii=False, indent=2))
        return 0
    loi = kiem(a.du_an)
    for x in loi:
        print("-", x)
    print("Sạch." if not loi else "%d vấn đề." % len(loi))
    return 1 if loi else 0


if __name__ == "__main__":
    sys.exit(main())
