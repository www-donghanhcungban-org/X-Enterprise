import re
import runpy
import shutil
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
from xml.etree import ElementTree

from addin.XMep import build_revit
from xmcp.cad_tools import CadToolError, mep_catalog

ROOT = Path(__file__).resolve().parents[1]
MEP = ROOT / "addin/XMep"


class Roadmap(unittest.TestCase):
    def test_signing_is_explicit_and_fail_closed(self) -> None:
        with patch.object(build_revit, "run_tool") as run:
            with self.assertRaises(ValueError):
                build_revit.sign(Path("XMEP"), "bad")
            run.assert_not_called()
            run.side_effect = RuntimeError("signature failed")
            with self.assertRaisesRegex(RuntimeError, "signature failed"):
                build_revit.sign(Path("XMEP"), "A" * 40)
            self.assertIn("A" * 40, run.call_args.args)

    def test_addins_use_the_product_version(self) -> None:
        version = (ROOT / "VERSION").read_text("ascii").strip()
        for project in (MEP / "AutoCAD/XEnterprise.Mep.AutoCAD.csproj", MEP / "Publish/Layout.csproj"):
            props = ElementTree.parse(project)  # noqa: S314 - tệp dự án cục bộ
            self.assertIn("VERSION", props.findtext("PropertyGroup/Version") or "")
        self.assertEqual(build_revit.product_version(), version)
        for name in ("AutoCAD/Core/Env.cs", "Publish/Look.cs", "Publish/Ui.cs"):
            self.assertNotRegex((MEP / name).read_text("utf8"), r"1\.2\.0|R7\.9")

    def test_each_mep_milestone_follows_the_previous_minor(self) -> None:
        plan = (ROOT / "docs/autopilot/PLAN.md").read_text("utf8")
        roadmap = (ROOT / "docs/plans/2026-12-28-x-enterprise.md").read_text("utf8")
        tasks = re.findall(r"`T-(12[2-8])` (\d+\.\d+\.\d+) ·", plan)
        versions = [f"0.{minor}.0" for minor in range(8, 13)]
        self.assertEqual([int(task) for task, _ in tasks], list(range(122, 129)))
        self.assertEqual([v for _, v in tasks], [versions[0]] * 2 + [versions[1]] * 2 + versions[2:])
        rows = re.findall(r"^\| \*\*(\d+\.\d+\.\d+) ·", roadmap, re.MULTILINE)
        start = rows.index("0.7.0")
        self.assertEqual(rows[start + 1 : start + 6], versions)


class LocalCatalog(unittest.TestCase):
    def test_catalog_matches_commands_and_honours_both_limits(self) -> None:
        data = (ROOT / "src/xmcp/data/xmep.txt").read_text("utf8").splitlines()
        self.assertEqual(mep_catalog("", 100, 12000).splitlines()[1:], data)
        modules = (MEP / "AutoCAD/Modules").glob("*.cs")
        names = re.findall(r'\[CommandMethod\("([^"]+)"', "\n".join(p.read_text("utf8") for p in modules))
        self.assertCountEqual([row.split(" · ")[0] for row in data], names)
        self.assertEqual({row.split(" · ")[1] for row in data}, {"CHUNG", "CTN", "DHKK", "DIEN", "PCCC"})
        self.assertIn("XE_KLNHAN", mep_catalog("  xe_klnhan  ", 1, 500))
        self.assertIn("0 kết quả", mep_catalog("XE_KLNHAN;QUIT", 1, 500))
        self.assertEqual(len(mep_catalog("Pccc", 2, 500).splitlines()), 3)
        clipped = mep_catalog("", 100, 500)
        self.assertLessEqual(len(clipped), 500)
        self.assertIn("72 kết quả", clipped)
        self.assertTrue(all(line in data for line in clipped.splitlines()[1:]))
        for limit in (-1, 0, 101, True):
            with self.assertRaises(CadToolError):
                mep_catalog("", limit, 500)


class Cad(unittest.TestCase):
    def test_commands(self) -> None:
        sources = list((MEP / "AutoCAD").rglob("*.cs"))
        text = "\n".join(p.read_text("utf8") for p in sources)
        names = re.findall(r'\[CommandMethod\("([^"]+)"', text)
        self.assertEqual(len(names), 72)
        self.assertEqual(len(set(names)), 72)
        self.assertTrue(all(re.fullmatch("XE_[A-Z0-9]+", n) for n in names))
        self.assertTrue({"XE_XUATKL", "XE_KLNHAN", "XE_KLVUNG"} <= set(names))
        self.assertNotRegex(text, "(?i)httools|HT_")
        self.assertIn("vohuutai01ak-cpu", (MEP / "THIRD-PARTY.txt").read_text("utf8"))


class Package(unittest.TestCase):
    def test_revit_option_requires_complete_stage(self) -> None:
        args = runpy.run_path(str(ROOT / "scripts/build-installer.py"))["compiler_args"]
        with TemporaryDirectory() as tmp:
            stage = Path(tmp)
            option = "/DWithRevit"
            self.assertNotIn(option, args("0.9.0", stage, stage / "setup.iss"))
            with self.assertRaises(FileNotFoundError):
                args("0.9.0", stage, stage / "setup.iss", require_revit=True)
            revit = stage / "revit"
            payload = revit / "XMEP"
            payload.mkdir(parents=True)
            (revit / "XMEP.addin").write_bytes(b"one")
            with self.assertRaises(FileNotFoundError):
                args("0.9.0", stage, stage / "setup.iss")
            (revit / "XMEP.Publish.addin").write_bytes(b"two")
            for name in ("Main", "Single", "Level", "Route", "Core", "Dim"):
                (payload / f"XMEP.Pro.{name}.dll").write_bytes(b"module")
            for file in (
                "XEnterprise.Mep.Layout.dll",
                "XMEP.Issue.R79.2024.dll",
                "XMEP_DocCad.scr",
                "THIRD-PARTY.txt",
            ):
                (payload / file).write_bytes(b"payload")
            resources = MEP / "Revit/resources"
            families = sorted(resources.rglob("*.rfa"))
            self.assertEqual(len(families), 25)
            for source in families:
                dest = payload / source.relative_to(resources)
                dest.parent.mkdir(exist_ok=True, parents=True)
                shutil.copyfile(source, dest)
            sample = payload / families[0].relative_to(resources)
            saved = sample.read_bytes()
            sample.unlink()
            with self.assertRaises(FileNotFoundError):
                args("0.9.0", stage, stage / "setup.iss")
            sample.write_bytes(bytes([saved[0] ^ 1]) + saved[1:])
            with self.assertRaises(ValueError):
                args("0.9.0", stage, stage / "setup.iss")
            sample.write_bytes(saved)
            extra = revit / "unexpected.RFA"
            extra.write_bytes(saved)
            with self.assertRaises(ValueError):
                args("0.9.0", stage, stage / "setup.iss")
            extra.unlink()
            self.assertIn(option, args("0.9.0", stage, stage / "setup.iss"))
            (payload / "XMEP.Issue.R79.2024.dll").write_bytes(b"")
            with self.assertRaises(FileNotFoundError):
                args("0.9.0", stage, stage / "setup.iss")

    def test_revit_install_checks_ownership_before_first_write(self) -> None:
        script = (ROOT / "installer/xmcp.iss").read_text(encoding="utf8")
        prepare = script.split("function PrepareToInstall", 1)[1].split("\nend;", 1)[0]
        guard = "if TouchSystem then Result := CheckRevit;"
        self.assertIn(guard, prepare)
        self.assertLess(prepare.index(guard), prepare.index("if not UpgradingXmcp then exit;"))
        self.assertIn("if Result <> '' then exit;", prepare)
        install = script.split("procedure CurStepChanged", 1)[1].split("\nend;", 1)[0]
        self.assertLess(install.index("Sleep(3000)"), install.index("RevitError := CheckRevit;"))
        self.assertIn("if RevitError <> '' then RaiseException(RevitError);", install)
        check = script.split("function CheckRevit", 1)[1].split("\nend;", 1)[0]
        self.assertIn("Running('Revit.exe')", check)
        self.assertIn("DirExists(Folder + 'XMEP')", check)
        self.assertIn("UpgradingXmcp and", check)
        for name in ("XMEP.addin", "XMEP.Publish.addin"):
            self.assertIn(f"OwnedManifest(Folder, '{name}')", check)
        owner = script.split("function OwnedManifest", 1)[1].split("\nend;", 1)[0]
        self.assertIn("GetSHA256OfFile", owner)
        self.assertIn(r"{app}\revit-ownership", owner)
        self.assertIn(r'DestDir: "{app}\revit-ownership"; Flags: ignoreversion; Check: TouchSystem', script)

    def test_bundle(self) -> None:
        # scripts/cai-dat.ps1 chỉ chép bridge, nên manifest gốc phải dùng được khi thiếu X-MEP.
        original = ROOT / "addin/autocad/PackageContents.xml"
        bridge = "./Contents/2026/XmcpBridge.AutoCAD.dll"
        mep = "./Contents/2026/XEnterprise.Mep.AutoCAD.dll"

        def entries(path: Path) -> list[str]:
            tree = ElementTree.parse(path)  # noqa: S314 - manifest tĩnh do dự án quản lý
            return [node.attrib["ModuleName"] for node in tree.iter("ComponentEntry")]

        self.assertEqual(entries(original), [bridge])
        build = runpy.run_path(str(ROOT / "scripts/build-installer.py"))
        include = build["include_mep"]
        self.assertFalse(include("0.7.0", preview=False))
        self.assertTrue(include("0.7.0", preview=True))
        for version in ("0.8.0", "0.10.0", "0.12.0"):
            self.assertTrue(include(version, preview=False))
        with TemporaryDirectory() as tmp:
            bundle = Path(tmp)
            dest = bundle / "PackageContents.xml"
            (bundle / bridge).parent.mkdir(parents=True)
            (bundle / bridge).write_bytes(b"bridge")
            write = build["write_manifest"]
            write(bundle, with_mep=False)
            self.assertEqual(dest.read_bytes(), original.read_bytes())
            for missing in (bundle / mep, bundle / "X-MEP-NOTICES.txt"):
                missing.touch()
                with self.assertRaises(FileNotFoundError):
                    write(bundle, with_mep=True)
                self.assertEqual(entries(dest), [bridge])
                missing.write_bytes(b"content")
            write(bundle, with_mep=True)
            self.assertEqual(entries(dest), [bridge, mep])


class Revit(unittest.TestCase):
    def test_resources(self) -> None:
        folder = MEP / "Revit"
        self.assertEqual(len(list((folder / "resources").rglob("*.rfa"))), 25)
        for rsp in folder.glob("*.rsp"):
            for line in rsp.read_text("utf8").splitlines():
                path = line.split(":", 1)[1].split(",")[0].replace("\\", "/")
                self.assertTrue((folder / path).is_file(), path)
        templates = list(MEP.rglob("*.addin.template"))
        self.assertEqual(len(templates), 2)
        ids = set()
        for template in templates:
            root = ElementTree.parse(template)  # noqa: S314 - manifest tĩnh do dự án quản lý
            self.assertTrue(str(root.findtext("AddIn/FullClassName")).startswith("XMEP."))
            ids.add(root.findtext("AddIn/AddInId"))
        self.assertEqual(len(ids), 2)
        self.assertNotIn(None, ids)
        self.assertIn("XMEPCAD:", (folder / "resources/XMEP_DocCad.scr").read_text("utf8"))

    def test_missing_api_has_no_side_effects(self) -> None:
        with TemporaryDirectory() as tmp:
            out = Path(tmp) / "2024" / "XMEP"
            api = Path(tmp) / "Revit 2024"
            with patch("subprocess.check_output") as sdk:
                with self.assertRaisesRegex(FileNotFoundError, "RevitAPI.dll"):
                    build_revit.build(out, api, False)
                sdk.assert_not_called()
                self.assertFalse(out.parent.exists())

    def test_core_requires_sdk_10_but_no_revit_api(self) -> None:
        with TemporaryDirectory() as tmp:
            folder = Path(tmp)
            with (
                patch("shutil.which", return_value=str(folder / "dotnet")),
                patch("subprocess.check_output", return_value="8.0.424 [sdk]"),
                self.assertRaisesRegex(FileNotFoundError, "SDK 10"),
            ):
                build_revit.build(folder, folder / "missing", True)
            with self.assertRaises(FileNotFoundError):
                build_revit.run_tool(Path("unknown.exe"))

    def test_preserves_existing_addins(self) -> None:
        with TemporaryDirectory() as tmp:
            folder = Path(tmp)
            api = folder / "api"
            api.mkdir()
            for name in ("RevitAPI.dll", "RevitAPIUI.dll", "Xceed.Wpf.AvalonDock.dll"):
                (api / name).touch()
            target = folder / "2024"
            target.mkdir()
            old = target / "XMEP.addin"
            old.write_bytes(b"previous")
            with self.assertRaises(FileExistsError):
                build_revit.build(target / "XMEP", api, False)
            self.assertEqual(old.read_bytes(), b"previous")
            self.assertFalse((target / "XMEP").exists())

    def test_manifests_require_distinct_ids_and_local_assemblies(self) -> None:
        templates = [MEP / "Revit/resources/XMEP.addin.template", MEP / "Publish/XMEP.Publish.addin.template"]
        with TemporaryDirectory() as tmp:
            folder = Path(tmp)
            inputs = [folder / template.name for template in templates]
            for template, target in zip(templates, inputs, strict=True):
                target.write_bytes(template.read_bytes())
            original = inputs[1].read_text("utf8")
            first = ElementTree.parse(inputs[0]).findtext("AddIn/AddInId")  # noqa: S314 - bản sao mẫu cục bộ
            self.assertIsNotNone(first)
            result = build_revit.manifests(inputs)
            self.assertEqual(set(result), {"XMEP.addin", "XMEP.Publish.addin"})
            for name, xml in result.items():
                entry = ElementTree.fromstring(xml)  # noqa: S314 - XML do bộ dựng tạo từ mẫu cố định
                dll = "XMEP.Pro.Single.dll" if name == "XMEP.addin" else "XMEP.Issue.R79.2024.dll"
                self.assertEqual(entry.findtext("AddIn/Assembly"), "XMEP\\" + dll)
            for tag, value in (
                ("AddInId", str(first).upper()),
                ("AddInId", "bad-id"),
                ("Assembly", "../Other.dll"),
                ("Assembly", "XMEP.Pro.Single.dll"),
                ("FullClassName", "XMEP.Other"),
            ):
                with self.subTest(tag=tag, value=value):
                    xml = re.sub(f"<{tag}>.*?</{tag}>", f"<{tag}>{value}</{tag}>", original)
                    inputs[1].write_text(xml, encoding="utf8")
                    with self.assertRaises(ValueError):
                        build_revit.manifests(inputs)

    def test_auto_support_rehearsal_is_scoped(self) -> None:
        single = MEP / "Revit/src/Single"
        run = (single / "Rehearsal.cs").read_text("utf8")
        edit = run.split("static string Shift(", 1)[1].split("internal static WriteResult Run(", 1)[0]
        self.assertNotIn("MoveElement(doc,", edit)
        self.assertNotIn('LookupParameter("Duong_kinh").Set', edit)
        self.assertLess(edit.index("Check(newSize, offset)"), edit.index("DatGiaDo.TryHorizontal"))
        updater = (single / "SupportUpdater.cs").read_text("utf8")
        self.assertIn("AddTrigger(id, doc, new[] { source }", updater)
        self.assertIn("UnregisterUpdater(id, doc)", updater)
        self.assertNotIn("FilteredElementCollector", updater)

    def test_support_family_contract(self) -> None:
        revit = MEP / "Revit"
        families = list((revit / "resources/Families").glob("*.rfa"))
        self.assertEqual(len(families), 11)
        for path in families:
            self.assertTrue(path.name.startswith("XMEP_GD_"), path)
        source = (revit / "src/Main/DatGiaDo.cs").read_text("utf8")
        for key in ("He", "Ong", "Phien_ban"):
            self.assertIn(f'"XMEP_{key}"', source)
            self.assertIn(f'"HT_{key}"', source)  # đọc dữ liệu v1
        self.assertNotIn('GhiChu(fi, "HT_', source)
        for guid in ("16338f11-83dc-4aed-924b-e2b97cb77967", "62a796da-2181-4b7d-a89c-40a05b13b766"):
            self.assertIn(guid, source)

    def test_clean_sources(self) -> None:
        for path in MEP.rglob("*"):
            if path.suffix in {".cs", ".scr", ".rsp", ".template", ".txt"} and "obj" not in path.parts:
                self.assertNotRegex(
                    path.read_text("utf8").lower(), r"httools|ht2|codexprimaryruntime", str(path)
                )


class Publish(unittest.TestCase):
    def test_dwg_fallback_and_saved_setup_share_preflight(self) -> None:
        folder = MEP / "Publish"
        output = (folder / "Output.cs").read_text("utf8")
        review = (folder / "Review.cs").read_text("utf8")
        self.assertIn("if(setup!=null)return DWGExportOptions.GetPredefinedOptions(doc,setup)", output)
        self.assertIn('new DWGExportOptions{MergedViews=true,LayerMapping="ISO13567"}', output)
        self.assertIn('setup==null?options.LayerMapping=="ISO13567":count>0', output)
        self.assertEqual(output.count("DwgOptions(d,j.DwgSetup)"), 3)
        self.assertIn("Output.DwgOptions(doc,j.DwgSetup)", review)
        self.assertIn("!o.MergedViews", review)
        self.assertIn("!Output.HasLayers(j.DwgSetup,o,t.Count)", review)

    def test_native_pdf_and_commands(self) -> None:
        folder = MEP / "Publish"
        output = (folder / "Output.cs").read_text("utf8")
        self.assertIn("PdfFile(d,rows", output)
        self.assertNotIn("Pdf.Replace", output)
        self.assertIn("doc.PageCount==expected", (folder / "Pdf.cs").read_text("utf8"))
        commands = set()
        for file in ("Cad.cs", "Frame76.cs"):
            commands.update(re.findall(r'\[CommandMethod\("([^"]+)"', (folder / file).read_text("utf8")))
        self.assertEqual(len(commands), 4)
        scripts = "".join((folder / f).read_text("utf8") for f in ("DwgPack.cs", "Pack76.cs"))
        for command in commands:
            self.assertIn(command, scripts)
        self.assertIn("!jobs.ContainsKey(relative)", output)
        self.assertIn("StringComparer.OrdinalIgnoreCase", output)
        self.assertIn("!j.Preview||!j.Update", output)
        self.assertIn("j.Revision(", output)
        distribution = (folder / "Distribution.cs").read_text("utf8")
        self.assertIn('LocalApplicationData),"X-Enterprise","MEP","Publish"', distribution)
        self.assertNotIn("DesktopDirectory", distribution)
