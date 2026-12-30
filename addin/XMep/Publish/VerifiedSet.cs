using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using static XMEP.Issue.Rules;

namespace XMEP.Issue {
 // Small in-session cache. Check the same document, ordered sheets, options and files every time.
 // This class is called on the Revit API thread. No deferred document or element access.
 internal static class VerifiedSet {

  internal sealed class Settings {
   internal HashSet<string> Ids;
   internal DateTime Date;
   internal string Project,Rev,DateField,RevField,PdfSetup,DwgSetup,Folder;
   internal bool Update,Pdf,Dwg,MergeDwg;
   internal string Paper;
   internal bool BlackLines;
   internal Dictionary<string,string> Overrides;
   internal Settings(Job j){
    Paper=j.Paper;
    BlackLines=j.BlackLines;
    Ids=new HashSet<string>(j.Items.Select(r=>r.Sheet.UniqueId));
    Date=DateTime.ParseExact(j.Date,"dd/MM/yyyy",System.Globalization.CultureInfo.InvariantCulture);
    Project=j.Project;Rev=j.Rev;DateField=j.DateField;RevField=j.RevField;Folder=j.Folder;
    Update=j.Update;Pdf=j.PDF;Dwg=j.DWG;MergeDwg=j.MergeDwg;PdfSetup=j.PdfSetup;DwgSetup=j.DwgSetup;
    Overrides=new Dictionary<string,string>(j.Overrides);
   }
  }
  internal static Settings Recent(Document d){
   Prune();return records.FirstOrDefault(v=>v.Host.Equals(d))?.Plan;
  }
  internal sealed class Source {
   readonly Dictionary<string,string> images;
   readonly string raw,digest;
   internal Source(string dwg,string folder){
    raw=dwg;digest=Hash(dwg);
    images=Directory.GetFiles(folder).Where(Distribution.Asset).ToDictionary(p=>p,p=>Hash(p));
   }
   internal bool Intact()=>File.Exists(raw)&&Hash(raw)==digest&&images.All(f=>File.Exists(f.Key)&&Hash(f.Key)==f.Value);
   internal void CopyTo(string folder,string target){
    File.Copy(raw,target);
    Require(Hash(target)==digest,"Dữ liệu DWG tạm đã thay đổi.");
    foreach(var kv in images){
     var path=Path.Combine(folder,Path.GetFileName(kv.Key));
     File.Copy(kv.Key,path);Require(Hash(path)==kv.Value,"Ảnh DWG đã thay đổi.");
    }
   }
  }
  internal sealed class Delta {
   internal HashSet<string> Dirty;
   internal string Stage;
   internal Dictionary<string,Source> Raw;
   internal bool PaperOnly,LayerWarning,ScaleWarning;
   internal Dictionary<string,string> Hashes;
   internal bool Needs(Row row)=>Dirty.Contains(row.Sheet.UniqueId);
  }
  sealed class Record {
   internal bool PaperOnly=true;
   internal HashSet<long> PlainNotes=new HashSet<long>();
   internal Settings Plan;
   internal HashSet<string> Dirty=new HashSet<string>();
   internal Dictionary<long,HashSet<string>> Places=new Dictionary<long,HashSet<string>>();
   internal Dictionary<long,long> Notes=new Dictionary<long,long>();
   internal Dictionary<string,Source> Raw;
   internal void Index(Document d,Job j){
    Plan=new Settings(j);Raw=j.Sources;
    foreach(var row in j.Items){
     foreach(var id in row.Sheet.GetAllPlacedViews().Concat(new[]{row.Sheet.Id})){
      var view=d.GetElement(id) as View;
      if(view==null)continue;
      var primary=view.GetPrimaryViewId();
      long family=primary==ElementId.InvalidElementId?id.Value:primary.Value;
      if(!Places.TryGetValue(family,out var uses))Places[family]=uses=new HashSet<string>();
      uses.Add(row.Sheet.UniqueId);
     }
    }
    foreach(TextNote note in new FilteredElementCollector(d).OfClass(typeof(TextNote))){
     var id=note.OwnerViewId;
     if(Places.ContainsKey(id.Value)){
      Notes[note.Id.Value]=id.Value;
      if(note.LeaderCount==0&&d.GetElement(id) is ViewSheet)PlainNotes.Add(note.Id.Value);
     }
    }
   }

   internal Document Host;
   internal List<string> Keys;
   internal Dictionary<string,string> Hashes;
   internal DateTime Recorded;
   internal string Stage;
   internal bool LayerWarning,ScaleWarning;
  }
  static readonly List<Record> records=new List<Record>();
  static Record last;
  static string reset="Chưa có bộ đã chuẩn bị.";
  static void Prune(){
   var now=DateTime.UtcNow;
   if(records.RemoveAll(v=>!v.Host.IsValidObject||v.Recorded>now||(now-v.Recorded).TotalMinutes>30)>0)reset="Hết thời gian dùng lại 30 phút.";
   last=records.FirstOrDefault();
  }
  static Autodesk.Revit.ApplicationServices.Application owner;
  internal static void Clear(string reason="Mô hình hoặc dữ liệu dùng chung đã thay đổi."){records.Clear();last=null;reset=reason;}
  // Only attribute genuinely view-owned drafting changes. Global edits must invalidate the whole set.
  static void Changed(object sender,DocumentChangedEventArgs ev){
   try{
    Prune();
    foreach(var rec in records.ToArray()){
     if(records.Count==0)return;
     Track(rec,ev);
    }
   }catch{Clear();}
  }
  static void Track(Record rec,DocumentChangedEventArgs ev){
   try{
    var d=ev.GetDocument();if(!rec.Host.Equals(d)){if(!d.IsFamilyDocument)Clear();return;}
    void Mark(long id){
     if(rec.Places.TryGetValue(id,out var targets))rec.Dirty.UnionWith(targets);
    }
    var changed=ev.GetAddedElementIds().Concat(ev.GetModifiedElementIds()).Distinct().ToList();
    var deleted=ev.GetDeletedElementIds();
    if(changed.Count+deleted.Count==0){Clear();return;}
    foreach(var id in deleted){
     if(!rec.Notes.TryGetValue(id.Value,out var old)){Clear();return;}
     if(!rec.PlainNotes.Remove(id.Value))rec.PaperOnly=false;
     Mark(old);rec.Notes.Remove(id.Value);
    }
    foreach(var id in changed){
     var e=d.GetElement(id);
     if(e==null){Clear();return;}
     // A sheet outside the selection may still be listed in the drawing index.
     // Likewise, a changed title block may have fields shown on other sheets.
     if(e is ViewSheet){Clear("Sheet hoặc danh mục có thay đổi.");return;}
     bool frame=e is FamilyInstance&&e.Category?.Id.Value==(long)BuiltInCategory.OST_TitleBlocks;
     if(e is RevitLinkInstance||e is RevitLinkType||e is ImportInstance||e is CADLinkType){Clear("Liên kết đã thay đổi.");return;}
     if(frame||!(e is TextNote||e is DetailCurve||e is IndependentTag||e is Dimension||e is Viewport)){
      Clear();return;
     }
     if(!(d.GetElement(e.OwnerViewId) is View view)){Clear();return;}
     if(view is ViewSheet && e is Viewport){Clear();return;}
     if(!(view is ViewSheet&&e is TextNote note&&note.LeaderCount==0&&
       (rec.PlainNotes.Contains(id.Value)||ev.GetAddedElementIds().Contains(id))))rec.PaperOnly=false;
     else rec.PlainNotes.Add(id.Value);
     var key=view.GetPrimaryViewId();
     if(key==ElementId.InvalidElementId)key=view.Id;
     if(rec.Notes.TryGetValue(id.Value,out var prior))Mark(prior);
     if(e is TextNote)rec.Notes[id.Value]=key.Value;
     Mark(key.Value);
    }
   }catch{Clear();}
  }
  static void Closing(object sender,DocumentClosingEventArgs e){
   // WEC checks may close temporary copies of title block families.
   if(last!=null&&!e.Document.IsFamilyDocument)Clear();
  }
  static void Listen(Document d){
   if(owner!=null)return;
   d.Application.DocumentChanged+=Changed;
   try{d.Application.DocumentClosing+=Closing;}
   catch{d.Application.DocumentChanged-=Changed;throw;}
   owner=d.Application;
  }
  internal static void Stop(){
   Clear();
   if(owner==null)return;
   if(owner.IsValidObject){owner.DocumentChanged-=Changed;owner.DocumentClosing-=Closing;}
   owner=null;
  }
  static List<string> Key(Document d,Job j,IEnumerable<string> names){
   if(j.Preview||d.IsModifiable||j.Items.Any(r=>r.Blocks.Count!=1))return null;
   var k=new List<string>{
    DateTime.Today.Ticks.ToString(),d.Title,d.PathName,j.Project,j.Date,j.Rev,j.DateField,j.RevField,
    j.PDF.ToString(),j.DWG.ToString(),j.MergeDwg.ToString(),j.PdfSetup,j.DwgSetup,j.Paper,j.BlackLines.ToString()
   };
   k.AddRange(names);
   foreach(var r in j.Items){
    if(r.Sheet.IsTemporaryHideIsolateActive())return null;
    k.AddRange(new[]{r.Group,r.Block,r.Floor,r.SystemName,r.Sheet.UniqueId,r.Sheet.VersionGuid.ToString(),
     r.Sheet.Name,r.Sheet.SheetNumber,r.Blocks[0].UniqueId,r.Blocks[0].VersionGuid.ToString(),
     r.Blocks[0].Symbol.FamilyName,r.Blocks[0].Symbol.VersionGuid.ToString(),j.Revision(r)});
   }
   if(d.IsWorkshared)using(var sets=new FilteredWorksetCollector(d)){
    foreach(var w in sets.OfKind(WorksetKind.UserWorkset).OrderBy(w=>w.Id.IntegerValue))k.Add(w.Id+"|"+w.IsOpen);
   }
   foreach(var id in ExternalFileUtils.GetAllExternalFileReferences(d).OrderBy(x=>x.Value)){
    var e=d.GetElement(id);using(var x=e.GetExternalFileReference()){
     k.Add(e.UniqueId+"|"+e.VersionGuid+"|"+x.GetLinkedFileStatus());
    }
   }
   if(j.DWG)foreach(var path in new[]{DwgPack.Plugin,DwgPack.Cad}){
    var f=new FileInfo(path);k.Add(path);k.Add(f.Length+"|"+f.LastWriteTimeUtc.Ticks);
   }
   return k;
  }
  internal static string Hash(string path){
   using(var fs=File.OpenRead(path))using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(fs));
  }
  internal static void Remember(Document d,Job j,string stage,IEnumerable<string> names,bool layer,bool scale,Action<string> log){
   if(j.Preview)return;
   Prune();
   try{
    var key=Key(d,j,names);if(key==null)return;
    Listen(d);
    var files=Distribution.Inputs(stage,names);
    var hashes=files.ToDictionary(f=>f,f=>Hash(Path.Combine(stage,f)),StringComparer.OrdinalIgnoreCase);
    last=new Record{Keys=key,Host=d,Stage=stage,Recorded=DateTime.UtcNow,Hashes=hashes,LayerWarning=layer,ScaleWarning=scale};
    last.Index(d,j);
    records.RemoveAll(p=>p.Host.Equals(d)&&p.Keys.SequenceEqual(key));
    records.Insert(0,last);
    if(records.Count>5)records.RemoveRange(5,records.Count-5);
    log("R7 VERIFIED "+files.Count+" SHA256 sets="+records.Count);
   }catch(Exception ex){Clear();log("R7 no reuse · "+ex.Message);}
  }
  static Record Find(Document d,Job j,IEnumerable<string> names,out string why){
   Prune();why=reset;
   var active=records.Where(r=>r.Host.Equals(d)).ToList();
   if(active.Count==0)return null;
   var key=Key(d,j,names);
   if(key==null){why="Không đủ dữ liệu để xác minh bộ cũ.";return null;}
   var hit=active.FirstOrDefault(r=>r.Keys.SequenceEqual(key));
   if(hit==null){why="Khác phạm vi, ngày, Rev, mẫu xuất hoặc trạng thái liên kết.";return null;}
   // Keeping a verified frame may reuse a stamped set. A Keep result never authorizes writing.
   if(j.Update&&!hit.Plan.Update){why="Cần ghi và xác minh khung tên trước.";return null;}
   why=hit.Dirty.Count>0?"Nội dung trên Sheet đã đổi.":"Đối chiếu tệp khi xuất.";
   return hit;
  }
  internal static bool Matches(Document d,Job j,IEnumerable<string> names)=>Find(d,j,names,out _)!=null;
  internal static string Estimate(Document d,Job j){
   var paths=new List<string>();
   foreach(var g in j.Items.GroupBy(x=>x.Group))
    foreach(var kind in new[]{j.PDF?"PDF":"",j.DWG?"DWG":""}.Where(s=>s!=""))
     foreach(var part in Distribution.Parts(g,kind,j.MergeDwg))paths.Add(Distribution.Leaf(j.Items,part[0],kind,j.MergeDwg));
   var hit=Find(d,j,paths,out var why);
   int n=hit?.Dirty.Count??j.Items.Count;
   return "Dự kiến xuất lại "+n+"/"+j.Items.Count+" Sheet. "+why+(j.DWG?" DWG không kèm ảnh rời.":"");
  }
  internal static bool TryStage(Document d,Job j,Dictionary<string,List<Row>> jobs,string stage,Action<string> log,out string notes){
   notes="";
   if(j.Preview)return false;
   Record v;
   try{
    v=Find(d,j,jobs.Keys,out var why);
    if(v==null){log("X-MEP "+Rules.ProductVersion+" FULL "+why);return false;}
    records.Remove(v);records.Insert(0,v);last=v;
    if(j.Update){Stamp.Validate(d,j);Stamp.Verify(j);}
    else if(v.Plan.Update){
     Stamp.Verify(j);
     log("X-MEP "+Rules.ProductVersion+" VERIFIED WRITE_TO_KEEP · "+j.Items.Count+" Sheet");
    }
    if(v!=last)return false;
    Require((File.GetAttributes(v.Stage)&FileAttributes.ReparsePoint)==0,"Thư mục làm việc đã thay đổi.");
    var inputs=Distribution.Inputs(v.Stage,jobs.Keys);
    Require(inputs.Count==v.Hashes.Count&&inputs.All(v.Hashes.ContainsKey),"Danh sách tệp đã thay đổi.");
    foreach(var f in inputs){
     Distribution.SafePath(v.Stage,f);
     Require(Hash(Path.Combine(v.Stage,f))==v.Hashes[f],"Tệp đã thay đổi "+f);
    }
    foreach(var pair in jobs.Where(p=>p.Key.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)))Pdf.Verify(Path.Combine(v.Stage,pair.Key),pair.Value.Count,j.Paper);
    if(v!=last)return false;
    if(v.Dirty.Count!=0){
     var dirty=new HashSet<string>(v.Dirty);
     if(j.DWG&&j.MergeDwg)foreach(var r in j.Items){
      var uid=r.Sheet.UniqueId;
      if(!dirty.Contains(uid)&&(!v.Raw.TryGetValue(uid,out var raw)||!raw.Intact()))dirty.Add(uid);
     }
     j.Changes=new Delta{Dirty=dirty,Stage=v.Stage,Raw=v.Raw,Hashes=v.Hashes,LayerWarning=v.LayerWarning,ScaleWarning=v.ScaleWarning,PaperOnly=v.PaperOnly&&dirty.Count==v.Dirty.Count};
     log("X-MEP "+Rules.ProductVersion+" DELTA "+dirty.Count+"/"+j.Items.Count+" "+string.Join(", ",j.Items.Where(r=>dirty.Contains(r.Sheet.UniqueId)).Select(r=>r.Sheet.SheetNumber)));
     return false;
    }
   }catch(Exception ex){Clear();log("R7 MISS · "+ex.Message);return false;}
   // The output directory is still untouched. Any interrupted copy fails closed.
   Distribution.Deliver(v.Stage,stage,jobs.Keys);
   VerifyCopies(stage);
   if(v.LayerWarning)notes+="\nKiểm tra cảnh báo Layer tại "+Path.GetDirectoryName(v.Stage);
   if(j.Paper!=PrintSpec.Native)notes+="\n"+j.Paper+" · In vừa trang, không đo tỷ lệ trên bản in.";
   if(v.ScaleWarning)notes+="\nMẫu PDF chưa bảo đảm in đúng tỷ lệ. Xem cảnh báo trước khi phát hành.";
   log("R7 REUSE · "+v.Stage+" · "+v.Hashes.Count+" SHA256");
   return true;
  }
  internal static void VerifyCopies(string stage){
   var v=last;Require(v!=null,"Dự án thay đổi trong khi xuất.");
   foreach(var pair in v.Hashes){
    Distribution.SafePath(stage,pair.Key);
    Require(Hash(Path.Combine(stage,pair.Key))==pair.Value,"Nội dung khác bản đã kiểm tra "+pair.Key);
   }
  }
 }
}
