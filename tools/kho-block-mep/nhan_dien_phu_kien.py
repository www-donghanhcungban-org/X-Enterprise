"""Nhận diện phụ kiện MEP trong bản vẽ AutoCAD đang mở và sắp chúng lên layer Hệ-PK-Loại-Cỡ.

Chạy trên Windows, AutoCAD đang mở bản vẽ cần xử lý (pywin32):

    python nhan_dien_phu_kien.py            # chỉ đếm, in bảng layer dự kiến (không sửa gì)
    python nhan_dien_phu_kien.py --long     # tính cả block lồng trong block khác
    python nhan_dien_phu_kien.py --apply    # đổi layer thật, ghi nhật ký để hoàn tác
    python nhan_dien_phu_kien.py --undo nhat-ky.json
    python nhan_dien_phu_kien.py --du-an D:/DuAn/X/du-an.json   # quy tắc chung + phần riêng của dự án

Quy tắc đọc từ src/xmcp/data/kho_block_mep/quy-tac.json; giải thích quy tắc ở README.md.
"""
import argparse
import collections
import json
import math
import os
import re
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))


def _com():
    import pythoncom
    import win32com.client
    return pythoncom, win32com.client


def R(f, *a):
    """Gọi COM, thử lại khi AutoCAD bận."""
    pythoncom, _ = _com()
    for _ in range(200):
        try:
            return f(*a)
        except pythoncom.com_error as e:
            if e.args[0] in (-2147418111, -2147417846):
                time.sleep(0.3)
                continue
            raise
        except AttributeError:
            time.sleep(0.3)
    return f(*a)


def G(o, a):
    return R(getattr, o, a)


def r50(x):
    return int(round(x / 50.0) * 50) if x >= 100 else int(round(x / 5.0) * 5)


class HinhHoc:
    """Đọc nét trong định nghĩa block (toạ độ local) để suy kích thước."""

    def __init__(self, doc):
        self.doc = doc
        self.cache = {}

    def lay(self, ten):
        if ten in self.cache:
            return self.cache[ten]
        b = R(G(self.doc, "Blocks").Item, ten)
        L, A, E = [], [], []
        for j in range(G(b, "Count")):
            e = R(b.Item, j)
            t = G(e, "ObjectName")
            if t == "AcDbLine":
                s, q = G(e, "StartPoint"), G(e, "EndPoint")
                L.append((s[0], s[1], q[0], q[1]))
            elif t == "AcDbPolyline":
                c = list(G(e, "Coordinates"))
                p = [(c[k], c[k + 1]) for k in range(0, len(c), 2)]
                if G(e, "Closed"):
                    p.append(p[0])
                L += [(p[k][0], p[k][1], p[k + 1][0], p[k + 1][1]) for k in range(len(p) - 1)]
            elif t == "AcDbArc":
                A.append((G(e, "Radius"), math.degrees(G(e, "TotalAngle"))))
            elif t == "AcDbEllipse":
                E.append(G(e, "MajorRadius"))
        self.cache[ten] = (L, A, E)
        return self.cache[ten]


def canh_dai_nhat(L):
    return max(math.hypot(c - a, d - b) for a, b, c, d in L)


def hai_canh_vuong_truc(L):
    v = sorted((round((a + c) / 2), abs(d - b)) for a, b, c, d in L if abs(a - c) < 0.5 and abs(d - b) > 1)
    return (v[0][1], v[-1][1]) if len(v) >= 2 else None


def mat_cuoi(L):
    """Bề rộng mặt cuối ở x lớn nhất; gộp các đoạn bị cắt rời."""
    mx = max(max(a, c) for a, b, c, d in L)
    ys = [b for a, b, c, d in L if abs(a - mx) < 0.5] + [d for a, b, c, d in L if abs(c - mx) < 0.5]
    return max(ys) - min(ys) if ys else 0


class PhanLoai:
    def __init__(self, doc, qt):
        self.qt = qt
        self.hh = HinhHoc(doc)
        keys = [k for k in qt["theo_ten"] if not k.startswith("_")]
        self.ten_dai = sorted((k for k in keys if len(k) >= 8), key=len, reverse=True)

    def __call__(self, ten_def, ten_hieu_luc, he_ong=None):
        """ten_def: tên định nghĩa (có thể *U của block động); ten_hieu_luc: EffectiveName."""
        nm = ten_hieu_luc
        if any(k in nm for k in self.qt["bo_qua"]):
            return None
        for r in self.qt["theo_hinh_hoc"]:
            if r["chua"] not in nm or not nm.startswith(r.get("bat_dau", "")):
                continue
            if "layer" in r:
                return r["layer"]
            L, A, E = self.hh.lay(ten_def)
            k = r["kieu"]
            if k == "co_upvc":
                co = self.qt["co_upvc_theo_ban_kinh_elip"].get(str(int(max(E)))) if E else None
                return "NN-PK-CO45-D%s" % (co or "?")
            if k == "co_ong_gio":
                if len(A) < 2:
                    return "OG-PK-CO-W?"
                rs = sorted(a[0] for a in A)
                goc = 90 if max(a[1] for a in A) > self.qt["goc_co_ong_gio_nguong"] else 45
                return "OG-PK-CO%d-W%d" % (goc, r50(rs[-1] - rs[0]))
            if k == "gia_treo_theo_ong":
                return "%s-PK-GIATREO" % (he_ong or "?")
            if not L:
                return r["mau"].split("-W")[0].split("-D")[0] + "-?"
            if k == "canh_dai_nhat":
                return r["mau"].format(w=r50(canh_dai_nhat(L)))
            if k == "mat_cuoi":
                w = mat_cuoi(L)
                return r["mau"].format(w=r50(w)) if w else r["mau"].format(w="?")
            if k == "hai_canh_vuong_truc":
                v = hai_canh_vuong_truc(L)
                return r["mau"].format(w1=r50(v[0]), w2=r50(v[1])) if v else "OG-PK-GIAM-W?"
        base = re.sub(r"-(\d{6,}|V\d+)-.*$", "", nm)
        if base in self.qt["theo_ten"]:
            return self.qt["theo_ten"][base]
        for k in self.ten_dai:
            if k in nm:
                return self.qt["theo_ten"][k]
        return None


def doan_ong(ms, qt):
    """Các đoạn nét ống (toạ độ WCS) kèm hệ, để gán giá treo tròn."""
    lop = {k.upper(): v for k, v in qt["lop_ong"].items() if not k.startswith("_")}
    out = []
    for j in range(G(ms, "Count")):
        e = R(ms.Item, j)
        lay = G(e, "Layer").upper()
        he = lop.get(lay) or next((h for h in ("OG", "NN", "OD") if lay.startswith(h + "-ONG")), None)
        if not he:
            continue
        t = G(e, "ObjectName")
        if t == "AcDbLine":
            s, q = G(e, "StartPoint"), G(e, "EndPoint")
            out.append((s[0], s[1], q[0], q[1], he))
        elif t == "AcDbPolyline":
            c = list(G(e, "Coordinates"))
            out += [(c[k], c[k + 1], c[k + 2], c[k + 3], he) for k in range(0, len(c) - 2, 2)]
    return out


def gan_nhat(p, doan, rmax):
    best = (rmax, None)
    for a, b, c, d, he in doan:
        dx, dy = c - a, d - b
        L2 = dx * dx + dy * dy
        t = 0 if L2 == 0 else max(0, min(1, ((p[0] - a) * dx + (p[1] - b) * dy) / L2))
        dist = math.hypot(a + t * dx - p[0], b + t * dy - p[1])
        if dist < best[0]:
            best = (dist, he)
    return best[1]


def dam_bao_layer(doc, ten, mau):
    lays = G(doc, "Layers")
    try:
        return R(lays.Item, ten)
    except Exception:
        lay = R(lays.Add, ten)
        he = ten.split("-")[0]
        R(setattr, lay, "Color", mau.get("GIATREO") if ten.endswith("GIATREO") else mau.get(he, 7))
        return lay


def goi_y_chua_phan_loai(chua, toi_da=25):
    """In các tên block chưa phân loại kèm gợi ý theo thư viện từ vựng (nếu có)."""
    if not chua:
        return
    try:
        sys.path.insert(0, os.path.join(os.path.dirname(HERE), "quy-uoc-mep"))
        import quy_uoc_mep
        goi_y = quy_uoc_mep.goi_y_ten
    except ImportError:
        goi_y = None
    print("\nBlock chưa phân loại (%d tên, hiện %d tên nhiều nhất):" % (len(chua), min(toi_da, len(chua))))
    for ten, n in chua.most_common(toi_da):
        r = goi_y(ten) if goi_y else None
        gy = ""
        if r:
            gy = "  -> gợi ý: %s (%s)" % ((r["he"] + "-PK-" + r["loai"]) if r.get("loai") else r["nhom"], r["mo_ta"])
        print("  %5d  %s%s" % (n, ten[:60], gy))


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--apply", action="store_true", help="đổi layer thật")
    ap.add_argument("--long", action="store_true", help="xử lý cả block lồng")
    ap.add_argument("--undo", metavar="NHAT_KY", help="trả layer cũ theo nhật ký")
    ap.add_argument("--nhat-ky", default="nhat-ky-phu-kien.json", help="file nhật ký khi --apply")
    ap.add_argument("--quy-tac", default=os.path.join(HERE, "..", "..", "src", "xmcp", "data", "kho_block_mep", "quy-tac.json"))
    ap.add_argument("--du-an", help="du-an.json của dự án (xem tools/quy-uoc-mep); thắng --quy-tac")
    a = ap.parse_args(argv)
    _, client = _com()
    doc = client.GetActiveObject("AutoCAD.Application").ActiveDocument
    if a.undo:
        log = json.load(open(a.undo, encoding="utf8"))
        for x in log:
            e = R(doc.HandleToObject, x["handle"])
            R(setattr, e, "Layer", x["cu"])
        print("Đã trả", len(log), "đối tượng về layer cũ.")
        return 0
    if a.du_an:
        sys.path.insert(0, os.path.join(os.path.dirname(HERE), "quy-uoc-mep"))
        import quy_uoc_mep
        qt = quy_uoc_mep.gop_quy_tac(a.du_an)
    else:
        qt = json.load(open(a.quy_tac, encoding="utf8"))
    pl = PhanLoai(doc, qt)
    ms = G(doc, "ModelSpace")
    doan = doan_ong(ms, qt)
    viec = []  # (đối tượng, handle, layer cũ, layer mới, vị trí)
    chua = collections.Counter()  # tên block chưa phân loại được

    def quet(cont, noi, he_mac_dinh=None):
        cho = []
        for j in range(G(cont, "Count")):
            e = R(cont.Item, j)
            if G(e, "ObjectName") != "AcDbBlockReference":
                continue
            p = G(e, "InsertionPoint")
            he = gan_nhat(p, doan, qt["ban_kinh_tim_ong"]) if noi == "ms" else he_mac_dinh
            moi = pl(G(e, "Name"), G(e, "EffectiveName"), he)
            if moi:
                cho.append((e, G(e, "Handle"), G(e, "Layer"), moi, noi))
            else:
                chua[G(e, "EffectiveName")] += 1
        return cho

    viec += quet(ms, "ms")
    if a.long:
        bl = G(doc, "Blocks")
        for i in range(G(bl, "Count")):
            b = R(bl.Item, i)
            if G(b, "IsLayout") or G(b, "IsXRef"):
                continue
            cho = quet(b, G(b, "Name"))
            # giá treo lồng: lấy hệ chiếm đa số của phụ kiện cùng khối
            he = collections.Counter(m[3].split("-")[0] for m in cho if not m[3].startswith("?")).most_common(1)
            he = he[0][0] if he else "?"
            viec += [(e, h, c, m.replace("?-", he + "-", 1) if m.startswith("?-") else m, n) for e, h, c, m, n in cho]
    dem = collections.Counter(m for _, _, c, m, _ in viec)
    for k in sorted(dem):
        print("%-34s %5d" % (k, dem[k]))
    print("Tổng: %d block, %d lớp." % (len(viec), len(dem)))
    chua_ro = [m for m in dem if "?" in m]
    if chua_ro:
        print("Chưa xác định:", ", ".join(chua_ro), "- kiểm tra bằng mắt trước khi --apply.")
    goi_y_chua_phan_loai(chua)
    if not a.apply:
        print("(Chạy thử, chưa đổi gì. Thêm --apply để đổi layer.)")
        return 0
    log = []
    for e, h, cu, moi, _ in viec:
        if cu == moi:
            continue
        dam_bao_layer(doc, moi, qt["mau_layer"])
        R(setattr, e, "Layer", moi)
        log.append({"handle": h, "cu": cu, "moi": moi})
    json.dump(log, open(a.nhat_ky, "w", encoding="utf8"), ensure_ascii=False, indent=1)
    print("Đã đổi %d đối tượng; nhật ký hoàn tác: %s" % (len(log), a.nhat_ky))
    return 0


if __name__ == "__main__":
    sys.exit(main())
