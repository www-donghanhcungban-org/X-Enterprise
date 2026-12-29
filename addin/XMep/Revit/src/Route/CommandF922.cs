using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace XMEP.BoLenh
{
    public sealed class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication app)
        {
            RoutePalette.Register(app);
            try { app.CreateRibbonTab("X-MEP"); }
            catch (Autodesk.Revit.Exceptions.ArgumentException) { }
            var panel = app.GetRibbonPanels("X-MEP").FirstOrDefault(p => p.Name == "Tuyến MEP")
                ?? app.CreateRibbonPanel("X-MEP", "Tuyến MEP");
            if (!panel.GetItems().Any(i => i.Name == "XMEP.RouteKit"))
            {
                var button = new PushButtonData("XMEP.RouteKit", "Công cụ\ntuyến MEP",
                    typeof(Command).Assembly.Location, typeof(Command).FullName);
                button.ToolTip = "X-MEP · "+typeof(Command).Assembly.GetName().Name+" · Dựng, căn chỉnh và nối tuyến theo từng hệ MEP.";
                button.Image = Dialogs.RibbonIcon(16);
                button.LargeImage = Dialogs.RibbonIcon(32);
                panel.AddItem(button);
            }
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            RoutePalette.Close(app);
            return Result.Succeeded;
        }
    }

    internal enum SystemGroup { Duct, Pipe, Fire, Tray, Fabrication, Common }

    internal enum Operation
    {
        Bloom, Tap, Down45, Right, Down, Left, Up, Flip, Rotate, Rotate180, Delete, Divide,
        Disconnect, MoveConnect, MoveAlignConnect, Align, Branch, BranchExtend,
        Sum, FabMoveAlign, FabMove, Section, CopyParameter, Up45, Offset
    }

    internal sealed class Option
    {
        internal Operation Operation { get; }
        internal string Name { get; }
        internal Option(Operation operation, string name) { Operation = operation; Name = name; }
        public override string ToString() => Name;
    }

    [Transaction(TransactionMode.Manual)]
    public sealed partial class Command : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var ui = data.Application.ActiveUIDocument;
            if (ui == null || ui.Document.IsFamilyDocument) return Result.Cancelled;

            try
            {
                RoutePalette.Show(data.Application);
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (OperationCanceledException) { return Result.Cancelled; }
            catch (Exception ex)
            {
                TaskDialog.Show("X-MEP · Công cụ tuyến MEP", ex.Message);
                return Result.Cancelled;
            }
        }

        internal static void Run(UIDocument ui, IntPtr owner, SystemGroup group, Operation action)
        {
            if(action==Operation.Offset){

                 int mode=CommandTiles.SelectedMode;bool side=mode>=2;
 double mm=CommandTiles.SelectedHeight*(mode%2==0?1:-1);
 while(true){
 var a=Pick(ui,e=>e is Autodesk.Revit.DB.Mechanical.Duct || e is Autodesk.Revit.DB.Plumbing.Pipe || e is Autodesk.Revit.DB.Electrical.CableTray,"Chọn điểm đầu · Esc để dừng");
 bool across=!side && ui.Document.GetElement(a.ElementId) is Autodesk.Revit.DB.Plumbing.Pipe fp && Model.InGroup(fp,SystemGroup.Fire);
 var b=Pick(ui,e=>e.Id==a.ElementId||(across && e is Autodesk.Revit.DB.Plumbing.Pipe && Model.InGroup(e,SystemGroup.Fire)),side?"Chọn phía cần đổi cao độ trên cùng đoạn":across?"Chọn điểm cuối cùng tuyến thẳng qua tê":"Chọn điểm cuối trên cùng đoạn");
 Model.Route912(ui.Document,a.ElementId,b.ElementId,a.GlobalPoint,b.GlobalPoint,CommandTiles.SelectedAngle,mm,side,()=>Dialogs.Choose(owner,"Cút 90° thiếu chỗ",new[]{"Hủy, giữ nguyên tuyến",$"Dùng cút 45° lần này · giữ độ chênh {mm:0.##} mm"})==1,extra=>Dialogs.Choose(owner,"Thiếu chỗ đặt Z 45°",new[]{"Hủy, giữ nguyên tuyến",$"Kéo dài đầu trống thêm {extra:0} mm để đặt Z"})==1,bid=>Dialogs.Choose(owner,"Cút cong thiếu chỗ đặt Z 45°",new[]{"Hủy, giữ nguyên tuyến",$"Đổi cút {bid} sang cút vuông (đầu 20 mm) và đặt Z"})==1);
 }}Repeat(first => RunOnce(ui, owner, group, action, first));
        }

        internal static void Repeat(Func<bool, bool> once)
        {
            bool first = true;
            while (once(first)) first = false;
        }

        static bool RunOnce(UIDocument ui, IntPtr owner, SystemGroup group, Operation action, bool firstPass)
        {
            var doc = ui.Document;
            Func<Element, bool> inGroup = e => Model.InGroup(e, group);
            switch (action)
            {
                case Operation.Bloom:
                {
                    var items = Many(ui, inGroup, "Chọn phần tử có đầu nối trống. Bấm Finish để xác nhận.", firstPass);
                    Model.Change(doc, "X-MEP · Kéo tuyến", () => Model.Bloom(doc, items, group));
                    break;
                }
                case Operation.Up45:
                case Operation.Down45:
                case Operation.Right:
                case Operation.Down:
                case Operation.Left:
                case Operation.Up:
                {
                    var hit = Pick(ui, e => inGroup(e) && e is MEPCurve, "Chọn gần đầu trống của đoạn thẳng.");
                    var open = PickEnd(doc, hit, group, true);
                    Model.Change(doc, "X-MEP · Tạo cút", () => Model.Elbow(doc, open, group, action));
                    break;
                }
                case Operation.Tap:
                case Operation.Branch:
                case Operation.BranchExtend:
                {
                    var firstHit=Pick(ui,e=>inGroup(e)&&e is MEPCurve,group==SystemGroup.Pipe?"① Cấp chọn ống chính · Thoát chọn đầu trống của nhánh":"Chọn vị trí trên ống chủ.");
                    bool drainFirst=group==SystemGroup.Pipe&&WaterFlow.Discharge(doc.GetElement(firstHit));
                    var secondHit=Pick(ui,e=>e.Id!=firstHit.ElementId&&inGroup(e)&&e is MEPCurve,drainFirst?"② Chọn ống gom tại vị trí đấu":"Chọn gần đầu trống của ống nhánh.");
                    if(group==SystemGroup.Pipe&&WaterFlow.Discharge(doc.GetElement(secondHit))!=drainFirst)throw new InvalidOperationException("Hai ống khác phân loại cấp và thoát.");
                    WaterFlow.Roles(drainFirst,firstHit,secondHit,out var main,out var branch);
                    var host = (MEPCurve)doc.GetElement(main);
                    var connector = PickEnd(doc, branch, group, true);
                    if(action==Operation.Tap&&group==SystemGroup.Pipe&&host is Autodesk.Revit.DB.Plumbing.Pipe trunk&&connector.Owner is Autodesk.Revit.DB.Plumbing.Pipe leg){
                       new Drain(doc).AttachPipe(trunk,main.GlobalPoint,leg,connector.Origin);break;
                    }
                    if(action==Operation.Tap&&group==SystemGroup.Fire&&host is Autodesk.Revit.DB.Plumbing.Pipe fire){
                        Model.FireTakeoff(doc,fire,connector,items=>Dialogs.Choose(owner,"Thiếu quy tắc Tap · Chọn phụ kiện PCCC",items));
                        break;
                    }
                    Model.Change(doc, "X-MEP · Căn hoặc nối nhánh", () =>
                    {
                        if (action == Operation.Tap && group==SystemGroup.Duct) Model.TapChecked904(doc,host,connector,msg=>Dialogs.Choose(owner,"Đặt chân rẽ vào ống đứng",new[]{"Hủy, giữ nguyên tuyến",msg})==1); else if (action == Operation.Tap) Model.Tap(doc, host, connector);
                        else Model.AlignBranch(doc, host, main.GlobalPoint, connector, action == Operation.BranchExtend);
                    });
                    break;
                }
                case Operation.Disconnect:
                {
                    var first = Pick(ui, inGroup, "Chọn phần tử thứ nhất, gần mối nối cần ngắt.");
                    var second = Pick(ui, e => e.Id != first.ElementId && inGroup(e), "Chọn phần tử bên kia mối nối.");
                    Model.Change(doc, "X-MEP · Ngắt kết nối", () => Model.Disconnect(doc, doc.GetElement(first), doc.GetElement(second), first.GlobalPoint, group));
                    break;
                }
                case Operation.MoveConnect:
                case Operation.MoveAlignConnect:
                case Operation.Align:
                case Operation.FabMoveAlign:
                case Operation.FabMove:
                {
                    var from = Pick(ui, inGroup, "Chọn gần đầu trống của phần tử muốn dời.");
                    var to = Pick(ui, e => e.Id != from.ElementId && inGroup(e), "Chọn gần đầu trống của phần tử đích.");
                    var moving = PickEnd(doc, from, group, true);
                    var target = PickEnd(doc, to, group, true);
                    Model.Change(doc, "X-MEP · Dời, căn hoặc nối", () => Model.MoveEnds(doc, moving, target, action));
                    break;
                }
                case Operation.Rotate:
                case Operation.Rotate180:
                {
                    var hit = Pick(ui, e => inGroup(e) && e is FamilyInstance, "Chọn phụ kiện gần đầu nối dùng làm trục xoay.");
                    var axis = PickEnd(doc, hit, group, false);
                    double degrees = action == Operation.Rotate180 ? 180
                        : Dialogs.ReadNumber(owner, "Xoay phụ kiện", "Góc xoay (độ)", 45, -360, 360);
                    Model.Change(doc, "X-MEP · Xoay phụ kiện", () => Model.Rotate(doc, axis, degrees));
                    break;
                }
                case Operation.Flip:
                {
                    var list = Many(ui, e => inGroup(e) && e is FamilyInstance, "Chọn các family cần lật. Bấm Finish.", firstPass);
                    var axial = group == SystemGroup.Pipe || group == SystemGroup.Fire;
                    var mode = Dialogs.Choose(owner, "Lật nhiều family", axial ? new[] { "Lật mặt (Facing)", "Đảo tay (Hand)", "Lật mặt phẳng làm việc", "Xoay van 180° quanh tim ống" } : group == SystemGroup.Tray ? new[] { "Lật mặt (Facing)", "Đảo tay (Hand)", "Lật mặt phẳng làm việc", "Đối xứng tại chỗ (chỉ phụ kiện rời)" } : new[] { "Lật mặt (Facing)", "Đảo tay (Hand)", "Lật mặt phẳng làm việc" });
                    Model.Change(doc, "X-MEP · Lật family", () => Model.Flip(doc, list.Cast<FamilyInstance>(), axial && mode == 3 ? 4 : mode));
                    break;
                }
                case Operation.Delete:
                case Operation.Divide:
                {
                    var elements = Many(ui, inGroup, "Chọn các phần tử thuộc hệ cần xử lý. Bấm Finish.", firstPass);
                    var found = Model.FindSystems(elements, group).OrderBy(s => s.Name).ToArray();
                    if (found.Length == 0) throw new InvalidOperationException("Các phần tử đã chọn chưa thuộc hệ phù hợp.");
                    var system = found[Dialogs.Choose(owner, "Chọn hệ cần xử lý", found.Select(s => s.Name + " · ID " + s.Id.Number64()).ToArray())];
                    if (action == Operation.Delete && TaskDialog.Show("X-MEP · Xóa hệ logic",
                        "Xóa hệ " + system.Name + " và kiểm tra giữ nguyên kết nối vật lý?", TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
                        TaskDialogResult.No) != TaskDialogResult.Yes) return false;
                    int count = 0;
                    Model.Change(doc, action == Operation.Delete ? "X-MEP · Xóa hệ logic" : "X-MEP · Chia mạng rời",
                        () => count = Model.ChangeSystem(doc, system, action == Operation.Divide));
                    if (action == Operation.Divide) TaskDialog.Show("X-MEP · Chia mạng rời", "Số hệ tạo được: " + count);
                    break;
                }
                case Operation.Section:
                {
                    var selected = Many(ui, e => e.get_BoundingBox(null) != null, "Chọn phần tử cần đưa vào mặt cắt. Bấm Finish.", firstPass);
                    var orientation = Dialogs.Choose(owner, "Hướng mặt cắt", new[] { "Dọc theo tuyến", "Ngang qua tuyến" });
                    ViewSection section = null;
                    Model.Change(doc, "X-MEP · Tạo mặt cắt", () => section = Model.CreateSection(doc, ui.ActiveView, selected, orientation == 1));
                    TaskDialog.Show("X-MEP · Tạo mặt cắt", "Đã tạo mặt cắt " + section.Name + ".");
                    break;
                }
                case Operation.Sum:
                {
                    var list = Many(ui, e => true, "Chọn phần tử cần cộng tham số. Bấm Finish.", firstPass);
                    var options = Model.ParameterOptions(list, true);
                    var totals = options.Select(p => Model.SumParameter(doc, list, p)
                        .Split(new[] { Environment.NewLine }, StringSplitOptions.None)[0]).ToArray();
                    Dialogs.ShowTotals(owner, totals, list.Length);
                    break;
                }
                case Operation.CopyParameter:
                {
                    var source = doc.GetElement(Pick(ui, e => true, "Chọn phần tử chứa giá trị gốc."));
                    var targets = Many(ui, e => e.Id != source.Id, "Chọn các phần tử nhận giá trị. Bấm Finish.", false);
                    var keys = Model.ParameterOptions(new[] { source }, false)
                        .Where(p => Model.WritableTargets(source, targets, p).Length > 0).ToArray();
                    var key = keys[Dialogs.Choose(owner, "Tham số nguồn", keys.Select(Model.DescribeParameter).ToArray())];
                    var destinations = Model.WritableTargets(source, targets, key);
                    var dest = destinations[Dialogs.Choose(owner, "Tham số nhận giá trị", destinations.Select(Model.DescribeParameter).ToArray())];
                    if (TaskDialog.Show("X-MEP · Chép tham số", "Ghi " + dest.Definition.Name + " cho " + targets.Length +
                        " phần tử được chọn?", TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No,
                        TaskDialogResult.No) != TaskDialogResult.Yes) return false;
                    Model.Change(doc, "X-MEP · Chép tham số", () => Model.CopyParameter(source, targets, key, dest));
                    break;
                }
                default: throw new ArgumentOutOfRangeException(nameof(action));
            }
            return true;
        }

        static Connector PickEnd(Document doc, Reference hit, SystemGroup group, bool open)
        {
            var connector = Model.Nearest(Model.Ends(doc.GetElement(hit)).Where(c => Model.ValidGroup(c, group)), hit.GlobalPoint, false);
            if (open && connector.IsConnected)
                throw new InvalidOperationException("Đầu nối gần điểm chọn đã có kết nối. Hãy chọn đầu trống.");
            return connector;
        }

        static Reference Pick(UIDocument ui, Func<Element, bool> allow, string message) =>
            ui.Selection.PickObject(ObjectType.Element, new Filter(allow), message + " · Esc để dừng");

        static Element[] Many(UIDocument ui, Func<Element, bool> allow, string message, bool useExisting)
        {
            var doc = ui.Document;
            var ids = ui.Selection.GetElementIds();
            var elements = useExisting ? ids.Select(doc.GetElement).Where(e => e != null && allow(e)).ToArray() : Array.Empty<Element>();
            if (elements.Length > 0 && elements.Length == ids.Count) return elements;
            return ui.Selection.PickObjects(ObjectType.Element, new Filter(allow), message + " · Esc để dừng")
                .Select(r => r.ElementId).Distinct().Select(doc.GetElement).ToArray();
        }

        sealed class Filter : ISelectionFilter
        {
            readonly Func<Element, bool> allow;
            internal Filter(Func<Element, bool> allow) { this.allow = allow; }
            public bool AllowElement(Element e) => allow(e);
            public bool AllowReference(Reference r, XYZ p) => false;
        }
    }
}
