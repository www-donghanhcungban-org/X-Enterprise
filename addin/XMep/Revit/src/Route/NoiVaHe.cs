using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace XMEP.BoLenh
{
    internal static partial class Model
    {
        static void RequireMovable(Element e)
        {
            if (e.Pinned || e.GroupId != ElementId.InvalidElementId)
                throw new InvalidOperationException("Phần tử đang ghim hoặc thuộc Group.");
        }

        static void RequireFree(Element e)
        {
            RequireMovable(e);
            if (Physical(e).Any(c => c.IsConnected))
                throw new InvalidOperationException("Phần tử đang nối với tuyến khác. Hãy chọn phần tử có thể dời độc lập.");
        }

        internal static bool IsJoined(Connector a, Connector b)
        {
            if (a.IsConnectedTo(b)) return true;
            var other = new HashSet<ElementId>(Connected(b).Select(c => c.Owner.Id));
            return Connected(a).Any(c => other.Contains(c.Owner.Id));
        }

        internal static void Disconnect(Document doc, Element a, Element b, XYZ near, SystemGroup systemGroup = SystemGroup.Common)
        {
            var pairs = (from end in Physical(a) where ValidGroup(end, systemGroup) from other in Connected(end) where other.Owner.Id == b.Id
                select Tuple.Create(end, other)).ToArray();
            if (pairs.Length == 0) throw new InvalidOperationException("Hai phần tử chưa nối trực tiếp với nhau.");
            if (pairs.Length > 1 && near == null) throw new InvalidOperationException("Chọn rõ vị trí mối nối cần ngắt.");
            var pair = near == null ? pairs[0] : pairs.OrderBy(p => p.Item1.Origin.DistanceTo(near)).First();
            int first = pair.Item1.Id, second = pair.Item2.Id;
            var before = PhysicalState.Capture(new[] { a, b }, c =>
                !(c.Owner.Id == a.Id && c.Id == first) && !(c.Owner.Id == b.Id && c.Id == second));
            pair.Item1.DisconnectFrom(pair.Item2);
            doc.Regenerate();
            if (Refresh(doc, a.Id, first).IsConnectedTo(Refresh(doc, b.Id, second)))
                throw new InvalidOperationException("Revit chưa ngắt mối nối đã chọn.");
            before.Verify(doc, false, true);
        }

        // Fabrication can insert two couplings and a gasket in one operation.
        static bool FabricationJoined(Connector a, Connector b)
        {
            var service = ((FabricationPart)a.Owner).ServiceId;
            var seen = new HashSet<ElementId> { a.Owner.Id };
            for (int hop = 0; hop <= 3; hop++)
            {
                var links = Connected(a).Take(2).ToArray();
                if (links.Length != 1) return false;
                var entry = links[0];
                if (entry.Owner.Id == b.Owner.Id)
                    return entry.Id == b.Id && b.IsConnectedTo(a);
                if (!(entry.Owner is FabricationPart piece) || piece.ServiceId != service ||
                    !seen.Add(piece.Id) || piece.IsAStraight()) return false;
                var ports = Physical(piece).ToArray();
                if (ports.Length != 2) return false;
                a = ports.Single(c => c.Id != entry.Id);
            }
            return false;
        }
        internal static void MoveEnds(Document doc, Connector moving, Connector target, Operation action)
        {
            var owner = moving.Owner;
            var destination = target.Owner;
            if (owner.Id == destination.Id || moving.Domain != target.Domain || moving.IsConnected || target.IsConnected)
                throw new InvalidOperationException("Chọn hai đầu trống khác phần tử, cùng miền kết nối.");
            RequireFree(owner);
            var state = PhysicalState.Capture(new[] { destination });
            var first = moving.Id;
            var second = target.Id;
            var targetOrigin = target.Origin;
            bool fabricated = action == Operation.FabMove || action == Operation.FabMoveAlign;
            if (fabricated && (!(owner is FabricationPart part) || !(destination is FabricationPart other) || part.ServiceId != other.ServiceId))
                throw new InvalidOperationException("Hai Fabrication Part phải thuộc cùng service.");
            bool rotate = action == Operation.MoveAlignConnect || action == Operation.Align || action == Operation.FabMoveAlign;
            if (rotate && fabricated)
            {
                if (!FabricationPart.AlignPartByConnectors(doc, moving, target, 0))
                    throw new InvalidOperationException("Fabrication không chấp nhận vị trí căn này.");
            }
            else
            {
                if (rotate) RotateFrame(doc, moving, target);
                var updated = Refresh(doc, owner.Id, first);
                var delta = targetOrigin - updated.Origin;
                if (delta.GetLength() > PositionTolerance) ElementTransformUtils.MoveElement(doc, owner.Id, delta);
            }
            doc.Regenerate();
            moving = Refresh(doc, owner.Id, first);
            target = Refresh(doc, destination.Id, second);
            if (moving.CoordinateSystem.BasisZ.DotProduct(target.CoordinateSystem.BasisZ) > -1 + DirectionTolerance ||
                moving.Origin.DistanceTo(target.Origin) > PositionTolerance)
                throw new InvalidOperationException("Hai đầu chưa đối mặt hoặc không đồng tâm. Hãy dùng lệnh dời và căn.");
            if (action != Operation.Align)
            {
                if (fabricated)
                {
                    if (!FabricationPart.ConnectAndCouple(doc, moving, target))
                        throw new InvalidOperationException("Không ghép được coupling từ cấu hình Fabrication.");
                }
                else moving.ConnectTo(target);
                doc.Regenerate();
                moving = Refresh(doc, owner.Id, first);
                target = Refresh(doc, destination.Id, second);
                if (!(fabricated ? FabricationJoined(moving, target) : IsJoined(moving, target)))
                    throw new InvalidOperationException("Revit chưa tạo kết nối giữa hai đầu.");
            }
            if (Refresh(doc, destination.Id, second).Origin.DistanceTo(targetOrigin) > PositionTolerance)
                throw new InvalidOperationException("Phần tử đích đã bị dời khi nối.");
            state.Verify(doc, true);
        }

        static void RotateFrame(Document doc, Connector moving, Connector target)
        {
            var ownerId = moving.Owner.Id;
            int index = moving.Id;
            var from = moving.CoordinateSystem.BasisZ.Normalize();
            var to = -target.CoordinateSystem.BasisZ.Normalize();
            double radians = from.AngleTo(to);
            if (radians > DirectionTolerance)
            {
                var axis = from.CrossProduct(to);
                if (axis.GetLength() < DirectionTolerance) axis = moving.CoordinateSystem.BasisX;
                ElementTransformUtils.RotateElement(doc, ownerId, Line.CreateUnbound(moving.Origin, axis.Normalize()), radians);
                doc.Regenerate();
            }
            moving = Refresh(doc, ownerId, index);
            if (moving.Owner is Autodesk.Revit.DB.Electrical.CableTray || moving.Shape == ConnectorProfileType.Round || target.Shape == ConnectorProfileType.Round) return;
            var x = moving.CoordinateSystem.BasisX.Normalize();
            var desired = target.CoordinateSystem.BasisX.Normalize();
            double roll = Math.Atan2(to.DotProduct(x.CrossProduct(desired)), x.DotProduct(desired));
            if (Math.Abs(roll) > DirectionTolerance)
                ElementTransformUtils.RotateElement(doc, ownerId, Line.CreateUnbound(moving.Origin, to), roll);
        }

        internal static void Rotate(Document doc, Connector axis, double degrees)
        {
            var e = axis.Owner;
            RequireMovable(e);
            var old = PhysicalState.Capture(new[] { e });
            ElementTransformUtils.RotateElement(doc, e.Id, Line.CreateUnbound(axis.Origin, axis.CoordinateSystem.BasisZ),
                degrees * Math.PI / 180);
            doc.Regenerate();
            old.Verify(doc, false);
        }

        // Native hand/facing flips may exchange the two port IDs of an inline accessory.
        // Reconnect by physical socket, never by proximity to an unrelated run.
        static Action ReversibleValve(Document doc, FamilyInstance f, int mode, HashSet<ElementId> selected)
        {
            if ((mode != 0 && mode != 1) || f.Category.Id != new ElementId(BuiltInCategory.OST_PipeAccessory)) return null;
            var ends = Physical(f).ToArray();
            if (ends.Length != 2 || ends.Any(c => c.ConnectorType != ConnectorType.End ||
                c.Domain != Domain.DomainPiping || c.Shape != ConnectorProfileType.Round || Connected(c).Count()!=1)) return null;
            var axis = (ends[1].Origin-ends[0].Origin).Normalize();
            if (Math.Abs(axis.DotProduct(mode==1 ? f.HandOrientation : f.FacingOrientation)) < 1-1e-8 ||
                ends.Any(c=>Math.Abs(axis.DotProduct(c.CoordinateSystem.BasisZ)) < 1-1e-8)) return null;
            var ports = ends.Select(c => {
                var peer = Connected(c).Single();
                return new { id=c.Id, pt=c.Origin, normal=c.CoordinateSystem.BasisZ, radius=c.Radius, flow=c.Direction,
                    owner=peer.Owner.Id, port=peer.Id, anchor=peer.Origin };
            }).ToArray();
            if (ports.Any(p=>selected.Contains(p.owner))) return null;
            var type=f.GetTypeId();
            bool before=mode==1?f.HandFlipped:f.FacingFlipped;
            foreach(var p in ports) Refresh(doc,f.Id,p.id).DisconnectFrom(Refresh(doc,p.owner,p.port));
            return () => {
                if (type!=f.GetTypeId() || before==(mode==1?f.HandFlipped:f.FacingFlipped))
                    throw new InvalidOperationException("Van không đổi hướng. ID "+f.Id);
                foreach(var p in ports)
                {
                    var c=Physical(f).SingleOrDefault(q=>q.Origin.DistanceTo(p.pt)<1e-7);
                    var peer=Refresh(doc,p.owner,p.port);
                    if(c==null || c.IsConnected || peer.IsConnected || peer.Origin.DistanceTo(p.anchor)>1e-7 ||
                       Math.Abs(c.Radius-p.radius)>1e-7 || c.CoordinateSystem.BasisZ.DotProduct(p.normal)<1-1e-8)
                        throw new InvalidOperationException("Lật làm lệch đầu nối van. ID "+f.Id);
                    if(c.Direction!=p.flow)
                        throw new InvalidOperationException("Lật sẽ đổi chiều đầu vào và đầu ra. Hãy dùng xoay 180° quanh tim ống. ID "+f.Id);
                    c.ConnectTo(peer);
                }
                doc.Regenerate();
                foreach(var p in ports)
                {
                    var peer=Refresh(doc,p.owner,p.port);
                    if(peer.Origin.DistanceTo(p.anchor)>1e-7 ||
                       !Physical(f).Any(c=>c.Origin.DistanceTo(p.pt)<1e-7 && c.IsConnectedTo(peer) &&
                         Math.Abs(c.Radius-p.radius)<1e-7 && c.Direction==p.flow))
                        throw new InvalidOperationException("Không khôi phục được kết nối van. ID "+f.Id);
                }
            };
        }

        internal static void Flip(Document doc, IEnumerable<FamilyInstance> list, int mode)
        {
            var instances = list.ToArray();
            if (mode == 4)
            {
                var plans = instances.Select(f => {
                    RequireMovable(f);
                    var ends = Physical(f).ToArray();
                    if (f.Category.Id != new ElementId(BuiltInCategory.OST_PipeAccessory) ||
                        ends.Length != 2 || ends.Any(c => c.Domain != Domain.DomainPiping ||
                        c.Shape != ConnectorProfileType.Round || Connected(c).Count() != 1))
                        throw new InvalidOperationException("Cần phụ kiện ống có hai đầu tròn đang nối. ID " + f.Id.Number64());
                    var axis = (ends[1].Origin - ends[0].Origin).Normalize();
                    if (ends.Any(c => Math.Abs(axis.DotProduct(c.CoordinateSystem.BasisZ)) < 1 - 1e-8) ||
                        ends[0].CoordinateSystem.BasisZ.DotProduct(ends[1].CoordinateSystem.BasisZ) > -1 + 1e-8)
                        throw new InvalidOperationException("Hai đầu nối không đồng trục. ID " + f.Id.Number64());
                    var frame = f.GetTransform();
                    return new { f, frame, line = Line.CreateUnbound(ends[0].Origin, axis),
                        turn = Transform.CreateRotationAtPoint(axis, Math.PI, ends[0].Origin) };
                }).ToList();
                var members = instances.Cast<Element>().Concat(instances.SelectMany(Physical)
                    .SelectMany(Connected).Select(c => c.Owner)).GroupBy(e => e.Id).Select(g => g.First());
                var state = PhysicalState.Capture(members);
                var perValve = plans.Select(plan => PhysicalState.Capture(new[] { plan.f })).ToArray();
                var pins = instances.SelectMany(Physical).SelectMany(c => Connected(c)
                    .Where(n => c.Origin.DistanceTo(n.Origin) > 1e-7 && n.Owner is Pipe && !n.Owner.Pinned)
                    .Select(n => n.Owner)).GroupBy(e => e.Id).Select(g => g.First()).ToList();
                foreach (var e in pins) e.Pinned = true;
                foreach (var plan in plans)
                {
                    using (var attempt = new SubTransaction(doc))
                    {
                        attempt.Start();
                        ElementTransformUtils.RotateElement(doc, plan.f.Id, plan.line, Math.PI);
                        doc.Regenerate();
                        var a = plan.f.GetTransform();
                        if (!a.BasisX.IsAlmostEqualTo(plan.frame.BasisX,1e-6) ||
                            !a.BasisY.IsAlmostEqualTo(plan.frame.BasisY,1e-6) ||
                            !a.BasisZ.IsAlmostEqualTo(plan.frame.BasisZ,1e-6))
                        {
                            if (attempt.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Không xoay được van.");
                            continue;
                        }
                        if (attempt.RollBack() != TransactionStatus.RolledBack) throw new InvalidOperationException("Không hoàn tác được bước xoay.");
                    }
                    var axis = plan.line.Direction;
                    var normal = axis.CrossProduct(Math.Abs(axis.Z) > .9 ? XYZ.BasisX : XYZ.BasisZ).Normalize();
                    foreach (var v in new[] { normal, normal.CrossProduct(axis) })
                    {
                        ElementTransformUtils.MirrorElements(doc, new[] { plan.f.Id }, Plane.CreateByNormalAndOrigin(v,plan.line.Origin), false);
                        doc.Regenerate();
                    }
                }
                foreach (var e in pins) e.Pinned = false;
                doc.Regenerate();
                for (int i = 0; i < plans.Count; i++)
                {
                    try { perValve[i].Verify(doc, false, true); }
                    catch (InvalidOperationException ex) { throw new InvalidOperationException("Van " + plans[i].f.Id.Number64() + " làm lệch đầu nối. Đã hủy cả nhóm.", ex); }
                }
                state.Verify(doc, false, true);
                foreach (var plan in plans)
                {
                    var expected = plan.turn.Multiply(plan.frame);
                    var actual = plan.f.GetTransform();
                    if (!actual.BasisX.IsAlmostEqualTo(expected.BasisX, 1e-6) ||
                        !actual.BasisY.IsAlmostEqualTo(expected.BasisY, 1e-6) ||
                        !actual.BasisZ.IsAlmostEqualTo(expected.BasisZ, 1e-6) ||
                        actual.Origin.DistanceTo(expected.Origin) > PositionTolerance)
                        throw new InvalidOperationException("Van không xoay đúng trục. ID " + plan.f.Id.Number64());
                }
                return;
            }
            if (mode == 3)
            {
                var plans = instances.Select(x => {
                    RequireFree(x);
                    if (x.Category.Id != new ElementId(BuiltInCategory.OST_CableTrayFitting) ||
                        !ElementTransformUtils.CanMirrorElement(doc, x.Id))
                        throw new InvalidOperationException("Chỉ đối xứng phụ kiện máng cáp rời có thể lật.");
                    var origin=x.GetTransform().Origin;
                    var plane=Plane.CreateByNormalAndOrigin(x.FacingOrientation,origin);
                    var reflection=Transform.CreateReflection(plane);
                    var points=Physical(x).Select(c=>reflection.OfPoint(c.Origin)).ToList();
                    if(points.Count==0) throw new InvalidOperationException("Không có đầu nối để kiểm tra.");
                    return new { x, origin, plane, points, mirrored=x.Mirrored, type=x.GetTypeId() };
                }).ToArray();
                foreach(var p in plans)
                    ElementTransformUtils.MirrorElements(doc,new[]{p.x.Id},p.plane,false);
                doc.Regenerate();
                foreach(var p in plans)
                {
                    if(!p.x.IsValidObject || p.x.GetTypeId()!=p.type || p.x.Mirrored==p.mirrored ||
                       p.x.GetTransform().Origin.DistanceTo(p.origin)>Feet(.01))
                        throw new InvalidOperationException("Phụ kiện đổi vị trí hoặc không lật được.");
                    RequireFree(p.x);
                    foreach(var c in Physical(p.x)){
                        int i=p.points.FindIndex(q=>q.DistanceTo(c.Origin)<Feet(.01));
                        if(i<0) throw new InvalidOperationException("Sai vị trí đầu nối sau khi lật.");
                        p.points.RemoveAt(i);
                    }
                    if(p.points.Count!=0) throw new InvalidOperationException("Thiếu đầu nối sau khi lật.");
                }
                return;
            }
            var selected = new HashSet<ElementId>(instances.Select(f=>f.Id));
            var reconnect = new List<Action>();
            foreach (var f in instances)
            {
                RequireMovable(f);
                var finish=ReversibleValve(doc,f,mode,selected);
                if(finish!=null) reconnect.Add(finish);
            }
            // A duct tap may slide its host-side port along an unchanged straight host.
            // Keep the branch and every other connection fixed.
            var slides = new Dictionary<(ElementId,int),Action>();
            if (mode==0 || mode==1) foreach(var f in instances)
            {
                if(f.Category.Id!=new ElementId(BuiltInCategory.OST_DuctFitting)) continue;
                var ends=Physical(f).ToArray();
                if(ends.Length!=2 || ends.Any(c=>Connected(c).Count()!=1)) continue;
                foreach(var c in ends)
                {
                    var p=Connected(c).Single();
                    if(p.ConnectorType!=ConnectorType.Curve || !(p.Owner is Duct host) || host.DuctType.Shape!=ConnectorProfileType.Rectangular ||
                       !((host.Location as LocationCurve)?.Curve is Line axis) || host.Pinned ||
                       host.GroupId!=ElementId.InvalidElementId || axis.Distance(p.Origin)>PositionTolerance || f.MEPModel is not MechanicalFitting mf || mf.PartType!=PartType.TapAdjustable && mf.PartType!=PartType.TapPerpendicular) continue;
                    var fid=f.Id;var hid=host.Id;var cid=c.Id;var pid=p.Id;
                    var a=axis.GetEndPoint(0);var b=axis.GetEndPoint(1);var origin=c.Origin;var anchor=p.Origin;
                    var width=host.Width;var height=host.Height;var normal=c.CoordinateSystem.BasisZ;
                    var fixedPorts=PhysicalState.Capture(new Element[]{host},x=>x.Owner.Id!=hid||x.Id!=pid);
                    slides.Add((fid,cid),()=>{
                        var x=Refresh(doc,fid,cid);var y=Refresh(doc,hid,pid);
                        var h=(Duct)doc.GetElement(hid);var line=((LocationCurve)h.Location).Curve;
                        var delta=x.Origin-origin;var dir=(b-a).Normalize();
                        if(!x.IsConnectedTo(y)||line.Distance(y.Origin)>PositionTolerance||
                            Math.Abs((x.Origin-y.Origin).GetLength()-(origin-anchor).GetLength())>PositionTolerance||
                            delta.CrossProduct(dir).GetLength()>PositionTolerance||
                            (x.Origin-a).DotProduct(dir)<=0||(b-x.Origin).DotProduct(dir)<=0||
                            x.CoordinateSystem.BasisZ.DotProduct(normal)<.999999||
                            a.DistanceTo(line.GetEndPoint(0))>PositionTolerance||b.DistanceTo(line.GetEndPoint(1))>PositionTolerance||
                            Math.Abs(h.Width-width)>PositionTolerance||Math.Abs(h.Height-height)>PositionTolerance)
                            throw new InvalidOperationException("Lật làm lệch ống chủ hoặc mất chân rẽ. ID "+fid);
                        fixedPorts.Verify(doc,false);
                    });
                }
            }
            var old = PhysicalState.Capture(instances,c=>!slides.ContainsKey((c.Owner.Id,c.Id)));
            foreach (var instance in instances)
            {
                RequireMovable(instance);
                if (mode == 0 && instance.CanFlipFacing && instance.flipFacing()) continue;
                if (mode == 1 && instance.CanFlipHand && instance.flipHand()) continue;
                if (mode == 2 && instance.CanFlipWorkPlane)
                {
                    instance.IsWorkPlaneFlipped = !instance.IsWorkPlaneFlipped;
                    continue;
                }
                throw new InvalidOperationException("Family " + instance.Name + " không hỗ trợ kiểu lật đã chọn.");
            }
            doc.Regenerate();
            foreach (var finish in reconnect) finish();
            foreach (var verify in slides.Values) verify();
            old.Verify(doc, false);
        }

        internal static IEnumerable<MEPSystem> FindSystems(IEnumerable<Element> elements, SystemGroup group) =>
            elements.SelectMany(e => e is MEPSystem sys ? new[] { sys } :
                Physical(e).Where(c => ValidGroup(c, group)).Select(c => c.MEPSystem))
                .Where(s => group == SystemGroup.Duct ? s is MechanicalSystem : s is PipingSystem)
                .GroupBy(s => s.Id).Select(g => g.First());

        internal static int ChangeSystem(Document doc, MEPSystem system, bool divide)
        {
            var network = system is MechanicalSystem duct ? duct.DuctNetwork : ((PipingSystem)system).PipingNetwork;
            var members = network.Cast<Element>().Concat(system.Elements.Cast<Element>()).Concat(new[] { system.BaseEquipment })
                .Where(e => e != null).GroupBy(e => e.Id).Select(g => g.First()).ToArray();
            var source = PhysicalState.Capture(members);
            var systemId = system.Id;
            int count;
            if (divide)
            {
                if (!system.IsSystemDividable()) throw new InvalidOperationException("Hệ đã chọn chỉ có một mạng vật lý hoặc Revit không cho chia.");
                var ids = system.DivideSystem(doc);
                count = ids.Count;
                if (count == 0) throw new InvalidOperationException("Revit chưa tạo hệ mới.");
            }
            else
            {
                var deleted = doc.Delete(systemId);
                if (!deleted.Contains(systemId) || deleted.Any(id => id != systemId))
                    throw new InvalidOperationException("Xóa hệ này sẽ xóa thêm phần tử phụ thuộc.");
                count = 1;
            }
            doc.Regenerate();
            source.Verify(doc, false, true);
            return count;
        }

        sealed class PhysicalState
        {
            readonly ElementId[] elements;
            readonly Edge[] edges;
            readonly Tuple<ElementId, int, XYZ>[] positions;

            PhysicalState(ElementId[] elements, Edge[] edges, Tuple<ElementId, int, XYZ>[] positions)
            {
                this.elements = elements;
                this.edges = edges;
                this.positions = positions;
            }

            internal static PhysicalState Capture(IEnumerable<Element> members, Func<Connector, bool> include = null)
            {
                var list = members.ToArray();
                var selected = new HashSet<ElementId>(list.Select(e => e.Id));
                return new PhysicalState(selected.ToArray(), list.SelectMany(Physical).Where(c => include == null || include(c))
                    .SelectMany(c => Connected(c).Where(n => include == null || include(n)).Select(n => new Edge(c, n))).ToArray(),
                    list.SelectMany(Physical).Select(c => Tuple.Create(c.Owner.Id, c.Id, c.Origin)).ToArray());
            }

            internal void Verify(Document doc, bool ignoreMovingPorts, bool keepAllPositions = false)
            {
                foreach (var id in elements)
                    if (doc.GetElement(id) == null) throw new InvalidOperationException("Revit đã xóa phần tử " + id.Number64() + ".");
                if (keepAllPositions)
                    foreach (var port in positions)
                        if (Refresh(doc, port.Item1, port.Item2).Origin.DistanceTo(port.Item3) > PositionTolerance)
                            throw new InvalidOperationException("Thao tác đã dời đầu nối của phần tử " + port.Item1.Number64() + ".");
                foreach (var edge in edges)
                {
                    var first = Refresh(doc, edge.Owner, edge.Port);
                    var second = Refresh(doc, edge.Other, edge.OtherPort);
                    if (!first.IsConnectedTo(second) || second.Origin.DistanceTo(edge.OtherPoint) > PositionTolerance ||
                        (!ignoreMovingPorts && first.Origin.DistanceTo(edge.Point) > PositionTolerance))
                        throw new InvalidOperationException("Thao tác làm dịch hoặc mất kết nối hiện có tại phần tử " + edge.Owner.Number64() + ".");
                }
            }

            sealed class Edge
            {
                internal readonly ElementId Owner, Other;
                internal readonly int Port, OtherPort;
                internal readonly XYZ Point, OtherPoint;

                internal Edge(Connector a, Connector b)
                {
                    Owner = a.Owner.Id; Port = a.Id; Point = a.Origin;
                    Other = b.Owner.Id; OtherPort = b.Id; OtherPoint = b.Origin;
                }
            }
        }
    }
}
