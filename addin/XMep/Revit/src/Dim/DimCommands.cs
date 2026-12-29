using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using F = System.Windows.Forms;
using G = System.Drawing;
using W = System.Windows;
using M = System.Windows.Media;

namespace XMEP.DimMEP
{
    public sealed class App : IExternalApplication
    {
        private UpdaterId centerGuideUpdater;

        public Result OnStartup(UIControlledApplication application)
        {
            centerGuideUpdater=CenterGuideUpdater.Register(application.ActiveAddInId);
            application.ControlledApplication.DocumentOpened+=CenterGuideUpdater.DocumentOpened;
            try { application.CreateRibbonTab("X-MEP"); }
            catch (Autodesk.Revit.Exceptions.ArgumentException) { }
            var panel = application.CreateRibbonPanel("X-MEP", "Dim MEP");
            var assembly = typeof(App).Assembly.Location;
            AddButton(panel, assembly, "Dim", "Dim", typeof(DimCommand), true,
                "Mở cửa sổ chung cho Dim nhanh, Dim tự động và Dim tuyến.");

            return Result.Succeeded;
        }

        static void AddButton(RibbonPanel panel, string assembly, string id, string label, Type command, bool multiple, string tip)
        {
            var data = new PushButtonData("XMEP.DimMEP." + id, label, assembly, command.FullName)
            {
                ToolTip = tip,
                Image = (id == "Riser" || id == "Dim") ? DimIcon(16, multiple) : ReadRibbonIcon(id, 16),
                LargeImage = (id == "Riser" || id == "Dim") ? DimIcon(32, multiple) : ReadRibbonIcon(id, 32)
            };
            panel.AddItem(data);
        }

        static M.ImageSource ReadRibbonIcon(string id, int size)
        {
            var key = "XMEP.DimMEP.Icons." + id + "_" + size + ".png";
            using (var stream = typeof(App).Assembly.GetManifestResourceStream(key))
            {
                return M.Imaging.BitmapFrame.Create(stream, M.Imaging.BitmapCreateOptions.PreservePixelFormat,
                    M.Imaging.BitmapCacheOption.OnLoad);
            }
        }

        internal static M.ImageSource DimIcon(int size, bool multiple)
        {
            var drawing = new M.DrawingGroup();
            var navy = new M.SolidColorBrush(M.Color.FromRgb(28, 53, 72));
            var ink = new M.Pen(M.Brushes.White, 1.5);
            var accent = new M.Pen(new M.SolidColorBrush(M.Color.FromRgb(108, 231, 211)), 1.7);
            using (var c = drawing.Open())
            {
                c.PushTransform(new M.ScaleTransform(size / 32.0, size / 32.0));
                c.DrawRectangle(M.Brushes.Transparent, null, new W.Rect(0, 0, 32, 32));
                c.DrawRoundedRectangle(navy, null, new W.Rect(1, 1, 30, 30), 6, 6);
                double mid = multiple ? 13 : 16;
                foreach (int x in new[] { 7, 25 })
                    c.DrawLine(ink, new W.Point(x, 7), new W.Point(x, 25));
                c.DrawLine(accent, new W.Point(6, mid), new W.Point(26, mid));
                foreach (int x in new[] { 7, 25 })
                    c.DrawLine(accent, new W.Point(x-2, mid+2), new W.Point(x+2, mid-2));
                if (multiple)
                {
                    c.DrawLine(accent, new W.Point(6, 21), new W.Point(26, 21));
                    c.DrawLine(ink, new W.Point(16, 9), new W.Point(16, 24));
                }
                c.Pop();
            }
            var image = new M.DrawingImage(drawing);
            image.Freeze();
            return image;
        }
        public Result OnShutdown(UIControlledApplication application)
        {
            application.ControlledApplication.DocumentOpened-=CenterGuideUpdater.DocumentOpened;
            if(centerGuideUpdater!=null && UpdaterRegistry.IsUpdaterRegistered(centerGuideUpdater))
                UpdaterRegistry.UnregisterUpdater(centerGuideUpdater);
            return Result.Succeeded;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class DimCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        { return DimWorkspace.Run(data,DimMode.Route); }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class QuickCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            return DimWorkspace.Run(data, false);
        }

        internal static Result Run(ExternalCommandData data, DimWorkspace workspace)
        {
            try
            {
                var ui = Commands.Project(data);
                var doc = ui.Document;
                var view = ui.ActiveView as ViewPlan;
                var owner = data.Application.MainWindowHandle;
                if (view == null || !AutoUI.IsPlan(view))
                {
                    view = AutoUI.ChooseView(ui, owner, "Dim nhanh", "Tiếp tục", workspace);
                    if (view == null) return Result.Cancelled;
                    ui.ActiveView = view;
                }
                var picked=ui.Selection.GetElementIds().Select(id=>doc.GetElement(id)).ToArray();
                int count=picked.All(Commands.IsCenterObject)?picked.Length:0;
                var config = Commands.Setup(doc, "Dim nhanh", owner, workspace,count);
                if (config == null) return Result.Cancelled;
                var marks = new List<Mark>();
                if (config.Mode == Mode.EdgeEdge || config.Mode == Mode.FaceLength)
                {
                    marks.Add(Marks.Face(doc, ui.Selection.PickObject(ObjectType.Face, "Chọn mặt mốc thứ nhất"), config.Insulation, "Mặt 1"));
                    marks.Add(Marks.Face(doc, ui.Selection.PickObject(ObjectType.Face, "Chọn mặt mốc thứ hai"), config.Insulation, "Mặt 2"));
                }
                else
                {
                    if (config.Mode == Mode.GridCenter)
                    {
                        if (config.Anchor == 0)
                        {
                            var r = ui.Selection.PickObject(ObjectType.Element, new Filter(e => e is Grid), "Chọn Grid thẳng");
                            marks.Add(Marks.GridMark(doc, view, (Grid)doc.GetElement(r), null));
                        }
                        else if (config.Anchor == 1)
                        {
                            var r = ui.Selection.PickObject(ObjectType.Face, "Chọn mặt tường làm mốc");
                            marks.Add(Marks.Face(doc,r,false,"Mặt tường",true));
                        }
                        else
                        {
                            var r = ui.Selection.PickObject(ObjectType.LinkedElement, "Chọn Grid trong link");
                            var link = (RevitLinkInstance)doc.GetElement(r);
                            var linked = link.GetLinkDocument();
                            var grid = linked == null ? null : linked.GetElement(r.LinkedElementId) as Grid;
                            if (grid == null) throw new InvalidOperationException("Mốc đã chọn cần là Grid trong link.");
                            marks.Add(Marks.GridMark(doc,view,grid,link));
                        }
                    }
                    var selected = config.UsePicked ? picked : config.Rectangle
                        ? ui.Selection.PickElementsByRectangle(new Filter(Commands.IsCenterObject), "Quét vùng chọn đối tượng đo tim").ToArray()
                        : ui.Selection.PickObjects(ObjectType.Element, new Filter(Commands.IsCenterObject), "Chọn đối tượng đo tim rồi bấm Finish").Select(r => doc.GetElement(r)).ToArray();
                    var wanted = marks.Count > 0 ? marks[0].Normal : null;
                    if (wanted == null)
                    {
                        var first = selected.OfType<MEPCurve>().FirstOrDefault();
                        wanted = first == null ? (config.Vertical ? view.UpDirection : view.RightDirection) : Marks.Center(doc, view, first, null).Normal;
                    }
                    foreach (var element in selected) marks.Add(Marks.Center(doc, view, element, wanted));
                    Commands.VerifyRows(view, marks);
                }
                var chain = new Chain(view, config.Mode, marks, false);
                XYZ point;
                var duplicate = NativeDimensions.Duplicate(doc, view, chain);
                if (duplicate != null) { workspace.Message("Dim đã có", duplicate); return Result.Cancelled; }
                var placement=new Placement(view);
                F.DialogResult action;
                do
                {
                    point=Commands.PickDimensionPoint(ui, view);
                    try { NativeDimensions.Create(doc, view, chain, point, config.Type, true); }
                    catch (Exception ex) { throw new InvalidOperationException(chain.Describe(view) + Environment.NewLine + ex.Message, ex); }
                    var notes=placement.Check(chain,point,config.Type);
                    action=Sketch.Quick(view,chain,point,notes,owner,"Xem trước Dim nhanh",workspace);
                } while(action==F.DialogResult.Retry);
                if(action!=F.DialogResult.OK) return Result.Cancelled;
                NativeDimensions.Create(doc, view, chain, point, config.Type, false);
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (Exception ex) { workspace.Message("Dim nhanh",ex.Message); return Result.Cancelled; }
        }
    }

    internal sealed class Config
    {
        internal Mode Mode;
        internal DimensionType Type;
        internal bool Rectangle, Insulation, Vertical, UsePicked;
        internal int Anchor;
    }

    internal static class Commands
    {
        internal static UIDocument Project(ExternalCommandData data)
        {
            var ui = data.Application.ActiveUIDocument;
            if (ui == null || ui.Document.IsFamilyDocument)
                throw new InvalidOperationException("Mở dự án Revit cần dim.");
            return ui;
        }

        internal static XYZ PickDimensionPoint(UIDocument ui, View view, string prompt="Chọn phía và vị trí dòng dim", Func<IDisposable> showPreview=null)
        {
            Func<XYZ> pick=()=>{
                using(var preview=showPreview==null?null:showPreview())
                    return ui.Selection.PickPoint(ObjectSnapTypes.None,prompt);
            };
            if (view.SketchPlane != null) return pick();
            var doc = ui.Document;
            using (var group = new TransactionGroup(doc, "Mặt phẳng chọn điểm dim"))
            {
                group.Start();
                try
                {
                    using (var tx = new Transaction(doc, "Mặt phẳng tạm cho điểm dim"))
                    {
                        tx.Start();
                        view.SketchPlane = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(view.ViewDirection, view.Origin));
                        if (tx.Commit() != TransactionStatus.Committed)
                            throw new InvalidOperationException("Không tạo được mặt phẳng chọn điểm trong view này.");
                    }
                    return pick();
                }
                finally { group.RollBack(); }
            }
        }

        internal static bool IsCenterObject(Element element)
        {
            return element is Autodesk.Revit.DB.Mechanical.Duct || element is Autodesk.Revit.DB.Plumbing.Pipe ||
                (element is FamilyInstance && element.Category != null && element.Category.Id == new ElementId(BuiltInCategory.OST_Sprinklers));
        }

        internal static void VerifyRows(View view, IList<Mark> marks)
        {
            if (marks.Count == 0) return;
            var heads = marks.Where(m => m.Label.StartsWith("Tim Center", StringComparison.Ordinal)).ToArray();
            if (heads.Length < 2) return;
            var across = view.ViewDirection.CrossProduct(marks[0].Normal);
            if (heads.Max(m => m.Point.DotProduct(across)) - heads.Min(m => m.Point.DotProduct(across)) > Chain.Coincident)
                throw new InvalidOperationException("Đầu phun lệch hàng. Chọn lại các đầu cùng hàng theo phương đo.");
        }

        internal static Config Setup(Document doc, string title, IntPtr owner, DimWorkspace workspace=null,int count=0)
        {
            var styles = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                .Where(x => x.StyleType == DimensionStyleType.Linear).OrderByDescending(x=>x.Id==doc.GetDefaultElementTypeId(ElementTypeGroup.LinearDimensionType)).ThenBy(x=>x.Name).ThenBy(x=>Marks.SortId(x.Id)).ToArray();
            if (styles.Length == 0) throw new InvalidOperationException("View chưa có kiểu dim tuyến tính.");
            using (var page = new DimPage(workspace, title, 564, 346))
            {
                var form=page.Form;
                var modes = Enum.GetValues(typeof(Mode)).Cast<Mode>().Where(m=>m!=Mode.RiserFlanges).ToArray();
                AutoUI.Heading(form, "Dim nhanh", "Chọn cách đo trước khi lấy mốc trên mặt bằng.");
                int modeIndex=0;
                var strip=new F.Panel { Left=20,Top=82,Width=524,Height=42 };
                form.Controls.Add(strip);
                var type = Combo(form, "Kiểu dim Revit", 134, styles.Select(x=>x.Name + " [" + x.Id + "]"), 20, 524);
                var options = new F.Panel {Left=20,Top=196,Width=524,Height=96,BackColor=AutoUI.Surface};
                var anchorFields = new F.Panel {Left=12,Top=8,Width=500,Height=57};
                var anchor = Combo(anchorFields, "Mốc định vị", 0, new[]{"Grid trong mô hình","Mặt tường","Grid trong mô hình liên kết"}, 0, 500);
                var rectangle = new F.CheckBox {Text="Quét vùng để chọn đối tượng",Left=12,Top=68,Width=500,Height=22};
                var vertical = new F.CheckBox {Text="Đo theo phương đứng của mặt bằng khi chỉ chọn đầu phun",Left=12,Top=37,Width=500,Height=22};
                var insulation = new F.CheckBox {Text="Chọn hai mặt ngoài của lớp cách nhiệt",Left=12,Top=14,Width=500,Height=24};
                var faceHelp = new F.Label {Text="Chọn hai mặt phẳng làm mốc trên mặt bằng.",Left=12,Top=16,Width=500,Height=28};
                options.Controls.AddRange(new F.Control[]{anchorFields,rectangle,vertical,insulation,faceHelp});
                form.Controls.Add(options);
                var use=new F.CheckBox{Text="Dùng "+count+" đối tượng đã chọn",Left=20,Top=302,Width=285,Height=30,Checked=count>0};
                form.Controls.Add(use);
                var next = AutoUI.Accept(form,"Chọn mốc",302,312);
                Action update = () => {
                    var selectedMode=modes[modeIndex];
                    bool grid=selectedMode==Mode.GridCenter;
                    bool center=selectedMode==Mode.CenterCenter;
                    bool edge=selectedMode==Mode.EdgeEdge;
                    anchorFields.Visible=grid;
                    use.Visible=use.Enabled=(grid && count>0)||(center && count>1);
                    rectangle.Visible=rectangle.Enabled=(grid || center) && !(use.Enabled && use.Checked);
                    rectangle.Top=(int)Math.Round((grid?68:12)*(form.Visible?form.DeviceDpi/96d:1));
                    vertical.Visible=vertical.Enabled=center;
                    insulation.Visible=insulation.Enabled=edge;
                    faceHelp.Visible=!grid && !center && !edge;
                    next.Text=rectangle.Enabled && rectangle.Checked && !grid?"Quét vùng":grid?"Chọn mốc":center?(use.Enabled&&use.Checked?"Đặt Dim":"Chọn đối tượng"):"Chọn mặt";
                };
                use.CheckedChanged+=(s,e)=>update(); rectangle.CheckedChanged+=(s,e)=>update();
                for(int i=0;i<modes.Length;i++){
                    int index=i;
                    var b=new F.RadioButton { Appearance=F.Appearance.Button,Left=i*131, Width=128, Height=36, Font=new G.Font("Segoe UI",8.5f), FlatStyle=F.FlatStyle.Flat,
                        TextAlign=G.ContentAlignment.MiddleCenter, AccessibleName=Chain.ModeText(modes[i]),
                        Text=modes[i]==Mode.EdgeEdge?"Mép → mép":modes[i]==Mode.FaceLength?"Hai mặt":modes[i]==Mode.GridCenter?"Mốc → tim":Chain.ModeText(modes[i]) };
                    strip.Controls.Add(b);
                    b.CheckedChanged+=(s,e)=>{
                        b.BackColor=b.Checked?G.Color.FromArgb(22,84,110):G.Color.White;
                        b.ForeColor=b.Checked?G.Color.White:G.Color.FromArgb(22,54,80);
                        if(b.Checked){modeIndex=index;update();}
                    };
                    b.Checked=i==0;
                }
                update();
                if (page.Show(owner)!=F.DialogResult.OK) return null;
                return new Config { UsePicked=use.Enabled&&use.Checked, Mode=modes[modeIndex], Type=styles[type.SelectedIndex], Anchor=anchor.SelectedIndex,
                    Vertical=vertical.Enabled && vertical.Checked, Rectangle=rectangle.Enabled && rectangle.Checked, Insulation=insulation.Enabled && insulation.Checked };
            }
        }

        internal static F.ComboBox Combo(F.Control form, string label, int top, IEnumerable<string> choices, int left=12, int width=382)
        {
            var control = new F.ComboBox { Left=left, Top=top+22, Width=width, DropDownStyle=F.ComboBoxStyle.DropDownList,
                AccessibleName=label, IntegralHeight=false, MaxDropDownItems=12 };
            control.Items.AddRange(choices.Cast<object>().ToArray());
            control.SelectedIndex=0;
            form.Controls.Add(new F.Label { Text=label, Left=left, Top=top, Width=width, Height=20 });
            form.Controls.Add(control);
            return control;
        }
    }

    internal sealed class Filter : ISelectionFilter
    {
        private readonly Func<Element,bool> accepts;
        internal Filter(Func<Element,bool> accepts) { this.accepts=accepts; }
        public bool AllowElement(Element elem) { return accepts(elem); }
        public bool AllowReference(Reference reference, XYZ position) { return true; }
    }

    internal sealed class Placement
    {
        private readonly View view;
        private readonly CurveLoop[] crop;
        private readonly string cropName;
        private readonly Annotation[] annotations;

        sealed class Annotation
        {
            internal string Id;
            internal double[] Bounds;
            internal XYZ Direction;
            internal double[][] Text;
        }

        internal Placement(View view)
        {
            this.view=view;
            crop=new CurveLoop[0];
            if(view.CropBoxActive)
            {
                var manager=view.GetCropRegionShapeManager();
                var active=view.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE);
                if(active!=null && active.AsInteger()==1)
                {
                    var loop=manager.GetAnnotationCropShape();
                    if(loop!=null) crop=new[]{loop};
                    cropName="crop chú thích";
                }
                else {crop=manager.GetCropShape().ToArray(); cropName="crop mặt bằng";}
            }
            annotations=new FilteredElementCollector(view.Document,view.Id).WhereElementIsNotElementType()
                .Where(e=>e is TextNote || e is Dimension || e is IndependentTag || e is SpatialElementTag)
                .Where(e=>e.OwnerViewId==view.Id)
                .Select(e=>ReadAnnotation(view,e))
                .Where(item=>item!=null).ToArray();
        }

        static Annotation ReadAnnotation(View view,Element element)
        {
            var box=element.get_BoundingBox(view);
            if(box==null)return null;
            var result=new Annotation{Id=element.Id.ToString(),Bounds=BoxBounds(view,box)};
            var dimension=element as Dimension;
            if(dimension==null || dimension is SpotDimension)return result;
            var line=dimension.Curve as Line;
            if(line==null)return result;
            var direction=line.Direction;
            var across=view.ViewDirection.CrossProduct(direction).Normalize();
            var parameter=dimension.DimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE);
            var height=(parameter==null?2.5/Chain.Mm:parameter.AsDouble())*view.Scale;
            try
            {
                if(dimension.Segments.Size==0)
                    result.Text=new[]{DimensionTextBounds(view,dimension.TextPosition,dimension.ValueOverride??dimension.ValueString,direction,across,height)};
                else
                    result.Text=dimension.Segments.Cast<DimensionSegment>().Select(s=>DimensionTextBounds(
                        view,s.TextPosition,string.IsNullOrEmpty(s.ValueOverride)?s.ValueString:s.ValueOverride,direction,across,height)).ToArray();
                result.Direction=direction;
            }
            catch(Autodesk.Revit.Exceptions.ApplicationException)
            {
                // Kiểu dim chưa cho đọc vị trí chữ vẫn dùng khung Revit.
            }
            catch(InvalidOperationException)
            {
                // Kiểu dim chưa cho đọc vị trí chữ vẫn dùng khung Revit.
            }
            return result;
        }

        static double[] DimensionTextBounds(View view,XYZ center,string text,XYZ direction,XYZ across,double height)
        {
            if(center==null)throw new InvalidOperationException("Không đọc được vị trí chữ dim.");
            var length=string.IsNullOrEmpty(text)?4:text.Length;
            var halfWidth=direction*(height*(.37*length+.4));
            var halfHeight=across*(height*.75);
            return Bounds(view,new[]{center-halfWidth-halfHeight,center+halfWidth-halfHeight,
                center-halfWidth+halfHeight,center+halfWidth+halfHeight});
        }
        internal string Check(Chain chain, XYZ point, DimensionType type, bool closeRoute=false)
        {
            var line = chain.LineAt(view, point);
            var size=type.get_Parameter(BuiltInParameter.TEXT_SIZE);
            var textHeight=size!=null && size.HasValue && size.StorageType==StorageType.Double ? size.AsDouble()*view.Scale : 2.5*view.Scale/Chain.Mm;
            var padding = Math.Max(3.0 * view.Scale / Chain.Mm,textHeight*1.6);
            var a = line.GetEndPoint(0) - chain.Direction * padding;
            var b = line.GetEndPoint(1) + chain.Direction * padding;
            var across = chain.Across(view);
            var upper = closeRoute ? textHeight + view.Scale/Chain.Mm : padding;
            var lower = closeRoute ? view.Scale/Chain.Mm : padding;
            var corners = new[] {a+across*upper,a-across*lower,b+across*upper,b-across*lower};
            var notes = new List<string>();
            if(crop.Length>0 && corners.Any(p=>!crop.Any(loop=>Inside(view,loop,p))))
                notes.Add("Vùng chữ ước tính có thể vượt "+cropName+".");
            var region=Bounds(view,corners);
            var collisions=annotations.Where(x=>{
                if(closeRoute && x.Direction!=null && Math.Abs(x.Direction.DotProduct(chain.Direction))<1e-6)
                    return x.Text.Any(label=>Intersects(label,region));
                return Intersects(x.Bounds,region);
            }).Select(x=>x.Id).Take(8).ToArray();
            if (collisions.Length>0) notes.Add("Có khả năng chạm chữ, tag hoặc dim [" + string.Join(", ",collisions) + "].");
            return string.Join(Environment.NewLine, notes);
        }

        private static bool Inside(View view, CurveLoop loop, XYZ point)
        {
            var x=point.DotProduct(view.RightDirection);
            var y=point.DotProduct(view.UpDirection);
            var inside=false;
            foreach (var curve in loop)
            {
                var a=curve.GetEndPoint(0);
                var b=curve.GetEndPoint(1);
                var ya=a.DotProduct(view.UpDirection);
                var yb=b.DotProduct(view.UpDirection);
                if ((ya>y)==(yb>y)) continue;
                var xa=a.DotProduct(view.RightDirection);
                var xb=b.DotProduct(view.RightDirection);
                if (x < xa + (xb-xa)*(y-ya)/(yb-ya)) inside=!inside;
            }
            return inside;
        }

        private static double[] Bounds(View view, IList<XYZ> points)
        {
            return new[] {points.Min(p=>p.DotProduct(view.RightDirection)),points.Max(p=>p.DotProduct(view.RightDirection)),
                points.Min(p=>p.DotProduct(view.UpDirection)),points.Max(p=>p.DotProduct(view.UpDirection))};
        }

        private static double[] BoxBounds(View view, BoundingBoxXYZ box)
        {
            var points = from x in new[]{box.Min.X,box.Max.X}
                         from y in new[]{box.Min.Y,box.Max.Y}
                         from z in new[]{box.Min.Z,box.Max.Z}
                         select box.Transform.OfPoint(new XYZ(x,y,z));
            return Bounds(view,points.ToArray());
        }

        private static bool Intersects(double[] box,double[] region)
        {
            return box[1]>=region[0] && box[0]<=region[1] && box[3]>=region[2] && box[2]<=region[3];
        }
    }
}
