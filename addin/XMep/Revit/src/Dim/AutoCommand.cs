using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using F=System.Windows.Forms;
using G=System.Drawing;

namespace XMEP.DimMEP
{
    [Transaction(TransactionMode.Manual)]
    public sealed class AutoCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            return DimWorkspace.Run(data, true);
        }

        internal static Result Run(ExternalCommandData data,DimWorkspace workspace)
        {
            try
            {
                var ui=data.Application.ActiveUIDocument;
                if(ui==null || ui.Document.IsFamilyDocument) throw new InvalidOperationException("Mở dự án Revit cần dim.");
                var doc=ui.Document;
                var owner=data.Application.MainWindowHandle;
                var picked=ui.Selection.GetElementIds().Select(id=>doc.GetElement(id)).ToList();
                bool usePicked=false;
                var count=picked.All(Commands.IsCenterObject)?picked.Count:0;
                var active=ui.ActiveView as ViewPlan;
                bool direct=count>0 && active!=null && AutoUI.IsPlan(active);
                bool redo=false;
                ViewPlan target;
                Template template;
                IList<Element> items;
                do {
                redo=false;
                usePicked=direct;
                target=direct?active:AutoUI.ChooseView(ui,owner,"Dim tự động","Khoanh vùng",workspace,count,b=>usePicked=b);
                if(target==null) return Result.Cancelled;
                if(ui.ActiveView.Id!=target.Id) ui.ActiveView=target;
                items=usePicked?picked:ui.Selection.PickElementsByRectangle(new Filter(e=>Commands.IsCenterObject(e)
                    || e is FamilyInstance),"Khoanh vùng đối tượng cần dim");
                if(items.Count==0) { workspace.Message("Vùng chọn chưa có đối tượng MEP","Quét lại vùng cần đo."); return Result.Cancelled; }
                template=AutoUI.Setup757(target,items,owner,workspace,direct?new Action(()=>redo=true):null);
                direct=false;
                }while(redo);
                if(template==null) return Result.Cancelled;
                if(AutoUI.HasAnchor(template.Profile))
                {
                    var pick=ui.Selection.PickObject(ObjectType.Element,new Filter(e=>e is Grid),"Chọn Grid làm mốc của mẫu");
                    template.Grid=Marks.GridMark(doc,target,(Grid)doc.GetElement(pick),null);
                }
                var plan=AutoPlan.Generate(target,items,template);
                if(template.PickShopStrip)
                {
                    var shopRows=plan.Rows.Where(row=>row.Chain.Mode==Mode.GridCenter).ToArray();
                    if(shopRows.Length!=0)
                    {
                        var point=Commands.PickDimensionPoint(ui,target,"Chọn dải trống đặt chuỗi dim định vị trên mặt bằng");
                        foreach(var row in shopRows)row.SetShopStrip(target,point);
                    }
                }
                AutoUI.Position(target,plan,template);
                if(!AutoUI.Review(ui,target,plan,template,owner,workspace)) return Result.Cancelled;
                var problems=new List<string>();
                var ids=new List<ElementId>();
                var selected=plan.Rows.Where(x=>x.Approved).ToArray();
                var scale=target.Scale;
                using(var group=new TransactionGroup(doc,"X-MEP Dim tự động"))
                {
                    group.Start();
                    foreach(var row in selected)
                    {
                        try
                        {
                            if(ui.ActiveView.Id!=target.Id || target.Scale!=scale) throw new InvalidOperationException("View hoặc tỷ lệ đã thay đổi.");
                            ids.Add(NativeDimensions.Create(doc,target,row.Chain,row.Point(target,template),template.Style,false));
                        }
                        catch(Exception ex){problems.Add(row.Label+" • "+string.Join(", ",row.Chain.Marks.Select(m=>m.Label))+" • "+ex.Message);}
                    }
                    if(ids.Count==0) group.RollBack(); else group.Assimilate();
                }
                if(ids.Count>0) ui.Selection.SetElementIds(ids);
                workspace.Message("Đã đặt "+ids.Count+"/"+selected.Length+" dòng đã duyệt",
                    problems.Count==0?"Revit đã đặt đủ các dòng được duyệt.":string.Join(Environment.NewLine,problems));
                return ids.Count==0?Result.Cancelled:Result.Succeeded;
            }
            catch(Autodesk.Revit.Exceptions.OperationCanceledException){return Result.Cancelled;}
            catch(Exception ex){workspace.Message("Dim tự động",ex.Message);return Result.Cancelled;}
        }
    }

    internal static class AutoUI
    {
        internal static bool HasAnchor(Profile mode)
        { return mode!=Profile.DuctFabrication && mode!=Profile.SprinklerRows; }

        internal static bool IsPlan(ViewPlan view)
        {
            return !view.IsTemplate && !view.IsAssemblyView && view.GenLevel!=null &&
                (view.ViewType==ViewType.FloorPlan || view.ViewType==ViewType.CeilingPlan || view.ViewType==ViewType.EngineeringPlan);
        }

        internal static ViewPlan ChooseView(UIDocument ui,IntPtr owner,string title,string next,DimWorkspace workspace=null,int count=0,Action<bool> onChoice=null)
        {
            var view=ui.ActiveView;
            var choices=new FilteredElementCollector(ui.Document).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                .Where(IsPlan)
                .OrderByDescending(v=>v.Id==view.Id).ThenBy(v=>v.Name).ToArray();
            if(choices.Length==0) throw new InvalidOperationException("Dự án chưa có mặt bằng hỗ trợ.");
            using(var page=new DimPage(workspace,title+" · Mặt bằng",520,210))
            {
                var form=page.Form;
                Heading(form,"Mặt bằng cần dim","Mặt bằng đang mở được chọn sẵn nếu có thể đặt dim.");
                var field=Commands.Combo(form,"Mặt bằng Revit",80,choices.Select(x=>x.Name+" ["+x.Id+"]"),20,480);
                var ok=Accept(form,next,150,268);
                if(count>0 && choices[0].Id==view.Id){
                    var use=new F.CheckBox{Text="Dùng "+count+" đối tượng đã chọn",Left=20,Top=150,Width=240,Height=29,Checked=true};
                    form.Controls.Add(use);
                    Action sync=()=>{
                        use.Visible=field.SelectedIndex==0;
                        bool enabled=field.SelectedIndex==0 && use.Checked;
                        ok.Text=enabled?"Tiếp tục":next;
                        onChoice?.Invoke(enabled);
                    };
                    field.SelectedIndexChanged+=(s,e)=>sync();
                    use.CheckedChanged+=(s,e)=>sync();
                    sync();
                }
                return page.Show(owner)==F.DialogResult.OK?choices[field.SelectedIndex]:null;
            }
        }

        internal static string SelectionHint(Profile mode,int heads)
        {
            if(mode==Profile.SprinklerGrid && heads<1) return "Chọn ít nhất một đầu phun để đo theo Grid.";
            if(mode==Profile.SprinklerRows && heads<2) return "Chọn ít nhất hai đầu phun cùng hàng để đo tim.";
            return "";
        }
        internal static string InputHint(Profile mode,int heads,bool ducts,bool pipes,bool validSystem)
        {
            if((mode==Profile.DuctLayout || mode==Profile.DuctFabrication) && !ducts)
                return "Vùng chọn thiếu ống gió. Đổi mẫu hoặc chọn lại vùng.";
            if(mode==Profile.Branch && !ducts && !pipes)
                return "Chọn ống gió hoặc ống nước để đo nhánh.";
            if(mode==Profile.GravityPipe || mode==Profile.PressurePipe){
                if(!pipes) return "Vùng chọn thiếu ống nước. Đổi mẫu hoặc chọn lại vùng.";
                if(!validSystem) return "Ống chưa có hệ thống phù hợp. Chọn lại tuyến.";
            }
            return SelectionHint(mode,heads);
        }
        internal static Template ChooseTemplate(View view,IList<Element> selected,IntPtr owner,DimWorkspace workspace=null)
            =>Setup757(view,selected,owner,workspace,null);
        internal static Template Setup757(View view,IList<Element> selected,IntPtr owner,DimWorkspace workspace,Action changeScope)
        {
            var doc=view.Document;
            var styles=new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                .Where(x=>x.StyleType==DimensionStyleType.Linear).OrderByDescending(x=>x.Id==doc.GetDefaultElementTypeId(ElementTypeGroup.LinearDimensionType)).ThenBy(x=>x.Name).ThenBy(x=>Marks.SortId(x.Id)).ToArray();
            if(styles.Length==0) throw new InvalidOperationException("Dự án chưa có kiểu dim tuyến tính.");
            bool hasDuct=selected.Any(x=>x is Duct),hasPipe=selected.Any(x=>x is Pipe);
            int headCount=selected.OfType<FamilyInstance>().Count(x=>x.Category!=null && x.Category.Id==new ElementId(BuiltInCategory.OST_Sprinklers));
            var pvc=selected.OfType<Pipe>().GroupBy(p=>new{Type=p.GetTypeId(),System=AutoPlan.SystemId(p)})
                .Where(p=>p.Key.System!=ElementId.InvalidElementId && doc.GetElement(p.Key.System)!=null).OrderBy(p=>doc.GetElement(p.Key.Type).Name).ToArray();
            var joints=selected.OfType<Duct>().SelectMany(d=>Marks.EndConnectors(d)).SelectMany(Marks.Connections)
                .Select(c=>c.Owner).OfType<FamilyInstance>().Where(f=>(f.MEPModel as MechanicalFitting)!=null &&
                    ((MechanicalFitting)f.MEPModel).PartType==PartType.Union)
                .Select(f=>f.Symbol).GroupBy(f=>f.Id).Select(g=>g.First()).OrderBy(f=>f.FamilyName).ThenBy(f=>f.Name).ToArray();
            using(var page=new DimPage(workspace,"Dim tự động · Thiết lập",684,458))
            {
                var form=page.Form;
                Heading(form,"Dim tự động",view.Name+"  ·  1:"+view.Scale+"  ·  "+selected.Count+" đối tượng trong vùng");
                if(changeScope!=null){
                    var scope=new F.Button{Text="Đổi vùng chọn",Left=506,Top=9,Width=150,Height=30,DialogResult=F.DialogResult.Retry};
                    scope.Click+=(s,e)=>changeScope();
                    form.Controls.Add(scope);
                }
                var tabs=new F.TabControl {Left=20,Top=78,Width=644,Height=294};
                var setup=new F.TabPage("Thiết lập") {BackColor=G.Color.White};
                var references=new F.TabPage("Mốc và phụ kiện") {BackColor=G.Color.White};
                tabs.TabPages.Add(setup);
                form.Controls.Add(tabs);
                var profile=Commands.Combo(setup,"Cách đo",14,new[]{"Shop ống gió · Chuỗi định vị","Ống gió · Gia công",
                    "Gió / PCCC · Định vị nhánh","Đầu phun · Theo lưới trục","Đầu phun · Tim đến tim theo hàng",
                    "uPVC · Tự chảy / nước ngưng","uPVC · Có áp / không yêu cầu dốc"},16,596);
                var style=Commands.Combo(setup,"Kiểu dim Revit",69,styles.Select(x=>x.Name+" ["+x.Id+"]"),16,596);
                var pipeArea=new F.Panel {Left=16,Top=181,Width=596,Height=62};
                var pipe=Commands.Combo(pipeArea,"Kiểu ống và hệ thống uPVC",4,new[]{"Chọn kiểu ống và hệ thống"}
                    .Concat(pvc.Select(x=>doc.GetElement(x.Key.Type).Name+" / "+doc.GetElement(x.Key.System).Name)),0,596);
                var paper=new F.NumericUpDown {Left=482,Top=134,Width=130,Height=25,DecimalPlaces=1,Minimum=1,Maximum=100,Value=6,
                    AccessibleName="Khoảng cách giữa các hàng dim trên giấy, tính bằng milimét"};
                var flange=new F.CheckBox {Left=16,Top=181,Width=580,Height=24,Text="Gia công theo mặt bích"};
                var longitudinal=new F.CheckBox {Left=16,Top=209,Width=580,Height=24,Text="Thêm dim dọc tuyến và mốc nhánh"};
                var pickStrip=new F.CheckBox {Left=16,Top=181,Width=580,Height=24,Text="Chọn dải đặt chuỗi trên mặt bằng"};
                setup.Controls.AddRange(new F.Control[]{new F.Label{Left=16,Top=133,Width=454,Height=32,TextAlign=G.ContentAlignment.MiddleLeft,Text="Khoảng cách hàng dim trên giấy (mm)"},
                    paper,pipeArea,flange,longitudinal,pickStrip});
                var allowed=new F.CheckedListBox {Left=16,Top=38,Width=596,Height=90,CheckOnClick=true,HorizontalScrollbar=true,
                    AccessibleName="Mối nối thẳng cho phép gộp"};
                allowed.Items.AddRange(joints.Select(x=>(object)(x.FamilyName+" / "+x.Name+" ["+x.Id+"]")).ToArray());
                var jointLabel=new F.Label {Left=16,Top=15,Width=596,Height=21,Text=joints.Length==0?
                    "Vùng chọn không có mối nối thẳng để gộp.":"Mối nối thẳng cho phép gộp"};
                var branches=new F.TextBox {Left=16,Top=174,Width=596,Height=72,Multiline=true,ScrollBars=F.ScrollBars.Vertical,
                    AccessibleName="Tham chiếu đã duyệt theo ID kiểu"};
                var branchLabel=new F.Label {Left=16,Top=144,Width=596,Height=27,Text="Mỗi dòng ghi ID kiểu = tên tham chiếu 1 | tên tham chiếu 2"};
                references.Controls.AddRange(new F.Control[]{jointLabel,allowed,branchLabel,branches});
                var error=new F.Label{Left=20,Top=378,Width=644,Height=30,ForeColor=G.Color.Firebrick};
                form.Controls.Add(error);
                var accept=Accept(form,"Tạo đề xuất",406,432);
                Action update=()=>{
                    error.Text="";
                    var selectedProfile=(Profile)profile.SelectedIndex; int ScaleY(int y)=>form.Visible?(int)Math.Round(y*form.DeviceDpi/96d):y;
                    pipeArea.Visible=pipe.Enabled=selectedProfile>=Profile.GravityPipe;
                    flange.Enabled=profile.SelectedIndex==(int)Profile.DuctFabrication;
                    flange.Visible=flange.Enabled;
                    longitudinal.Visible=profile.SelectedIndex==(int)Profile.DuctLayout;
                    pickStrip.Visible=selectedProfile==Profile.DuctLayout;
                    allowed.Enabled=selectedProfile<=Profile.DuctFabrication && joints.Length>0;
                    branches.Enabled=(selectedProfile==Profile.DuctLayout && longitudinal.Checked) || selectedProfile==Profile.Branch ||
                        selectedProfile>=Profile.GravityPipe || (flange.Enabled && flange.Checked);
                    bool showJoints=selectedProfile<=Profile.DuctFabrication; jointLabel.Visible=allowed.Visible=showJoints;
                    branchLabel.Visible=branches.Visible=branches.Enabled;
                    branchLabel.Top=ScaleY(showJoints?144:15);
                    branches.Top=ScaleY(showJoints?174:42);
                    bool needsReferences=showJoints || branches.Enabled;
                    if(needsReferences && !tabs.TabPages.Contains(references)) tabs.TabPages.Add(references);
                    if(!needsReferences && tabs.TabPages.Contains(references)) tabs.TabPages.Remove(references);
                    bool compact=selectedProfile==Profile.SprinklerGrid || selectedProfile==Profile.SprinklerRows;
                    tabs.Height=ScaleY(compact?214:294);
                    error.Top=tabs.Bottom+ScaleY(4);
                    accept.Top=tabs.Bottom+ScaleY(38);
                    if(form.CancelButton is F.Button cancelSetup)cancelSetup.Top=accept.Top;

                    if(form.WindowState==F.FormWindowState.Normal)form.ClientSize=new G.Size(form.ClientSize.Width,accept.Bottom+ScaleY(16)+(workspace==null||form.Visible?0:50));
                    accept.Text=HasAnchor(selectedProfile)?"Chọn trục":"Tạo đề xuất";
                };
                if(pvc.Length==1)pipe.SelectedIndex=1;
                if(selected.Count>0 && selected.All(e=>e.Category!=null && e.Category.Id==new ElementId(BuiltInCategory.OST_Sprinklers)))
                    profile.SelectedIndex=(int)Profile.SprinklerGrid;
                profile.SelectedIndexChanged+=(s,e)=>update();
                flange.CheckedChanged+=(s,e)=>update();
                longitudinal.CheckedChanged+=(s,e)=>update();
                page.Guard((s,e)=>{
                    if(form.DialogResult!=F.DialogResult.OK) return;
                    var hint=InputHint((Profile)profile.SelectedIndex,headCount,hasDuct,hasPipe,pvc.Length>0);
                    if(hint.Length>0){e.Cancel=true;tabs.SelectedTab=setup;profile.Focus();error.Text=hint;return;}
                    if(pipe.Enabled && pipe.SelectedIndex==0)
                    {e.Cancel=true; tabs.SelectedTab=setup; pipe.Focus(); error.Text="Chọn kiểu ống và hệ thống theo mẫu dự án."; return;}
                    if(branches.Enabled){
                        var problem=ReferenceHint(branches.Lines,flange.Enabled && flange.Checked);
                        if(problem.Length>0){e.Cancel=true;tabs.SelectedTab=references;branches.Focus();error.Text=problem;}
                    }
                });
                tabs.Disposed+=(s,e)=>references.Dispose();
                update();
                if(page.Show(owner)!=F.DialogResult.OK) return null;
                var template=new Template{Profile=(Profile)profile.SelectedIndex,Style=styles[style.SelectedIndex],
                    PaperGap=(double)paper.Value,Flanges=flange.Enabled && flange.Checked,
                    ShowLongitudinal=profile.SelectedIndex==(int)Profile.DuctLayout && longitudinal.Checked,
                    PickShopStrip=profile.SelectedIndex==(int)Profile.DuctLayout && pickStrip.Checked};
                if(pipe.Enabled) {template.PipeType=pvc[pipe.SelectedIndex-1].Key.Type; template.SystemType=pvc[pipe.SelectedIndex-1].Key.System;}
                if(allowed.Enabled) foreach(int index in allowed.CheckedIndices) template.Unions.Add(joints[index].Id);
                if(branches.Enabled) foreach(var entry in branches.Lines.Where(BranchEntry))
                {
                    var parts=entry.Split(new[]{'='},2);
                    ElementId id;
                    if (Marks.TryId(parts[0], out id)) template.BranchRefs[id]=parts[1].Trim();
                }
                return template;
            }
        }

        internal static string ReferenceHint(string[] lines,bool required)
        {
            var used=new HashSet<ElementId>();
            for(int i=0;i<lines.Length;i++){
                var line=lines[i];
                if(string.IsNullOrWhiteSpace(line)) continue;
                if(!BranchEntry(line)) return "Dòng "+(i+1)+". Nhập ID kiểu = tên tham chiếu.";
                ElementId id;
                Marks.TryId(line.Split('=')[0],out id);
                if(!used.Add(id)) return "Dòng "+(i+1)+" trùng ID. Gộp các mốc của cùng kiểu trên một dòng, cách nhau bằng |.";
            }
            return required && used.Count==0?"Nhập mốc mặt bích hoặc bỏ chọn đo theo mặt bích.":"";
        }
        private static bool BranchEntry(string line)
        {
            var parts=line.Split(new[]{'='},2);
            ElementId id;
            return parts.Length==2 && Marks.TryId(parts[0],out id) && parts[1].Split('|').Any(x=>!string.IsNullOrWhiteSpace(x));
        }

        internal static void Position(View view,Plan plan,Template template)
        {
            var placed=new List<Proposal>();
            var placement=new Placement(view);
            foreach(var row in plan.Rows)
            {
                row.Existing=NativeDimensions.Duplicate(view.Document,view,row.Chain);
                if(row.HasPickedStation)
                {
                    UpdateWarning(view,row,template,placed,placement);
                    placed.Add(row);
                    continue;
                }
                bool clear=false;
                foreach(var index in Enumerable.Range(1,3))
                {
                    row.Row=index;
                    foreach(var side in new[]{1,-1})
                    {
                        row.Side=side;
                        UpdateWarning(view,row,template,placed,placement);
                        if(row.Warning==""){ clear=true; break; }
                    }
                    if(clear) break;
                }
                placed.Add(row);
            }
        }

        private static void UpdateWarning(View view,Proposal row,Template template,IList<Proposal> others, Placement placement)
        {
            var notes=placement.Check(row.Chain,row.Point(view,template),template.Style);
            var mine=row.Chain.LineAt(view,row.Point(view,template));
            var limit=Proposal.PaperDistance(view.Scale,template.PaperGap);
            foreach(var other in others)
            {
                if(other==row || Math.Abs(row.Chain.Direction.DotProduct(other.Chain.Direction))<.999999999) continue;
                var candidate=other.Chain.LineAt(view,other.Point(view,template));
                var point=candidate.GetEndPoint(0)-mine.GetEndPoint(0);
                if(Math.Abs(point.DotProduct(row.Chain.Across(view)))>=limit-Chain.Coincident) continue;
                var from=point.DotProduct(row.Chain.Direction);
                var to=(candidate.GetEndPoint(1)-mine.GetEndPoint(0)).DotProduct(row.Chain.Direction);
                if(Math.Min(from,to)>=mine.Length+limit || Math.Max(from,to)<=-limit) continue;
                notes+= (notes==""?"":Environment.NewLine)+"Gần chuỗi khác hơn khoảng cách hàng dim trên giấy.";
                break;
            }
            row.Warning=notes;
        }

        static void CheckEditedMark(View view,Template template,Proposal row)
        {
            row.Existing=NativeDimensions.Duplicate(view.Document,view,row.Chain);
            if(row.Existing==null)
                NativeDimensions.Create(view.Document,view,row.Chain,row.Point(view,template),template.Style,true);
        }

        internal static Mark PickReviewMark(UIDocument ui,View view,Proposal row,int index)
        {
            var doc=view.Document;
            if(index>=0 && row.Chain.Marks[index].IsAnchor)
            {
                var pick=ui.Selection.PickObject(ObjectType.Element,new Filter(e=>e is Grid),"Chọn Grid thay cho mốc đang chọn");
                return Marks.GridMark(doc,view,(Grid)doc.GetElement(pick),null);
            }
            if(row.Chain.Mode==Mode.GridCenter || row.Chain.Mode==Mode.CenterCenter)
            {
                var pick=ui.Selection.PickObject(ObjectType.Element,new Filter(Commands.IsCenterObject),
                    "Chọn đối tượng MEP cần bắt tim theo phương chuỗi");
                return Marks.Center(doc,view,doc.GetElement(pick),row.Chain.Direction);
            }
            return Marks.Face(doc,ui.Selection.PickObject(ObjectType.Face,"Chọn mặt phẳng cần bắt dim"),false,"Mặt chọn");
        }

        internal static bool Review(UIDocument ui,View view,Plan plan,Template template,IntPtr owner,DimWorkspace workspace=null)
        {
            var placement=new Placement(view);
            int selectedRow=plan.Rows.Count==0?-1:0;
            string thaoTac=null, loiChon=null;
            int mocChon=-1;
            while(true)
            {
                using(var page=new DimPage(workspace,"Dim tự động · Duyệt đề xuất",976,628))
                {
                    var form=page.Form;
                    Heading(form,"Duyệt dim tự động",view.Name+"  ·  1:"+view.Scale);
                    var left=new F.CheckedListBox{Left=20,Top=99,Width=388,Height=285,CheckOnClick=true,HorizontalScrollbar=true,
                        AccessibleName="Chuỗi dim đề xuất"};
                    var tabs=new F.TabControl{Left=424,Top=78,Width=532,Height=464};
                    var detailTab=new F.TabPage("Sơ đồ và số đo"){BackColor=G.Color.White};
                    var editTab=new F.TabPage("Sửa mốc / vị trí"){BackColor=G.Color.White};
                    var note=new F.Label{Left=12,Top=12,Width=490,Height=32,
                        Text="Chọn mốc cần sửa. Bấm Thêm hoặc Đổi để bắt lại trên mặt bằng."};
                    var marks=new F.ComboBox{Left=12,Top=50,Width=480,DropDownStyle=F.ComboBoxStyle.DropDownList,AccessibleName="Mốc đang chọn"};
                    var add=new F.Button{Left=12,Top=85,Width=96,Height=30,Text="Thêm mốc"};
                    var replace=new F.Button{Left=116,Top=85,Width=96,Height=30,Text="Đổi mốc"};
                    var remove=new F.Button{Left=220,Top=85,Width=96,Height=30,Text="Bỏ mốc"};
                    var gapLabel=new F.Label{Left=12,Top=145,Width=480,Height=24,Text="Khoảng cách riêng của chuỗi · mm trên giấy"};
                    var gap=new F.NumericUpDown{Left=12,Top=172,Width=96,Minimum=0,Maximum=100000,
                        DecimalPlaces=2,Increment=.5M,AccessibleName="Khoảng cách riêng trên giấy (mm)"};
                    var setGap=new F.Button{Left=116,Top=169,Width=155,Height=30,Text="Áp dụng khoảng cách"};
                    var pickLine=new F.Button{Left=12,Top=213,Width=205,Height=30,Text="Chọn vị trí trên mặt bằng"};
                    var noteEdit=new F.Label{Left=12,Top=262,Width=490,Height=94,ForeColor=G.Color.Maroon,Text=loiChon??""};
                    editTab.Controls.AddRange(new F.Control[]{note,marks,add,replace,remove,gapLabel,gap,setGap,pickLine,noteEdit});
                    var noticeTab=new F.TabPage("Lưu ý vùng chọn ("+plan.Notices.Count+")"){BackColor=G.Color.White};
                    tabs.TabPages.AddRange(new[]{detailTab,editTab,noticeTab});
                    var details=new F.TextBox{Left=10,Top=232,Width=504,Height=187,Multiline=true,ReadOnly=true,ScrollBars=F.ScrollBars.Both,
                        WordWrap=false,BackColor=G.Color.White,AccessibleName="Mốc, số đo và cảnh báo của chuỗi đang chọn"};
                    var notices=new F.TextBox{Dock=F.DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=F.ScrollBars.Vertical,
                        BackColor=G.Color.White,AccessibleName="Lưu ý vùng chọn",
                        Text=plan.Notices.Count==0?"Không có lưu ý cho vùng chọn.":string.Join(Environment.NewLine,plan.Notices)};
                    var sketch=new F.Panel{Left=10,Top=10,Width=504,Height=206,BackColor=G.Color.White,BorderStyle=F.BorderStyle.FixedSingle,
                        AccessibleName="Sơ đồ chuỗi dim đang chọn"};
                    detailTab.Controls.AddRange(new F.Control[]{sketch,details});
                    noticeTab.Controls.Add(notices);
                    var flip=new F.Button{Left=20,Top=390,Width=98,Height=30,Text="Đổi phía"};
                    var closer=new F.Button{Left=126,Top=390,Width=95,Height=30,Text="Dời gần"};
                    var farther=new F.Button{Left=229,Top=390,Width=95,Height=30,Text="Dời xa"};
                    var splitIndex=new F.NumericUpDown{Left=20,Top=435,Width=55,Minimum=2,Maximum=2000,Value=2,AccessibleName="Số thứ tự mốc tách"};
                    var split=new F.Button{Left=83,Top=430,Width=123,Height=30,Text="Tách tại mốc"};
                    var verify=new F.Button{Left=20,Top=470,Width=170,Height=30,Text="Kiểm mốc trong Revit"};
                    var all=new F.Button{Left=20,Top=510,Width=180,Height=30,Text="Duyệt dòng không vướng"};
                    var summary=new F.Label{Left=20,Top=579,Width=650,Height=26};
                    form.Controls.AddRange(new F.Control[]{new F.Label{Left=20,Top=77,Width=388,Height=21,Text="Chuỗi dim đề xuất"},
                        left,tabs,flip,closer,farther,splitIndex,split,all,verify,summary});
                    var place=Accept(form,"Đặt dòng đã duyệt",572,724);
                    Action showApproval=()=>{
                        int approved=plan.Rows.Count(row=>row.Approved);
                        summary.Text=approved+"/"+plan.Rows.Count+" dòng đã duyệt";
                        place.Enabled=approved>0;
                    };
                    Action update=()=>{
                        var i=left.SelectedIndex;
                        var row=i<0?null:plan.Rows[i];
                        details.Text=row==null?"":row.Chain.Describe(view)+Environment.NewLine+
                            "Hàng "+row.Row+" • "+(row.Side>0?"phía +":"phía −")+" • "+
                            (row.HasPickedStation?"Vị trí đã chọn + ":"Cách mốc ") +
                            row.OffsetOnPaper(template).ToString("0.##")+" mm trên giấy • "+
                            (row.OffsetOnPaper(template)*view.Scale).ToString("0.##")+" mm trên mô hình"+
                            (row.Warning==""?"":Environment.NewLine+row.Warning)+
                            (row.Existing==null?"":Environment.NewLine+row.Existing)+
                            (row.Attention==null?"":Environment.NewLine+row.Attention);
                        split.Enabled=row!=null && row.Chain.Marks.Length>2;
                        flip.Enabled=closer.Enabled=farther.Enabled=verify.Enabled=row!=null;
                        splitIndex.Enabled=split.Enabled;
                        if(split.Enabled) splitIndex.Maximum=row.Chain.Marks.Length-1;
                        marks.Items.Clear();
                        if(row!=null)
                        {
                            for(int j=0;j<row.Chain.Marks.Length;j++) marks.Items.Add((j+1)+" · "+row.Chain.Marks[j].Label);
                            marks.SelectedIndex=Math.Max(0,Math.Min(mocChon,marks.Items.Count-1));
                            gap.Value=(decimal)Math.Max(0,Math.Min((double)gap.Maximum,row.OffsetOnPaper(template)));
                        }
                        add.Enabled=replace.Enabled=setGap.Enabled=pickLine.Enabled=gap.Enabled=row!=null;
                        remove.Enabled=row!=null && row.Chain.Marks.Length>2 &&
                            marks.SelectedIndex>=0 && !row.Chain.Marks[marks.SelectedIndex].IsAnchor;
                        sketch.Invalidate();
                    };
                    Action<int> reload=index=>{
                        left.Items.Clear();
                        foreach(var row in plan.Rows) left.Items.Add(row.Label+" • "+row.Chain.Marks.Length+" mốc"+(row.Existing!=null?" • đã có":row.Warning=="" && row.Attention==null?"":" • cần xem"),row.Approved);
                        if(index>=0 && index<left.Items.Count) left.SelectedIndex=index;
                        update();
                        showApproval();
                    };
                    left.ItemCheck+=(s,e)=>{
                        var row=plan.Rows[e.Index];
                        if(row.Existing!=null) e.NewValue=F.CheckState.Unchecked;
                        row.Approved=e.NewValue==F.CheckState.Checked;
                        showApproval();
                    };
                    left.SelectedIndexChanged+=(s,e)=>update();
                    marks.SelectedIndexChanged+=(s,e)=>{
                        var i=left.SelectedIndex; var j=marks.SelectedIndex;
                        remove.Enabled=i>=0 && j>=0 && plan.Rows[i].Chain.Marks.Length>2 &&
                            !plan.Rows[i].Chain.Marks[j].IsAnchor;
                    };
                    sketch.Paint+=(s,e)=>{
                        if(left.SelectedIndex<0) return;
                        var row=plan.Rows[left.SelectedIndex];
                        Sketch.Draw(e.Graphics,sketch.ClientRectangle,view,row.Chain,row.Point(view,template));
                    };
                    Action<Proposal> modified=row=>{
                        row.Approved=false;
                        var index=left.SelectedIndex;
                        foreach(var item in plan.Rows)
                        {
                            var warning=item.Warning;
                            UpdateWarning(view,item,template,plan.Rows,placement);
                            if(item.Warning!="" && item.Warning!=warning) item.Approved=false;
                        }
                        reload(index);
                    };
                    flip.Click+=(s,e)=>{var row=plan.Rows[left.SelectedIndex]; row.Side=-row.Side; modified(row);};
                    Action<int> nudge=step=>{
                        var row=plan.Rows[left.SelectedIndex];
                        if(row.HasPaperOffset) row.SetPaperOffset(Math.Max(0,row.OffsetOnPaper(template)+step*template.PaperGap));
                        else row.Row=Math.Max(1,row.Row+step);
                        modified(row);
                    };
                    closer.Click+=(s,e)=>nudge(-1);
                    farther.Click+=(s,e)=>nudge(1);
                    setGap.Click+=(s,e)=>{
                        var row=plan.Rows[left.SelectedIndex];
                        row.SetPaperOffset((double)gap.Value);
                        noteEdit.Text="";
                        modified(row);
                    };
                    Action<string> pick=action=>{
                        selectedRow=left.SelectedIndex;
                        mocChon=action=="add"?-1:marks.SelectedIndex;
                        thaoTac=action;
                        form.DialogResult=F.DialogResult.Retry;
                    };
                    add.Click+=(s,e)=>pick("add");
                    replace.Click+=(s,e)=>pick("replace");
                    pickLine.Click+=(s,e)=>pick("line");
                    remove.Click+=(s,e)=>{
                        try
                        {
                            var row=plan.Rows[left.SelectedIndex].EditMark(view,marks.SelectedIndex,null);
                            CheckEditedMark(view,template,row);
                            plan.Rows[left.SelectedIndex]=row;
                            noteEdit.Text="";
                            modified(row);
                        }
                        catch(Exception ex){noteEdit.Text=ex.Message;}
                    };
                    split.Click+=(s,e)=>{
                        int index=left.SelectedIndex;
                        var row=plan.Rows[index];
                        var k=(int)splitIndex.Value;
                        var a=row.Part(view,new Chain(view,row.Chain.Mode,row.Chain.Marks.Take(k),false),row.Label+" (1)");
                        var b=row.Part(view,new Chain(view,row.Chain.Mode,row.Chain.Marks.Skip(k-1),false),row.Label+" (2)");
                        plan.Rows.RemoveAt(index);
                        plan.Rows.InsertRange(index,new[]{a,b});
                        a.Row=row.Row; a.Side=row.Side; a.Attention=row.Attention;
                        b.Row=row.Row+1; b.Side=row.Side; b.Attention=row.Attention;
                        if(row.HasPaperOffset)
                        {
                            a.SetPaperOffset(row.OffsetOnPaper(template));
                            b.SetPaperOffset(row.OffsetOnPaper(template)+template.PaperGap);
                        }
                        a.Existing=NativeDimensions.Duplicate(view.Document,view,a.Chain);
                        b.Existing=NativeDimensions.Duplicate(view.Document,view,b.Chain);
                        UpdateWarning(view,a,template,plan.Rows,placement);
                        UpdateWarning(view,b,template,plan.Rows,placement);
                        reload(index);
                    };
                    verify.Click+=(s,e)=>{
                        var row=plan.Rows[left.SelectedIndex];
                        try {
                            NativeDimensions.Create(view.Document,view,row.Chain,row.Point(view,template),template.Style,true);
                            details.AppendText(Environment.NewLine+"Revit đã xác nhận số đo và từng tham chiếu.");
                        } catch(Exception ex){details.AppendText(Environment.NewLine+ex.Message);}
                        tabs.SelectedTab=detailTab;
                    };
                    all.Click+=(s,e)=>{for(int i=0;i<plan.Rows.Count;i++) if(plan.Rows[i].Warning=="" && plan.Rows[i].Existing==null && plan.Rows[i].Attention==null) left.SetItemChecked(i,true);};
                    page.Guard((s,e)=>{if(form.DialogResult==F.DialogResult.OK && !plan.Rows.Any(x=>x.Approved))
                        {e.Cancel=true; summary.Text="Chọn ít nhất một dòng cần đặt.";}});
                    reload(selectedRow);
                    if(plan.Rows.Count==0) tabs.SelectedTab=noticeTab;
                    else if(thaoTac!=null) tabs.SelectedTab=editTab;
                    var result=page.Show(owner);
                    if(result!=F.DialogResult.Retry) return result==F.DialogResult.OK;
                    loiChon=null;
                    try
                    {
                        if(ui.ActiveView.Id!=view.Id) throw new InvalidOperationException("Quay lại view đang duyệt dim.");
                        var row=plan.Rows[selectedRow];
                        if(thaoTac=="line")
                            row.PlaceOnView(view,Commands.PickDimensionPoint(ui,view,"Chọn vị trí đặt chuỗi dim đang duyệt"));
                        else
                        {
                            var mark=PickReviewMark(ui,view,row,mocChon);
                            var edited=row.EditMark(view,mocChon,mark);
                            CheckEditedMark(view,template,edited);
                            plan.Rows[selectedRow]=row=edited;
                        }
                        row.Approved=false;
                        foreach(var item in plan.Rows)
                        {
                            var warning=item.Warning;
                            UpdateWarning(view,item,template,plan.Rows,placement);
                            if(item.Warning!="" && item.Warning!=warning) item.Approved=false;
                        }
                    }
                    catch(Autodesk.Revit.Exceptions.OperationCanceledException){loiChon="Đã hủy chọn. Chuỗi đang duyệt vẫn còn.";}
                    catch(Exception ex){loiChon=ex.Message;}
                }
            }
        }

        internal static readonly G.Color Surface=G.Color.FromArgb(238,243,248);

        internal static void Heading(F.Control parent,string title,string context)
        {
            parent.Controls.Add(new F.Label {Text=title,ForeColor=G.Color.FromArgb(0,101,111),Left=20,Top=9,AutoSize=true,
                Font=new G.Font(parent.Font.FontFamily,14f,G.FontStyle.Bold)});
            parent.Controls.Add(new F.Label {Text=context,Left=20,Top=41,Width=parent.ClientSize.Width-40,Height=23,
                AutoEllipsis=true,ForeColor=G.Color.FromArgb(64,82,98)});
        }

        internal static F.Form Form(string title,int width,int height)
        {
            return new F.Form{Text=title,ClientSize=new G.Size(width,height),StartPosition=F.FormStartPosition.CenterParent,
                FormBorderStyle=F.FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,
                AutoScaleMode=F.AutoScaleMode.None,AutoScroll=true,Font=new G.Font("Segoe UI",9f),
                BackColor=G.Color.FromArgb(248,250,252),ForeColor=G.Color.FromArgb(23,41,57)};
        }

        sealed class RevitOwner : F.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            public RevitOwner(IntPtr handle) { Handle=handle; }
        }

        internal static F.DialogResult Show(F.Form form,IntPtr owner)
        {
            var primary=form.AcceptButton as F.Button;
            if(primary!=null)
            {
                primary.FlatStyle=F.FlatStyle.Flat;
                primary.FlatAppearance.BorderSize=0;
                primary.BackColor=G.Color.FromArgb(21,94,116);
                primary.ForeColor=G.Color.White;
            }
            var area=(owner==IntPtr.Zero?F.Screen.PrimaryScreen:F.Screen.FromHandle(owner)).WorkingArea;
            form.AutoScrollMargin=G.Size.Empty;form.AutoScroll=false;
            form.AutoScrollMinSize=new G.Size(
                form.Controls.Cast<F.Control>().Select(c=>c.Right).DefaultIfEmpty(0).Max(),
                form.Controls.Cast<F.Control>().Select(c=>c.Bottom).DefaultIfEmpty(0).Max());
            form.AutoScroll=form.Width>area.Width || form.Height>area.Height;form.StartPosition=F.FormStartPosition.Manual;
            Action position=()=>{
                form.MaximumSize=area.Size;
                form.Location=new G.Point(area.Left+Math.Max(0,(area.Width-form.Width)/2),
                    area.Top+Math.Max(0,(area.Height-form.Height)/2));
            };
            EventHandler onLoad=(s,e)=>position();
            position();
            form.Load+=onLoad;
            try {return owner==IntPtr.Zero?form.ShowDialog():form.ShowDialog(new RevitOwner(owner));}
            finally {form.Load-=onLoad;}
        }

        internal static F.Button Accept(F.Form form,string label,int top,int left)
        {
            var accept=new F.Button{Text=label,DialogResult=F.DialogResult.OK,Top=top,Left=left+81,Width=145,Height=29};
            accept.BackColor=G.Color.FromArgb(0,112,119);accept.ForeColor=G.Color.White;accept.FlatStyle=F.FlatStyle.Flat;accept.FlatAppearance.BorderSize=0;accept.Height=32;
            accept.Font=new G.Font(form.Font,G.FontStyle.Bold);
            var cancel=new F.Button{Text="Hủy",DialogResult=F.DialogResult.Cancel,Top=top,Left=left,Width=75,Height=32};
            form.Controls.AddRange(new F.Control[]{accept,cancel});
            form.AcceptButton=accept;
            form.CancelButton=cancel;
            return accept;
        }
    }

    internal static class Sketch
    {
        internal static void Draw(G.Graphics drawing,G.Rectangle box,View view,Chain chain,XYZ point)
        {
            var line=chain.LineAt(view,point);
            var a=line.GetEndPoint(0);
            var b=line.GetEndPoint(1);
            var pts=chain.Marks.Select(m=>m.Point).Concat(new[]{a,b}).ToArray();
            double loX=pts.Min(p=>p.DotProduct(view.RightDirection)), hiX=pts.Max(p=>p.DotProduct(view.RightDirection));
            double loY=pts.Min(p=>p.DotProduct(view.UpDirection)), hiY=pts.Max(p=>p.DotProduct(view.UpDirection));
            var scale=Math.Min((box.Width-46)/Math.Max(.01,hiX-loX),(box.Height-44)/Math.Max(.01,hiY-loY));
            Func<XYZ,G.PointF> map=p=>new G.PointF((float)(box.Width*.5+(p.DotProduct(view.RightDirection)-(loX+hiX)*.5)*scale),
                (float)(box.Height*.5-(p.DotProduct(view.UpDirection)-(loY+hiY)*.5)*scale));
            drawing.SmoothingMode=G.Drawing2D.SmoothingMode.AntiAlias;
            using(var linePen=new G.Pen(G.Color.FromArgb(19,85,120),2))
            using(var witness=new G.Pen(G.Color.FromArgb(82,116,129),1))
            using(var text=new G.SolidBrush(G.Color.FromArgb(22,42,54)))
            using(var font=new G.Font("Segoe UI",9f))
            {
                drawing.DrawLine(linePen,map(a),map(b));
                for(int i=0;i<chain.Marks.Length;i++)
                {
                    var mark=chain.Marks[i];
                    var start=map(mark.Point);
                    var crossing=map(a+chain.Direction*(mark.Point-a).DotProduct(chain.Direction));
                    drawing.DrawLine(witness,start,crossing);
                    drawing.FillEllipse(text,crossing.X-2,crossing.Y-2,4,4);
                    drawing.DrawString((i+1).ToString(),font,text,crossing.X+4,crossing.Y+2);
                }
            }
        }

        internal static F.DialogResult Quick(View view,Chain chain,XYZ point,string notes,IntPtr owner,string title="Xem trước Dim nhanh",DimWorkspace workspace=null)
        {
            using(var page=new DimPage(workspace,title,740,444))
            {
                var form=page.Form;
                AutoUI.Heading(form,"Duyệt trước khi đặt dim",view.Name+"  ·  1:"+view.Scale+"  ·  "+Chain.ModeText(chain.Mode));
                var diagram=new F.Panel{Left=20,Top=99,Width=340,Height=231,BackColor=G.Color.White,BorderStyle=F.BorderStyle.FixedSingle,
                    AccessibleName="Sơ đồ đường dim và các mốc"};
                diagram.Paint+=(s,e)=>Draw(e.Graphics,diagram.ClientRectangle,view,chain,point);
                var labels=new F.TextBox{Left=376,Top=99,Width=344,Height=231,Multiline=true,ReadOnly=true,BackColor=G.Color.White,
                    ScrollBars=F.ScrollBars.Vertical,Text=chain.Describe(view),AccessibleName="Mốc và số đo"};
                var warning=new F.Label{Left=20,Top=342,Width=700,Height=42,Text=notes,
                    ForeColor=G.Color.FromArgb(138,65,12)};
                form.Controls.AddRange(new F.Control[]{new F.Label{Left=20,Top=77,Width=340,Height=20,Text="Sơ đồ đường dim"},
                    new F.Label{Left=376,Top=77,Width=344,Height=20,Text="Mốc và số đo"},diagram,labels,warning});
                var retry=new F.Button{Left=334,Top=392,Width=145,Height=29,Text="Chọn lại vị trí",DialogResult=F.DialogResult.Retry};
                form.Controls.Add(retry);
                AutoUI.Accept(form,"Đặt dim",392,488);
                return page.Show(owner);
            }
        }
    }
}
