using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace XMEP.DimMEP
{
    internal sealed class CenterGuideUpdater : IUpdater
    {
        static readonly Guid BindingSchemaId=new Guid("c088c19d-8055-4416-b5f6-4acf0623ccc2");
        static readonly Guid WatchId=new Guid("ed170a4c-3c19-4522-ad93-7ae62ca5ea1b");
        const string OldMarker="XMEP_TDC_CENTER:";
        const double PositionTolerance=.01/Chain.Mm;
        readonly UpdaterId id;

        CenterGuideUpdater(AddInId addIn){id=new UpdaterId(addIn,WatchId);}

        internal static UpdaterId Register(AddInId addIn)
        {
            var updater=new CenterGuideUpdater(addIn);
            if(!UpdaterRegistry.IsUpdaterRegistered(updater.id))
            {
                UpdaterRegistry.RegisterUpdater(updater,true);
                var fittings=new ElementMulticategoryFilter(new List<BuiltInCategory>{BuiltInCategory.OST_DuctFitting,BuiltInCategory.OST_Sprinklers,BuiltInCategory.OST_DuctCurves});
                UpdaterRegistry.AddTrigger(updater.id,fittings,Element.GetChangeTypeGeometry());
                UpdaterRegistry.AddTrigger(updater.id,fittings,Element.GetChangeTypeElementDeletion());
            }
            return updater.id;
        }

        public UpdaterId GetUpdaterId(){return id;}
        public ChangePriority GetChangePriority(){return ChangePriority.Annotations;}
        public string GetUpdaterName(){return "X-MEP cập nhật mốc tâm TDC";}
        public string GetAdditionalInformation(){return "Giữ dim phủ bì tại tâm đầu nối thật của phần tử TDC.";}

        public void Execute(UpdaterData data)
        { RefreshEnds(data);
            var schema=Schema.Lookup(BindingSchemaId);
            if(schema==null)return;
            var doc=data.GetDocument();
            var changed=new HashSet<ElementId>(data.GetModifiedElementIds());
            changed.UnionWith(data.GetDeletedElementIds());
            if(changed.Count==0)return;
            var field=schema.GetField("Joint");
            var guides=new FilteredElementCollector(doc).OfClass(typeof(CurveElement))
                .WherePasses(new ExtensibleStorageFilter(BindingSchemaId)).OfType<DetailCurve>().ToArray();
            foreach(var guide in guides)
            {
                var binding=guide.GetEntity(schema);
                if(!binding.IsValid())continue;
                var jointId=binding.Get<ElementId>(field);
                if(!changed.Contains(jointId))continue;
                RefreshGuide(doc,guide,jointId);
            }
        }

        internal static readonly Guid EndSchema=new Guid("5cf47767-55be-41ce-b8e9-dac9262c815b");
        internal static void BindEnd(DetailCurve g,ElementId owner,int side){
            var schema=Schema.Lookup(EndSchema);
            if(schema==null){
                var b=new SchemaBuilder(EndSchema);b.SetSchemaName("XMEPProjectedDuctEnd");
                b.AddSimpleField("Owner",typeof(ElementId));b.AddSimpleField("End",typeof(int));schema=b.Finish();
            }
            var entity=new Entity(schema);entity.Set("Owner",owner);entity.Set("End",side);g.SetEntity(entity);
        }
        static void RefreshEnds(UpdaterData data){
            var schema=Schema.Lookup(EndSchema);if(schema==null)return;
            var doc=data.GetDocument();var changed=new HashSet<ElementId>(data.GetModifiedElementIds());
            changed.UnionWith(data.GetDeletedElementIds());if(changed.Count==0)return;
            foreach(var g in new FilteredElementCollector(doc).OfClass(typeof(CurveElement)).WherePasses(new ExtensibleStorageFilter(EndSchema)).OfType<DetailCurve>().ToList()){
                var e=g.GetEntity(schema);var id=e.Get<ElementId>("Owner");if(!changed.Contains(id))continue;
                var duct=doc.GetElement(id) as MEPCurve;
                if(duct==null){doc.Delete(g.Id);continue;}
                var axis=Marks.Axis(duct);var line=g.GeometryCurve as Line;var v=doc.GetElement(g.OwnerViewId) as View;
                if(axis==null||line==null||v==null)continue;
                var n=v.ViewDirection.CrossProduct(axis.Direction);if(n.GetLength()<1e-8){doc.Delete(g.Id);continue;}
                var p=line.Evaluate(.5,true);var shift=InPlane(v,axis.GetEndPoint(e.Get<int>("End"))-p);
                n=n.Normalize();if(n.DotProduct(line.Direction)<0)n=-n;
                if(n.DotProduct(line.Direction)>.999999999){if(shift.GetLength()>PositionTolerance)ElementTransformUtils.MoveElement(doc,g.Id,shift);}
                else g.SetGeometryCurve(Line.CreateBound(p+shift-n*line.Length/2,p+shift+n*line.Length/2),true);
            }
        }
        internal static void Bind(DetailCurve guide,ElementId jointId)
        {
            var schema=Schema.Lookup(BindingSchemaId);
            if(schema==null)
            {
                var builder=new SchemaBuilder(BindingSchemaId);
                builder.SetSchemaName("XMEPTdcCenterGuide");
                builder.AddSimpleField("Joint",typeof(ElementId));
                schema=builder.Finish();
            }
            var entity=new Entity(schema);
            entity.Set(schema.GetField("Joint"),jointId);
            guide.SetEntity(entity);
        }

        static void RefreshGuide(Document doc,DetailCurve guide,ElementId jointId)
        {
            var joint=doc.GetElement(jointId) as FamilyInstance;
            var view=doc.GetElement(guide.OwnerViewId) as View;
            var line=guide.GeometryCurve as Line;
            if(view==null || line==null)return;
            if(joint!=null && joint.Category.Id==new ElementId(BuiltInCategory.OST_Sprinklers)){
                var delta=InPlane(view,joint.GetTransform().Origin-line.Evaluate(.5,true));
                if(delta.GetLength()>PositionTolerance)ElementTransformUtils.MoveElement(doc,guide.Id,delta);
                return;
            }
            var ports=joint==null?new Connector[0]:Marks.EndConnectors(joint)
                .Where(c=>c.ConnectorType==ConnectorType.End).ToArray();
            if(ports.Length!=2)
            {
                // Revit updates or removes dimensions whose referenced model element was removed.
                doc.Delete(guide.Id);
                return;
            }
            var center=(ports[0].Origin+ports[1].Origin)/2;
            // DetailCurve nằm trên mặt phẳng riêng của view, có thể lệch cao độ so với View.Origin.
            var current=line.Evaluate(.5,true);
            var target=current+InPlane(view,center-current);
            var transverse=view.ViewDirection.CrossProduct(ports[0].CoordinateSystem.BasisZ);
            if(transverse.GetLength()<1e-8)
            {
                doc.Delete(guide.Id);
                return;
            }
            transverse=transverse.Normalize();
            var shift=target-current;
            if(Math.Abs(transverse.DotProduct(line.Direction))>.999999999)
            {
                if(shift.GetLength()>PositionTolerance)ElementTransformUtils.MoveElement(doc,guide.Id,shift);
                return;
            }
            if(transverse.DotProduct(line.Direction)<0)transverse=-transverse;
            var half=transverse*(line.Length/2);
            guide.SetGeometryCurve(Line.CreateBound(target-half,target+half),true);
        }

        static XYZ InPlane(View view,XYZ vector)
        {
            return vector-view.ViewDirection*vector.DotProduct(view.ViewDirection);
        }

        internal static void DocumentOpened(object sender,DocumentOpenedEventArgs args)
        {
            Migrate(args.Document);
        }

        internal static int Migrate(Document doc)
        {
            if(doc.IsFamilyDocument || doc.IsReadOnly || doc.IsModifiable)return 0;
            var dimSchema=Schema.Lookup(NativeDimensions.StorageId);
            if(dimSchema==null)return 0;
            var guideSchema=Schema.Lookup(BindingSchemaId);
            var found=new Dictionary<ElementId,ElementId>();
            var dims=new FilteredElementCollector(doc).OfClass(typeof(Dimension))
                .WherePasses(new ExtensibleStorageFilter(NativeDimensions.StorageId)).Cast<Dimension>();
            foreach(var dim in dims)
            {
                var view=doc.GetElement(dim.OwnerViewId) as View;
                if(view==null)continue;
                var signature=dim.GetEntity(dimSchema).Get<string>("Marks");
                if(string.IsNullOrEmpty(signature) || signature.IndexOf(OldMarker,StringComparison.Ordinal)<0)continue;
                var previous=signature.Split('\n').Select(key=>ReadOldCenter(doc,key)).Where(value=>value!=null).ToArray();
                if(previous.Length==0)continue;
                foreach(var guide in dim.References.Cast<Reference>().Select(r=>doc.GetElement(r.ElementId)).OfType<DetailCurve>())
                {
                    if(found.ContainsKey(guide.Id) || !guide.IsHidden(view) ||
                        (guideSchema!=null && guide.GetEntity(guideSchema).IsValid()))continue;
                    var midpoint=guide.GeometryCurve.Evaluate(.5,true);
                    var same=previous.Where(m=>InPlane(view,m.Item2-midpoint).GetLength()<PositionTolerance).ToArray();
                    if(same.Length==1)found.Add(guide.Id,same[0].Item1);
                }
            }
            if(found.Count==0)return 0;
            using(var tx=new Transaction(doc,"X-MEP liên kết dim TDC cũ với mối nối"))
            {
                tx.Start();
                try
                {
                    foreach(var pair in found)
                    {
                        var guide=(DetailCurve)doc.GetElement(pair.Key);
                        Bind(guide,pair.Value);
                        RefreshGuide(doc,guide,pair.Value);
                    }
                    return tx.Commit()==TransactionStatus.Committed?found.Count:0;
                }
                finally{if(tx.GetStatus()==TransactionStatus.Started)tx.RollBack();}
            }
        }

        static Tuple<ElementId,XYZ> ReadOldCenter(Document doc,string key)
        {
            if(!key.StartsWith(OldMarker,StringComparison.Ordinal))return null;
            int stop=key.IndexOf(':',OldMarker.Length);
            if(stop<0)return null;
            var joint=doc.GetElement(key.Substring(OldMarker.Length,stop-OldMarker.Length)) as FamilyInstance;
            if(joint==null)return null;
            var values=key.Substring(stop+1).Trim('(',')').Split(',');
            double x,y,z;
            if(values.Length!=3 ||
                !double.TryParse(values[0],NumberStyles.Float,CultureInfo.InvariantCulture,out x) ||
                !double.TryParse(values[1],NumberStyles.Float,CultureInfo.InvariantCulture,out y) ||
                !double.TryParse(values[2],NumberStyles.Float,CultureInfo.InvariantCulture,out z))return null;
            return Tuple.Create(joint.Id,new XYZ(x,y,z));
        }
    }
}
