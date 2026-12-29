using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;

namespace XMEP.BoLenh
{
    internal static partial class Model
    {
        internal static ViewSection CreateSection(Document doc, View view, Element[] elements, bool cross)
        {
            if (elements.Length == 0) throw new InvalidOperationException("Chưa chọn phần tử để tạo mặt cắt.");
            var type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                .FirstOrDefault(v => v.ViewFamily == ViewFamily.Section)
                ?? throw new InvalidOperationException("Dự án chưa có kiểu mặt cắt.");
            var line = elements.OfType<MEPCurve>().Select(e => (e.Location as LocationCurve)?.Curve as Line).FirstOrDefault(l => l != null);
            var direction = line?.Direction ?? view.RightDirection;
            var along = new XYZ(direction.X, direction.Y, 0);
            if (along.GetLength() < DirectionTolerance) along = XYZ.BasisX;
            along = along.Normalize();
            var forward = cross ? along : along.CrossProduct(XYZ.BasisZ);
            var right = XYZ.BasisZ.CrossProduct(forward);
            var boxes = elements.Select(e => e.get_BoundingBox(null)).Where(b => b != null).ToArray();
            if (boxes.Length == 0) throw new InvalidOperationException("Không lấy được phạm vi hình học.");
            var frame = Transform.Identity;
            frame.Origin = boxes[0].Transform.OfPoint((boxes[0].Min + boxes[0].Max) * .5);
            frame.BasisX = right;
            frame.BasisY = XYZ.BasisZ;
            frame.BasisZ = forward;
            var inverse = frame.Inverse;
            var corners = (from b in boxes
                           from x in new[] { b.Min.X, b.Max.X }
                           from y in new[] { b.Min.Y, b.Max.Y }
                           from z in new[] { b.Min.Z, b.Max.Z }
                           select inverse.OfPoint(b.Transform.OfPoint(new XYZ(x, y, z)))).ToArray();
            double margin = Feet(300);
            var bounds = new BoundingBoxXYZ
            {
                Transform = frame,
                Min = new XYZ(corners.Min(p => p.X) - margin, corners.Min(p => p.Y) - margin, corners.Min(p => p.Z) - margin),
                Max = new XYZ(corners.Max(p => p.X) + margin, corners.Max(p => p.Y) + margin, corners.Max(p => p.Z) + margin)
            };
            return ViewSection.CreateSection(doc, type.Id, bounds);
        }

        static readonly HashSet<ForgeTypeId> NoSums = new HashSet<ForgeTypeId>
        {
            SpecTypeId.Boolean.YesNo
        };

        internal static Parameter[] ParameterOptions(Element[] list, bool numeric)
        {
            if (list.Length == 0) return Array.Empty<Parameter>();
            var others = list.Skip(1).ToArray();
            return list[0].Parameters.Cast<Parameter>().Where(p => p.Definition != null && p.HasValue &&
                (numeric ? IsNumber(p) : p.StorageType == StorageType.String || IsNumber(p) || p.StorageType == StorageType.Integer) &&
                others.All(e =>
                {
                    var match = Match(e, p);
                    return match != null && match.HasValue;
                }))
                .OrderBy(p => p.Definition.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Id.Number64()).ToArray();
        }

        static bool IsNumber(Parameter p) => (p.StorageType == StorageType.Double || p.StorageType == StorageType.Integer)
            && !NoSums.Contains(p.Definition.GetDataType());

        internal static string DescribeParameter(Parameter p) => p.Definition.Name + " · ID " + p.Id.Number64();

        static Parameter Match(Element element, Parameter key)
        {
            var found = element.get_Parameter(key.Definition);
            return found != null && found.Id == key.Id && found.StorageType == key.StorageType &&
                found.Definition.GetDataType() == key.Definition.GetDataType() ? found : null;
        }

        internal static string SumParameter(Document doc, IEnumerable<Element> elements, Parameter key)
        {
            var parms = elements.Select(e => Match(e, key)).ToArray();
            if (!IsNumber(key) || parms.Length == 0 || parms.Any(p => p == null || !p.HasValue))
                throw new InvalidOperationException("Một số phần tử thiếu tham số số cùng định nghĩa.");
            var unit = key.Definition.GetDataType();
            string formatted;
            if (key.StorageType == StorageType.Integer)
                formatted = parms.Sum(p => (long)p.AsInteger()).ToString("N0", CultureInfo.CurrentCulture);
            else
            {
                double sum = parms.Sum(p => p.AsDouble());
                formatted = UnitUtils.IsMeasurableSpec(unit) ? UnitFormatUtils.Format(doc.GetUnits(), unit, sum, false) :
                    sum.ToString("G12", CultureInfo.CurrentCulture);
            }
            return key.Definition.Name + " = " + formatted + Environment.NewLine + "Số phần tử: " + parms.Length;
        }

        internal static Parameter[] WritableTargets(Element source, Element[] targets, Parameter key) =>
            targets.Length == 0 ? Array.Empty<Parameter>() :
            targets[0].Parameters.Cast<Parameter>().Where(p => IsWritableMatch(p, key) &&
                targets.All(e => e.Id != source.Id && Match(e, p) is Parameter match && !match.IsReadOnly))
                .OrderByDescending(p => p.Id == key.Id).ThenBy(p => p.Definition.Name).ToArray();

        static bool IsWritableMatch(Parameter destination, Parameter source)
        {
#if R22
            // Revit 2022 can expose legacy parameter groups that cannot be mapped to ForgeTypeId.
            if (destination.IsReadOnly || destination.StorageType != source.StorageType ||
                destination.Definition.GetDataType() != source.Definition.GetDataType()) return false;
            if (destination.IsShared) return true;
            try
            {
                var group = destination.Definition.GetGroupTypeId();
                return group == GroupTypeId.Text || group == GroupTypeId.IdentityData;
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException ex) when (ex.Message.Contains("builtInParamGroup"))
            {
                return false;
            }
#else
            var group = destination.Definition.GetGroupTypeId();
            return !destination.IsReadOnly && destination.StorageType == source.StorageType &&
                destination.Definition.GetDataType() == source.Definition.GetDataType() &&
                (group == GroupTypeId.Text || group == GroupTypeId.IdentityData || destination.IsShared);
#endif
        }

        internal static void CopyParameter(Element source, Element[] targets, Parameter key, Parameter destination = null)
        {
            destination = destination ?? key;
            if (!key.HasValue || !WritableTargets(source, targets, key).Any(p => p.Id == destination.Id))
                throw new InvalidOperationException("Tham số khóa ghi hoặc không khớp định nghĩa trên tất cả phần tử đích.");
            foreach (var e in targets)
            {
                var target = Match(e, destination);
                bool ok;
                switch (key.StorageType)
                {
                    case StorageType.String:
                        string value = key.AsString() ?? "";
                        ok = (target.AsString() ?? "") == value || target.Set(value);
                        break;
                    case StorageType.Integer:
                        ok = target.AsInteger() == key.AsInteger() || target.Set(key.AsInteger());
                        break;
                    case StorageType.Double:
                        ok = target.AsDouble() == key.AsDouble() || target.Set(key.AsDouble());
                        break;
                    default: throw new InvalidOperationException("Kiểu dữ liệu tham số không hỗ trợ.");
                }
                if (!ok) throw new InvalidOperationException("Revit chưa ghi được tham số trên phần tử " + e.Id.Number64() + ".");
            }
        }
    }
}
