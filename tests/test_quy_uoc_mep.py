"""Kiểm tra tools/quy-uoc-mep/quy_uoc_mep.py: gộp quy tắc chung + riêng, kiểm tên, tạo dự án."""

import contextlib
import datetime
import importlib
import io
import json
import os
import subprocess
import sys
import tempfile
import unittest
from typing import Any
from unittest import mock

GOC = os.path.join(os.path.dirname(__file__), "..", "tools", "quy-uoc-mep")
sys.path.insert(0, os.path.abspath(GOC))
try:
    q: Any = importlib.import_module("quy_uoc_mep")
    checklist: Any = importlib.import_module("checklist_excel")
finally:
    sys.path.pop(0)


class GopTests(unittest.TestCase):
    def test_tron_sau_va_khong_sua_goc(self) -> None:
        goc: dict[str, Any] = {"a": {"x": 1, "y": 2}, "l": [1, 2]}
        kq = q.gop(goc, {"a": {"y": 3}, "_bo": 1})
        self.assertEqual(kq, {"a": {"x": 1, "y": 3}, "l": [1, 2]})
        self.assertEqual(goc["a"]["y"], 2)

    def test_them_va_bo(self) -> None:
        goc: dict[str, Any] = {"l": [1, 2], "d": {"a": 1, "b": 2}}
        kq = q.gop(goc, {"+l": [2, 3], "-d": ["a"]})
        self.assertEqual(kq, {"l": [1, 2, 3], "d": {"b": 2}})
        kq = q.gop(goc, {"-l": [1], "+moi": ["x"]})
        self.assertEqual(kq["l"], [2])
        self.assertEqual(kq["moi"], ["x"])

    def test_bo_khoa_khong_ton_tai_khong_loi(self) -> None:
        self.assertEqual(q.gop({"a": 1}, {"-khong_co": ["x"]}), {"a": 1})


class TenLayerTests(unittest.TestCase):
    HE = {"OG", "NN", "OD"}

    def test_hop_le(self) -> None:
        for ten in (
            "OG-PK-CO90-W400",
            "NN-PK-CO45-D21",
            "OG-ONG-W800",
            "OD-ONG-D15.9",
            "OG-PK-GIATREO",
            "OG-PK-MIENGGIO-SAG1200x150",
            "OG-PK-GIAM-W200-W150",
        ):
            self.assertTrue(q.ten_layer_hop_le(ten, self.HE), ten)

    def test_khong_hop_le(self) -> None:
        for ten in ("XX-PK-CO90-W400", "OG-PK", "OG-ONG", "OG-ONG-W800-W200", "og-pk-co90", "OG-PK-CO90-D?"):
            self.assertFalse(q.ten_layer_hop_le(ten, self.HE), ten)


class KiemTests(unittest.TestCase):
    def test_ban_chung_sach(self) -> None:
        self.assertEqual(q.kiem(), [])

    def test_du_an_loi(self) -> None:
        with tempfile.TemporaryDirectory() as t:
            f = os.path.join(t, "du-an.json")
            with open(f, "w", encoding="utf8") as h:
                json.dump(
                    {
                        "ma_du_an": "X",
                        "ke_thua": {"chung": os.path.join(t, "khong-co")},
                        "he_thong_dung": ["ZZ"],
                        "la": 1,
                        "ghi_de": {"quy_tac": {"theo_ten": {"BLOCK": "SAI-TEN"}}, "xxx": {}},
                    },
                    h,
                )
            loi = "\n".join(q.kiem(f))
        for mau in ("khóa lạ 'la'", "hệ 'ZZ'", "SAI-TEN", "ghi_de: khóa lạ 'xxx'", "ke_thua.chung"):
            self.assertIn(mau, loi)

    def test_thieu_khoa_bat_buoc(self) -> None:
        with tempfile.TemporaryDirectory() as t:
            f = os.path.join(t, "du-an.json")
            with open(f, "w", encoding="utf8") as h:
                json.dump({}, h)
            loi = "\n".join(q.kiem(f))
        self.assertIn("thiếu 'ma_du_an'", loi)
        self.assertIn("thiếu 'ke_thua'", loi)


class TaoDuAnTests(unittest.TestCase):
    NGAY = datetime.date(2026, 12, 10)

    def _tao(self, che_do: str) -> str:
        t = tempfile.TemporaryDirectory()
        self.addCleanup(t.cleanup)
        dich = os.path.join(t.name, "duan")
        q.tao_du_an("DA-1", dich, che_do, cho_phep_trong_repo=True, ten="Dự án 1", hom_nay=self.NGAY)
        return dich

    def test_ke_thua(self) -> None:
        dich = self._tao("ke-thua")
        da = q.doc_json(os.path.join(dich, "du-an.json"))
        self.assertEqual(da["ma_du_an"], "DA-1")
        self.assertEqual(da["ke_thua"]["che_do"], "ke-thua")
        self.assertEqual(da["ke_thua"]["ngay"], "2026-12-10")
        self.assertEqual(da["ke_thua"]["phien_ban"], q.phien_ban(q.CHUNG, q.QUY_TAC_CHUNG))
        with open(os.path.join(dich, "DA-1.md"), encoding="utf8") as f:
            md = f.read()
        self.assertIn("Dự án 1 (DA-1)", md)
        self.assertNotIn("{{", md)
        self.assertEqual(q.kiem(os.path.join(dich, "du-an.json")), [])

    def test_sao_chep_dung_ban_chup(self) -> None:
        dich = self._tao("sao-chep")
        f = os.path.join(dich, "du-an.json")
        da = q.doc_json(f)
        snap = os.path.join(dich, da["ke_thua"]["chung"])
        for ten in list(q.FILE_CHUNG) + ["quy-tac.json"]:
            self.assertTrue(os.path.isfile(os.path.join(snap, ten)), ten)
        # Sửa bản chụp: dự án phải đọc bản chụp, không đọc bản trong repo.
        qt = q.doc_json(os.path.join(snap, "quy-tac.json"))
        qt["bo_qua"] = ["CHI-CO-TRONG-BAN-CHUP"]
        q.ghi_json(os.path.join(snap, "quy-tac.json"), qt)
        self.assertEqual(q.gop_quy_tac(f)["bo_qua"], ["CHI-CO-TRONG-BAN-CHUP"])
        self.assertEqual(q.kiem(f), [])

    def test_ghi_de_ap_vao_quy_tac(self) -> None:
        dich = self._tao("ke-thua")
        f = os.path.join(dich, "du-an.json")
        da = q.doc_json(f)
        da["ghi_de"] = {
            "quy_tac": {"+bo_qua": ["MOI"], "-theo_ten": ["GIAM"], "lop_ong": {"LAYER-RIENG": "OD"}}
        }
        q.ghi_json(f, da)
        kq = q.gop_quy_tac(f)
        chung = q.gop_quy_tac()
        self.assertIn("MOI", kq["bo_qua"])
        self.assertNotIn("GIAM", kq["theo_ten"])
        self.assertIn("GIAM", chung["theo_ten"])
        self.assertEqual(kq["lop_ong"]["LAYER-RIENG"], "OD")
        self.assertEqual(kq["lop_ong"]["P-PIPE-1"], "OD")

    def test_tu_choi(self) -> None:
        with tempfile.TemporaryDirectory() as t:
            with self.assertRaises(ValueError):
                q.tao_du_an("DA", t, "khac", cho_phep_trong_repo=True)
            with self.assertRaises(ValueError):
                q.tao_du_an("DA 1", t, cho_phep_trong_repo=True)
            q.tao_du_an("DA", t, cho_phep_trong_repo=True)
            with self.assertRaises(ValueError):  # không ghi đè
                q.tao_du_an("DA", t, cho_phep_trong_repo=True)

    def test_khong_cho_tao_trong_repo(self) -> None:
        trong = os.path.join(os.path.abspath(GOC), "du-an-thu")
        if not q.trong_repo(trong):
            self.skipTest("không chạy trong một kho git")
        with self.assertRaises(ValueError):
            q.tao_du_an("DA", trong)
        self.assertFalse(os.path.exists(trong))

    def test_trong_repo_tren_thu_muc_ngoai(self) -> None:
        with tempfile.TemporaryDirectory() as t:
            self.assertFalse(q.trong_repo(t))


class TaoTrongKhoTests(unittest.TestCase):
    """ADR-0013: kho x-workspaces được nằm trong clone khi git bỏ qua nó."""

    def setUp(self) -> None:
        tam = tempfile.TemporaryDirectory()
        self.addCleanup(tam.cleanup)
        self.goc = os.path.join(os.path.realpath(tam.name), "clone")
        self.du_an = os.path.join(self.goc, "x-workspaces", "projects", "DA01")
        os.makedirs(os.path.dirname(self.du_an))
        self.git("init", "-q")
        self.che("/x-workspaces/*\n")

    def git(self, *lenh: str) -> None:
        moi_truong = {k: v for k, v in os.environ.items() if not k.startswith("GIT_")}
        subprocess.run(["git", "-C", self.goc, *lenh], check=True, capture_output=True, env=moi_truong)

    def che(self, noi_dung: str) -> None:
        with open(os.path.join(self.goc, ".gitignore"), "w", encoding="utf-8") as f:
            f.write(noi_dung)

    def tu_choi(self, dich: str) -> None:
        with self.assertRaisesRegex(ValueError, "kho git"):
            q.tao_du_an("DA01", dich, "sao-chep")
        self.assertFalse(os.path.exists(os.path.join(dich, "du-an.json")))

    def test_cho_tao_khi_git_bo_qua(self) -> None:
        q.tao_du_an("DA01", self.du_an, "sao-chep")
        self.assertTrue(os.path.isfile(os.path.join(self.du_an, "DA01.md")))
        self.assertEqual(q.kiem(os.path.join(self.du_an, "du-an.json")), [])

    def test_tu_choi_khi_git_khong_bo_qua(self) -> None:
        for noi_dung in ("", "du-an.json\n", "/x-workspaces/projects/DA01/*\n!DA01.md\n"):
            with self.subTest(noi_dung):
                self.che(noi_dung)
                self.tu_choi(self.du_an)

    def test_tu_choi_khi_tep_da_duoc_theo_doi(self) -> None:
        """Git vẫn ghi nhận thay đổi của tệp đã theo dõi dù `.gitignore` có che."""
        os.mkdir(self.du_an)
        ho_so = os.path.join(self.du_an, "DA01.md")
        with open(ho_so, "w", encoding="utf-8"):
            pass
        self.git("add", "-f", ho_so)
        self.tu_choi(self.du_an)

    def test_tu_choi_cho_khac_du_git_bo_qua(self) -> None:
        self.che("*\n")
        for phan in (
            ("x-workspaces",),
            ("x-workspaces", "projects"),
            ("x-workspaces", "temp", "A"),
            ("nhap", "A"),
        ):
            with self.subTest(phan):
                self.tu_choi(os.path.join(self.goc, *phan))
        self.tu_choi(os.path.join(self.du_an, "..", "..", "..", "src"))

    def test_tu_choi_khi_khong_hoi_duoc_git(self) -> None:
        with mock.patch.object(q.subprocess, "run", side_effect=FileNotFoundError):
            self.tu_choi(self.du_an)

    def test_tu_choi_kho_git_rieng_trong_du_an(self) -> None:
        os.makedirs(os.path.join(self.du_an, ".git"))
        self.tu_choi(self.du_an)

    def test_tu_choi_lien_ket(self) -> None:
        """Xét nơi tệp thật sự nằm: liên kết vào clone và liên kết từ kho ra chỗ khác đều bị từ chối."""
        ngoai = os.path.join(os.path.dirname(self.goc), "ngoai")
        os.mkdir(ngoai)
        vao, ra = os.path.join(ngoai, "vao"), self.du_an
        os.mkdir(os.path.join(self.goc, "src"))
        for dich, lien_ket in ((os.path.join(self.goc, "src"), vao), (ngoai, ra)):
            if sys.platform == "win32":  # mypy trên Linux bỏ qua nhánh này
                import _winapi

                _winapi.CreateJunction(dich, lien_ket)
                self.addCleanup(os.rmdir, lien_ket)
            else:
                os.symlink(dich, lien_ket, target_is_directory=True)
            self.tu_choi(lien_ket)


class GoiYTenTests(unittest.TestCase):
    def test_goi_y_theo_ten(self) -> None:
        mong_doi = {
            "UPVC_2-2_Y": ("NN", "TE-CHECH"),
            "UPVC_3-3_E90": ("NN", "CO90"),
            "UPVC_4_COUPLING": ("NN", "NOI"),
            "UPVC_4-2_reducer": ("NN", "GIAM"),
            "BELAL VD": ("OG", "VAN-DIEUCHINH"),
            "BELAL FSD": ("OG", "VAN-CHANKHOI"),
            "RAG-100": ("OG", "MIENGGIO-GRILLE"),
            "supply round diffuser 01": ("OG", "MIENGGIO-KHUECHTAN"),
            "BELAL LINEAR SLOT": ("OG", "MIENGGIO-KHE"),
            "flexible duct 01": ("OG", "NOIMEM"),
            "ACCESS DOOR": ("OG", "CUATHAM"),
            "0-M-H-ELBOW-45": ("OG", "CO45"),
            "ELBOW 90": ("OG", "CO90"),
            "pipe riser support": ("OG", "GIATREO"),
        }
        for ten, (he, loai) in mong_doi.items():
            r = q.goi_y_ten(ten)
            self.assertIsNotNone(r, ten)
            self.assertEqual((r["he"], r["loai"]), (he, loai), ten)

    def test_thiet_bi_khong_thanh_phu_kien(self) -> None:
        for ten in ("FCU 20000", "ahu-1", "vav box 01", "thermostat 01", "split 01", "EFAN"):
            r = q.goi_y_ten(ten)
            self.assertIsNotNone(r, ten)
            self.assertEqual(r["nhom"], "thiet-bi", ten)

    def test_khong_khop(self) -> None:
        self.assertIsNone(q.goi_y_ten("sdfgs"))
        self.assertIsNone(q.goi_y_ten("ereee"))

    def test_thu_vien_tuy_chinh(self) -> None:
        tv = {"ten_block": [{"mau": "^abc$", "he": "OG", "loai": "CO90", "nhom": "phu-kien", "mo_ta": "x"}]}
        self.assertEqual(q.goi_y_ten("ABC", tv)["loai"], "CO90")
        self.assertIsNone(q.goi_y_ten("abcd", tv))


class CongKiemTests(unittest.TestCase):
    """Cổng kiểm trước khi bóc: B0–B5, bằng chứng ảnh, thứ tự nhóm, dấu bản vẽ."""

    def setUp(self) -> None:
        t = tempfile.TemporaryDirectory()
        self.addCleanup(t.cleanup)
        self.d = t.name
        q.tao_du_an(
            "DA", os.path.join(self.d, "da"), cho_phep_trong_repo=True, hom_nay=datetime.date(2026, 12, 10)
        )
        self.f = os.path.join(self.d, "da", "du-an.json")
        da = q.doc_json(self.f)
        da["nhom_boc"] = {"OG": ["A", "B"]}
        q.ghi_json(self.f, da)
        self.dwg = os.path.join(self.d, "ban-ve.dwg")
        with open(self.dwg, "wb") as h:
            h.write(b"dwg-v1")
        q.khoi_tao_tien_do(self.f, self.dwg)

    def anh(self, ten: str, noi_dung: bytes = b"png") -> str:
        p = os.path.join(self.d, ten)
        with open(p, "wb") as h:
            h.write(noi_dung)
        return p

    def anhs(self, n: int, tien_to: str = "a") -> list[str]:
        return [self.anh(f"{tien_to}{i}.png", f"x{i}".encode()) for i in range(n)]

    B0 = dict(don_vi="mm", khung_mat_bang="T1", nguon_cao_do="x", ban_sao_luu="y")

    def b0(self) -> None:
        self.assertEqual(q.ghi_buoc(self.f, None, "B0", dict(self.B0), self.anhs(1, "k")), [])

    def den_b3(self) -> None:
        self.b0()
        self.assertEqual(
            q.ghi_buoc(
                self.f,
                "OG",
                "B1",
                {"chua_phan_loai": 0, "da_doi_layer": 5, "du_kien_doi_layer": 5},
                self.anhs(1, "l"),
            ),
            [],
        )
        self.assertEqual(
            q.ghi_buoc(
                self.f, "OG", "B2", {"do_doi_x": 1, "so_o_luoi": 2, "n_goc": 9, "n_sao": 9}, self.anhs(4, "g")
            ),
            [],
        )
        self.assertEqual(
            q.ghi_buoc(
                self.f,
                "OG",
                "B3",
                {
                    "khoang_ho_con_lai": 0,
                    "net_chua_ghep_con_lai": 0,
                    "o_luoi_da_doi_chieu": 2,
                    "so_o_luoi": 2,
                    "dim_bo_sung": 3,
                },
                self.anhs(2, "v"),
            ),
            [],
        )

    def test_chan_buoc_sau_khi_chua_xong_buoc_truoc(self) -> None:
        loi = q.ghi_buoc(
            self.f, "OG", "B1", {"chua_phan_loai": 0, "da_doi_layer": 1, "du_kien_doi_layer": 1}, self.anhs(1)
        )
        self.assertTrue(any("B0 chưa xong" in x for x in loi), loi)
        self.assertTrue(q.kiem_cong(self.f, "OG", "B4"))

    def test_buoc_phai_co_anh_va_so_lieu(self) -> None:
        self.assertTrue(any("ảnh" in x for x in q.ghi_buoc(self.f, None, "B0", dict(self.B0), [])))
        thieu = dict(self.B0)
        del thieu["nguon_cao_do"]
        self.assertTrue(any("nguon_cao_do" in x for x in q.ghi_buoc(self.f, None, "B0", thieu, self.anhs(1))))
        self.assertTrue(
            any(
                "don_vi" in x
                for x in q.ghi_buoc(self.f, None, "B0", dict(self.B0, don_vi="cm"), self.anhs(1))
            )
        )
        self.assertEqual(q.tai_tien_do(self.f)["chung"], {})  # chưa ghi gì

    def test_b1_giai_trinh_thay_cho_so_khong(self) -> None:
        self.b0()
        sl = {"chua_phan_loai": 3, "da_doi_layer": 5, "du_kien_doi_layer": 5}
        self.assertTrue(q.ghi_buoc(self.f, "OG", "B1", sl, self.anhs(1)))
        self.assertEqual(
            q.ghi_buoc(self.f, "OG", "B1", sl, self.anhs(1), ghi_chu="3 block là thiết bị, bỏ qua"), []
        )

    def test_b2_dem_khong_khop_va_thieu_anh(self) -> None:
        self.b0()
        self.assertEqual(
            q.ghi_buoc(
                self.f,
                "OG",
                "B1",
                {"chua_phan_loai": 0, "da_doi_layer": 1, "du_kien_doi_layer": 1},
                self.anhs(1),
            ),
            [],
        )
        sl = {"do_doi_x": 1, "so_o_luoi": 2, "n_goc": 152, "n_sao": 73}
        loi = "\n".join(q.ghi_buoc(self.f, "OG", "B2", sl, self.anhs(4)))
        self.assertIn("n_goc == n_sao", loi)
        sl["n_sao"] = 152
        loi = "\n".join(q.ghi_buoc(self.f, "OG", "B2", sl, self.anhs(3)))
        self.assertIn("cần ít nhất 4 ảnh", loi)

    def test_so_o_luoi_khong_phai_so_thi_khong_cho_qua(self) -> None:
        self.b0()
        b1 = {"chua_phan_loai": 0, "da_doi_layer": 1, "du_kien_doi_layer": 1}
        self.assertEqual(q.ghi_buoc(self.f, "OG", "B1", b1, self.anhs(1)), [])
        for sai in ("3x3", 0, -2, True, 0.4, 2.5, "0,4"):
            sl = {"do_doi_x": 1, "so_o_luoi": sai, "n_goc": 9, "n_sao": 9}
            self.assertIn(
                "'so_o_luoi' phải là số nguyên từ 1 trở lên",
                "\n".join(q.ghi_buoc(self.f, "OG", "B2", sl, [])),
            )

    def test_so_lieu_vo_han_bao_loi_gon(self) -> None:
        self.b0()
        b1 = {"chua_phan_loai": 0, "da_doi_layer": 1, "du_kien_doi_layer": 1}
        self.assertEqual(q.ghi_buoc(self.f, "OG", "B1", b1, self.anhs(1)), [])
        for sai in ("nan", "inf", "-inf", "1e999", float("nan"), float("inf")):
            sl = {"do_doi_x": 1, "so_o_luoi": 1, "n_goc": sai, "n_sao": sai}
            loi = "\n".join(q.ghi_buoc(self.f, "OG", "B2", sl, self.anhs(2)))
            self.assertIn("'n_goc' phải là số hữu hạn", loi)
            loi = "\n".join(q.ghi_buoc(self.f, "OG", "B2", dict(sl, so_o_luoi=sai), []))
            self.assertIn("'so_o_luoi' phải là số hữu hạn", loi)
        err = io.StringIO()
        with contextlib.redirect_stdout(err), contextlib.redirect_stderr(err):
            lenh = ["xong", "--du-an", self.f, "--he", "OG", "--buoc", "B2", "--so-lieu"]
            self.assertEqual(q.main([*lenh, "do_doi_x=1", "so_o_luoi=inf", "n_goc=nan", "n_sao=nan"]), 1)
        self.assertIn("'so_o_luoi' phải là số hữu hạn", err.getvalue())

    def test_nhom_theo_thu_tu_va_dau_ban_ve(self) -> None:
        self.assertTrue(
            q.ghi_nhom(
                self.f, "OG", "A", {"tong": 1, "don_vi": "m", "so_dong": 1, "da_danh_dau": 1}, self.anhs(1)
            )
        )  # chưa qua B3 nên chưa được bóc
        self.den_b3()
        sl = {"tong": 10, "don_vi": "m", "so_dong": 3, "da_danh_dau": 3}
        self.assertTrue(
            any("trước nhóm B" in x for x in q.ghi_nhom(self.f, "OG", "B", sl, self.anhs(1, "n")))
        )
        self.assertEqual(q.ghi_nhom(self.f, "OG", "A", sl, self.anhs(1, "n")), [])
        self.assertEqual(q.ghi_nhom(self.f, "OG", "B", sl, self.anhs(1, "m")), [])
        self.assertTrue(
            any("B4 chưa xong" in x for x in q.kiem_cong(self.f, "OG", "B5"))
        )  # đủ nhóm nhưng chưa ghi B4
        self.assertTrue(q.ghi_nhom(self.f, "OG", "A", {"tong": 1}, self.anhs(1)))  # thiếu số liệu
        with self.assertRaises(ValueError):
            q.ghi_nhom(self.f, "OG", "Z", sl, self.anhs(1))
        # B4 chỉ ghi được khi mọi nhóm đã xong, rồi tới B5 và cổng giao
        self.assertEqual(q.ghi_buoc(self.f, "OG", "B4", {"so_sot_chua_danh_dau": 0}, self.anhs(1, "s")), [])
        b5 = {
            "tong_phuong_phap_a": 100,
            "tong_phuong_phap_b": 101,
            "lech_phan_tram": 1,
            "nguong_phan_tram": 2,
            "tong_theo_layer": 100,
            "tong_trong_bang": 100,
            "so_o_luoi": 2,
        }
        self.assertTrue(
            any("nguoi" in x or "người" in x for x in q.ghi_buoc(self.f, "OG", "B5", b5, self.anhs(2, "t")))
        )
        self.assertEqual(q.ghi_buoc(self.f, "OG", "B5", b5, self.anhs(2, "t"), nguoi="Kỹ sư A"), [])
        self.assertEqual(q.kiem_cong(self.f, "OG", "B5", giao=True), [])
        with open(self.dwg, "wb") as h:
            h.write(b"dwg-v2")
        self.assertTrue(any("BẢN VẼ ĐÃ ĐỔI" in x for x in q.kiem_cong(self.f, "OG", "B5", giao=True)))

    def test_anh_bi_thay_hoac_mat_thi_cong_chan(self) -> None:
        self.den_b3()
        self.assertEqual(q.kiem_cong(self.f, "OG", "B4"), [])
        a = os.path.join(self.d, "l0.png")
        with open(a, "wb") as h:
            h.write(b"da-bi-thay")
        self.assertTrue(any("đã bị thay" in x for x in q.kiem_cong(self.f, "OG", "B4")))
        os.remove(a)
        self.assertTrue(any("không còn" in x for x in q.kiem_cong(self.f, "OG", "B4")))

    def test_ma_he_va_buoc_sai(self) -> None:
        with self.assertRaises(ValueError):
            q.kiem_cong(self.f, "ZZ", "B4")
        with self.assertRaises(ValueError):
            q.ghi_buoc(self.f, "OG", "B9", {}, [])
        with self.assertRaises(ValueError):
            q.ghi_buoc(self.f, None, "B0", dict(self.B0), [os.path.join(self.d, "khong-co.png")])
        with self.assertRaises(ValueError):
            q.khoi_tao_tien_do(self.f, os.path.join(self.d, "khong-co.dwg"))

    def test_bang_tien_do(self) -> None:
        self.b0()
        bang = q.bang_tien_do(self.f)
        self.assertIn("B0 dùng chung: xong", bang)
        self.assertIn("OG", bang)

    def test_so_sanh_va_doc_so_lieu(self) -> None:
        self.assertEqual(q._doc_so_lieu(["a=1", "b=2,5", "c=mm"]), {"a": 1, "b": 2.5, "c": "mm"})
        with self.assertRaises(ValueError):
            q._doc_so_lieu(["hong"])
        self.assertTrue(q._so_sanh(1, "<=", 2))
        self.assertFalse(q._so_sanh("a", "<=", "b"))
        self.assertTrue(q._so_sanh("a", "==", "a"))

    def test_kiem_quy_trinh(self) -> None:
        self.assertEqual(q.kiem_quy_trinh(q.doc_json(os.path.join(q.CHUNG, "quy-trinh-boc.json"))), [])
        hong = {
            "doi_chieu_toan_tu": ["=="],
            "buoc": [{"id": "B0", "pham_vi": "x", "doi_chieu": [{"op": "~"}]}, {"id": "B0"}],
        }
        loi = "\n".join(q.kiem_quy_trinh(hong))
        for mau in ("trùng", "thiếu 'ten'", "pham_vi lạ", "toán tử lạ"):
            self.assertIn(mau, loi)

    def test_kiem_nhom_boc_sai_he(self) -> None:
        da = q.doc_json(self.f)
        da["nhom_boc"] = {"CC": ["x"], "_ghi_chu": "bo qua"}
        q.ghi_json(self.f, da)
        loi = "\n".join(q.kiem(self.f))
        self.assertIn("nhom_boc có hệ 'CC'", loi)
        self.assertNotIn("_ghi_chu", loi)

    def test_cli(self) -> None:
        with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
            self.assertEqual(q.main(["tien-do", "--du-an", self.f]), 0)
            self.assertEqual(q.main(["cong", "--du-an", self.f, "--he", "OG"]), 1)
            self.assertEqual(q.main(["cong", "--du-an", self.f, "--he", "ZZ"]), 2)
            anh = self.anhs(2, "k")
            ma = ["xong", "--du-an", self.f, "--buoc", "B0", "--so-lieu"] + [
                "{}={}".format(*kv) for kv in self.B0.items()
            ]
            self.assertEqual(q.main(ma + ["--anh"] + anh[:1]), 0)
            self.assertEqual(q.main(["xong", "--du-an", self.f, "--buoc", "B0", "--so-lieu", "x"]), 2)
            for i in range(2):  # dấu * được mở rộng
                self.anh(f"lot{i}.png", f"l{i}".encode())
            b1 = [
                "xong",
                "--du-an",
                self.f,
                "--he",
                "OG",
                "--buoc",
                "B1",
                "--so-lieu",
                "chua_phan_loai=0",
                "da_doi_layer=2",
                "du_kien_doi_layer=2",
                "--anh",
                os.path.join(self.d, "lot*.png"),
            ]
            self.assertEqual(q.main(b1), 0)
            self.assertEqual(len(q.tai_tien_do(self.f)["he"]["OG"]["B1"]["anh"]), 2)
            self.assertEqual(q.main(["xong-nhom", "--du-an", self.f, "--he", "OG", "--nhom", "A"]), 1)


class ChecklistExcelTests(unittest.TestCase):
    def test_tom_tat_va_chu_thich(self) -> None:
        dong: list[dict[str, bool]] = [{"dat": True}, {"dat": False}, {}]
        self.assertEqual(checklist.tom_tat(dong), (1, 3))
        self.assertIn("1/3 dòng", checklist.chu_thich(dong))
        self.assertIn("2 dòng cần người kiểm tra", checklist.chu_thich(dong))


class CliTests(unittest.TestCase):
    def test_tao_gop_kiem(self) -> None:
        with (
            tempfile.TemporaryDirectory() as t,
            contextlib.redirect_stdout(io.StringIO()),
            contextlib.redirect_stderr(io.StringIO()),
        ):
            dich = os.path.join(t, "da")
            self.assertEqual(q.main(["tao", "--ma", "DA", "--dich", dich, "--cho-phep-trong-repo"]), 0)
            f = os.path.join(dich, "du-an.json")
            self.assertEqual(q.main(["kiem", "--du-an", f]), 0)
            self.assertEqual(q.main(["gop", "--du-an", f]), 0)
            self.assertEqual(q.main(["tao", "--ma", "DA", "--dich", dich]), 2)  # trong repo hoặc đã có


if __name__ == "__main__":
    unittest.main()
