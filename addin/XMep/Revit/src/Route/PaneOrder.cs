using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Xceed.Wpf.AvalonDock;
using Xceed.Wpf.AvalonDock.Layout;
namespace XMEP.BoLenh {
internal static class PaneOrder {
 internal static string state;
 static double lastBrowser, toolWidth;
 static bool? paired;
 static LayoutAnchorable watched;
 static FrameworkElement target;
 static bool pending;
 internal static int adjustments; internal static void Opening(){paired=null;}
 static void BrowserChanged(object sender,EventArgs e){
   if(target!=null && target.IsVisible)Schedule(target);
 }
 internal static void Attach(FrameworkElement panel){
   panel.Loaded+=(s,e)=>Schedule(panel);
   panel.IsVisibleChanged+=(s,e)=>{
     if(panel.IsVisible)Schedule(panel);
     else paired=null;
   };
   panel.SizeChanged+=(s,e)=>{
     if(e.WidthChanged && panel.IsVisible && paired.HasValue && !pending)Schedule(panel);
   };
 }
 internal static void Schedule(FrameworkElement panel){
   if(pending)return;
   pending=true;
   panel.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
     try{if(panel.IsVisible)Apply(panel);}
     finally{pending=false;}
   }));
 }
 static DockingManager Locate(DependencyObject obj,int depth){
    if(obj==null||depth>12)return null;
    if(obj is DockingManager manager && manager.Layout.RootPanel.Descendents().OfType<LayoutAnchorable>().Any(x=>string.Equals(x.ContentId,"89dc5f71-788b-4c34-850d-82b00c74b257",StringComparison.OrdinalIgnoreCase)))return manager;
    for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++){
      var found=Locate(VisualTreeHelper.GetChild(obj,i),depth+1);
      if(found!=null)return found;
    }
    return null;
 }
 static void Apply(FrameworkElement panel){
  try{
   DependencyObject p=panel;
   while(p!=null&&!(p is DockingManager))p=VisualTreeHelper.GetParent(p);
   var roots=PresentationSource.CurrentSources.Cast<PresentationSource>().Where(x=>x.Dispatcher==panel.Dispatcher&&!x.IsDisposed&&x.RootVisual!=null).Select(x=>x.RootVisual).ToList();
   var m=p as DockingManager??roots.Select(x=>Locate(x,0)).FirstOrDefault(x=>x!=null);
   if(m==null){state="no manager "+string.Join(",",roots.Select(r=>r.GetType().Name).Distinct());return;}
   var root=m.Layout.RootPanel;
   var items=root.Descendents().OfType<LayoutAnchorable>().ToList();
   var ht=items.FirstOrDefault(a=>string.Equals(a.ContentId,"89dc5f71-788b-4c34-850d-82b00c74b257",StringComparison.OrdinalIgnoreCase));
   var pane=ht?.Parent as LayoutAnchorablePane;
   if(pane==null)return;
   if(pane.Parent is LayoutAnchorablePaneGroup group && group.Orientation==System.Windows.Controls.Orientation.Horizontal){
     var doc=root.Children.OfType<LayoutDocumentPaneGroup>().FirstOrDefault();
     if(doc==null||root.Children.IndexOf(group)<=root.Children.IndexOf(doc))return;
     if(pane.Children.Count>1){
       var sibling=pane.Children.FirstOrDefault(a=>a!=ht && (string.Equals(a.ContentId,"A0E2C059-00D2-4C76-91B0-3BC7C6D340B2",StringComparison.OrdinalIgnoreCase)||string.Equals(a.ContentId,"8A36AB57-F45B-4E83-BFA0-FBC3ACF401EF",StringComparison.OrdinalIgnoreCase)));
       if(sibling==null)return;
       var own=new LayoutAnchorablePane();
       group.Children.Insert(0,own);
       try{own.Children.Add(ht);}
       catch{if(!pane.Children.Contains(ht))pane.Children.Add(ht);if(own.Children.Count==0)group.Children.Remove(own);throw;}
       sibling.IsSelected=true;ht.IsSelected=true;
       pane=own;
     }
     var idx=group.Children.IndexOf(pane);
     if(idx>0)group.Children.Move(idx,0);
     var browser=group.Descendents().OfType<LayoutAnchorable>().FirstOrDefault(a=>a.IsVisible && (string.Equals(a.ContentId,"A0E2C059-00D2-4C76-91B0-3BC7C6D340B2",StringComparison.OrdinalIgnoreCase)||string.Equals(a.ContentId,"8A36AB57-F45B-4E83-BFA0-FBC3ACF401EF",StringComparison.OrdinalIgnoreCase)));
     target=panel;
     if(browser!=null&&watched!=browser){
       if(watched!=null)watched.IsVisibleChanged-=BrowserChanged;
       watched=browser;watched.IsVisibleChanged+=BrowserChanged;
     }
     var other=browser?.Parent as LayoutAnchorablePane;
     var visible=group.Descendents().OfType<LayoutAnchorable>().Where(a=>a.IsVisible).Select(a=>a.Parent).Distinct().ToList();
     if(m.ActualWidth>0 && group.DockWidth.IsAbsolute && visible.Count==(other==null?1:2)){
       bool both=other!=null;
       double total=group.DockWidth.Value;

       if(paired==both){
         // Both splitters belong to the user until a pane is added or removed.
         if(!both)toolWidth=total;
         else if(pane.DockWidth.IsStar&&other.DockWidth.IsStar&&other.DockWidth.Value>0){
           double usable=total-m.GridSplitterWidth;
           lastBrowser=usable*other.DockWidth.Value/(pane.DockWidth.Value+other.DockWidth.Value);
           toolWidth=usable-lastBrowser;
         }
       }else{
         if(toolWidth<=0)toolWidth=Math.Max(pane.DockMinWidth,Math.Min(330,Math.Round(m.ActualWidth*.18)));
         if(both&&lastBrowser<=0)lastBrowser=Math.Max(other.DockMinWidth,Math.Min(240,Math.Round(m.ActualWidth*.08)));
         double desired=Math.Max(pane.DockMinWidth,toolWidth);
         double b=both?Math.Max(other.DockMinWidth,lastBrowser):0;
         double width=desired+(both?b+m.GridSplitterWidth:0);
         paired=both;
         adjustments++;

         if(Math.Abs(total-width)>1){
           group.DockWidth=new GridLength(width);
         }

         if(both){
           other.DockWidth=new GridLength(1,GridUnitType.Star);
           pane.DockWidth=new GridLength(desired/b,GridUnitType.Star);
         }
       }
     }
     state="changes="+adjustments+" width="+group.DockWidth+" X-MEP index="+group.Children.IndexOf(pane)+" order="+string.Join("/",group.Descendents().OfType<LayoutAnchorable>().Select(x=>x.ContentId+":"+x.IsVisible+":"+x.IsSelected+":"+((LayoutAnchorablePane)x.Parent).DockWidth));
   }
  }catch(Exception ex){state=ex.Message;}
 }
}}
