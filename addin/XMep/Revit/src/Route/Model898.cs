using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace XMEP.BoLenh
{
    internal static partial class Model
    {
        const double PositionTolerance = 0.00033;
        const double DirectionTolerance = 1e-5;
        internal static double Feet(double mm) => UnitUtils.ConvertToInternalUnits(mm, UnitTypeId.Millimeters);

        internal static void Change(Document doc, string name, Action action)
        {
            using (var tx = new Transaction(doc, name))
            {
                if (tx.Start() != TransactionStatus.Started) throw new InvalidOperationException("Không mở được giao dịch Revit.");
                var options = tx.GetFailureHandlingOptions().SetForcedModalHandling(true);
                tx.SetFailureHandlingOptions(options.SetFailuresPreprocessor(new HandleFailure()).SetClearAfterRollback(true));
                try
                {
                    action();
                    if (tx.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit từ chối thao tác. " + HandleFailure.Description(options));
                }
                catch
                {
                    if (tx.GetStatus() == TransactionStatus.Started) tx.RollBack();
                    throw;
                }
            }
        }

        sealed class HandleFailure : IFailuresPreprocessor
        {
            string error;
            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            {
                var messages = accessor.GetFailureMessages();
                var failures = messages.Where(m => m.GetSeverity() != FailureSeverity.Warning).ToArray();
                if (failures.Length == 0) return FailureProcessingResult.Continue;
                error = string.Join(" · ", failures.Select(m => m.GetDescriptionText()));
                return FailureProcessingResult.ProceedWithRollBack;
            }
            internal static string Description(FailureHandlingOptions options) =>
                (options.GetFailuresPreprocessor() as HandleFailure)?.error ?? "";
        }

        public static bool FireType(Element e){
            if(e==null)return false;
            var type=e as PipingSystemType;
            if(type==null){
                var id=e is PipingSystem?e.GetTypeId():e.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId();
                if(id!=null)type=e.Document.GetElement(id) as PipingSystemType;
            }
            if(type==null)return false;
            var cls=type.SystemClassification.ToString();
            if(cls.StartsWith("Fire",StringComparison.OrdinalIgnoreCase))return true;
            return cls=="OtherPipe" && System.Text.RegularExpressions.Regex.IsMatch(type.Name,@"(?i)(^|[^a-z])(PCCC|FP|FIRE|SPRINKLER|CHỮA CHÁY)([^a-z]|$)");
        }
        static bool FirePort(Connector c){
            if(c.Domain!=Domain.DomainPiping)return false;
            if(FireType(c.MEPSystem) || FireType(c.Owner))return true;
            try{return c.PipeSystemType.ToString().StartsWith("Fire",StringComparison.OrdinalIgnoreCase);}
            catch(Autodesk.Revit.Exceptions.InvalidOperationException){return false;}
        }
        internal static bool InGroup(Element e, SystemGroup group)
        {
            if (group == SystemGroup.Common) return true;
            if (group == SystemGroup.Fabrication) return e is FabricationPart;
            if (e is FabricationPart) return false;
            if (group == SystemGroup.Duct) return e is MechanicalSystem || Ends(e).Any(c => c.Domain == Domain.DomainHvac);
            if(group==SystemGroup.Pipe || group==SystemGroup.Fire) return e is PipingSystem ? FireType(e)==(group==SystemGroup.Fire) : Ends(e).Any(c=>ValidGroup(c,group));

            return InCategory(e, BuiltInCategory.OST_CableTray, BuiltInCategory.OST_CableTrayFitting);
        }

        static bool InCategory(Element e, params BuiltInCategory[] categories) =>
            e.Category != null && categories.Any(c => e.Category.Id.Number64() == (long)c);

        internal static IEnumerable<Connector> Ends(Element e)
        {
            var manager = Manager(e);
            return manager == null ? Enumerable.Empty<Connector>() : manager.Connectors.Cast<Connector>()
                .Where(c => c.ConnectorType == ConnectorType.End);
        }

        static ConnectorManager Manager(Element e) =>
            (e as MEPCurve)?.ConnectorManager ??
            (e as FamilyInstance)?.MEPModel?.ConnectorManager ??
            (e as FabricationPart)?.ConnectorManager;

        static IEnumerable<Connector> Physical(Element e)
        {
            var all = Manager(e)?.Connectors;
            return all == null ? Enumerable.Empty<Connector>() : all.Cast<Connector>().Where(PhysicalConnector);
        }

        static bool PhysicalConnector(Connector c) => c.ConnectorType == ConnectorType.End ||
            c.ConnectorType == ConnectorType.Curve || c.ConnectorType == ConnectorType.Physical;

        static IEnumerable<Connector> Connected(Connector c) => !c.IsConnected ? Enumerable.Empty<Connector>() :
            c.AllRefs.Cast<Connector>().Where(other => other.Owner.Id != c.Owner.Id && PhysicalConnector(other) && c.IsConnectedTo(other));

        internal static Connector Nearest(IEnumerable<Connector> ends, XYZ point, bool open)
        {
            var eligible = ends.Where(c => !open || !c.IsConnected).ToArray();
            if (eligible.Length == 0) throw new InvalidOperationException(open ? "Phần tử không có đầu nối trống." : "Không tìm thấy đầu nối.");
            if (point == null && eligible.Length != 1)
                throw new InvalidOperationException("Chọn rõ vị trí gần đầu nối cần dùng.");
            return point == null ? eligible[0] : eligible.OrderBy(c => c.Origin.DistanceTo(point)).ThenBy(c => c.Id).First();
        }

        static Line Straight(MEPCurve curve) => (curve.Location as LocationCurve)?.Curve as Line
            ?? throw new InvalidOperationException("Lệnh này cần đoạn ống hoặc máng thẳng.");

        static ElementId LevelFor(Document doc, Element e, double z)
        {
            var id = (e as MEPCurve)?.ReferenceLevel?.Id ?? e.LevelId;
            if (doc.GetElement(id) is Level) return id;
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).ToArray();
            var level = levels.LastOrDefault(l => l.ProjectElevation <= z + PositionTolerance) ?? levels.FirstOrDefault();
            return level?.Id ?? throw new InvalidOperationException("Dự án chưa có Level.");
        }

        internal static bool ValidGroup(Connector c, SystemGroup group) =>
            group == SystemGroup.Duct ? c.Domain == Domain.DomainHvac :
            (group==SystemGroup.Fire || group==SystemGroup.Pipe) ? c.Domain==Domain.DomainPiping && FirePort(c)==(group==SystemGroup.Fire) :
            group == SystemGroup.Tray ? c.Domain == Domain.DomainCableTrayConduit : true;

        static ElementId FluidSystemType(Document doc, Connector end, SystemGroup group)
        {
            var id = end.MEPSystem?.GetTypeId() ??
                end.Owner.get_Parameter(group == SystemGroup.Duct ? BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM : BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId();
            if (id != null && doc.GetElement(id) is MEPSystemType) return id;
            string classification = group == SystemGroup.Duct ? end.DuctSystemType.ToString() : end.PipeSystemType.ToString();
            var cls = group == SystemGroup.Duct ? typeof(MechanicalSystemType) : typeof(PipingSystemType);
            var choices = new FilteredElementCollector(doc).OfClass(cls).Cast<MEPSystemType>()
                .Where(s => s.SystemClassification.ToString() == classification).ToArray();
            if (choices.Length != 1) throw new InvalidOperationException("Không xác định được một kiểu hệ duy nhất cho đầu nối. Hãy gán kiểu hệ trước khi kéo tuyến.");
            return choices[0].Id;
        }

        static ElementId CurveType(Document doc, Connector end, SystemGroup group)
        {
            if (end.Owner is MEPCurve curve) return curve.GetTypeId();
            var connectedTypes = Ends(end.Owner).Where(c => c.Domain == end.Domain && c.Shape == end.Shape)
                .SelectMany(Connected).Select(c => c.Owner).OfType<MEPCurve>().Where(c => InGroup(c, group))
                .Select(c => c.GetTypeId()).Distinct().ToArray();
            if (connectedTypes.Length == 1) return connectedTypes[0];
            if (connectedTypes.Length > 1) throw new InvalidOperationException("Có nhiều kiểu ống đang nối vào phần tử. Hãy kéo từ đầu đoạn ống có kiểu cần dùng.");
            var cls = group == SystemGroup.Duct ? typeof(DuctType) : (group == SystemGroup.Pipe || group == SystemGroup.Fire) ? typeof(PipeType) :
                typeof(CableTrayType);
            var candidates = new FilteredElementCollector(doc).OfClass(cls).Cast<ElementType>()
                .Where(t => !(t is DuctType duct) || duct.Shape == end.Shape).ToArray();
            var defaultGroup = group == SystemGroup.Duct ? ElementTypeGroup.DuctType :
                (group == SystemGroup.Pipe || group == SystemGroup.Fire) ? ElementTypeGroup.PipeType :
                ElementTypeGroup.CableTrayType;
            var preferred = doc.GetDefaultElementTypeId(defaultGroup);
            if (candidates.Any(t => t.Id == preferred)) return preferred;
            if (candidates.Length == 1) return candidates[0].Id;
            throw new InvalidOperationException("Chưa xác định được một kiểu tuyến duy nhất. Hãy chọn một đoạn có kiểu cần dùng hoặc một family đã nối với đoạn đó.");
        }

        internal static MEPCurve CreateRun(Document doc, Connector parent, SystemGroup group, XYZ from, XYZ to, ElementId explicitType = null)
        {
            if (!ValidGroup(parent, group)) throw new InvalidOperationException("Đầu nối không thuộc hệ đang chọn.");
            var type = explicitType ?? CurveType(doc, parent, group);
            var level = LevelFor(doc, parent.Owner, from.Z);
            MEPCurve curve;
            switch (group)
            {
                case SystemGroup.Duct:
                    curve = Duct.Create(doc, FluidSystemType(doc, parent, group), type, level, from, to);
                    break;
                case SystemGroup.Fire:
                case SystemGroup.Pipe:
                    curve = Pipe.Create(doc, FluidSystemType(doc, parent, group), type, level, from, to);
                    break;

                case SystemGroup.Tray: curve = CableTray.Create(doc, type, from, to, level); break;
                default: throw new InvalidOperationException("Chọn hệ tuyến hỗ trợ.");
            }
            if (parent.Shape == ConnectorProfileType.Round)
            {
                var id = group == SystemGroup.Duct ? BuiltInParameter.RBS_CURVE_DIAMETER_PARAM :
                    (group == SystemGroup.Pipe || group == SystemGroup.Fire) ? BuiltInParameter.RBS_PIPE_DIAMETER_PARAM : BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM;
                SetSize(curve, id, 2 * parent.Radius);
            }
            else
            {
                SetSize(curve, group == SystemGroup.Tray ? BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM : BuiltInParameter.RBS_CURVE_WIDTH_PARAM, parent.Width);
                SetSize(curve, group == SystemGroup.Tray ? BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM : BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, parent.Height);
            }
            doc.Regenerate();
            if (!SameSize(parent, Nearest(Ends(curve), from, false)))
                throw new InvalidOperationException("Kiểu ống hoặc máng không nhận cùng tiết diện với đầu nối.");
            return curve;
        }

        static void SetSize(Element e, BuiltInParameter key, double value)
        {
            var p = e.get_Parameter(key);
            if (p != null && !p.IsReadOnly && Math.Abs(p.AsDouble() - value) > PositionTolerance) p.Set(value);
        }

        static bool SameSize(Connector a, Connector b)
        {
            if (a.Shape != b.Shape) return false;
            if (a.Shape == ConnectorProfileType.Round) return Math.Abs(a.Radius - b.Radius) < PositionTolerance;
            return Math.Abs(a.Width - b.Width) < PositionTolerance && Math.Abs(a.Height - b.Height) < PositionTolerance;
        }

        static Connector Refresh(Document doc, ElementId owner, int index) =>
            Manager(doc.GetElement(owner))?.Lookup(index) ?? throw new InvalidOperationException("Revit đã đổi đầu nối trong quá trình xử lý.");

        internal static int Bloom(Document doc, IEnumerable<Element> elements, SystemGroup group, double mm = 300, ElementId type = null)
        {
            var ends = elements.SelectMany(Ends).Where(c => ValidGroup(c, group) && !c.IsConnected).ToArray();
            if (ends.Length == 0) throw new InvalidOperationException("Không có đầu nối trống thuộc hệ đang chọn.");
            foreach (var end in ends)
            {
                var start = end.Origin;
                var axis = end.CoordinateSystem.BasisZ.Normalize();
                var run = CreateRun(doc, end, group, start, start + axis * Feet(mm), type);
                var near = Nearest(Ends(run), start, true);
                end.ConnectTo(near);
                doc.Regenerate();
                if (!IsJoined(end, near)) throw new InvalidOperationException("Đoạn mới chưa nối được vào phần tử gốc.");
            }
            return ends.Length;
        }

        internal static XYZ BendDirection(XYZ direction, Operation kind)
        {
            var axis = direction.Normalize();
            var lateral = XYZ.BasisZ.CrossProduct(axis);
            if (lateral.GetLength() < DirectionTolerance)
                throw new InvalidOperationException("Đầu tuyến thẳng đứng cần hướng tham chiếu trên mặt bằng để xác định hướng rẽ.");
            lateral = lateral.Normalize();
            var up = axis.CrossProduct(lateral).Normalize();
            switch (kind)
            {
                case Operation.Left: return lateral;
                case Operation.Right: return -lateral;
                case Operation.Up: return up;
                case Operation.Down: return -up;
                case Operation.Up45: return (axis + up).Normalize();
                case Operation.Down45: return (axis - up).Normalize();
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        internal static FamilyInstance Elbow(Document doc, Connector end, SystemGroup group, Operation kind, double mm = 500)
        {
            var original = (MEPCurve)end.Owner;
            var edge = Straight(original);
            var type = doc.GetElement(original.GetTypeId());
            if ((type is ConduitType conduit && !conduit.IsWithFitting) ||
                (type is CableTrayType tray && !tray.IsWithFitting))
                throw new InvalidOperationException("Kiểu tuyến đang dùng loại không có phụ kiện. Chọn đoạn có kiểu With Fittings để đặt cút.");
            var origin = end.Origin;
            var inputFrame=end.CoordinateSystem;
            var direction = BendDirection(inputFrame.BasisZ, kind);
            bool box=original is Duct && end.Shape==ConnectorProfileType.Rectangular;
            XYZ widthAxis=null;
            if(box){
                var axis=inputFrame.BasisZ.CrossProduct(direction).Normalize();
                widthAxis=Transform.CreateRotation(axis,inputFrame.BasisZ.AngleTo(direction)).OfVector(inputFrame.BasisX).Normalize();
            }
            var old = PhysicalState.Capture(new[] { original });
            var straightLength = Feet(mm);
            var section = end.Shape == ConnectorProfileType.Round ? 2 * end.Radius : Math.Max(end.Width, end.Height);
            var fittingAllowance = Math.Max(straightLength, section);
            var extension = CreateRun(doc, end, group, origin, origin + direction * (straightLength + fittingAllowance));
            var originalId = original.Id;
            var extensionId = extension.Id;
            int fromPort = end.Id;
            if(box){
                var actual=Nearest(Ends(extension),origin,true).CoordinateSystem.BasisX;
                double twist=Math.Atan2(direction.DotProduct(actual.CrossProduct(widthAxis)),actual.DotProduct(widthAxis));
                if(twist>Math.PI/2)twist-=Math.PI;
                if(twist< -Math.PI/2)twist+=Math.PI;
                if(Math.Abs(twist)>1e-7){
                    ElementTransformUtils.RotateElement(doc,extensionId,Line.CreateUnbound(origin,direction),twist);
                    doc.Regenerate();
                }
            }
            int toPort = Nearest(Ends(extension), origin, true).Id;
            FamilyInstance elbow;
            try { elbow = InsertElbow(doc, originalId, fromPort, extensionId, toPort); }
            catch (InvalidOperationException ex) when (group == SystemGroup.Tray && kind == Operation.Down45)
            {
                throw new InvalidOperationException("Kiểu máng này chưa tạo được cút đứng 45°. Kiểm phụ kiện Vertical Outside Bend có hỗ trợ 45° trong Type Properties. Kiểu chỉ có cút 90° cần dùng một kiểu máng phù hợp. " + ex.Message);
            }
            doc.Regenerate();
            extension = (MEPCurve)doc.GetElement(extensionId);
            var extensionPorts = Ends(extension).ToArray();
            var joined = extensionPorts.SingleOrDefault(c => c.IsConnected);
            var open = extensionPorts.SingleOrDefault(c => !c.IsConnected);
            var originalPort = Nearest(Ends(original), origin, false);
            if (joined == null || open == null || !FittingPath(originalPort, joined, elbow.Id))
                throw new InvalidOperationException("Cút chưa nối đủ hai đoạn. Kiểm phụ kiện cút tương thích với kiểu, góc và tiết diện.");

            // Revit trims the new curve to make room for the fitting. Set the length from its actual outlet.
            var anchor = joined.Origin;
            var fittedAxis = (open.Origin - anchor).Normalize();
            var target = anchor + fittedAxis * straightLength;
            if (open.Origin.DistanceTo(target) > PositionTolerance)
            {
                var fixedConnections = PhysicalState.Capture(new Element[] { elbow, extension });
                var installed = Straight(extension);
                bool fromConnectedEnd = installed.GetEndPoint(0).DistanceTo(anchor) < PositionTolerance;
                var openPortId = open.Id;
                var joinedPortId = joined.Id;
                ((LocationCurve)extension.Location).Curve = fromConnectedEnd
                    ? Line.CreateBound(anchor, target) : Line.CreateBound(target, anchor);
                doc.Regenerate();
                fixedConnections.Verify(doc, false);
                var actualOpen = Refresh(doc, extensionId, openPortId);
                var actualJoined = Refresh(doc, extensionId, joinedPortId);
                if (actualOpen.IsConnected || !actualJoined.IsConnected ||
                    actualOpen.Origin.DistanceTo(target) > PositionTolerance ||
                    actualJoined.Origin.DistanceTo(anchor) > PositionTolerance)
                    throw new InvalidOperationException("Không giữ được chiều dài hoặc đầu nối của đoạn ống chờ.");
            }
            old.Verify(doc, true);
            var far = edge.GetEndPoint(0).DistanceTo(origin) > edge.GetEndPoint(1).DistanceTo(origin) ? edge.GetEndPoint(0) : edge.GetEndPoint(1);
            if (Ends(original).All(c => c.Origin.DistanceTo(far) > PositionTolerance))
                throw new InvalidOperationException("Đầu xa của tuyến gốc đã bị dịch.");
            if(box){
                var source=Refresh(doc,originalId,fromPort);
                var outlet=Ends(extension).Single(c=>c.IsConnected);
                var free=Ends(extension).Single(c=>!c.IsConnected);
                if(!SameSize(source,free) || Math.Abs(free.CoordinateSystem.BasisX.DotProduct(widthAxis))<.999999 ||
                   Math.Abs(source.CoordinateSystem.BasisX.DotProduct(inputFrame.BasisX))<.999999 ||
                   free.CoordinateSystem.BasisZ.DotProduct(direction)<.999999 ||
                   !Connected(source).Any(c=>c.Owner.Id==elbow.Id) || !Connected(outlet).Any(c=>c.Owner.Id==elbow.Id))
                    throw new InvalidOperationException("Tiết diện bị xoay hoặc Revit chèn côn chuyển. Đã hoàn tác lượt này.");
            }            return elbow;
        }

        static FamilyInstance InsertElbow(Document doc, ElementId fromId, int from, ElementId toId, int to)
        {
            using (var trial = new SubTransaction(doc))
            {
                trial.Start();
                try
                {
                    var elbow = doc.Create.NewElbowFitting(Refresh(doc, fromId, from), Refresh(doc, toId, to));
                    if (elbow == null) throw new InvalidOperationException("Revit chưa tạo cút.");
                    trial.Commit();
                    return elbow;
                }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException) { trial.RollBack(); }
            }
            var a = Refresh(doc, fromId, from);
            var b = Refresh(doc, toId, to);
            try { a.ConnectTo(b); }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
            {
                throw new InvalidOperationException("Kiểu tuyến chưa có cút tương thích với góc và tiết diện đã chọn. " + ex.Message);
            }
            doc.Regenerate();
            var idB = new HashSet<ElementId>(Connected(b).Select(c => c.Owner.Id));
            var fitting = Connected(a).Select(c => c.Owner).OfType<FamilyInstance>().FirstOrDefault(e => idB.Contains(e.Id));
            return fitting ?? throw new InvalidOperationException("Revit chưa tạo được cút vật lý. Kiểm các phụ kiện mặc định của kiểu tuyến.");
        }

        static bool FittingPath(Connector start, Connector finish, ElementId wanted)
        {
            var pending = new Queue<Connector>();
            var visited = new HashSet<ElementId> { start.Owner.Id };
            var goal = finish.Owner.Id;
            pending.Enqueue(start);
            bool sawElbow = false;
            bool sawTarget = false;
            while (pending.Count != 0)
            {
                foreach (var next in Connected(pending.Dequeue()))
                {
                    if (!visited.Add(next.Owner.Id)) continue;
                    if (next.Owner.Id == goal) { sawTarget = true; continue; }
                    if (!(next.Owner is FamilyInstance)) continue;
                    if (next.Owner.Id == wanted) sawElbow = true;
                    foreach (var c in Physical(next.Owner)) pending.Enqueue(c);
                }
            }
            return sawElbow && sawTarget;
        }

        internal static void Tap(Document doc, MEPCurve host, Connector branch)
        {
            Straight(host);
            var before = PhysicalState.Capture(new[] { host, branch.Owner });
            FamilyInstance fitting;
            try { fitting = doc.Create.NewTakeoffFitting(branch, host); }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
            {
                throw new InvalidOperationException("Revit chưa đặt được chân rẽ. Kiểm kiểu ống chủ có phụ kiện Tap phù hợp với cỡ nhánh. " + ex.Message);
            }
            doc.Regenerate();
            if (!Physical(fitting).SelectMany(Connected).Select(c => c.Owner.Id).ToHashSet().SetEquals(new[] { host.Id, branch.Owner.Id }))
                throw new InvalidOperationException("Chân rẽ chưa nối đúng ống chủ và ống nhánh.");
            before.Verify(doc, true);
        }

        static void AlignAttached897(Document doc,Duct leg,Connector open,XYZ move,MEPCurve host){
            var ports=Physical(leg).ToArray();
            if(open.IsConnected||ports.Length!=2||ports.Count(k=>k.IsConnected)!=1)
                throw new InvalidOperationException("Nhánh cần một đầu trống và không có chân rẽ giữa đốt.");
            var join=ports.Single(k=>k.IsConnected);
            var bend=Connected(join).Single().Owner as FamilyInstance;
            if(bend==null || (bend.MEPModel as MechanicalFitting)?.PartType!=PartType.Elbow || Physical(bend).Count()!=2)
                throw new InvalidOperationException("Đầu xa không nối với cút đơn. Giữ nguyên tuyến.");
            RequireMovable(bend);
            var other=Physical(bend).Single(k=>!k.IsConnectedTo(join));
            var tailPort=Connected(other).SingleOrDefault();
            var tail=tailPort?.Owner as Duct;
            var moving=new List<Element>{leg,bend};
            var all=new List<Element>{leg,bend,host};
            if(move.GetLength()<PositionTolerance)throw new InvalidOperationException("Nhánh đã đúng vị trí.");
            if(other.IsConnected){
                if(tail==null||tail.Id==host.Id||tail.Id==leg.Id||Physical(tail).Count()!=2)
                    throw new InvalidOperationException("Đầu xa không có đoạn thẳng độc lập để bù.");
                RequireMovable(tail);
                var axis=Straight(tail);
                if(move.CrossProduct(axis.Direction).GetLength()>PositionTolerance||
                   (Physical(tail).Single(k=>k.Id!=tailPort.Id).Origin-tailPort.Origin-move).DotProduct(-tailPort.CoordinateSystem.BasisZ)<doc.Application.ShortCurveTolerance)
                    throw new InvalidOperationException("Đoạn sau cút không thể bù dịch chuyển mà giữ cố định đầu xa.");
                all.Add(tail);
            }
            var checks=new List<Action>();
            foreach(var e in all)foreach(var k in Physical(e)){
                var id=e.Id;int pin=k.Id;
                bool shift=moving.Any(x=>x.Id==id)||(tail!=null&&id==tail.Id&&pin==tailPort.Id);
                XYZ want=k.Origin+(shift?move:XYZ.Zero);
                var deltaBefore=Connected(k).ToDictionary(v=>v.Owner.Id.ToString()+":"+v.Id,v=>v.Origin-k.Origin);
                var links=Connected(k).Select(v=>v.Owner.Id.ToString()+":"+v.Id).ToHashSet();
                checks.Add(()=>{
                    var actual=Refresh(doc,id,pin);
                    if(actual.Origin.DistanceTo(want)>PositionTolerance || !links.SetEquals(Connected(actual).Select(v=>v.Owner.Id.ToString()+":"+v.Id))||
                       Connected(actual).Any(v=>(v.Origin-actual.Origin).DistanceTo(deltaBefore[v.Owner.Id.ToString()+":"+v.Id])>PositionTolerance))
                        throw new InvalidOperationException("Đầu nối "+id+"."+pin+" "+e.Name+" sai vị trí hoặc mất kết nối. Đã hủy căn.");
                });
            }
            ElementTransformUtils.MoveElements(doc,moving.Select(x=>x.Id).ToList(),move);
            doc.Regenerate();foreach(var check in checks)check();
        }

        internal static void AlignBranch(Document doc, MEPCurve host, XYZ point, Connector branch, bool extend)
        {
            var curve = (MEPCurve)branch.Owner;
            bool attached=curve is Duct && host is Duct && Physical(curve).Any(k=>k.IsConnected);var main = Straight(host);
            var line = Straight(curve);
            RequireMovable(curve);
            var old = PhysicalState.Capture(new[] { curve });
            var a = main.GetEndPoint(0);
            var b = line.GetEndPoint(0);
            var u = main.Direction;
            var v = line.Direction;
            var uPlan = new XYZ(u.X, u.Y, 0);
            var vPlan = new XYZ(v.X, v.Y, 0);
            if (uPlan.GetLength() < DirectionTolerance || vPlan.GetLength() < DirectionTolerance)
                throw new InvalidOperationException("Căn nhánh cần hai đoạn có hình chiếu trên mặt bằng.");
            var determinant = u.X * v.Y - u.Y * v.X;
            var far = line.GetEndPoint(line.GetEndPoint(0).DistanceTo(branch.Origin) < PositionTolerance ? 1 : 0);
            if (!extend)
            {
                if(!attached)RequireFree(curve);
                if (Math.Abs(determinant) < DirectionTolerance)
                {
                    double t0 = (branch.Origin - a).DotProduct(uPlan) / uPlan.DotProduct(uPlan);
                    var closest = a + u * t0;
                    var delta=XYZ.BasisZ*(closest.Z-branch.Origin.Z); if(attached){AlignAttached897(doc,(Duct)curve,branch,delta,host);return;} ElementTransformUtils.MoveElement(doc,curve.Id,delta);
                }
                else
                {
                    double t = ((b.X - a.X) * v.Y - (b.Y - a.Y) * v.X) / determinant;
                    double s = ((b.X - a.X) * u.Y - (b.Y - a.Y) * u.X) / determinant;
                    var delta=XYZ.BasisZ*((a+u*t).Z-(b+v*s).Z); if(attached){AlignAttached897(doc,(Duct)curve,branch,delta,host);return;} ElementTransformUtils.MoveElement(doc,curve.Id,delta);
                }
            }
            else
            {
                if(!attached)RequireFree(curve);
                var pick = point ?? main.Evaluate(.5, true);
                double t = (pick - a).DotProduct(uPlan) / uPlan.DotProduct(uPlan);
                if (t < -PositionTolerance || t > main.Length + PositionTolerance)
                    throw new InvalidOperationException("Vị trí căn nằm ngoài đoạn ống chủ.");
                var mainPoint = a + u * t;
                var side = XYZ.BasisZ.CrossProduct(uPlan).Normalize();
                if (side.DotProduct(far - mainPoint) < 0) side = -side;
                double gap = Math.Max(0, side.DotProduct(branch.Origin - mainPoint));
                double planLength = line.Length * vPlan.GetLength();
                double slope = Math.Abs(u.Z) / uPlan.GetLength();
                var corrected = mainPoint + side * gap + XYZ.BasisZ * (gap * slope);
                var other = corrected + side * planLength + XYZ.BasisZ * (planLength * slope);
                if(attached){var move=corrected-branch.Origin;if((far+move).DistanceTo(other)>PositionTolerance)throw new InvalidOperationException("Căn vuông góc sẽ xoay đầu đã nối.");AlignAttached897(doc,(Duct)curve,branch,move,host);return;} ((LocationCurve)curve.Location).Curve = line.GetEndPoint(0).DistanceTo(branch.Origin) < PositionTolerance
                    ? Line.CreateBound(corrected, other) : Line.CreateBound(other, corrected);
            }
            doc.Regenerate();
            old.Verify(doc, true);
        }
    }
}
