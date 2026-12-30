using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.Attributes;
using static XMEP.Issue.Rules;
namespace XMEP.Issue {
public class App:IExternalApplication {
 public Result OnStartup(UIControlledApplication a){
  try{a.CreateRibbonTab("X-MEP");}catch(Autodesk.Revit.Exceptions.ArgumentException){}
  var panel=a.GetRibbonPanels("X-MEP").FirstOrDefault(p=>p.Name=="Hồ sơ")??a.CreateRibbonPanel("X-MEP","Hồ sơ");
  var btn=new PushButtonData("XMEP_Issue929","Phát hành\nbản vẽ",typeof(App).Assembly.Location,typeof(Command).FullName);
  btn.ToolTip="Cập nhật khung tên và xuất PDF, DWG theo tầng";
  var ic=new System.Windows.Media.Imaging.BitmapImage();
  ic.BeginInit(); ic.StreamSource=typeof(App).Assembly.GetManifestResourceStream("issue.png");ic.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;ic.EndInit();ic.Freeze();
  btn.LargeImage=ic;panel.AddItem(btn);return Result.Succeeded;
 }
 public Result OnShutdown(UIControlledApplication a){VerifiedSet.Stop();return Result.Succeeded;}
}
internal sealed class Host:System.Windows.Forms.IWin32Window {public IntPtr Handle{get;} public Host(IntPtr h){Handle=h;}}
public class Row {
 public ViewSheet Sheet;
 public string Group,Block,Floor,SystemName,Sort,CurrentRev,HistoryRev,RevProblem,RevSource,ReadField;
 public bool RevConflict,InitialWec;
 internal string SheetCode,FirstCode,FirstDate,SheetDate;
 internal bool PendingZero=>InitialWec&&(SheetCode!="00"||FirstCode!="00");
 public List<FamilyInstance> Blocks=new List<FamilyInstance>();
 public override string ToString()=>Sheet.SheetNumber+"  "+Sheet.Name;
 public string FloorKey=>Block+" / "+Floor;
}
public class Job {
 public string Paper="A3";
 public bool BlackLines=true;
 internal bool OfferFirst;
 internal VerifiedSet.Delta Changes;
 internal Dictionary<string,VerifiedSet.Source> Sources;
 public List<Row> Items;public string Date,Rev,Project,Folder,DateField,RevField,DwgSetup,PdfSetup;
 public bool Update,PDF,DWG,Preview,Prepare,MergeDwg;
 public int FileCount=>Items.GroupBy(r=>r.Group).Count()*((PDF?1:0)+(DWG&&MergeDwg?1:0))+(DWG&&!MergeDwg?Items.Count:0);public string Warnings;
 public string RootName;internal string Work;
 public Dictionary<string,string> Overrides=new Dictionary<string,string>();
 public string Revision(Row r)=>Overrides.TryGetValue(r.Group,out var value)&&!string.IsNullOrWhiteSpace(value)?value.Trim():Rev;
 public List<Job> ByRevision(){
  return Items.GroupBy(Revision).Select(group=>{
   var copy=(Job)MemberwiseClone();copy.Items=group.ToList();copy.Rev=group.Key;copy.Overrides=new Dictionary<string,string>();return copy;
  }).ToList();
 }
 public string Caption=>Overrides.Count==0?"Rev "+Rev:string.Join("   /   ",Items.GroupBy(r=>r.Group).Select(g=>g.First()).Select(r=>r.Block+" T"+r.Floor+" "+r.SystemName+" · "+Revision(r)));
}
[Transaction(TransactionMode.Manual)]
public class Command:IExternalCommand {
 public Result Execute(ExternalCommandData data,ref string message,ElementSet set){
 try{
  var uid=data.Application.ActiveUIDocument;
  Require(uid!=null&&!uid.Document.IsFamilyDocument,"Mở dự án trước khi phát hành.");
  Document d=uid.Document;
  var org=BrowserOrganization.GetCurrentBrowserOrganizationForSheets(d);
  var map=new FilteredElementCollector(d).OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().ToLookup(x=>x.OwnerViewId);
  var rows=new List<Row>();
  foreach(ViewSheet s in new FilteredElementCollector(d).OfClass(typeof(ViewSheet))){
   if(s.IsPlaceholder||!org.AreFiltersSatisfied(s.Id))continue;
   var path=org.GetFolderItems(s.Id).Select(x=>x.Name).ToArray();
   var p=Parse(path);
   var param=org.SortingParameterId==new ElementId(BuiltInParameter.SHEET_NUMBER)?null:s.Parameters.Cast<Parameter>().FirstOrDefault(x=>x.Id==org.SortingParameterId);
   var value=param?.StorageType==StorageType.String?param.AsString():param?.AsValueString();
   if(org.SortingParameterId==new ElementId(BuiltInParameter.SHEET_NAME))value=s.Name;
   rows.Add(new Row{Sheet=s,Blocks=map[s.Id].ToList(),Sort=Key(value??s.SheetNumber),Group=path.Length>0?string.Join(" / ",path):s.SheetNumber,Block=p?[0]??"",Floor=p?[1]??"",SystemName=p?[2]??""});
  }
  Require(rows.Count>0,"Không có Sheet trong Browser hiện tại.");
  rows=(org.SortingOrder==SortingOrder.Descending?rows.OrderByDescending(r=>r.Sort):rows.OrderBy(r=>r.Sort)).ThenBy(r=>Key(r.Sheet.SheetNumber)).ToList();
  var selection=uid.Selection.GetElementIds();var seed=rows.FirstOrDefault(r=>selection.Contains(r.Sheet.Id))??rows.FirstOrDefault(r=>r.Sheet.Id==d.ActiveView.Id)??rows.FirstOrDefault(r=>r.Block!="")??rows.First();
  using(var ui=new Window(d,rows,seed)){
   var owner=new Host(data.Application.MainWindowHandle);
   while(ui.ShowDialog(owner)==System.Windows.Forms.DialogResult.OK){
    var job=ui.Plan;
    var success=IssueProgress.Execute(d,job,owner.Handle);
    if(success&&!job.Preview)return Result.Succeeded;
    ui.InvalidateIssuedInfo();
   }
  }
  return Result.Succeeded;
 }catch(Exception ex){message=ex.Message;return Result.Failed;}
 }
}
public static class Stamp {
 public const string Issue="Sheet · Ngày phát hành (Revit)", Native="Rev · Revision có sẵn trong Revit";
 public static IEnumerable<string> Fields(Row r){
  foreach(var owner in new Element[]{r.Sheet}.Concat(r.Blocks)){
   foreach(Parameter p in owner.Parameters)
    if(!p.IsReadOnly&&p.StorageType==StorageType.String&&long.TryParse(p.Id.ToString(),out var pid)&&pid>0)
      yield return (owner is ViewSheet?"Sheet · ":"Khung · ")+p.Definition.Name;
  }
 }
 internal static List<Parameter> Get(Row r,string key){
  if(key==Issue)return new List<Parameter>{r.Sheet.get_Parameter(BuiltInParameter.SHEET_ISSUE_DATE)};
  Require(key!=null&&key.Length>8,"Chọn trường ngày và Rev.");
  var list=new List<Parameter>();
  foreach(Element e in key.StartsWith("Sheet")?new Element[]{r.Sheet}:r.Blocks.Cast<Element>()){
   var ps=e.GetParameters(key.Substring(8));
   Require(ps.Count==1,r+" · Thiếu hoặc trùng "+key);list.Add(ps[0]);
  }
  return list;
 }
 public static void Verify(Job j){if(j.Overrides.Count>0){foreach(var sub in j.ByRevision())Verify(sub);return;}if(j.RevField==Wec.Mode){Wec.Verify(j);return;}
  foreach(var r in j.Items){
   Require(r.Blocks.Count>0,r+" · Thiếu khung tên.");
   Require(Get(r,j.DateField).All(p=>p!=null&&p.AsString()==j.Date),r+" · Ngày trên dự án chưa khớp "+j.Date);
   if(j.RevField==Native){
    var id=r.Sheet.GetCurrentRevision();
    Require(id!=null&&id!=ElementId.InvalidElementId&&r.Sheet.GetRevisionNumberOnSheet(id)==j.Rev,r+" · Rev hiện tại chưa khớp "+j.Rev);
   }else Require(Get(r,j.RevField).All(p=>p.AsString()==j.Rev),r+" · Rev trên khung tên chưa khớp "+j.Rev);
  }
 }
 public static void Apply(Document d,Job j,Action<string> log){
  var batches=j.ByRevision();
  if(batches.Count==1){Process(d,batches[0],log,false);return;}
  Validate(d,j);
  using(var tg=new TransactionGroup(d,"X-MEP · Rev riêng theo bộ")){
   Require(tg.Start()==TransactionStatus.Started,"Không thể mở nhóm cập nhật.");
   foreach(var sub in batches)Process(d,sub,log,false);
   Verify(j);
   Require(tg.Assimilate()==TransactionStatus.Committed,"Không xác nhận được các bộ Rev.");
  }
 }
 internal static void Validate(Document d,Job j){
  foreach(var sub in j.ByRevision())Process(d,sub,text=>{},true);
 }
 static void Process(Document d,Job j,Action<string> log,bool checkOnly){
  if(j.RevField==Wec.Mode){Wec.Apply(d,j,log,checkOnly);return;}
  Require(!d.IsReadOnly&&!d.IsModifiable,"Dự án đang khóa hoặc đang trong giao dịch khác.");
  Require(j.DateField!=j.RevField,"Ngày và Rev phải khác trường.");
  var entries=new List<Tuple<Row,Parameter,string>>();
  var revs=new Dictionary<Row,Revision>();
  var old=new Dictionary<Row,List<ElementId>>();
  foreach(var r in j.Items){
   Require(r.Blocks.Count>0,r+" · Thiếu khung tên.");
   foreach(var p in Get(r,j.DateField))entries.Add(Tuple.Create(r,p,j.Date));
   if(j.RevField==Native){
    var matches=Revision.GetAllRevisionIds(d).Select(id=>(Revision)d.GetElement(id)).Where(x=>x.RevisionDate==j.Date).ToList();
    if(RevisionSettings.GetRevisionSettings(d).RevisionNumbering==RevisionNumbering.PerProject)
      matches=matches.Where(x=>x.RevisionNumber==j.Rev).ToList();
    Require(matches.Count==1,"Cần đúng một Revision có sẵn khớp ngày "+j.Date+" và số "+j.Rev+". Hoặc chọn trường Rev của khung tên.");
    revs[r]=matches.Single();old[r]=r.Sheet.GetAllRevisionIds().ToList();
   }else foreach(var p in Get(r,j.RevField))entries.Add(Tuple.Create(r,p,j.Rev));
  }
  foreach(var t in entries){
   var p=t.Item2;
   Require(p!=null&&!p.IsReadOnly&&p.StorageType==StorageType.String&&p.GetAssociatedGlobalParameter()==ElementId.InvalidElementId,t.Item1+" · Tham số bị khóa hoặc liên kết.");
   log(t.Item1+" | "+p.Element.Id+" | "+p.Definition.Name+" | "+p.AsString()+" → "+t.Item3);
  }
  if(checkOnly)return;
  using(var group=new TransactionGroup(d,"X-MEP · Ngày trình và Rev")){
   Require(group.Start()==TransactionStatus.Started,"Không thể bắt đầu cập nhật.");
   using(var tr=new Transaction(d,"Ghi Sheet và khung tên")){
    tr.Start();
    foreach(var t in entries)if(t.Item2.AsString()!=t.Item3)Require(t.Item2.Set(t.Item3),t.Item1+" · Không ghi được "+t.Item2.Definition.Name);
    foreach(var pair in revs){
     var s=pair.Key.Sheet;var ids=s.GetAdditionalRevisionIds().ToList();
     if(!s.GetAllRevisionIds().Contains(pair.Value.Id)){ids.Add(pair.Value.Id);s.SetAdditionalRevisionIds(ids);}
    }
    d.Regenerate();
    Require(tr.Commit()==TransactionStatus.Committed,"Revit từ chối cập nhật.");
   }
   foreach(var t in entries)Require(t.Item2.AsString()==t.Item3,t.Item1+" · Giá trị đọc lại sai.");
   foreach(var pair in revs){
    var s=pair.Key.Sheet;
    Require(s.GetCurrentRevision()==pair.Value.Id&&s.GetRevisionNumberOnSheet(pair.Value.Id)==j.Rev&&!old[pair.Key].Except(s.GetAllRevisionIds()).Any(),pair.Key+" · Sai Rev hoặc mất lịch sử.");
   }
   Verify(j);
   Require(group.Assimilate()==TransactionStatus.Committed,"Không xác nhận được giao dịch.");
  }
 }
}
}
