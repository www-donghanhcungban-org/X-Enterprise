using System.Text.Json.Nodes;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;

[assembly: CommandClass(typeof(Xmcp.Tests.SaveCommand))]

namespace Xmcp.Tests;

/// <summary>
/// XMCPTHULUU: chỉ chạy trong acad.exe (lưu qua COM). Vẽ một DIM vào BẢN SAO đang mở, lưu bằng drawing_save lúc AutoCAD rảnh
/// như bridge thật, rồi mở và đóng tệp XMCP_THU_MO bằng drawing_open, drawing_close. Ghi kết quả ra XMCP_THU_OUT rồi thoát AutoCAD.
/// </summary>
public sealed class SaveCommand
{
    [CommandMethod("XMCPTHULUU", CommandFlags.Session)]
    public void Run() => Application.Idle += OnIdle;

    private static void OnIdle(object? sender, EventArgs e)
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        if (doc is null || !doc.Editor.IsQuiescent)
        {
            return;
        }

        Application.Idle -= OnIdle;
        var log = new List<string>();
        try
        {
            // Chốt an toàn: chỉ chạy trên tệp mang tên bản sao.
            if (!Path.GetFileName(doc.Name).StartsWith("thu-luu", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("tệp phải tên thu-luu*.dwg");
            }

            string layer;
            using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
            {
                layer = ((LayerTableRecord)tr.GetObject(doc.Database.Clayer, OpenMode.ForRead)).Name;
            }

            var dimension = new JsonObject
            {
                ["dimensions"] = new JsonArray(new JsonObject { ["x1"] = 0, ["y1"] = 0, ["x2"] = 1110, ["y2"] = 0, ["px"] = 0, ["py"] = 300, ["layer"] = layer }),
            };
            log.Add(Step(doc, "dimension_create", dimension.ToJsonString(), out _));
            log.Add("DBMOD trước lưu: " + Application.GetSystemVariable("DBMOD"));
            var unsaved = Call(doc, "drawing_close", "{}", null);
            Check(log, "drawing_close từ chối bản vẽ chưa lưu", unsaved["previewToken"] is null && Show(unsaved).Contains("E-CLOSE-UNSAVED"), Show(unsaved));
            log.Add(Step(doc, "drawing_save", "{}", out var token));
            log.Add("DBMOD sau lưu: " + Application.GetSystemVariable("DBMOD"));
            log.Add("dùng lại token: " + Show(Call(doc, "drawing_save", "{}", token)));
            OpenAndClose(doc, log);
        }
        catch (System.Exception ex)
        {
            log.Add("LỖI " + ex);
        }

        File.WriteAllLines(Environment.GetEnvironmentVariable("XMCP_THU_OUT")!, log);
        doc.SendStringToExecute("_.QUIT\n", true, false, false); // đã lưu nên không hỏi gì
    }

    private static void OpenAndClose(Document first, List<string> log)
    {
        var path = Path.GetFullPath(Environment.GetEnvironmentVariable("XMCP_THU_MO")!);
        string Config(bool readOnly) => new JsonObject { ["path"] = path, ["readOnly"] = readOnly }.ToJsonString();
        Check(log, "mở chỉ đọc", Step(first, "drawing_open", Config(true), out _) is var opened && opened.Contains("Đã mở") && opened.Contains("(chỉ đọc)"), opened);
        var second = Application.DocumentManager.Cast<Document>().Single(d => string.Equals(d.Name, path, StringComparison.OrdinalIgnoreCase));
        Check(log, "tab mở ra thật sự chỉ đọc", second.IsReadOnly, second.IsReadOnly);

        // Tab đầu đang mở để ghi: xin chỉ đọc thì phải nói đúng trạng thái của tab.
        var same = Show(Call(second, "drawing_open", new JsonObject { ["path"] = first.Name, ["readOnly"] = true }.ToJsonString(), null));
        Check(log, "tab đang mở để ghi không bị báo là chỉ đọc", same.Contains("không đổi sang chỉ đọc") && !same.Contains("(chỉ đọc)"), same);

        var closed = Step(second, "drawing_close", "{}", out _);
        var left = Application.DocumentManager.Cast<Document>().Select(d => Path.GetFileName(d.Name)).ToList();
        Check(log, "drawing_close đóng đúng bản vẽ", closed.Contains("Đã đóng") && left.SequenceEqual([Path.GetFileName(first.Name)]), closed + " | còn: " + string.Join(", ", left));
    }

    private static void Check(List<string> log, string name, bool ok, object detail) => log.Add($"{(ok ? "đạt" : "HỎNG")}  {name}: {detail}");

    private static JsonObject Call(Document doc, string command, string config, string? token) =>
        (JsonObject)Writes.RunOn(command, Pure.ParseObject(config)!, doc, token is null ? null : doc.Name, token is null, new JsonObject { ["previewToken"] = token });

    private static string Step(Document doc, string command, string config, out string? token)
    {
        var preview = Call(doc, command, config, null);
        token = preview["previewToken"]?.GetValue<string>();
        return token is null ? Show(preview) : Show(preview) + "\n  → " + Show(Call(doc, command, config, token));
    }

    private static string Show(JsonObject r) => $"{r["success"]} {r["summary"]} {r["messages"]?.ToJsonString()} {r["errors"]?.ToJsonString()}";
}
