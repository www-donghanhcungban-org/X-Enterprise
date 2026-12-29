using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
namespace XMEP.BoLenh {
 internal static partial class Model {
    internal static void TapChecked904(Document doc, MEPCurve host, Connector port, Func<string,bool> confirm) {
        var leg=port.Owner as Duct;
        if(!(host is Duct main)||leg==null||port.Shape!=ConnectorProfileType.Rectangular){
            Tap(doc,host,port);return;
        }
        if(port.IsConnected)throw new InvalidOperationException("Đầu nhánh đã nối. Giữ nguyên kết nối.");
        var line=Straight(main);
        var axis=port.CoordinateSystem.BasisZ;
        var ends=Physical(main).Where(k=>k.ConnectorType==ConnectorType.End).ToArray();
        if(ends.Length!=2||ends[0].Shape!=ConnectorProfileType.Rectangular||
           Math.Abs(line.Direction.Z)<1-1e-10||Math.Abs(axis.Z)>1e-6){
            Tap(doc,host,port);return;
        }
        var h=ends[0];var frame=h.CoordinateSystem;
        var side=XYZ.BasisZ.CrossProduct(axis).Normalize();
        double dx=Math.Abs(side.DotProduct(frame.BasisX)),dy=Math.Abs(side.DotProduct(frame.BasisY));
        if(Math.Min(dx,dy)>1e-6){Tap(doc,host,port);return;}
        var b=port.CoordinateSystem;
        double span=(dx*h.Width+dy*h.Height)/2;
        double hw=(Math.Abs(side.DotProduct(b.BasisX))*port.Width+Math.Abs(side.DotProduct(b.BasisY))*port.Height)/2;
        double hh=(Math.Abs(b.BasisX.Z)*port.Width+Math.Abs(b.BasisY.Z)*port.Height)/2;
        var start=port.Origin;
        double offset=(h.Origin-start).DotProduct(side);
        double tol=PositionTolerance;
        if(hw>span+tol)throw new InvalidOperationException("Nhánh rộng hơn mặt đấu ống đứng. Kiểm tra chiều xoay hoặc dùng côn thu.");
        double shift=Math.Abs(offset)+hw>span+tol?offset:0;
        if(shift!=0){
            if(Physical(leg).Any(k=>k.IsConnected))throw new InvalidOperationException($"Nhánh lệch tim {Math.Abs(offset)*304.8:0.#} mm, vượt mép ống đứng. Đầu kia đã nối, giữ nguyên tuyến.");
            RequireFree(leg);
        }
        var lo=ends.OrderBy(k=>k.Origin.Z).First();var hi=ends.OrderByDescending(k=>k.Origin.Z).First();
        double low=lo.Origin.Z, high=hi.Origin.Z;
        double down=Math.Max(0,low-start.Z+hh), up=Math.Max(0,start.Z+hh-high);
        if(down<=tol)down=0;if(up<=tol)up=0;
        if(down+up>0){
            RequireMovable(main);
            if((down>0&&lo.IsConnected)||(up>0&&hi.IsConnected)||down*up>0)
                throw new InvalidOperationException("Nhánh vượt giới hạn ống đứng. Không dời đầu đã nối.");
        }
        if(shift!=0||down+up>0){
            var msg=(shift==0?"":$"Dời ngang nhánh rời {Math.Abs(shift)*304.8:0.#} mm. ")+(down+up==0?"":$"Kéo {(down>0?"xuống":"lên")} ống đứng {(down+up)*304.8:0.#} mm. ");
            if(!confirm(msg+"Giữ cao độ nhánh"))throw new System.OperationCanceledException("Đã hủy");
        }
        var far=Physical(leg).Single(k=>k.ConnectorType==ConnectorType.End&&k.Id!=port.Id).Origin;
        var before=PhysicalState.Capture(new Element[]{main,leg});
        var move=side*shift;
        if(down+up>0){
            var a=new XYZ(h.Origin.X,h.Origin.Y,low-down);var z=new XYZ(a.X,a.Y,high+up);
            ((LocationCurve)main.Location).Curve=line.Direction.Z>0?Line.CreateBound(a,z):Line.CreateBound(z,a);
        }
        if(shift!=0)ElementTransformUtils.MoveElement(doc,leg.Id,move);
        doc.Regenerate();
        var use=Nearest(Ends(leg),start+move,false);
        if(use.IsConnected||use.Origin.DistanceTo(start+move)>tol)throw new InvalidOperationException("Vị trí nhánh thay đổi ngoài dự kiến.");
        Tap(doc,main,use);
        before.Verify(doc,true);
        var fixedEnd=Nearest(Ends(leg),far+move,false);
        var joined=Ends(leg).Single(k=>k.Id!=fixedEnd.Id);
        var check=Ends(main).Select(k=>k.Origin.Z).ToArray();
        if(fixedEnd.Origin.DistanceTo(far+move)>tol||Math.Abs(joined.Origin.Z-start.Z)>tol||
           Math.Abs(check.Min()-low+down)>tol||Math.Abs(check.Max()-high-up)>tol||
           Math.Abs((joined.Origin-start-move).DotProduct(side))>tol||!joined.IsConnected)
            throw new InvalidOperationException("Sai vị trí sau khi nối. Hoàn tác.");
    }
 }
}
