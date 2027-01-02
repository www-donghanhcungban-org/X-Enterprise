using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using F=System.Windows.Forms;
using G=System.Drawing;

namespace XMEP.DimMEP
{
    [Transaction(TransactionMode.Manual)]
    public sealed class RouteCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        { return DimWorkspace.Run(data,DimMode.Route); }

        internal static Result Run(ExternalCommandData data,DimWorkspace workspace)
        {
            try
            {
                var ui=Commands.Project(data);
                var doc=ui.Document;
                var owner=data.Application.MainWindowHandle;
                var view=ui.ActiveView as ViewPlan;
                if(view==null || !AutoUI.IsPlan(view))
                {
                    workspace.Message("Dim tuyến","Mở mặt bằng cần dim rồi chạy lại.");
                    return Result.Cancelled;
                }
                CenterGuideUpdater.Migrate(doc);
                var choice=ChooseRun(workspace,owner);
                if(choice==null)return Result.Cancelled;
                var type=doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.LinearDimensionType)) as DimensionType
                    ?? new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                        .FirstOrDefault(t=>t.StyleType==DimensionStyleType.Linear);
                if(type==null)throw new InvalidOperationException("View chưa có kiểu dim tuyến tính.");
                if(choice.Action==RouteAction.SelectedMarks){
                    var refs=ui.Selection.PickObjects(ObjectType.Face,"Chọn lần lượt các mặt mốc song song, kể cả mặt cuối ngoài tuyến. Bấm Finish để đặt Dim.");
                    var chain=RouteDim.SelectedFaces(view,refs);
                    var exists=NativeDimensions.FindMatching(doc,view,chain);
                    if(exists!=null){ui.Selection.SetElementIds(new[]{exists.Id});workspace.Message("Dim theo mốc","Đã có Dim cùng mốc, ID "+exists.Id+".");return Result.Succeeded;}
                    var point=Commands.PickDimensionPoint(ui,view,"Bấm vị trí đặt đường Dim, trong hoặc ngoài ống.");
                    var result=NativeDimensions.Create(doc,view,chain,point,type,false,true,false);
                    ui.Selection.SetElementIds(new[]{result});
                    return Result.Succeeded;
                }
                if(choice.Action!=RouteAction.Route)return PlanRouteDim.Run(ui,view,type,choice,workspace);
                var old=ui.Selection.GetElementIds().ToArray();
                var seeds=old.Select(doc.GetElement).OfType<MEPCurve>().Where(c=>RouteDim.CanSeed(view,c)).ToArray();
                MEPCurve first=seeds.Length==1?seeds[0]:null;
                var filter=new Filter(e=>e is MEPCurve && RouteDim.CanSeed(view,(MEPCurve)e));
                var last=RunRouteLoop(prompt=>{
                    var seed=first;
                    first=null;
                    if(seed==null)
                        seed=(MEPCurve)doc.GetElement(ui.Selection.PickObject(ObjectType.Element,filter,prompt));
                    return PlacePickedRoute(ui,view,seed,type,workspace,owner,choice);
                });
                if(last==null)
                {
                    ui.Selection.SetElementIds(old);
                    return Result.Cancelled;
                }
                ui.Selection.SetElementIds(new[]{last});
                return Result.Succeeded;
            }            catch(Autodesk.Revit.Exceptions.OperationCanceledException){return Result.Cancelled;}
            catch(Exception ex){workspace.Message("Dim tuyến",ex.Message);return Result.Cancelled;}
        }

        internal static ElementId RunRouteLoop(Func<string,Tuple<ElementId,bool,string>> placeRoute)
        {
            const string next="Chọn tuyến khác hoặc bấm Esc để thoát.";
            var prompt="Chọn một đốt để tự đo cả tuyến theo mối nối. Esc để thoát.";
            ElementId last=null;
            while(true)
            {
                try
                {
                    var result=placeRoute(prompt);
                    if(result.Item1!=null)last=result.Item1;
                    if(result.Item2)return last;
                    prompt=result.Item3+" "+next;
                }
                catch(Autodesk.Revit.Exceptions.OperationCanceledException){return last;}
                catch(InvalidOperationException ex){prompt=ex.Message+" "+next;}
            }
        }

        static Tuple<ElementId,bool,string> PlacePickedRoute(UIDocument ui,View view,MEPCurve seed,
            DimensionType type,DimWorkspace workspace,IntPtr owner,RouteChoice choice)
        {
            var runs=RouteDim.Sections(view,seed); if(seed is Duct)runs=runs.OrderByDescending(s=>s.Any(x=>x.Id==seed.Id)).ToList();
            var placed=new List<ElementId>();
            var missed=new List<string>();
            bool cancelled=false;
            using(var batch=new TransactionGroup(view.Document,"X-MEP Dim tuyến"))
            {
                batch.Start();
                try
                {
                    for(int i=0;i<runs.Count && !workspace.ModeChanging;i++)
                    {
                        var section=runs[i];
                        var name="Đoạn thẳng "+(i+1)+"/"+runs.Count;
                        try
                        {
                            if(choice.Preview)ui.Selection.SetElementIds(section.Select(e=>e.Id).ToArray());
                            var ids=choice.Preview
                                ?PlaceSection(ui,view,section,type,name,workspace,owner,choice)
                                :RouteDim.PlaceRows(view,section,type,choice.IncludeTotal,choice.OmitGapMm,
                                    row=>PickRoutePosition(ui,view,section,type,row,choice.OmitGapMm),choice.Inside);
                            if(ids.Count==0)missed.Add(name+" đã bỏ qua.");
                            else placed.AddRange(ids);
                        }
                        catch(Autodesk.Revit.Exceptions.OperationCanceledException){cancelled=true;break;}
                        catch(InvalidOperationException ex){missed.Add(ex.Message);}
                        catch(Autodesk.Revit.Exceptions.ApplicationException ex){missed.Add(ex.Message);}
                    }
                    if(placed.Count>0 && batch.Assimilate()!=TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit chưa ghi các chuỗi dim của tuyến.");
                }
                finally { if(batch.GetStatus()==TransactionStatus.Started)batch.RollBack(); }
            }
            var message="Đã xử lý "+placed.Count+" chuỗi Dim.";
            if(missed.Count>0)message+=" "+missed[0]; if(placed.Count==0 && missed.Count>0 && !cancelled && !workspace.ModeChanging)workspace.Message("Dim tuyến",message);
            return Tuple.Create(placed.LastOrDefault(),cancelled || workspace.ModeChanging,message);
        }
        static RouteChoice ChooseRun(DimWorkspace workspace,IntPtr owner)
        {
            using(var page=new DimPage(workspace,"Dim tuyến",564,206))
            {
                var form=page.Form;
                var state=new RouteChoice();var inside=new F.CheckBox{Text="Dim theo tim ống gió",Left=342,Top=54,Checked=true,AutoSize=true};
                var preview=new F.CheckBox{Text="Xem trước",Left=18,Top=14,AutoSize=true};
                var total=new F.CheckBox{Text="Dim tổng",Left=185,Top=14,AutoSize=true};
                var gapLabel=new F.Label{Text="Gộp mốc ≤",Left=18,Top=56,AutoSize=true};
                var gap=new F.NumericUpDown{Left=185,Top=52,Width=94,DecimalPlaces=1,
                    Increment=.5m,Minimum=0,Maximum=1000,Value=3,AccessibleName="Khoảng cách gộp mốc tối đa (mm mô hình)"};
                var unit=new F.Label{Text="mm",Left=290,Top=56,AutoSize=true};
                var cad=new F.CheckBox{Text="Mốc từ CAD link",Left=342,Top=14,AutoSize=true};
                Func<string,RouteAction,int,F.Button> ActionButton=(label,action,top)=>
                {
                    var button=new F.Button{Text=label,Left=20+(top-14)/42*133,Top=125,Width=125,Height=38,FlatStyle=F.FlatStyle.Flat,BackColor=action==RouteAction.Route?G.Color.Teal:G.Color.White,ForeColor=action==RouteAction.Route?G.Color.White:G.Color.FromArgb(19,59,76)};
                    button.Click+=(sender,args)=>{
                        state.Action=action;state.Inside=inside.Checked;
                        state.Preview=preview.Checked;
                        state.IncludeTotal=total.Checked;
                        state.OmitGapMm=(double)gap.Value;
                        state.Cad=cad.Checked;
                        form.DialogResult=F.DialogResult.OK;
                    };
                    return button;
                };
                var route=ActionButton("Chọn tuyến",RouteAction.Route,14);
                var faces=ActionButton("Chọn từng mốc",RouteAction.SelectedMarks,56);var scan=ActionButton("Quét chọn",RouteAction.Scan,98);
                var locate=ActionButton("Dim định vị",RouteAction.Locate,140);
                var cancel=new F.Button{Text="Hủy",DialogResult=F.DialogResult.Cancel,Left=452,Top=171,Width=92,Height=28};
                var settings=new F.Panel{Left=20,Top=16,Width=524,Height=94,BackColor=G.Color.White};
                gapLabel.Text="Gộp mốc cách nhau ≤";
                settings.Controls.AddRange(new F.Control[]{preview,total,gapLabel,gap,unit,cad,inside});
                form.Controls.AddRange(new F.Control[]{settings,route,faces,scan,locate,cancel});
                form.AcceptButton=route;
                form.CancelButton=cancel;
                return page.Show(owner)==F.DialogResult.OK?state:null;
            }
        }

        static List<ElementId> PlaceSection(UIDocument ui, View view, IList<MEPCurve> section, DimensionType type, string name, DimWorkspace workspace, IntPtr owner, RouteChoice options)
        {
            var placement=new Placement(view);
            Chain chain=null;
            XYZ point=null;
            string note=null;
            try { chain=RouteDim.FromEnds(view,section); }
            catch(InvalidOperationException ex){note=ex.Message;}
            while(true)
            {
                if(chain!=null && point==null)
                {
                    point=options.Inside && section.All(x=>x is Duct) ? Marks.Axis(section[0]).Evaluate(.5,true) : RouteDim.FindPlacement(view,chain,section,type,placement,options.IncludeTotal,options.OmitGapMm);
                    if(point==null)
                    {
                        point=PickRoutePosition(ui,view,section,type,chain,options.OmitGapMm);
                        return RouteDim.WriteRows(view,chain,section,point,type,options.IncludeTotal,options.OmitGapMm);
                    }
                }
                if(chain!=null && point!=null)
                {
                    var previewChoice=F.DialogResult.Cancel;
                    bool previewReady=false;
                    using(var preview=new TransactionGroup(view.Document,"Xem thử dim tuyến"))
                    {
                        preview.Start();
                        try
                        {
                            var ids=RouteDim.WriteRows(view,chain,section,point,type,options.IncludeTotal,options.OmitGapMm);
                            previewReady=true;
                            ui.RefreshActiveView();
                            var offset=RouteDim.OffsetOnPaper(view,chain,section,point);
                            var warning=placement.Check(chain,point,type,true);
                            previewChoice=ShowRoutePage(workspace,owner,name,chain.Marks.Length+" mốc · cách mép tuyến "+
                                offset.ToString("0.##")+" mm trên giấy"+(warning==""?"":Environment.NewLine+warning),true,true);
                            if(previewChoice==F.DialogResult.OK)
                            {
                                if(preview.Assimilate()!=TransactionStatus.Committed)
                                    throw new InvalidOperationException("Revit chưa ghi chuỗi dim.");
                                return ids;
                            }
                        }
                        catch(InvalidOperationException ex) { note=ex.Message; }
                        finally { if(preview.GetStatus()==TransactionStatus.Started) preview.RollBack(); }
                    }
                    ui.RefreshActiveView();
                    if(previewReady && previewChoice==F.DialogResult.Cancel) return new List<ElementId>();
                    if(previewChoice==F.DialogResult.Retry)
                    {
                        point=PickRoutePosition(ui,view,section,type,chain,options.OmitGapMm);
                        continue;
                    }
                    if(previewChoice==F.DialogResult.Ignore)
                    {
                        try { chain=PickFaces(ui,view,section); point=null; }
                        catch(InvalidOperationException ex){note=ex.Message;point=null;}
                        continue;
                    }
                }
                var choice=ShowRoutePage(workspace,owner,name,note??"Chọn cách xử lý chuỗi.",false,chain!=null);
                try
                {
                    if(choice==F.DialogResult.Retry)point=PickRoutePosition(ui,view,section,type,chain,options.OmitGapMm);
                    else if(choice==F.DialogResult.Ignore){chain=PickFaces(ui,view,section);point=null;note=null;}
                    else return new List<ElementId>();
                }
                catch(InvalidOperationException ex){note=ex.Message;}
            }
        }

        static XYZ PickRoutePosition(UIDocument ui,View view,IList<MEPCurve> section,DimensionType type,Chain chain,double gapMm)
        {
            var row=RouteDim.DetailRow(view,chain,gapMm)??chain;
            var placement=new ScanPlacement(view,section,new[]{row});
            return Commands.PickDimensionPoint(ui,view,"Rê chuột tới chỗ trống và bấm để đặt đường dim.",
                ()=>ScanPreview.Open(ui,view,type,placement));
        }
        static F.DialogResult ShowRoutePage(DimWorkspace workspace,IntPtr owner,string title,string text,bool canPlace,bool canMove)
        {
            using(var page=new DimPage(workspace,"Dim tuyến · Duyệt vị trí",580,228))
            {
                var form=page.Form;
                AutoUI.Heading(form,title,"Dim tuyến");
                form.Controls.Add(new F.TextBox{Left=20,Top=72,Width=540,Height=80,Multiline=true,
                    ReadOnly=true,ScrollBars=F.ScrollBars.Vertical,Text=text});
                var place=RouteButton("Đặt chuỗi",F.DialogResult.OK,20,117);
                var move=RouteButton("Chọn lại vị trí",F.DialogResult.Retry,143,125);
                var mark=RouteButton("Bắt lại mốc",F.DialogResult.Ignore,274,130);
                var skip=RouteButton("Bỏ qua",F.DialogResult.Cancel,410,110);
                place.Enabled=canPlace;
                move.Enabled=canMove;
                form.Controls.AddRange(new F.Control[]{place,move,mark,skip});
                if(canPlace)form.AcceptButton=place;
                form.CancelButton=skip;
                return page.Show(owner);
            }
        }

        static F.Button RouteButton(string name,F.DialogResult result,int left,int width)
        { return new F.Button{Text=name,DialogResult=result,Left=left,Top=173,Width=width,Height=33}; }

        static Chain PickFaces(UIDocument ui,View view,IList<MEPCurve> section)
        {
            var refs=ui.Selection.PickObjects(ObjectType.Face,"Chọn ít nhất hai mặt theo phương tuyến, rồi bấm Finish");
            var marks=refs.Select(r=>Marks.Face(view.Document,r,false,"Mặt chọn"));
            return RouteDim.ManualChain(view,section,marks);
        }
    }

    internal static class RouteDim
    {
        internal static Chain SelectedFaces(View view,IList<Reference> refs)
        {
            var marks=refs.Select(r=>Marks.Face(view.Document,r,false,"Mặt chọn",false,true));
            return new Chain(view,Mode.FaceLength,marks,false);
        }
        internal static bool IsPlanCurve(View view,MEPCurve curve)
        {
            if(!(curve is Duct || curve is Pipe || curve is CableTray))return false;
            var axis=Marks.Axis(curve);
            return axis!=null && Math.Abs(axis.Direction.DotProduct(view.ViewDirection))<.000001;
        }

        static XYZ Flat(View view,XYZ dir)
        {return (dir-view.ViewDirection*dir.DotProduct(view.ViewDirection)).Normalize();}
        static bool Shallow(View view,MEPCurve c)
        {
            if(!(c is Duct))return false;
            var l=Marks.Axis(c);if(l==null)return false;
            double z=Math.Abs(l.Direction.DotProduct(view.ViewDirection));
            return z>=.000001 && z<=.05*Math.Sqrt(1-z*z);
        }
        static Mark EndMark(View view,MEPCurve c,int side)
        {
            if(!Shallow(view,c))return AutoPlan.EndFace(view,c,side);
            var l=Marks.Axis(c);
            return new Mark(c,side,l.GetEndPoint(side),Flat(view,l.Direction));
        }
        internal static bool CanSeed(View view,MEPCurve c)
        {
            return IsPlanCurve(view,c) || (c is Duct && Marks.Axis(c)!=null);
        }

        // Walk inclined links but dimension only the bounding horizontal faces.
        static bool Continues(View v,MEPCurve a,MEPCurve b)
        {
            if(!(a is Duct && b is Duct))return SameStraight(a,b);
            var x=Marks.Axis(a);var y=Marks.Axis(b);
            var u=Flat(v,x.Direction);var w=Flat(v,y.Direction);if(Math.Abs(u.DotProduct(w))<.999999999)return false;
            var delta=y.GetEndPoint(0)-x.GetEndPoint(0);
            if(Math.Abs(delta.DotProduct(v.ViewDirection.CrossProduct(u)))*Chain.Mm>1)return false;
            double p=delta.DotProduct(u),q=(y.GetEndPoint(1)-x.GetEndPoint(0)).DotProduct(u);
            return Math.Min(p,q)>=Math.Abs((x.GetEndPoint(1)-x.GetEndPoint(0)).DotProduct(u))-Chain.Coincident || Math.Max(p,q)<=Chain.Coincident;
        }
        internal static List<List<MEPCurve>> Sections(View view,MEPCurve seed)
        {
            var used=new HashSet<ElementId>{seed.Id};
            var ends=PhysicalEnds(seed).OrderBy(c=>c.Origin.DistanceTo(Marks.Axis(seed).GetEndPoint(0))).ToArray();
            var left=ends.Length>0 ? Walk(view,seed,ends[0],used) : new List<MEPCurve>();
            var right=ends.Length>1 ? Walk(view,seed,ends[ends.Length-1],used) : new List<MEPCurve>();
            left.Reverse();
            var sections=new List<List<MEPCurve>>();
            List<MEPCurve> current=null;
            foreach(var curve in left.Concat(new[]{seed}).Concat(right))
            {
                if(!IsPlanCurve(view,curve)&&!Shallow(view,curve))continue;
                if(current==null || !Continues(view,current[0],curve) || !Continues(view,current.Last(),curve))
                {
                    current=new List<MEPCurve>();
                    sections.Add(current);
                }
                current.Add(curve);
            }
            if(sections.Count==0)throw new InvalidOperationException("Không có đoạn ngang nối với đoạn lượn trên mặt bằng này.");
            return sections;
        }

        static List<MEPCurve> Walk(View view,MEPCurve seed,Connector exit,HashSet<ElementId> used)
        {
            var curves=new List<MEPCurve>();
            var category=seed.Category.Id;
            var fittings=new HashSet<ElementId>();
            while(exit!=null)
            {
                var links=Marks.Connections(exit).Where(c=>c.ConnectorType==ConnectorType.End).Take(2).ToArray();
                if(links.Length!=1)break;
                var entry=links[0];
                var owner=entry.Owner;
                var curve=owner as MEPCurve;
                if(curve!=null)
                {
                    if(curve.Category==null || curve.Category.Id!=category || !CanSeed(view,curve) || !used.Add(curve.Id))
                        break;
                    if(curve is Duct && curve.ReferenceLevel!=null && seed.ReferenceLevel!=null && curve.ReferenceLevel.Id!=seed.ReferenceLevel.Id)break;
                    curves.Add(curve);
                }
                else if(!IsInlineFitting(owner) || !fittings.Add(owner.Id))break;
                var ends=PhysicalEnds(owner).Take(3).ToArray();
                if(ends.Length!=2)break;
                exit=ends.FirstOrDefault(c=>c.Id!=entry.Id);
            }
            return curves;
        }

        static bool IsInlineFitting(Element e)
        {
            if(!(e is FamilyInstance) || e.Category==null)return false;
            return new[]{BuiltInCategory.OST_DuctFitting,BuiltInCategory.OST_PipeFitting,BuiltInCategory.OST_CableTrayFitting,
                BuiltInCategory.OST_DuctAccessory,BuiltInCategory.OST_PipeAccessory}
                .Any(c=>e.Category.Id==new ElementId(c));
        }

        static IEnumerable<Connector> PhysicalEnds(Element e)
        { return Marks.EndConnectors(e).Where(c=>c.ConnectorType==ConnectorType.End); }

        internal static bool SameStraight(MEPCurve a,MEPCurve b)
        {
            var axis=Marks.Axis(a); var other=Marks.Axis(b);
            return Math.Abs(axis.Direction.DotProduct(other.Direction))>.999999999 &&
                (other.GetEndPoint(0)-axis.GetEndPoint(0)).CrossProduct(axis.Direction).GetLength()<=1/Chain.Mm;
        }

        internal static Chain FromEnds(View view,IList<MEPCurve> section)
        {
            var ends=section.ToDictionary(c=>c.Id,c=>new[]{EndMark(view,c,0),EndMark(view,c,1)});
            var marks=ends.Values.SelectMany(m=>m).ToList();
            var axis=Flat(view,Marks.Axis(section[0]).Direction);
            var seen=new HashSet<ElementId>();
            var verified=new Dictionary<Tuple<ElementId,FamilyInstanceReferenceType>,int>();
            foreach(var duct in section.OfType<Duct>())
            foreach(var linked in PhysicalEnds(duct).SelectMany(Marks.Connections))
            {
                var union=linked.Owner as FamilyInstance;
                var fitting=union==null?null:union.MEPModel as MechanicalFitting;
                if(fitting==null || fitting.PartType!=PartType.Union || !seen.Add(union.Id))continue;
                var ports=PhysicalEnds(union).ToArray();
                if(ports.Length!=2 || ports.Any(port=>Math.Abs(Flat(view,port.CoordinateSystem.BasisZ).DotProduct(axis))<.999999999))continue;
                var faces=ports.Select(port=>ConnectedFace(port,ends,axis)).Where(face=>face!=null).ToArray();
                if(faces.Length==0 || (faces.Length==2 && faces[0].Owner==faces[1].Owner))continue;
                var midpoint=(ports[0].Origin+ports[1].Origin)/2;
                // Dùng mặt xa của đốt thay cho nửa bích 1 mm để kiểm tham chiếu của mối TDC.
                var anchor=faces.SelectMany(face=>ends[face.Owner]).Distinct()
                    .OrderByDescending(face=>Math.Abs((face.Point-midpoint).DotProduct(axis))).First();
                var center=UseLinkedGuide(union)||faces.Any(f=>f.IsViewCenter)
                    ?new Mark(union,midpoint,axis):UnionCenter(view,union,axis,midpoint,anchor,verified);
                if(center==null)
                {
                    // Mối không có bề dày có thể dùng mặt đầu trùng đúng vị trí tâm.
                    if(Math.Abs((ports[0].Origin-ports[1].Origin).DotProduct(axis))*Chain.Mm<=.05)continue;
                    var familyName=union.Symbol.FamilyName;
                    if(familyName.IndexOf("TDC",StringComparison.OrdinalIgnoreCase)>=0)
                        center=new Mark(union,midpoint,axis);
                    else throw new InvalidOperationException("Family "+Marks.Describe(union)+" chưa có tham chiếu tâm dùng được để dim phủ bì.");
                }
                foreach(var face in faces)marks.Remove(face);
                marks.Add(center);
            }
            return new Chain(view,Mode.FaceLength,marks,true);
        }

        static bool UseLinkedGuide(FamilyInstance union)
        {
            // Family TDC chuẩn của dự án có mặt phẳng tâm bị tắt và nhiều Weak Reference từ chi tiết bu lông.
            // Các mặt này không dùng được để dim tâm, nên lấy ngay trung điểm hai đầu nối.
            return string.Equals(union.Symbol.FamilyName,"02.REC Union (TDC Flanged)",StringComparison.OrdinalIgnoreCase);
        }
        static Mark ConnectedFace(Connector port,IDictionary<ElementId,Mark[]> ends,XYZ axis)
        {
            var linked=Marks.Connections(port).Where(c=>ends.ContainsKey(c.Owner.Id)).ToArray();
            if(linked.Length!=1)return null;
            return ends[linked[0].Owner.Id].FirstOrDefault(m=>
                Math.Abs((m.Point-port.Origin).DotProduct(axis))<=.05/Chain.Mm);
        }

        static Mark UnionCenter(View view,FamilyInstance union,XYZ axis,XYZ midpoint,Mark anchor,
            IDictionary<Tuple<ElementId,FamilyInstanceReferenceType>,int> verified)
        {
            var transform=union.GetTransform();
            var plane=FamilyInstanceReferenceType.NotAReference;
            if(Math.Abs(transform.BasisX.DotProduct(axis))>.999999999)plane=FamilyInstanceReferenceType.CenterLeftRight;
            else if(Math.Abs(transform.BasisY.DotProduct(axis))>.999999999)plane=FamilyInstanceReferenceType.CenterFrontBack;
            else if(Math.Abs(transform.BasisZ.DotProduct(axis))>.999999999)plane=FamilyInstanceReferenceType.CenterElevation;
            var kinds=new[]{plane,FamilyInstanceReferenceType.StrongReference,FamilyInstanceReferenceType.WeakReference};
            var references=kinds.Where(kind=>kind!=FamilyInstanceReferenceType.NotAReference)
                .SelectMany(kind=>union.GetReferences(kind)??new List<Reference>()).ToArray();
            if(references.Length==0 || Math.Abs((anchor.Point-midpoint).DotProduct(axis))<=view.Document.Application.ShortCurveTolerance)
                return null;
            var key=Tuple.Create(union.GetTypeId(),plane);
            var label="Tâm mối nối "+Marks.Describe(union);
            int index;
            if(verified.TryGetValue(key,out index))
                return index>=0 && index<references.Length
                    ?new Mark(view.Document,references[index],midpoint,axis,label):null;
            var doc=view.Document;
            var type=doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.LinearDimensionType)) as DimensionType
                ?? new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                    .FirstOrDefault(t=>t.StyleType==DimensionStyleType.Linear);
            if(type==null)return null;
            for(int i=0;i<references.Length;i++)
            {
                var mark=new Mark(doc,references[i],midpoint,axis,label);
                var check=new Chain(view,Mode.FaceLength,new[]{anchor,mark},false);
                try
                {
                    NativeDimensions.Create(doc,view,check,midpoint+check.Across(view),type,true,verifyReference:true);
                    verified[key]=i;
                    return mark;
                }
                catch(InvalidOperationException) {}
                catch(Autodesk.Revit.Exceptions.ApplicationException) {}
            }
            return null;
        }
        internal static Chain ManualChain(View view,IList<MEPCurve> section,IEnumerable<Mark> marks)
        {
            var chain=new Chain(view,Mode.FaceLength,marks,false);
            if(Math.Abs(chain.Direction.DotProduct(Marks.Axis(section[0]).Direction))<.999999999)
                throw new InvalidOperationException("Các mặt đã chọn khác phương đoạn tuyến.");
            return chain;
        }

        static double[] SectionEdges(View view,Chain chain,MEPCurve curve)
        {
            var across=chain.Across(view);
            var limits=new List<double>();
            foreach(var port in PhysicalEnds(curve))
            {
                double radius;
                if(port.Shape==ConnectorProfileType.Round)radius=port.Radius;
                else if(port.Shape==ConnectorProfileType.Rectangular || port.Shape==ConnectorProfileType.Oval)
                {
                    var basis=port.CoordinateSystem;
                    var x=port.Width/2*Math.Abs(across.DotProduct(basis.BasisX));
                    var y=port.Height/2*Math.Abs(across.DotProduct(basis.BasisY));
                    radius=port.Shape==ConnectorProfileType.Rectangular?x+y:Math.Sqrt(x*x+y*y);
                }
                else continue;
                var center=port.Origin.DotProduct(across);
                limits.Add(center-radius);
                limits.Add(center+radius);
            }
            if(limits.Count>0)return new[]{limits.Min(),limits.Max()};
            var box=curve.get_BoundingBox(view);
            if(box==null)
            {
                var center=Marks.Axis(curve).GetEndPoint(0).DotProduct(across);
                return new[]{center,center};
            }
            var projected=(from x in new[]{box.Min.X,box.Max.X} from y in new[]{box.Min.Y,box.Max.Y}
                from z in new[]{box.Min.Z,box.Max.Z} select box.Transform.OfPoint(new XYZ(x,y,z)).DotProduct(across)).ToArray();
            return new[]{projected.Min(),projected.Max()};
        }

        static double[] Edges(View view,Chain chain,IList<MEPCurve> section)
        {
            var limits=section.Select(c=>SectionEdges(view,chain,c)).ToArray();
            return new[]{limits.Min(e=>e[0]),limits.Max(e=>e[1])};
        }

        static double DimSetting(DimensionType type,BuiltInParameter id,double fallback)
        {
            var p=type.get_Parameter(id);
            return p!=null && p.StorageType==StorageType.Double && p.HasValue?p.AsDouble():fallback;
        }

        internal static bool FitsOnCenter(View view,Chain detail,IList<MEPCurve> section,DimensionType type,XYZ center)
        {
            var across=detail.Across(view);
            var station=center.DotProduct(across);
            var half=section.Select(c=>SectionEdges(view,detail,c))
                .Min(e=>Math.Min(station-e[0],e[1]-station));
            var height=DimSetting(type,BuiltInParameter.TEXT_SIZE,2.5/Chain.Mm);
            var offset=DimSetting(type,BuiltInParameter.TEXT_DIST_TO_LINE,0.8/Chain.Mm);
            var tick=DimSetting(type,BuiltInParameter.ARROW_SIZE,1.5/Chain.Mm);
            var margin=0.4/Chain.Mm;
            if(half<Math.Max(height+offset,tick/2)*view.Scale+margin*view.Scale)return false;
            var widthScale=DimSetting(type,BuiltInParameter.TEXT_WIDTH_SCALE,1);
            var fontParam=type.get_Parameter(BuiltInParameter.TEXT_FONT);
            var fontName=fontParam==null?null:fontParam.AsString();
            const float pointsPerFoot=864;
            var units=view.Document.GetUnits();
            var format=new FormatValueOptions();
            var rules=type.GetUnitsFormatOptions();
            if(rules!=null && !rules.UseDefault)format.SetFormatOptions(rules);
            using(var bmp=new G.Bitmap(1,1))
            using(var graphics=G.Graphics.FromImage(bmp))
            using(var font=new G.Font(string.IsNullOrWhiteSpace(fontName)?"Arial":fontName,
                (float)(height*pointsPerFoot),G.GraphicsUnit.Point))
            {
                graphics.PageUnit=G.GraphicsUnit.Point;
                var widths=new Dictionary<string,double>();
                foreach(var span in detail.Distances())
                {
                    var label=UnitFormatUtils.Format(units,SpecTypeId.Length,span,false,format);
                    double width;
                    if(!widths.TryGetValue(label,out width))
                    {
                        width=graphics.MeasureString(label,font,new G.PointF(),G.StringFormat.GenericTypographic).Width
                            /pointsPerFoot*widthScale*view.Scale;
                        widths[label]=width;
                    }
                    if(span<width+(tick+2*margin)*view.Scale)return false;
                }
            }
            return true;
        }
        internal static Chain DetailRow(View view,Chain full,double omitGapMm)
        {
            if(omitGapMm<=0)return full;
            var marks=full.Marks;
            var end=marks.Last();
            var limit=omitGapMm/Chain.Mm+1e-9;
            if((end.Point-marks[0].Point).DotProduct(full.Direction)<=limit)return null;
            var kept=new List<Mark>{marks[0]};
            foreach(var mark in marks.Skip(1).Take(marks.Length-2))
            {
                if((mark.Point-kept.Last().Point).DotProduct(full.Direction)>limit &&
                    (end.Point-mark.Point).DotProduct(full.Direction)>limit)kept.Add(mark);
            }
            kept.Add(end);
            return kept.Count==marks.Length?full:new Chain(view,full.Mode,kept,false);
        }

        static Chain TotalRow(View view,Chain full,Chain detail,bool include)
        {
            if(!include || (detail!=null && detail.Marks.Length==2))return null;
            return new Chain(view,full.Mode,new[]{full.Marks[0],full.Marks.Last()},false);
        }
        static XYZ TotalPoint(View view,Chain chain,IList<MEPCurve> section,XYZ point)
        {
            var across=chain.Across(view);
            var edges=Edges(view,chain,section);
            var side=point.DotProduct(across)>=(edges[0]+edges[1])/2?1:-1;
            var pos=point.DotProduct(across);
            var edge=edges[side>0?1:0];
            var baseline=side>0?Math.Max(pos,edge):Math.Min(pos,edge);
            return point+across*(baseline-pos+side*Proposal.PaperDistance(view.Scale,5));
        }

        internal static List<ElementId> PlaceRows(View view,IList<MEPCurve> section,DimensionType type,
            bool includeTotal,double omitGapMm,Func<Chain,XYZ> pickIfBlocked=null,bool inside=false)
        {
            var chain=FromEnds(view,section);
            var detail=DetailRow(view,chain,omitGapMm);
            if(detail!=null && TotalRow(view,chain,detail,includeTotal)==null)
            {
                var existing=NativeDimensions.FindMatching(view.Document,view,detail);
                if(existing!=null){
                    if(inside && section.All(x=>x is Duct) && existing.Curve is Line line &&
                        Math.Abs((line.Origin-Marks.Axis(section[0]).Evaluate(.5,true)).DotProduct(detail.Across(view)))*Chain.Mm>0.1)
                        throw new InvalidOperationException("Đã có Dim cùng mốc ngoài tim ống (ID "+existing.Id+"). Giữ nguyên Dim cũ để tránh ghi đè.");
                    EnsureDuctRow(view,detail,existing.Id,type);return new List<ElementId>{existing.Id};
                }
            }
            var point=inside && section.All(x=>x is Duct) ? Marks.Axis(section[0]).Evaluate(.5,true) : FindPlacement(view,chain,section,type,new Placement(view),includeTotal,omitGapMm);
            if(point==null && pickIfBlocked!=null)point=pickIfBlocked(chain);
            if(point==null)throw new InvalidOperationException("Không tìm được chỗ trống đặt dim.");
            return WriteRows(view,chain,section,point,type,includeTotal,omitGapMm);
        }

        internal static List<ElementId> WriteRows(View view,Chain chain,IList<MEPCurve> section,XYZ point,DimensionType type,
            bool includeTotal,double omitGapMm)
        {
            var detail=DetailRow(view,chain,omitGapMm);
            var total=TotalRow(view,chain,detail,includeTotal);
            if(detail==null && total==null)throw new InvalidOperationException("Mọi khoảng đo đều nằm trong ngưỡng bỏ khe.");
            var doc=view.Document;
            using(var group=new TransactionGroup(doc,"Đặt dim theo tuyến"))
            {
                group.Start();
                try
                {
                    var ids=new List<ElementId>();
                    if(detail!=null)
                    {
                        var nearType=section.All(x=>x is Duct) && Math.Abs((point-Marks.Axis(section[0]).Evaluate(.5,true)).DotProduct(detail.Across(view)))*Chain.Mm<.1 ? type : NearWitnessType(doc,type);
                        // Tuyến phẳng cũng có thể đã có Dim trên một phần: chỉ điền khoảng còn thiếu, không đặt cả chuỗi đè lên.
                        var rows=section.All(x=>x is Duct) ? MissingRows(view,detail,point,ids).ToArray() : new[]{detail};
                        foreach(var row in rows){
                            ids.Add(NativeDimensions.Create(doc,view,row,point,nearType,false,reuseExisting:true));
                            EnsureDuctRow(view,row,ids.Last(),nearType);
                        }
                    }
                    if(total!=null)
                    {
                        var place=detail!=null?TotalPoint(view,chain,section,point):point;
                        ids.Add(NativeDimensions.Create(doc,view,total,place,type,false,reuseExisting:true));
                    }
                    if(group.Assimilate()!=TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit chưa ghi dim tuyến.");
                    return ids;
                }
                finally { if(group.GetStatus()==TransactionStatus.Started)group.RollBack(); }
            }
        }

        // Existing X-MEP fragments on this centre line already cover some spans.
        // Keep their ids and annotations, filling only uncovered intervals.
        static IEnumerable<Chain> MissingRows(View view,Chain row,XYZ point,List<ElementId> ids)
        {
            var schema=Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(NativeDimensions.StorageId);
            if(schema==null){yield return row;yield break;}
            var occupied=new bool[row.Marks.Length-1];
            var rowKeys=row.Marks.Select(m=>NativeDimensions.StableIdentity(m.NativeKey)).ToArray();
            double start=row.Marks[0].Point.DotProduct(row.Direction),end=row.Marks.Last().Point.DotProduct(row.Direction);
            var dims=new FilteredElementCollector(view.Document).OfClass(typeof(Dimension)).OwnedByView(view.Id)
                .WherePasses(new Autodesk.Revit.DB.ExtensibleStorage.ExtensibleStorageFilter(NativeDimensions.StorageId)).Cast<Dimension>().ToList();
            foreach(var dim in dims){
                if(!(dim.Curve is Line line)||Math.Abs(line.Direction.DotProduct(row.Direction))<.999999999 ||
                    Math.Abs((line.Origin-point).DotProduct(row.Across(view)))*Chain.Mm>.1 || dim.IsHidden(view))continue;
                var data=dim.GetEntity(schema);
                if(!data.IsValid())continue;
                var keys=(data.Get<string>("Marks")??"").Split('\n').Select(NativeDimensions.StableIdentity).ToArray();
                int first=data.Get<string>("Mode")==row.Mode.ToString()?PhuDoan.ViTri(rowKeys,keys):-1;
                if(first<0){
                    // Nối thêm đốt thì mốc cuối cũ (mặt đầu ống) thành tâm bích. Dim cũ vẫn nằm đó nhưng đo tới mốc đã mất, đặt thêm là chồng số.
                    var span=Span(dim,row.Direction);
                    if(span.HasValue && PhuDoan.Chong(start,end,span.Value.From,span.Value.To,1/Chain.Mm))
                        throw new InvalidOperationException("Đã có Dim X-MEP (ID "+dim.Id+") trên đoạn này với mốc khác, có thể do tuyến đã dài thêm hoặc đổi mốc. Xóa Dim đó rồi đặt lại để không chồng số.");
                    continue;
                }
                var part=new Chain(view,row.Mode,row.Marks.Skip(first).Take(keys.Length),false);
                EnsureDuctRow(view,part,dim.Id,(DimensionType)view.Document.GetElement(dim.GetTypeId()));
                for(int i=first;i<first+keys.Length-1;i++)occupied[i]=true;
                ids.Add(dim.Id);
            }
            foreach(var gap in PhuDoan.Trong(occupied))
                yield return new Chain(view,row.Mode,row.Marks.Skip(gap.Dau).Take(gap.SoKhoang+1),false);
        }

        // Khoảng mà Dim đang chiếm dọc theo đường kích thước. Null khi Revit chưa tính được giá trị.
        static (double From,double To)? Span(Dimension dim,XYZ direction)
        {
            var parts=(dim.NumberOfSegments==0?new[]{(At:dim.Origin,dim.Value)}:
                dim.Segments.Cast<DimensionSegment>().Select(x=>(At:x.Origin,x.Value)).ToArray())
                .Where(x=>x.At!=null && x.Value.HasValue).Select(x=>(Mid:x.At.DotProduct(direction),Half:x.Value.Value/2)).ToArray();
            return parts.Length==0?((double,double)?)null:(parts.Min(x=>x.Mid-x.Half),parts.Max(x=>x.Mid+x.Half));
        }
        static void EnsureDuctRow(View view,Chain chain,ElementId id,DimensionType style)
        {
            var doc=view.Document;
            var joints=new HashSet<ElementId>(chain.Marks.Where(m=>m.IsViewCenter && m.NativeKey.StartsWith("XMEP_TDC_CENTER:")).Select(m=>m.Owner));
            if(joints.Count==0 && !chain.Marks.Any(m=>m.ProjectedEnd>=0))return;
            var dim=(Dimension)doc.GetElement(id);
            var schema=Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(NativeDimensions.StorageId);
            if(schema==null || !dim.GetEntity(schema).IsValid())return;
            var binding=Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(new Guid("c088c19d-8055-4416-b5f6-4acf0623ccc2"));

            var endSchema=Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(CenterGuideUpdater.EndSchema);
            var hidden=dim.References.Cast<Reference>().Select(r=>doc.GetElement(r.ElementId)).OfType<DetailCurve>()
                .Where(g=>g.OwnerViewId==view.Id && g.IsHidden(view))
                .Where(g=>{if(binding!=null){var e=g.GetEntity(binding);if(e.IsValid()&&joints.Contains(e.Get<ElementId>("Joint")))return true;}
                    if(endSchema==null)return false;
                    var info=g.GetEntity(endSchema);
                    return info.IsValid()&&chain.Marks.Any(m=>m.ProjectedEnd>=0&&m.Owner==info.Get<ElementId>("Owner")&&m.ProjectedEnd==info.Get<int>("End"));})
                .Select(g=>g.Id).Distinct().ToList();
            using(var group=new TransactionGroup(doc,"Kiểm tra hiển thị Dim bích")){
                group.Start();
                try{
                    if(hidden.Count>0){
                        using(var tx=new Transaction(doc,"Khôi phục mốc bích X-MEP")){
                            tx.Start();
                            try{
                                view.UnhideElements(hidden);
                                if(dim.Name==style.Name+" · X-MEP sát mép" && !dim.Pinned)dim.ChangeTypeId(style.Id);
                                if(tx.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Không thể khôi phục mốc bích.");
                            }finally{if(tx.GetStatus()==TransactionStatus.Started)tx.RollBack();}
                        }
                    }
                    dim=(Dimension)doc.GetElement(id);
                    var displayed=new FilteredElementCollector(doc,view.Id).OfClass(typeof(Dimension)).ToElementIds().Contains(id);
                    var box=dim?.get_BoundingBox(view);
                    if(dim==null||!dim.AreReferencesAvailable || box==null || !displayed || dim.IsHidden(view))
                        throw new InvalidOperationException("Dim chưa hiển thị. Ref="+dim?.AreReferencesAvailable+" box="+(box!=null)+" inView="+displayed+" hidden="+dim?.IsHidden(view)+" . Kiểm tra hiển thị đường chi tiết và kích thước trong mặt bằng.");
                    var actual=dim.NumberOfSegments==0?new[]{dim.Value}:dim.Segments.Cast<DimensionSegment>().Select(s=>s.Value).ToArray();
                    var expected=chain.Distances();
                    bool Match(double?[] a)=>a.Length==expected.Length&&a.Select((v,i)=>v.HasValue&&Math.Abs(v.Value-expected[i])*Chain.Mm<=.05).All(x=>x);
                    if(!Match(actual)&&!Match(actual.Reverse().ToArray()))throw new InvalidOperationException("Dim cũ lệch tâm bích. Kiểm tra lại mốc.");
                    if(group.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit chưa xác nhận Dim bích.");
                }finally{if(group.GetStatus()==TransactionStatus.Started)group.RollBack();}
            }
        }
        static DimensionType NearWitnessType(Document doc,DimensionType source)
        {
            var control=source.get_Parameter(BuiltInParameter.DIM_WITNS_LINE_CNTRL);
            var gap=source.get_Parameter(BuiltInParameter.WITNS_LINE_GAP_TO_ELT);
            if(control==null || gap==null)return source;
            const int gapToElement=0;
            double offset=0.7/Chain.Mm;
            if(control.AsInteger()==gapToElement && gap.AsDouble()<=offset+1e-9)return source;
            string name=source.Name+" · X-MEP sát mép";
            var existing=new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                .FirstOrDefault(t=>t.Name==name && t.StyleType==source.StyleType);
            if(existing!=null)return existing;
            using(var tx=new Transaction(doc,"Kiểu dim X-MEP sát mép"))
            {
                tx.Start();
                var near=(DimensionType)source.Duplicate(name);
                var nearControl=near.get_Parameter(BuiltInParameter.DIM_WITNS_LINE_CNTRL);
                var nearGap=near.get_Parameter(BuiltInParameter.WITNS_LINE_GAP_TO_ELT);
                if(nearControl.AsInteger()!=gapToElement && (nearControl.IsReadOnly || !nearControl.Set(gapToElement)))
                {
                    tx.RollBack();
                    return source;
                }
                doc.Regenerate();
                if(Math.Abs(nearGap.AsDouble()-offset)>1e-9 && (nearGap.IsReadOnly || !nearGap.Set(offset)))
                {
                    tx.RollBack();
                    return source;
                }
                return tx.Commit()==TransactionStatus.Committed?near:source;
            }
        }

        internal static XYZ FindPlacement(View view,Chain chain,IList<MEPCurve> section,DimensionType type,
            Placement placement,bool includeTotal,double omitGapMm)
        {
            var detail=DetailRow(view,chain,omitGapMm);
            var total=TotalRow(view,chain,detail,includeTotal);
            if(detail==null && total==null)throw new InvalidOperationException("Mọi khoảng đo đều nằm trong ngưỡng bỏ khe.");
            var across=chain.Across(view);
            var edges=Edges(view,chain,section);
            var origin=chain.Marks[0].Point;
            var center=Marks.Axis(section[0]).Evaluate(.5,true);
            if(detail!=null && FitsOnCenter(view,detail,section,type,center) &&
                placement.Check(detail,center,type,true)=="" &&
                (total==null || placement.Check(total,TotalPoint(view,chain,section,center),type,true)==""))return center;
            foreach(var gap in new[]{0.35,0.6,0.8,1.25,2.0,3.5,5.0,7.0,9.0,12.0,16.0,20.0})
                foreach(int side in new[]{1,-1})
                {
                    var station=edges[side>0?1:0]+side*Proposal.PaperDistance(view.Scale,gap);
                    var point=origin+across*(station-origin.DotProduct(across));
                    if(detail!=null && placement.Check(detail,point,type,true)!="")continue;
                    var outer=detail!=null?TotalPoint(view,chain,section,point):point;
                    if(total==null || placement.Check(total,outer,type,true)=="")return point;
                }
            return null;
        }
        internal static double OffsetOnPaper(View view,Chain chain,IList<MEPCurve> section,XYZ point)
        {
            var edges=Edges(view,chain,section);
            var pos=point.DotProduct(chain.Across(view));
            return Math.Max(0,Math.Max(edges[0]-pos,pos-edges[1]))*Chain.Mm/view.Scale;
        }
    }
}
