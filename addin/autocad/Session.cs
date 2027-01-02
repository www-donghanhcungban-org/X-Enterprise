using System.Text.Json.Nodes;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;

namespace Xmcp;

/// <summary>Mở, đóng, chép bản vẽ, zoom và plot PDF. Không chạy trong giao dịch; không bao giờ ghi đè hay bỏ thay đổi chưa lưu.</summary>
public static partial class Writes
{
    private static readonly string[] SessionCommands = ["drawing_open", "drawing_close", "drawing_save_copy", "view_zoom", "plot_pdf"];

    private static JsonObject Session(string command, JsonObject config, Document doc, bool commit, string? expected)
    {
        try
        {
            return command switch
            {
                "drawing_open" => DrawingOpen(config, commit, expected),
                "drawing_close" => DrawingClose(config, doc, commit, expected),
                "drawing_save_copy" => DrawingSaveCopy(config, doc, commit, expected),
                "view_zoom" => ViewZoom(config, doc, commit, expected),
                _ => PlotPdf(config, doc, commit, expected),
            };
        }
        catch (Autodesk.AutoCAD.Runtime.Exception ex)
        {
            return Failure("E-AUTOCAD: " + ex.ErrorStatus);
        }
    }

    private static JsonObject DrawingOpen(JsonObject config, bool commit, string? expected)
    {
        var error = Pure.UnknownKey(config, "", "path", "readOnly", "dryRun") ?? Pure.LocalPath(config, ".dwg", out _)
            ?? Pure.GetBool(config, "readOnly", out _);
        if (error is not null)
        {
            return Failure(error);
        }

        Pure.LocalPath(config, ".dwg", out var path);
        Pure.GetBool(config, "readOnly", out var readOnly);
        if (!File.Exists(path))
        {
            return Failure("E-OPEN-FILE: không thấy tệp");
        }

        path = Path.GetFullPath(path);
        var documents = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager;
        var opened = documents.Cast<Document>().FirstOrDefault(d => string.Equals(d.Name, path, StringComparison.OrdinalIgnoreCase));
        var digest = Pure.PlanDigest([$"open:{path.ToUpperInvariant()}:{readOnly}:{opened?.IsReadOnly.ToString() ?? "new"}"]);
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var what = (opened is null ? "mở " : "chuyển sang tab đang mở ") + $"\"{path}\"" + Pure.OpenNote(readOnly == true, opened?.IsReadOnly);
        if (!commit)
        {
            return Done("Sẽ " + what, 1, [], digest);
        }

        documents.MdiActiveDocument = opened ?? DocumentCollectionExtension.Open(documents, path, readOnly == true);
        return Done("Đã " + what, 1, [], digest);
    }

    private static bool Unsaved(Document doc)
    {
        dynamic document = doc.GetAcadDocument();
        return !(bool)document.Saved;
    }

    private static JsonObject DrawingClose(JsonObject config, Document doc, bool commit, string? expected)
    {
        if (Pure.UnknownKey(config, "", "dryRun") is { } unknown)
        {
            return Failure(unknown);
        }

        // Không bao giờ bỏ thay đổi: còn chưa lưu thì người dùng quyết (drawing_save hoặc tự đóng).
        if (Unsaved(doc))
        {
            return Failure("E-CLOSE-UNSAVED: bản vẽ còn thay đổi chưa lưu; drawing_save trước, hoặc người dùng tự đóng nếu muốn bỏ");
        }

        var digest = Pure.PlanDigest([$"close:{doc.Name.ToUpperInvariant()}"]);
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var name = doc.Name;
        if (!commit)
        {
            return Done($"Sẽ đóng \"{name}\"", 1, [], digest);
        }

        DocumentExtension.CloseAndDiscard(doc); // đã kiểm không có gì chưa lưu
        return Done($"Đã đóng \"{name}\"", 1, [], digest);
    }

    private static JsonObject DrawingSaveCopy(JsonObject config, Document doc, bool commit, string? expected)
    {
        var error = Pure.UnknownKey(config, "", "path", "dryRun") ?? Pure.LocalPath(config, ".dwg", out _);
        if (error is not null)
        {
            return Failure(error);
        }

        Pure.LocalPath(config, ".dwg", out var path);
        path = Path.GetFullPath(path);
        if (File.Exists(path) || !Directory.Exists(Path.GetDirectoryName(path)))
        {
            return Failure("E-COPY-PATH: tệp đích đã tồn tại hoặc chưa có thư mục; lệnh không ghi đè");
        }

        var digest = Pure.PlanDigest([$"savecopy:{doc.Name.ToUpperInvariant()}:{path.ToUpperInvariant()}"]);
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        if (!commit)
        {
            return Done($"Sẽ chép bản đang mở ra \"{path}\"", 1, [], digest);
        }

        using (doc.LockDocument())
        {
            var version = doc.Database.OriginalFileVersion;
            doc.Database.SaveAs(path, version is DwgVersion.Unknown or DwgVersion.MC0To0 ? DwgVersion.Current : version);
        }

        return Done($"Đã chép ra \"{path}\"; bản vẽ đang mở không đổi tên", 1, [], digest);
    }

    private static JsonObject ViewZoom(JsonObject config, Document doc, bool commit, string? expected)
    {
        if ((Pure.UnknownKey(config, "", "window", "dryRun") ?? Pure.ParseWindow(config["window"], out _)) is { } error)
        {
            return Failure(error);
        }

        Pure.ParseWindow(config["window"], out var w);
        var digest = Pure.PlanDigest([$"zoom:{Num(w.MinX)},{Num(w.MinY)},{Num(w.MaxX)},{Num(w.MaxY)}"]);
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var where = $"({Num(w.MinX)}, {Num(w.MinY)}) – ({Num(w.MaxX)}, {Num(w.MaxY)})";
        if (!commit)
        {
            return Done("Sẽ zoom tới " + where, 1, [], digest);
        }

        // Mặt bằng nhìn từ trên: đặt tâm và khổ khung nhìn hiện hành.
        using var view = doc.Editor.GetCurrentView();
        view.ViewDirection = Vector3d.ZAxis;
        view.Target = Point3d.Origin;
        view.ViewTwist = 0;
        view.CenterPoint = new Point2d((w.MinX + w.MaxX) / 2, (w.MinY + w.MaxY) / 2);
        var ratio = view.Width / view.Height;
        view.Height = Math.Max(w.MaxY - w.MinY, (w.MaxX - w.MinX) / ratio);
        view.Width = view.Height * ratio;
        doc.Editor.SetCurrentView(view);
        return Done("Đã zoom tới " + where, 1, [], digest);
    }

    private static JsonObject PlotPdf(JsonObject config, Document doc, bool commit, string? expected)
    {
        if (Pure.ParsePlot(config, out var parsed) is { } parseError)
        {
            return Failure(parseError);
        }

        var p = parsed!;
        var path = Path.GetFullPath(p.Path);
        if (File.Exists(path) || !Directory.Exists(Path.GetDirectoryName(path)))
        {
            return Failure("E-PLOT-PATH: tệp PDF đã tồn tại hoặc chưa có thư mục; lệnh không ghi đè");
        }

        if (!doc.Database.TileMode)
        {
            return Failure("E-PLOT-LAYOUT: chỉ plot vùng của Model; người dùng chuyển sang tab Model");
        }

        if (PlotFactory.ProcessPlotState != ProcessPlotState.NotPlotting)
        {
            return Failure("E-BUSY: AutoCAD đang plot");
        }

        var w = p.Window;
        Matrix3d toView;
        string looking;
        using (var view = doc.Editor.GetCurrentView())
        {
            toView = WcsToDcs(view);
            looking = $"{Num(view.ViewDirection.X)},{Num(view.ViewDirection.Y)},{Num(view.ViewDirection.Z)}:{Num(view.ViewTwist)}";
        }

        // Cửa sổ plot tính theo toạ độ khung nhìn: khung nhìn xoay hay nhìn nghiêng thì khác toạ độ mô hình.
        var area = Pure.PlotArea(w, (x, y) =>
        {
            var q = new Point3d(x, y, 0).TransformBy(toView);
            return (q.X, q.Y);
        });
        if (area is not { } shown)
        {
            return Failure("E-PLOT-VIEW: khung nhìn hiện hành nhìn ngang mặt bằng nên vùng in không có diện tích; view_zoom để về mặt bằng rồi thử lại");
        }

        var digest = Pure.PlanDigest([$"plot:{path.ToUpperInvariant()}:{Num(w.MinX)},{Num(w.MinY)},{Num(w.MaxX)},{Num(w.MaxY)}:{p.Media}:{p.Style}:{looking}"]);
        if (Changed(digest, expected) is { } changed)
        {
            return changed;
        }

        var summary = $"{p.Media} vào \"{path}\"";
        if (!commit)
        {
            return Done("Sẽ plot " + summary, 1, [], digest);
        }

        using var documentLock = doc.LockDocument();
        var background = Autodesk.AutoCAD.ApplicationServices.Core.Application.GetSystemVariable("BACKGROUNDPLOT");
        Autodesk.AutoCAD.ApplicationServices.Core.Application.SetSystemVariable("BACKGROUNDPLOT", (short)0);
        try
        {
            using var tr = doc.Database.TransactionManager.StartTransaction();
            var layouts = (DBDictionary)tr.GetObject(doc.Database.LayoutDictionaryId, OpenMode.ForRead);
            var layout = (Layout)tr.GetObject(layouts.GetAt("Model"), OpenMode.ForRead);
            using var settings = new PlotSettings(true);
            settings.CopyFrom(layout);
            var validator = PlotSettingsValidator.Current;
            validator.SetPlotConfigurationName(settings, "DWG To PDF.pc3", null);
            validator.RefreshLists(settings);
            var size = p.Media switch { "A0" => "841.00_x_1189.00", "A1" => "594.00_x_841.00", "A2" => "420.00_x_594.00", "A3" => "297.00_x_420.00", _ => "210.00_x_297.00" };
            var turned = string.Join("_x_", size.Split("_x_").Reverse());
            var wide = shown.MaxX - shown.MinX >= shown.MaxY - shown.MinY;
            var media = validator.GetCanonicalMediaNameList(settings).Cast<string>()
                .Where(m => m.Contains(wide ? turned : size, StringComparison.Ordinal))
                .OrderByDescending(m => m.Contains("full_bleed", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
            if (media is null)
            {
                return Failure($"E-PLOT-MEDIA: máy in PDF không có khổ {p.Media}");
            }

            validator.SetCanonicalMediaName(settings, media);
            validator.SetPlotWindowArea(settings, new Extents2d(shown.MinX, shown.MinY, shown.MaxX, shown.MaxY));
            validator.SetPlotType(settings, Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
            validator.SetUseStandardScale(settings, true);
            validator.SetStdScaleType(settings, StdScaleType.ScaleToFit);
            validator.SetPlotCentered(settings, true);
            validator.SetPlotRotation(settings, PlotRotation.Degrees000); // khổ giấy đã chọn đúng chiều; bỏ góc xoay chép từ layout
            if (p.Style is not null)
            {
                validator.SetCurrentStyleSheet(settings, p.Style);
            }

            using var info = new PlotInfo { Layout = layout.ObjectId };
            info.OverrideSettings = settings;
            using var checker = new PlotInfoValidator { MediaMatchingPolicy = MatchingPolicy.MatchEnabled };
            checker.Validate(info);
            using var engine = PlotFactory.CreatePublishEngine();
            engine.BeginPlot(null, null);
            engine.BeginDocument(info, doc.Name, null, 1, true, path);
            using var page = new PlotPageInfo();
            engine.BeginPage(page, info, true, null);
            engine.BeginGenerateGraphics(null);
            engine.EndGenerateGraphics(null);
            engine.EndPage(null);
            engine.EndDocument(null);
            engine.EndPlot(null);
        }
        finally
        {
            Autodesk.AutoCAD.ApplicationServices.Core.Application.SetSystemVariable("BACKGROUNDPLOT", background);
        }

        return File.Exists(path)
            ? Done("Đã plot " + summary, 1, [], digest)
            : Failure("E-PLOT: AutoCAD không báo lỗi nhưng không có tệp PDF");
    }

    /// <summary>Cùng phép đổi với <c>HomeXuat.WcsToDcs</c> của X-MEP.</summary>
    private static Matrix3d WcsToDcs(ViewTableRecord v) =>
        (Matrix3d.Rotation(-v.ViewTwist, v.ViewDirection, v.Target)
            * Matrix3d.Displacement(v.Target - Point3d.Origin)
            * Matrix3d.PlaneToWorld(v.ViewDirection)).Inverse();
}
