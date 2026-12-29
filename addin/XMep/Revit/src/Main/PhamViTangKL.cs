using System;
using System.Linq;
using Autodesk.Revit.DB;

namespace XMEP.Revit.Lenh
{
    /// <summary>Giới hạn theo cao độ thật khi bóc trên mặt bằng, dùng chung cho quét, đọc lại và cả view.</summary>
    internal sealed class PhamViTangKL
    {
        const double SaiSoFt = 0.001 / 304.8;
        readonly ViewPlan _view;
        readonly double _duoi;
        readonly double _tren;

        PhamViTangKL(ViewPlan view, double duoi, double tren)
        {
            _view = view;
            _duoi = duoi;
            _tren = tren;
        }

        internal static PhamViTangKL Tao(View view)
        {
            if (!(view is ViewPlan matBang) || matBang.GenLevel == null) return null;

            var doc = view.Document;
            double san = matBang.GenLevel.ProjectElevation;
            using (var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)))
            {
                var benTren = levels.Cast<Level>()
                    .Where(level => level.ProjectElevation > san + SaiSoFt)
                    .OrderBy(level => level.ProjectElevation).ToList();
                var tangTiep = benTren.FirstOrDefault(level =>
                    level.get_Parameter(BuiltInParameter.LEVEL_IS_BUILDING_STORY)?.AsInteger() == 1) ?? benTren.FirstOrDefault();
                if (tangTiep != null)
                    return new PhamViTangKL(matBang, san, tangTiep.ProjectElevation);
            }

            // Tầng cao nhất có thể dùng mặt phẳng Top của View Range để giới hạn phía trên.
            using (var range = matBang.GetViewRange())
            {
                var id = range.GetLevelId(PlanViewPlane.TopClipPlane);
                if (id != ElementId.InvalidElementId && doc.GetElement(id) is Level level)
                {
                    double tren = level.ProjectElevation + range.GetOffset(PlanViewPlane.TopClipPlane);
                    if (tren > san + SaiSoFt) return new PhamViTangKL(matBang, san, tren);
                }
            }
            return new PhamViTangKL(matBang, san, double.PositiveInfinity);
        }

        internal static string Nhan(View view)
            => view is ViewPlan plan && plan.GenLevel is Level level ? level.Name : view?.Name;

        internal bool Chua(Element element, BoundingBoxXYZ hop = null)
        {
            // Với ống/ống gió/thang máng thẳng, dùng trục thật thay cho hộp bao.
            // Ống đứng đi qua tầng vẫn thuộc phạm vi dù Reference Level ở tầng khác.
            if (element is MEPCurve && (element.Location as LocationCurve)?.Curve is Line line && line.IsBound)
            {
                double a = line.GetEndPoint(0).Z, b = line.GetEndPoint(1).Z;
                return ChuaKhoang(Math.Min(a, b), Math.Max(a, b));
            }

            hop = hop ?? element.get_BoundingBox(null) ?? element.get_BoundingBox(_view);
            if (hop != null)
            {
                var bien = hop.Transform;
                var tam = bien.OfPoint((hop.Min + hop.Max).Multiply(0.5));
                var nua = (hop.Max - hop.Min).Multiply(0.5);
                double nuaCao = Math.Abs(bien.BasisX.Z) * nua.X + Math.Abs(bien.BasisY.Z) * nua.Y + Math.Abs(bien.BasisZ.Z) * nua.Z;
                return ChuaKhoang(tam.Z - nuaCao, tam.Z + nuaCao);
            }

            if (element.Location is LocationPoint diem)
                return ChuaKhoang(diem.Point.Z, diem.Point.Z);

            var level = element.Document.GetElement(element.LevelId) as Level;
            return level != null && ChuaKhoang(level.ProjectElevation, level.ProjectElevation);
        }

        bool ChuaKhoang(double duoi, double tren)
        {
            if (tren - duoi <= SaiSoFt)
                return duoi >= _duoi - SaiSoFt && duoi < _tren - SaiSoFt;
            return tren > _duoi + SaiSoFt && duoi < _tren - SaiSoFt;
        }
    }
}
