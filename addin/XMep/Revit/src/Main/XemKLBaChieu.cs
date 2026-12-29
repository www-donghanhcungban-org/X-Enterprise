using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace XMEP.Revit.Khung
{
    internal static class XemKLBaChieu
    {
        const string Ten="XMEP - Xem KL 3D";
        static readonly Guid Ma=new Guid("72a402e8-7215-4785-be9c-ad5ba9d64a0e");
        sealed class PhienXem
        {
            public Document Doc;
            public ElementId Truoc;
            public long Luot;
        }
        static readonly List<PhienXem> CacPhien = new List<PhienXem>();
        static readonly XuLyNut3D XuLy=new XuLyNut3D();
        static ExternalEvent _suKien;

        public static void TaoSuKien()
        {
            if (_suKien == null) _suKien = ExternalEvent.Create(XuLy);
        }

        public static bool Yeu(Action<UIApplication> viec)
        {
            if(_suKien==null)return false;
            XuLy.Viec=viec;
            var r=_suKien.Raise();
            if(r==ExternalEventRequest.Accepted||r==ExternalEventRequest.Pending)return true;
            XuLy.Viec=null;
            return false;
        }

        sealed class XuLyNut3D : IExternalEventHandler
        {
            public Action<UIApplication> Viec;
            public void Execute(UIApplication app)
            {
                var v=Viec;Viec=null;v?.Invoke(app);
            }
            public string GetName() => "X-MEP – Xem KL 3D";
        }

        static Schema Dau()
        {
            var old=Schema.Lookup(Ma);
            if(old!=null)return old;
            var b=new SchemaBuilder(Ma);
            b.SetSchemaName("XMEPXemKLBaChieu");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.AddSimpleField("Loai",typeof(string));
            return b.Finish();
        }

        static bool LaViewXMEP(View v)
        {
            var schema=Schema.Lookup(Ma);
            if(schema==null||!(v is View3D))return false;
            var e=v.GetEntity(schema);
            return e.IsValid() && e.Get<string>("Loai")=="XemKL";
        }

        public static bool DangXem(UIDocument ui) => ui!=null&&LaViewXMEP(ui.ActiveView);

        public static string VeViewTruoc(UIDocument ui,Document doc)
        {
            if (!Compat.CungTaiLieu(ui?.Document, doc))throw new InvalidOperationException("Chuyển sang đúng mô hình của bảng KL.");
            if(!DangXem(ui))return "Đang ở view "+ui.ActiveView.Name+".";
            var phien = TimPhien(doc);
            if (phien?.Truoc == null || !(doc.GetElement(phien.Truoc) is View view) || view.IsTemplate)
                throw new InvalidOperationException("Không tìm thấy view trước. Chọn lại mặt bằng trong Revit.");
            phien.Luot++;
            ui.ActiveView=view;
            return "Đã về "+view.Name+".";
        }

        static PhienXem TimPhien(Document doc)
        {
            CacPhien.RemoveAll(p => p.Doc?.IsValidObject != true);
            return CacPhien.FirstOrDefault(p => Compat.CungTaiLieu(p.Doc, doc));
        }

        public static void VeNeuDangXem(UIDocument ui)
        {
            if(DangXem(ui))VeViewTruoc(ui,ui.Document);
        }

        public static string Hien(UIDocument ui,Document doc,List<long> ids0,int[] che,XYZ dau=null,XYZ cuoi=null)
        {
            if (!Compat.CungTaiLieu(ui?.Document, doc))throw new InvalidOperationException("Chuyển sang đúng mô hình của bảng KL.");
            var es=ids0.Distinct().Select(id=>doc.GetElement(Compat.Id(id))).Where(e=>e!=null).ToArray();
            if(es.Length==0)throw new InvalidOperationException("Chọn một dòng KL có phần tử trong mô hình.");
            var diem=new List<XYZ>();
            if(dau!=null&&cuoi!=null){diem.Add(dau);diem.Add(cuoi);}
            else
            {
                foreach(var e in es)
                {
                    var box=e.get_BoundingBox(null);
                    if(box==null)continue;
                    for(int i=0;i<8;i++)diem.Add(box.Transform.OfPoint(new XYZ(
                        (i&1)==0?box.Min.X:box.Max.X,(i&2)==0?box.Min.Y:box.Max.Y,(i&4)==0?box.Min.Z:box.Max.Z)));
                }
            }
            if(diem.Count==0)throw new InvalidOperationException("Phần tử chưa có hình học để mở 3D.");
            var min=new XYZ(diem.Min(p=>p.X),diem.Min(p=>p.Y),diem.Min(p=>p.Z));
            var max=new XYZ(diem.Max(p=>p.X),diem.Max(p=>p.Y),diem.Max(p=>p.Z));
            const double le=2.0;
            var pad=new XYZ(le,le,le);
            var cut=new BoundingBoxXYZ{Min=min-pad,Max=max+pad};
            var center=(min+max)/2;
            var allViews=new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>().Where(x=>!x.IsTemplate).ToArray();
            var v=allViews.FirstOrDefault(LaViewXMEP);
            var phien = TimPhien(doc);
            if (phien == null)
            {
                phien = new PhienXem { Doc = doc };
                CacPhien.Add(phien);
            }
            if(!DangXem(ui))phien.Truoc=ui.ActiveView.Id;
            using(var tx=new Transaction(doc,"X-MEP · Xem KL 3D"))
            {
                tx.Start();
                if(v==null)
                {
                    var type=new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                        .FirstOrDefault(t=>t.ViewFamily==ViewFamily.ThreeDimensional);
                    if(type==null)throw new InvalidOperationException("Mô hình không có kiểu view 3D.");
                    v=View3D.CreateIsometric(doc,type.Id);
                    var names=new HashSet<string>(allViews.Select(x=>x.Name),StringComparer.OrdinalIgnoreCase);
                    string ten=Ten;
                    for(int i=2;names.Contains(ten);i++)ten=Ten+" "+i;
                    v.Name=ten;
                    v.Discipline=ViewDiscipline.Coordination;
                    v.DetailLevel=ViewDetailLevel.Fine;
                    v.DisplayStyle=DisplayStyle.ShadingWithEdges;
                    var ent=new Entity(Dau());
                    ent.Set("Loai","XemKL");v.SetEntity(ent);
                    var fwd=new XYZ(-1,1,-.72).Normalize();
                    var up=(XYZ.BasisZ-fwd*XYZ.BasisZ.DotProduct(fwd)).Normalize();
                    v.SetOrientation(new ViewOrientation3D(center-fwd*(max.DistanceTo(min)+15),up,fwd));
                }
                v.IsSectionBoxActive=true;
                v.SetSectionBox(cut);
                if(tx.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit chưa tạo được khung cắt 3D.");
            }
            if(ui.ActiveView.Id!=v.Id)ui.ActiveView=v;
            ui.Selection.SetElementIds(es.Select(x=>x.Id).ToList());
            var luot=++phien.Luot;
            var viewId = v.Id;
            var app=new UIApplication(doc.Application);
            EventHandler<IdlingEventArgs> xen=null;
            xen=(s,e)=>
            {
                app.Idling-=xen;
                var uiHien = (s as UIApplication)?.ActiveUIDocument;
                if (phien.Luot != luot || !Compat.CungTaiLieu(uiHien?.Document, doc) ||
                    uiHien.ActiveView?.Id != viewId || !v.IsValidObject) return;
                try
                {
                    var u = uiHien.GetOpenUIViews().FirstOrDefault(x => x.ViewId == viewId);
                    if (u == null) return;
                    var mn=cut.Min;var mx=cut.Max;
                    if(!ChonPhanTu.DoiChoKhongChe(u,v,ref mn,ref mx,che))
                    {
                        var d=(mx-mn)/2;
                        var x=v.RightDirection;var y=v.UpDirection;
                        double Chieu(XYZ h)=>Math.Abs(h.X)*d.X+Math.Abs(h.Y)*d.Y+Math.Abs(h.Z)*d.Z;
                        var leZoom=x*Chieu(x)*1.10+y*Chieu(y)*1.10;
                        mn=center-leZoom;mx=center+leZoom;
                    }
                    u.ZoomAndCenterRectangle(mn,mx);
                }
                catch(Exception ex){NhatKy.Loi("Xem KL 3D: zoom khung cắt",ex);}
            };
            app.Idling+=xen;
            return "3D · Đã mở khung cắt và chọn "+es.Length+" phần tử.";
        }
    }
}
