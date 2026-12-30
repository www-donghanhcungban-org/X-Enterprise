using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;

// Exercise the shipped DLLs without starting Excel, Revit or a PDF/DWG renderer.
internal static class ExportTest
{
    static readonly XNamespace Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    static void Require(bool valid, string detail)
    {
        if (!valid) throw new InvalidDataException(detail);
    }

    static XDocument Xml(ZipArchive zip, string path)
    {
        using (var stream = zip.GetEntry(path).Open()) return XDocument.Load(stream);
    }

    static XElement Cell(XDocument doc, string address)
    {
        return doc.Descendants(Sheet+"c").Single(c => (string)c.Attribute("r")==address);
    }

    static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (TargetInvocationException ex)
        {
            if (ex.InnerException is T) return;
            throw;
        }
        throw new Exception("Expected "+typeof(T).Name);
    }

    static void View(Assembly main, string root)
    {
        var export = main.GetType("XMEP.Revit.Lenh.XuatExcelKL", true)
            .GetMethod("XuatBangDangXem", BindingFlags.NonPublic | BindingFlags.Static);
        var rows = new List<ValueTuple<object[], int>> {
            new ValueTuple<object[], int>(new object[] {1, "Ống gió 500×300", 12.375, "m²"}, 0),
            new ValueTuple<object[], int>(new object[] {2, "=1+2", 0.0, "m²"}, 4)
        };
        string path = Path.Combine(root, "Ống gió.xlsx");
        var args = new object[] {path, "Tầng 1", new[]{"STT","Diễn giải","SL","ĐVT"},
            new double[]{50,200,80,80}, rows};
        args[0] = Path.Combine(root, "wrong.xlsm");
        Reject<ArgumentException>(()=>export.Invoke(null, args));
        args[0] = path;
        export.Invoke(null, args);
        var original = File.ReadAllBytes(path);
        export.Invoke(null, args);
        Require(File.Exists(Path.Combine(root, "Ống gió (2).xlsx")) &&
            original.SequenceEqual(File.ReadAllBytes(path)), "View overwrite");
        using (var zip = new ZipArchive(File.OpenRead(path), ZipArchiveMode.Read))
        {
            var sheet = Xml(zip, "xl/worksheets/sheet1.xml");
            Require(Cell(sheet,"B3").Value=="Ống gió 500×300" && Cell(sheet,"C3").Value=="12.375" &&
                Cell(sheet,"C4").Value=="0", "View text, decimal or zero");
            var literal = Cell(sheet,"B4");
            Require(literal.Value=="=1+2" && (string)literal.Attribute("t")=="inlineStr" &&
                !sheet.Descendants(Sheet+"f").Any(), "Unexpected formula");
            Require(Xml(zip,"xl/workbook.xml").Descendants(Sheet+"definedName").Single().Value==
                "'Tầng 1'!$A$1:$D$4", "Print area");
        }
    }

    static void Pipes(Assembly main, string root)
    {
        var type = main.GetType("XMEP.Revit.Lenh.DongOngMang", true);
        var list = typeof(List<>).MakeGenericType(type);
        var detail = (IList)Activator.CreateInstance(list);
        string[] systems = {"Cấp nước", "Thoát nước", "PCCC", "Chiller", "Máng cáp"};
        foreach (var system in systems)
        {
            var row = Activator.CreateInstance(type, true);
            type.GetProperty("HeDat").SetValue(row, system, null);
            type.GetProperty("Ma").SetValue(row, system=="Máng cáp"?"MÁNG CÁP":"ỐNG", null);
            type.GetProperty("DienGiai").SetValue(row, "Mẫu "+system, null);
            type.GetProperty("Dvt").SetValue(row, "m", null);
            type.GetProperty("SL").SetValue(row, 2.125, null);
            if (system=="Chiller")
            {
                type.GetProperty("LopCachNhiet").SetValue(row, "Bọc thử", null);
                type.GetProperty("DienTichCachNhiet").SetValue(row, 1.25, null);
            }
            if (system=="PCCC") type.GetProperty("CanKiem").SetValue(row, "Kiểm tra phụ kiện", null);
            detail.Add(row);
        }
        var group = main.GetType("XMEP.Revit.Lenh.CuaSoKLOngMang",true)
            .GetMethod("Tong",BindingFlags.NonPublic | BindingFlags.Static);
        var order = (IList)group.Invoke(null,new object[]{detail});
        Require(order.Count==4,"Flagged row entered order");
        var write = main.GetType("XMEP.Revit.Lenh.ExcelKLOngMang",true)
            .GetMethod("Ghi",BindingFlags.NonPublic | BindingFlags.Static);
        string path = Path.Combine(root, "Ống và máng.xlsx");
        Action<int,string> quiet = (p,s)=>{};
        Reject<ArgumentException>(()=>write.Invoke(null,new object[]{path+".txt",detail,order,quiet}));
        write.Invoke(null,new object[]{path,detail,order,quiet});
        using (var zip = new ZipArchive(File.OpenRead(path), ZipArchiveMode.Read))
        {
            var names = Xml(zip,"xl/workbook.xml").Descendants(Sheet+"sheet")
                .Select(s=>(string)s.Attribute("name")).ToArray();
            Require(names.SequenceEqual(new[]{"Cấp nước","Chiller","Máng cáp","Thoát nước","Theo vị trí","Cần kiểm"}), "Order sheets");
            var positions = Xml(zip,"xl/worksheets/sheet5.xml");
            var flagged = Xml(zip,"xl/worksheets/sheet6.xml");
            Require(Cell(positions,"M2").Value=="2.125" && Cell(positions,"C6").Value=="Mẫu Máng cáp", "Position rows");
            Require(Cell(positions,"P7").Element(Sheet+"v").Value=="1.25" &&
                Cell(positions,"P7").Element(Sheet+"f").Value=="SUBTOTAL(109,P2:P6)", "Insulation subtotal");
            Require(flagged.Descendants(Sheet+"row").Count()==2 &&
                Cell(flagged,"C2").Value=="Mẫu PCCC", "Review rows");
            Require(Cell(Xml(zip,"xl/worksheets/sheet1.xml"),"I5").Value=="2.125", "Order quantity");
        }
        string collision = Path.Combine(root,"race.xlsx");
        Action<int,string> concurrent = (p,s)=>{ if(p==95) File.WriteAllText(collision,"other"); };
        Reject<IOException>(()=>write.Invoke(null,new object[]{collision,detail,order,concurrent}));
        Require(File.ReadAllText(collision)=="other","Concurrent export overwritten");
        File.Delete(collision);
        Action<int,string> cancel = (p,s)=>{throw new OperationCanceledException();};
        Reject<OperationCanceledException>(()=>write.Invoke(null,new object[]{collision,detail,order,cancel}));
        Require(!File.Exists(collision) && !Directory.GetFiles(root,".X-MEP-*").Any(),"Incomplete workbook");
    }

    static void Publish(Assembly issue, string root)
    {
        var deliver = issue.GetType("XMEP.Issue.Distribution",true).GetMethod("Deliver");
        var control = issue.GetType("XMEP.Issue.DeliveryControl",true);
        var cancel = control.GetMethod("Cancel",BindingFlags.NonPublic | BindingFlags.Instance);
        var stage = Directory.CreateDirectory(Path.Combine(root,"stage")).FullName;
        var target = Directory.CreateDirectory(Path.Combine(root,"out")).FullName;
        var names = new[]{@"PDF\Tầng 1.pdf", @"DWG\Tầng 2.dwg"};
        foreach (var name in names)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(stage,name)));
            File.WriteAllText(Path.Combine(stage,name), "Synthetic fixture "+name);
        }
        var token = Activator.CreateInstance(control,true);
        Reject<InvalidOperationException>(()=>deliver.Invoke(null,new object[]{
            stage,target,new[]{names[0],names[0].ToUpperInvariant()},null,null}));
        Action stop = ()=>cancel.Invoke(token,null);
        Reject<OperationCanceledException>(()=>deliver.Invoke(null,new object[]{stage,target,names,token,stop}));
        Require(!Directory.GetFiles(target,"*",SearchOption.AllDirectories).Any(),"Late cancel left files");
        deliver.Invoke(null,new object[]{stage,target,names,null,null});
        Reject<InvalidOperationException>(()=>deliver.Invoke(null,new object[]{stage,target,names,null,null}));
        foreach (var name in names)
            Require(File.ReadAllBytes(Path.Combine(stage,name)).SequenceEqual(File.ReadAllBytes(Path.Combine(target,name))),
                "Publish copy mismatch");
    }

    internal static void Run(Assembly main, Assembly issue, string samples)
    {
        var root = Path.Combine(Path.GetTempPath(),"xmep-check-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            View(main, root);
            Pipes(main, root);
            Console.WriteLine("PASS XLSX view, positions, order, review, insulation, conflict and cancellation");
            Publish(issue, root);
            Console.WriteLine("PASS Publish delivery, late cancellation, rollback and retry with synthetic files");
            if (samples!=null)
            {
                Directory.CreateDirectory(samples);
                foreach (var file in Directory.GetFiles(root,"*.xlsx"))
                    File.Copy(file,Path.Combine(samples,Path.GetFileName(file)));
            }
        }
        finally { Directory.Delete(root,true); }
    }
}
