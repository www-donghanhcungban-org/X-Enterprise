using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using F=System.Windows.Forms;

namespace XMEP.DimMEP
{
    [Transaction(TransactionMode.Manual)]
    public sealed class RiserCommand : IExternalCommand
    {
        const string Title="Dim ống đứng";

        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            try
            {
                var ui=Commands.Project(data);
                var view=ui.ActiveView as ViewSection;
                if(view==null || view.IsTemplate || (view.ViewType!=ViewType.Section && view.ViewType!=ViewType.Detail && view.ViewType!=ViewType.Elevation) ||
                    Math.Abs(view.ViewDirection.DotProduct(XYZ.BasisZ))>.000001)
                    throw new InvalidOperationException("Mở mặt cắt đứng hoặc mặt đứng có Level và mặt bích cần đo.");
                var doc=view.Document;
                var owner=data.Application.MainWindowHandle;
                var cfg=Choose(view,owner);
                if(cfg==null) return Result.Cancelled;
                var flanges=ui.Selection.PickElementsByRectangle(new Filter(e=>RiserMarks.IsVerticalFlange(e as FamilyInstance)),
                    "Quét mặt bích của một hoặc nhiều trục ống đứng giữa hai Level.").Cast<FamilyInstance>().ToArray();
                if(flanges.Length==0) throw new InvalidOperationException("Vùng quét chưa có mặt bích ống gió đứng có hai cổng đồng trục.");
                var groups=GroupAxes(flanges,view);
                var pending=new List<AxisChain>();
                var duplicates=new List<string>();
                for(var i=0;i<groups.Length;i++)
                {
                    var group=groups[i];
                    var label="Trục "+(i+1)+"/"+groups.Length;
                    var picked=new List<Mark>();
                    foreach(var flange in group.Flanges.OrderBy(f=>RiserMarks.VerticalPorts(f).Min(c=>c.Origin.Z)))
                    {
                        var faces=RiserMarks.Faces(flange,cfg.Low.ProjectElevation,cfg.High.ProjectElevation);
                        if(faces.Length==0)
                            throw new InvalidOperationException(label+": không thấy mặt phẳng ngang tham chiếu được giữa hai Level tại "+Marks.Describe(flange)+".");
                        var face=ChooseFace(flange,faces,cfg.Low,owner,label);
                        if(face==null)return Result.Cancelled;
                        picked.Add(face);
                    }
                    var chain=RiserMarks.MakeChain(view,cfg.Low,cfg.High,picked,group.Axis);
                    var duplicate=NativeDimensions.Duplicate(doc,view,chain);
                    if(duplicate==null)pending.Add(new AxisChain{Label=label,Chain=chain});
                    else duplicates.Add(label+" · "+duplicate);
                }
                if(pending.Count==0)
                {
                    TaskDialog.Show(Title,string.Join(Environment.NewLine,duplicates));
                    return Result.Cancelled;
                }

                var placement=new Placement(view);
                foreach(var item in pending)
                {
                    F.DialogResult action;
                    do
                    {
                        item.Point=Commands.PickDimensionPoint(ui,view,item.Label+" · Chọn vị trí đặt chuỗi dim");
                        NativeDimensions.Create(doc,view,item.Chain,item.Point,cfg.Style,true);
                        action=Sketch.Quick(view,item.Chain,item.Point,placement.Check(item.Chain,item.Point,cfg.Style),
                            owner,"Xem trước Dim ống đứng · "+item.Label);
                    } while(action==F.DialogResult.Retry);
                    if(action!=F.DialogResult.OK)return Result.Cancelled;
                }
                var ids=new List<ElementId>();
                using(var batch=new TransactionGroup(doc,"Đặt dim ống đứng"))
                {
                    batch.Start();
                    try
                    {
                        foreach(var item in pending)
                            ids.Add(NativeDimensions.Create(doc,view,item.Chain,item.Point,cfg.Style,false));
                        if(batch.Assimilate()!=TransactionStatus.Committed)
                            throw new InvalidOperationException("Revit chưa lưu các chuỗi dim.");
                    }
                    finally
                    {
                        if(batch.GetStatus()==TransactionStatus.Started)batch.RollBack();
                    }
                }
                ui.Selection.SetElementIds(ids);
                if(duplicates.Count>0)
                    TaskDialog.Show(Title,"Đã đặt "+ids.Count+" chuỗi dim."+Environment.NewLine+string.Join(Environment.NewLine,duplicates));
                return Result.Succeeded;
            }
            catch(Autodesk.Revit.Exceptions.OperationCanceledException){return Result.Cancelled;}
            catch(Exception ex){TaskDialog.Show(Title,ex.Message);return Result.Cancelled;}
        }


        sealed class AxisFlanges
        {
            internal XYZ Axis;
            internal readonly List<FamilyInstance> Flanges=new List<FamilyInstance>();
        }

        sealed class AxisChain
        {
            internal string Label;
            internal Chain Chain;
            internal XYZ Point;
        }

        static AxisFlanges[] GroupAxes(IEnumerable<FamilyInstance> flanges,View view)
        {
            var groups=new List<AxisFlanges>();
            foreach(var flange in flanges.OrderBy(f=>Marks.SortId(f.Id)))
            {
                var ports=RiserMarks.VerticalPorts(flange);
                var axis=(ports[0].Origin+ports[1].Origin)*.5;
                var matching=groups.Where(g=>RiserMarks.SameAxis(g.Axis,axis)).ToArray();
                if(matching.Length>1)
                    throw new InvalidOperationException("Mặt bích "+flange.Id+" nằm sát hai tim ống. Quét riêng hai trục này.");
                if(matching.Length==1)matching[0].Flanges.Add(flange);
                else groups.Add(new AxisFlanges{Axis=axis,Flanges={flange}});
            }
            return groups.OrderBy(g=>g.Axis.DotProduct(view.RightDirection))
                .ThenBy(g=>g.Axis.DotProduct(view.ViewDirection)).ToArray();
        }

        sealed class Setup
        {
            internal Level Low,High;
            internal DimensionType Style;
        }
        static Setup Choose(View view,IntPtr owner)
        {
            var doc=view.Document;
            var levels=new FilteredElementCollector(doc,view.Id).OfClass(typeof(Level)).Cast<Level>()
                .OrderBy(l=>l.ProjectElevation).ToArray();
            var styles=new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>()
                .Where(t=>t.StyleType==DimensionStyleType.Linear).OrderBy(t=>t.Name).ToArray();
            if(levels.Length<2 || styles.Length==0)
                throw new InvalidOperationException("Mặt cắt cần có ít nhất hai Level hiện ra và một kiểu dim tuyến tính.");
            using(var f=AutoUI.Form("Dim ống đứng · Chọn mốc",430,255))
            {
                var labels=levels.Select(l=>l.Name+" · "+(l.ProjectElevation*Chain.Mm).ToString("0.##")+" mm").ToArray();
                var low=Commands.Combo(f,"Level dưới",12,labels);
                var high=Commands.Combo(f,"Level trên",62,labels);
                high.SelectedIndex=1;
                var style=Commands.Combo(f,"Kiểu dim Revit",112,styles.Select(t=>t.Name+" ["+t.Id+"]"));
                var next=AutoUI.Accept(f,"Quét mặt bích",186,175);
                Action update=()=>next.Enabled=low.SelectedIndex<high.SelectedIndex;
                low.SelectedIndexChanged+=(s,e)=>update();high.SelectedIndexChanged+=(s,e)=>update();
                if(AutoUI.Show(f,owner)!=F.DialogResult.OK)return null;
                return new Setup{Low=levels[low.SelectedIndex],High=levels[high.SelectedIndex],Style=styles[style.SelectedIndex]};
            }
        }

        static Mark ChooseFace(FamilyInstance flange,Mark[] faces,Level low,IntPtr owner,string label)
        {
            if(faces.Length==1)return faces[0];
            using(var form=AutoUI.Form("Chọn mặt bích · ["+flange.Id+"] · "+label,480,160))
            {
                var field=Commands.Combo(form,"Mặt phẳng thực tế so với "+low.Name,12,
                    faces.Select(x=>((x.Point.Z-low.ProjectElevation)*Chain.Mm).ToString("+0.###;-0.###;0")+" mm"));
                field.SelectedIndex=-1;
                var next=AutoUI.Accept(form,"Dùng mặt này",100,220);
                next.Enabled=false;
                field.SelectedIndexChanged+=(s,e)=>next.Enabled=field.SelectedIndex>=0;
                return AutoUI.Show(form,owner)==F.DialogResult.OK?faces[field.SelectedIndex]:null;
            }
        }
    }

    internal static class RiserMarks
    {
        internal static Connector[] VerticalPorts(FamilyInstance f)
        {
            return Marks.EndConnectors(f).Where(c=>c.ConnectorType==ConnectorType.End &&
                c.Domain==Domain.DomainHvac).ToArray();
        }

        internal static bool SameAxis(XYZ a,XYZ b)
        { return new XYZ(a.X-b.X,a.Y-b.Y,0).GetLength()<=1/Chain.Mm; }

        internal static bool IsVerticalFlange(FamilyInstance f)
        {
            if(f==null || f.Category==null || f.Category.Id!=new ElementId(BuiltInCategory.OST_DuctFitting))return false;
            var part=f.MEPModel as MechanicalFitting;
            var name=f.Symbol.FamilyName+" "+f.Symbol.Name;
            if(part==null || (part.PartType!=PartType.Union &&
                name.IndexOf("flang",StringComparison.OrdinalIgnoreCase)<0 && name.IndexOf("bích",StringComparison.OrdinalIgnoreCase)<0))
                return false;
            var ports=VerticalPorts(f);
            return ports.Length==2 && ports.All(p=>Math.Abs(p.CoordinateSystem.BasisZ.Z)>.999999) &&
                SameAxis(ports[0].Origin,ports[1].Origin);
        }

        internal static Mark[] Faces(FamilyInstance f,double low,double high)
        {
            var geometry=f.get_Geometry(new Options{ComputeReferences=true,DetailLevel=ViewDetailLevel.Fine});
            if(geometry==null)return new Mark[0];
            var result=new List<KeyValuePair<double,Mark>>();
            Collect(f,geometry,Transform.Identity,low,high,result);
            var byHeight=new List<Mark>();
            foreach(var face in result.OrderBy(p=>p.Value.Point.Z).ThenByDescending(p=>p.Key))
                if(byHeight.Count==0 || face.Value.Point.Z-byHeight.Last().Point.Z>.05/Chain.Mm)
                    byHeight.Add(face.Value);
            return byHeight.ToArray();
        }

        static void Collect(FamilyInstance f,GeometryElement geometry,Transform t,double low,double high,List<KeyValuePair<double,Mark>> result)
        {
            foreach(var obj in geometry)
            {
                var instance=obj as GeometryInstance;
                if(instance!=null){Collect(f,instance.GetSymbolGeometry(),t.Multiply(instance.Transform),low,high,result);continue;}
                var solid=obj as Solid;
                if(solid==null || solid.Faces.Size==0)continue;
                foreach(var face in solid.Faces.OfType<PlanarFace>())
                {
                    var point=t.OfPoint(face.Origin);
                    var normal=t.OfVector(face.FaceNormal);
                    if(face.Reference==null || face.Reference.ElementId!=f.Id || Math.Abs(normal.Z)<.999999 ||
                        point.Z<=low+Chain.Coincident || point.Z>=high-Chain.Coincident)continue;
                    result.Add(new KeyValuePair<double,Mark>(face.Area,new Mark(f.Document,face.Reference,point,normal,
                        "Mặt bích "+f.Symbol.FamilyName+" ["+f.Id+"] · "+(point.Z*Chain.Mm).ToString("0.###")+" mm")));
                }
            }
        }

        internal static Chain MakeChain(View view,Level low,Level high,IEnumerable<Mark> faces,XYZ axis)
        {
            if(low.ProjectElevation>=high.ProjectElevation)throw new InvalidOperationException("Level trên phải cao hơn Level dưới.");
            var marks=faces.ToArray();
            if(marks.Length==0 || marks.Any(m=>m.Point.Z<=low.ProjectElevation+Chain.Coincident || m.Point.Z>=high.ProjectElevation-Chain.Coincident))
                throw new InvalidOperationException("Các mặt bích phải nằm giữa hai Level.");
            var a=LevelMark(low,axis);
            var b=LevelMark(high,axis);
            return new Chain(view,Mode.RiserFlanges,new[]{a}.Concat(marks).Concat(new[]{b}),false);
        }

        static Mark LevelMark(Level level,XYZ axis)
        {
            return new Mark(level.Document,level.GetPlaneReference(),new XYZ(axis.X,axis.Y,level.ProjectElevation),XYZ.BasisZ,
                level.Name+" ["+level.Id+"]",":0:SURFACE",true);
        }
    }
}
