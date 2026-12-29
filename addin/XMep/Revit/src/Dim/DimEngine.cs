using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;

namespace XMEP.DimMEP
{
    internal enum Mode { GridCenter, CenterCenter, EdgeEdge, FaceLength, RiserFlanges }

    internal sealed class Mark
    {
        internal readonly string Stable, NativeKey, Label;
        internal readonly ElementId Owner, LinkedOwner;
        internal readonly bool IsAnchor, IsViewCenter;
        internal readonly XYZ Point, Normal;

        internal Mark(Document doc, Reference reference, XYZ point, XYZ normal, string label, string nativeSuffix = null, bool isAnchor = false)
        {
            Stable = reference.ConvertToStableRepresentation(doc);
            NativeKey = nativeSuffix == null ? Stable : Stable + nativeSuffix;
            Owner = reference.ElementId;
            LinkedOwner = reference.LinkedElementId;
            Point = point;
            Normal = normal.Normalize();
            Label = label;
            IsAnchor = isAnchor;
        }

        internal readonly int ProjectedEnd=-1;
        internal Mark(MEPCurve duct,int side,XYZ point,XYZ normal){
            Owner=duct.Id;LinkedOwner=ElementId.InvalidElementId;Point=point;Normal=normal;ProjectedEnd=side;
            IsViewCenter=true;Stable=NativeKey="XMEP_PLAN_END:"+duct.UniqueId+":"+side;Label="Đầu ống chiếu "+duct.Id;
        }
        internal Mark(FamilyInstance joint,XYZ point,XYZ normal)
        {
            Owner=joint.Id;
            LinkedOwner=ElementId.InvalidElementId;
            Point=point;
            Normal=normal.Normalize();
            IsViewCenter=true;
            bool head=joint.Category.Id==new ElementId(BuiltInCategory.OST_Sprinklers); Label=(head?"Tâm đầu phun · mốc liên kết ":"Mốc tâm TDC ")+Marks.Describe(joint);
            Stable=NativeKey=head?"XMEP_HEAD:"+joint.UniqueId:"XMEP_TDC_CENTER:"+joint.UniqueId+":"+point.ToString();
        }
        internal Reference Resolve(Document doc)
        {
            if (doc.GetElement(Owner) == null)
                throw new InvalidOperationException("Đã mất đối tượng tại " + Label);
            if (LinkedOwner != ElementId.InvalidElementId)
            {
                var link = doc.GetElement(Owner) as RevitLinkInstance;
                if (link == null || link.GetLinkDocument() == null || link.GetLinkDocument().GetElement(LinkedOwner) == null)
                    throw new InvalidOperationException("Đã mất mốc trong link tại " + Label);
            }
            try { return Reference.ParseFromStableRepresentation(doc, Stable); }
            catch (Exception ex) { throw new InvalidOperationException("Tham chiếu hết hiệu lực tại " + Label, ex); }
        }
    }

    internal sealed class Chain
    {
        internal const double Mm = 304.8;
        internal const double Coincident = 0.001 / Mm;
        internal readonly Mode Mode;
        internal readonly XYZ Direction;
        internal readonly Mark[] Marks;

        internal Chain(View view, Mode mode, IEnumerable<Mark> marks, bool mergeCoincident)
        {
            Mode = mode;
            var list = marks.ToArray();
            if (list.Length < 2) throw new InvalidOperationException("Cần ít nhất hai mốc.");
            if (list.Any(m => Math.Abs(m.Normal.DotProduct(view.ViewDirection)) > 0.000001))
                throw new InvalidOperationException("Phương đo nằm ngoài mặt phẳng view.");
            Direction = ViewDirection(view,list[0].Normal);
            var ordered = new List<Mark>();
            foreach (var mark in list.OrderBy(m => m.Point.DotProduct(Direction)).ThenBy(m => m.Stable, StringComparer.Ordinal))
            {
                if (Math.Abs(mark.Normal.DotProduct(Direction)) < 0.999999999)
                    throw new InvalidOperationException("Khác phương tại " + mark.Label);
                if (ordered.Count != 0 && (mark.Point - ordered.Last().Point).DotProduct(Direction) <= Coincident)
                {
                    if (mergeCoincident) continue;
                    throw new InvalidOperationException("Mốc trùng hình chiếu tại " + ordered.Last().Label + " và " + mark.Label);
                }
                ordered.Add(mark);
            }
            if (ordered.Count < 2) throw new InvalidOperationException("Các mốc có cùng vị trí theo phương đo.");
            Marks = ordered.ToArray();
        }

        internal XYZ Across(View view) { return view.ViewDirection.CrossProduct(Direction).Normalize(); }
        internal static XYZ ViewDirection(View view,XYZ normal)
        {
            double right=normal.DotProduct(view.RightDirection);
            return right < -0.000001 || (Math.Abs(right)<=0.000001 && normal.DotProduct(view.UpDirection)<0) ? -normal:normal;
        }
        internal Line LineAt(View view, XYZ point)
        {
            var projected = point - view.ViewDirection * (point - view.Origin).DotProduct(view.ViewDirection);
            var a = projected + Direction * ((Marks[0].Point - projected).DotProduct(Direction));
            var b = projected + Direction * ((Marks.Last().Point - projected).DotProduct(Direction));
            return Line.CreateBound(a, b);
        }

        internal double[] Distances()
        {
            return Enumerable.Range(1, Marks.Length - 1)
                .Select(i => (Marks[i].Point - Marks[i - 1].Point).DotProduct(Direction)).ToArray();
        }

        internal string Describe(View view)
        {
            var angle = Math.Atan2(Direction.DotProduct(view.UpDirection), Direction.DotProduct(view.RightDirection)) * 180 / Math.PI;
            return ModeText(Mode) + " | " + angle.ToString("0.##", CultureInfo.CurrentCulture) + "° so với phương ngang view" +
                Environment.NewLine + string.Join(Environment.NewLine, Marks.Select((m, i) => (i + 1) + ". " + m.Label)) +
                Environment.NewLine + string.Join(" | ", Distances().Select(x => (x * Mm).ToString("0.###") + " mm"));
        }

        internal static string ModeText(Mode mode)
        {
            switch (mode)
            {
                case Mode.GridCenter: return "Grid / mốc đến tim";
                case Mode.CenterCenter: return "Tim đến tim";
                case Mode.EdgeEdge: return "Mép đến mép";
                case Mode.RiserFlanges: return "Chia đốt ống đứng · Level và mặt bích";
                default: return "Chiều dài theo hai mặt";
            }
        }
    }

    internal static class Marks
    {
        internal static long SortId(ElementId id)
        {
#if REVIT2022
            return id.IntegerValue;
#else
            return id.Value;
#endif
        }

        internal static bool TryId(string text, out ElementId id)
        {
#if REVIT2022
            int number;
            bool parsed = int.TryParse(text, out number);
#else
            long number;
            bool parsed = long.TryParse(text, out number);
#endif
            id = parsed && number > 0 ? new ElementId(number) : ElementId.InvalidElementId;
            return id != ElementId.InvalidElementId;
        }

        internal static Line Axis(MEPCurve curve)
        {
            var location = curve.Location as LocationCurve;
            return location == null ? null : location.Curve as Line;
        }

        internal static Mark GridMark(Document doc, View view, Grid grid, RevitLinkInstance link)
        {
            var axis = grid.Curve as Line;
            if (axis == null) throw new InvalidOperationException("Grid cong " + grid.Name + " không có phương đo thẳng.");
            var reference = new Reference(grid);
            var point = axis.GetEndPoint(0);
            var dir = axis.Direction;
            if (link != null)
            {
                reference = reference.CreateLinkReference(link);
                point = link.GetTotalTransform().OfPoint(point);
                dir = link.GetTotalTransform().OfVector(dir);
            }
            if (Math.Abs(dir.DotProduct(view.ViewDirection)) > 0.000001)
                throw new InvalidOperationException("Grid " + grid.Name + " không nằm theo phương của view.");
            return new Mark(doc, reference, point, view.ViewDirection.CrossProduct(dir), "Grid " + grid.Name + " [" + grid.Id + "]" + LinkLabel(link), link == null ? ":0:SURFACE" : null, true);
        }

        internal static Mark Center(Document doc, View view, Element element, XYZ wantedNormal)
        {
            var curve = element as MEPCurve;
            if (curve != null)
            {
                var axis = Axis(curve);
                if (axis == null) throw new InvalidOperationException("Thiếu tim tuyến thẳng của " + Describe(element));
                var normal = view.ViewDirection.CrossProduct(axis.Direction);
                if (normal.GetLength() < 0.000001) throw new InvalidOperationException("Tim đứng cần tham chiếu theo phương đã kiểm ở " + Describe(element));
                normal = normal.Normalize();
                return new Mark(doc, new Reference(curve), axis.Evaluate(.5, true), normal, "Tim " + Describe(element) + ConnectionLabel(element), ":0:LINEAR");
            }
            var family = element as FamilyInstance;
            if (family == null || element.Category == null || element.Category.Id != new ElementId(BuiltInCategory.OST_Sprinklers))
                throw new InvalidOperationException("Thiếu quy tắc tim đã xác minh cho " + Describe(element));
            if (wantedNormal == null) throw new InvalidOperationException("Cần phương đo cho family " + Describe(element));
            var t = family.GetTransform();
            var options = new[] { new { Type=FamilyInstanceReferenceType.CenterLeftRight, Normal=t.BasisX },
                                  new { Type=FamilyInstanceReferenceType.CenterFrontBack, Normal=t.BasisY } };
            foreach (var option in options.Where(x => Math.Abs(x.Normal.Normalize().DotProduct(wantedNormal)) > 0.999999999))
            {
                var refs = family.GetReferences(option.Type);
                if (refs.Count == 1)
                    return new Mark(doc, refs[0], t.Origin, option.Normal, "Tim " + option.Type + " " + Describe(element) + ConnectionLabel(element));
            }
            if (options.All(x => Math.Abs(x.Normal.Normalize().DotProduct(wantedNormal)) <= 0.999999999))
                throw new InvalidOperationException("Phương tim của family không song song với phương đo: " + Describe(element));
            throw new InvalidOperationException("Family thiếu tham chiếu tim đúng phương: " + Describe(element));
        }

        internal static Mark Face(Document doc, Reference selected, bool insulation, string label, bool wallOnly = false, bool useFaceOrigin = false)
        {
            var owner = doc.GetElement(selected.ElementId);
            var link = owner as RevitLinkInstance;
            var geometryRef = selected;
            if (link != null)
            {
                var linked = link.GetLinkDocument();
                if (linked == null) throw new InvalidOperationException("Link chưa nạp [" + link.Id + "].");
                owner = linked.GetElement(selected.LinkedElementId);
                geometryRef = selected.CreateReferenceInLink();
            }
            if (owner == null) throw new InvalidOperationException("Không đọc được phần tử của mặt đã chọn.");
            if (wallOnly && !(owner is Wall)) throw new InvalidOperationException("Mốc cần là mặt tường đã chọn.");
            if (insulation && !(owner is InsulationLiningBase))
                throw new InvalidOperationException("Mốc phải là mặt ngoài lớp cách nhiệt, tại " + Describe(owner));
            if (insulation && owner.Category != null && owner.Category.Id == new ElementId(BuiltInCategory.OST_DuctLinings))
                throw new InvalidOperationException("Mốc đang bám vào lớp lót trong.");
            var face = owner.GetGeometryObjectFromReference(geometryRef) as PlanarFace;
            if (face == null) throw new InvalidOperationException("Không có mặt phẳng tham chiếu tại " + Describe(owner) + LinkLabel(link));
            var point = selected.GlobalPoint ?? (useFaceOrigin ? (link==null ? face.Origin : link.GetTotalTransform().OfPoint(face.Origin)) : null);
            if (point == null) throw new InvalidOperationException("Không đọc được điểm chọn trên mặt " + Describe(owner));
            var normal = link == null ? face.FaceNormal : link.GetTotalTransform().OfVector(face.FaceNormal);
            if (insulation)
            {
                var layer = (InsulationLiningBase)owner;
                var host = owner.Document.GetElement(layer.HostElementId) as MEPCurve;
                var hostAxis = host == null ? null : Axis(host);
                if (hostAxis == null || Math.Abs(face.FaceNormal.DotProduct(hostAxis.Direction)) > 0.000001 ||
                    (face.Origin - hostAxis.Evaluate(.5, true)).DotProduct(face.FaceNormal) <= layer.Thickness)
                    throw new InvalidOperationException("Chưa xác minh được mặt ngoài lớp cách nhiệt ở " + Describe(owner));
            }
            return new Mark(doc, selected, point, normal, label + " " + Describe(owner) + LinkLabel(link), null, wallOnly);
        }

        internal static string Describe(Element e) { return (e is FamilyInstance ? ((FamilyInstance)e).Symbol.FamilyName + " / " : "") + e.Name + " [" + e.Id + "]"; }
        private static string LinkLabel(RevitLinkInstance link) { return link == null ? "" : " (link " + link.Name + " [" + link.Id + "])"; }

        internal static IEnumerable<Connector> EndConnectors(Element element)
        {
            var curve = element as MEPCurve;
            var family = element as FamilyInstance;
            var manager = curve != null ? curve.ConnectorManager :
                family != null && family.MEPModel != null ? family.MEPModel.ConnectorManager : null;
            return manager == null ? Enumerable.Empty<Connector>() :
                manager.Connectors.Cast<Connector>().Where(c => c.ConnectorType == ConnectorType.End || c.ConnectorType == ConnectorType.Curve);
        }

        internal static IEnumerable<Connector> Connections(Connector connector)
        {
            if (!connector.IsConnected) return Enumerable.Empty<Connector>();
            return connector.AllRefs.Cast<Connector>().Where(r => r.Owner.Id != connector.Owner.Id &&
                (r.ConnectorType == ConnectorType.End || r.ConnectorType == ConnectorType.Curve) && connector.IsConnectedTo(r));
        }

        private static string ConnectionLabel(Element e)
        {
            var ends = EndConnectors(e).ToArray();
            if (ends.Length == 0) return " • chưa đọc được cổng";
            var missing = ends.Count(x => !Connections(x).Any());
            return missing == 0 ? "" : " • Chưa nối " + missing + "/" + ends.Length + " cổng";
        }
    }

    internal static class NativeDimensions
    {
        internal static readonly Guid StorageId = new Guid("F17F7771-8277-449C-AB1E-87EDE41102C8");

        internal static string Duplicate(Document doc, View view, Chain chain)
        {
            var dim=FindMatching(doc,view,chain);
            if(dim==null)return null;
            var schema=Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(StorageId);
            return schema!=null && dim.GetEntity(schema).IsValid()
                ?"Dim X-MEP hiện có ["+dim.Id+"]. Giữ nguyên để anh duyệt nếu cần sửa."
                :"Đã có dim tay cùng tham chiếu ["+dim.Id+"].";
        }

        internal static Dimension FindMatching(Document doc,View view,Chain chain)
        {
            var signature=Key(chain.Marks.Select(m=>StableIdentity(m.NativeKey)));
            var schema=Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(StorageId);
            foreach(var dim in new FilteredElementCollector(doc).OfClass(typeof(Dimension)).OwnedByView(view.Id).Cast<Dimension>())
            {
                if(dim.OwnerViewId!=view.Id || dim is SpotDimension)continue;
                var current=dim.References;
                if(current==null || current.Size!=chain.Marks.Length)continue;
                var key=Key(current.Cast<Reference>().Select(r=>r.ConvertToStableRepresentation(doc)));
                if(schema!=null)
                {
                    var entity=dim.GetEntity(schema);
                    if(entity.IsValid())
                    {
                        if(entity.Get<string>("Mode")!=chain.Mode.ToString())continue;
                        var marks=entity.Get<string>("Marks");
                        if((!string.IsNullOrEmpty(marks) && Key(marks.Split('\n').Select(StableIdentity))==signature)
                            || key==signature)return dim;
                        continue;
                    }
                }
                if(key==signature)return dim;
            }
            return null;
        }
        internal static string StableIdentity(string key)
        {
            const string marker="XMEP_TDC_CENTER:";
            if(!key.StartsWith(marker,StringComparison.Ordinal))return key;
            int separator=key.IndexOf(':',marker.Length);
            return separator<0?key:key.Substring(0,separator);
        }
        private static string Key(IEnumerable<string> parts) { return string.Join("\n", parts.OrderBy(x => x, StringComparer.Ordinal)); }

        internal static ElementId Create(Document doc, View view, Chain chain, XYZ point, DimensionType type, bool dryRun, bool verifyReference=false, bool reuseExisting=false)
        {
            var existing=dryRun && verifyReference?null:FindMatching(doc,view,chain);
            if(existing!=null)
            {
                if(!dryRun && reuseExisting)return existing.Id;
                throw new InvalidOperationException("Đã có chuỗi cùng mốc dim ["+existing.Id+"].");
            }
            using (var tx = new Transaction(doc, dryRun ? "Kiểm Dim X-MEP" : "Đặt Dim X-MEP"))
            {
                tx.Start();
                var failures = new RollbackOnErrors();
                tx.SetFailureHandlingOptions(tx.GetFailureHandlingOptions().SetFailuresPreprocessor(failures)
                    .SetClearAfterRollback(true).SetForcedModalHandling(true));
                try
                {
                    var refs = new ReferenceArray();
                    var guides=new List<ElementId>();
                    var nativeKeys=new List<string>();
                    foreach(var mark in chain.Marks)
                    {
                        var reference=mark.IsViewCenter?CreateCenterGuide(doc,view,chain,mark,guides):mark.Resolve(doc);
                        refs.Append(reference);
                        nativeKeys.Add(mark.IsViewCenter?reference.ConvertToStableRepresentation(doc):mark.NativeKey);
                    }
                    var dim = doc.Create.NewDimension(view, chain.LineAt(view, point), refs, type);
                    if (dim == null) throw new InvalidOperationException("Revit trả về dim rỗng.");
                    doc.Regenerate();
                    var signature = Key(chain.Marks.Select(m => m.NativeKey));
                    var actual = Key(dim.References.Cast<Reference>().Select(r => r.ConvertToStableRepresentation(doc)));
                    var expectedRefs=Key(nativeKeys);
                    if (expectedRefs != actual)
                        throw new InvalidOperationException("Tham chiếu Revit trả về khác mốc xin duyệt. " + actual.Replace("\n", " | "));
                    var values = dim.NumberOfSegments == 0 ? new[] { dim.Value } :
                        dim.Segments.Cast<DimensionSegment>().Select(s => s.Value).ToArray();
                    var expected = chain.Distances();
                    if (!Matches(values, expected) && !Matches(values.Reverse().ToArray(), expected))
                        throw new InvalidOperationException("Số đo Revit khác khoảng cách theo mốc đã chọn.");
                    var locked = dim.NumberOfSegments == 0 ? dim.IsLocked : dim.Segments.Cast<DimensionSegment>().Any(seg=>seg.IsLocked);
                    if (locked) throw new InvalidOperationException("Revit tạo dim có khóa.");
                    var id = dim.Id;
                    if (dryRun) { tx.RollBack(); return ElementId.InvalidElementId; }
                    if(guides.Count>0 && !chain.Marks.Any(m=>m.ProjectedEnd>=0 || (m.IsViewCenter && m.NativeKey.StartsWith("XMEP_TDC_CENTER:"))))view.HideElements(guides);
                    SaveSignature(dim, chain.Mode, signature);
                    if (tx.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit hoàn tác dòng dim. " + failures.Message);
                    return id;
                }
                finally { if (tx.GetStatus() == TransactionStatus.Started) tx.RollBack(); }
            }
        }

        static Reference CreateCenterGuide(Document doc,View view,Chain chain,Mark mark,IList<ElementId> guides)
        {
            var center=mark.Point-view.ViewDirection*(mark.Point-view.Origin).DotProduct(view.ViewDirection);
            var half=chain.Across(view)*Math.Max(3/Chain.Mm,doc.Application.ShortCurveTolerance);
            var guide=doc.Create.NewDetailCurve(view,Line.CreateBound(center-half,center+half));
            if(guide==null || !guide.CanBeHidden(view))
                throw new InvalidOperationException("Không tạo được mốc tâm TDC ẩn trong mặt bằng.");
            doc.Regenerate();
            var reference=guide.GeometryCurve.Reference;
            if(reference==null)
            {
                var geometry=guide.get_Geometry(new Options{View=view,ComputeReferences=true});
                reference=geometry==null?null:geometry.OfType<Line>().Select(l=>l.Reference).FirstOrDefault(r=>r!=null);
            }
            if(reference==null)throw new InvalidOperationException("Revit chưa cấp tham chiếu cho mốc tâm TDC.");
            if(mark.ProjectedEnd>=0)CenterGuideUpdater.BindEnd(guide,mark.Owner,mark.ProjectedEnd);else CenterGuideUpdater.Bind(guide,mark.Owner);
            guides.Add(guide.Id);
            return reference;
        }
        private static bool Matches(double?[] actual, double[] expected)
        {
            return actual.Length == expected.Length && actual.Select((x,i) => x.HasValue && Math.Abs(x.Value-expected[i])*Chain.Mm <= 0.05).All(x => x);
        }

        private static void SaveSignature(Dimension dim, Mode mode, string signature)
        {
            var schema = Autodesk.Revit.DB.ExtensibleStorage.Schema.Lookup(StorageId);
            if (schema == null)
            {
                var builder = new Autodesk.Revit.DB.ExtensibleStorage.SchemaBuilder(StorageId);
                builder.SetSchemaName("XMEPDimensionMEP");
                builder.AddSimpleField("Mode", typeof(string));
                builder.AddSimpleField("Marks", typeof(string));
                schema = builder.Finish();
            }
            var entity = new Autodesk.Revit.DB.ExtensibleStorage.Entity(schema);
            entity.Set("Mode", mode.ToString());
            entity.Set("Marks", signature);
            dim.SetEntity(entity);
        }

        private sealed class RollbackOnErrors : IFailuresPreprocessor
        {
            internal string Message;
            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            {
                var errors = accessor.GetFailureMessages().Where(x => x.GetSeverity() != FailureSeverity.Warning).ToArray();
                if (errors.Length == 0) return FailureProcessingResult.Continue;
                Message = string.Join(" | ", errors.Select(x => x.GetDescriptionText()));
                return FailureProcessingResult.ProceedWithRollBack;
            }
        }
    }
}
