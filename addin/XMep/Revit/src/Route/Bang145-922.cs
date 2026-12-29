using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.UI;

namespace XMEP.BoLenh
{
    internal sealed class RoutePalette : IExternalEventHandler, IDockablePaneProvider
    {
        const string Title = "X-MEP · Công cụ tuyến MEP";
        static RoutePalette current;
        readonly UserControl panel;
        static readonly DockablePaneId PaneId = new DockablePaneId(new Guid("89dc5f71-788b-4c34-850d-82b00c74b257"));
        readonly FrameworkElement tools;
        readonly TextBlock notice;
        readonly ExternalEvent externalEvent;
        readonly Action<UIDocument, IntPtr, SystemGroup, Operation> run;
        (SystemGroup Group, Operation Command)? queued;
        bool executing;
        bool closed;


        RoutePalette()
        {
            run = Command.Run;
            tools = Dialogs.BuildCommandForm(Queue);
            notice = new TextBlock
            {
                Margin = new Thickness(16, 0, 16, 12),
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(130, 45, 37)),
                Visibility = Visibility.Collapsed
            };
            var body = new DockPanel { VerticalAlignment=VerticalAlignment.Stretch };
            DockPanel.SetDock(notice, Dock.Bottom);
            body.Children.Add(notice);
            body.Children.Add(tools);
            panel = new UserControl { Content=body, Background=new SolidColorBrush(Color.FromRgb(242,246,249)) };
            externalEvent = ExternalEvent.Create(this);
        }

        public void SetupDockablePane(DockablePaneProviderData data)
        {
            data.FrameworkElement = panel;
            PaneOrder.Attach(panel);
            data.InitialState = new DockablePaneState { DockPosition = DockPosition.Right, MinimumWidth = 280 };
            data.VisibleByDefault = false;
        }
        internal static void Register(UIControlledApplication app)
        {
            if(current!=null)return;
            var palette=new RoutePalette();
            try { app.RegisterDockablePane(PaneId,Title,palette);current=palette;app.Idling+=HideRestoredPane; }
            catch { palette.externalEvent.Dispose();throw; }
        }
        static Window floating;
        static RoutePalette fallback;
        internal static void Show(UIApplication ui)
        {
            if(current!=null && DockablePane.PaneExists(PaneId))
            {
                try
                {
                    ui.Idling-=HideRestoredPane;
                    var pane=ui.GetDockablePane(PaneId);
                    if(!pane.IsShown()){
                        current.ShowNotice(null);
                        if(current.tools is Border frame && frame.Child is TabControl tabs)tabs.SelectedIndex=0;

                        PaneOrder.Opening();pane.Show();
                    }
                    PaneOrder.Schedule(current.panel);
                    floating?.Close();
                    return;
                }
                catch(Autodesk.Revit.Exceptions.ArgumentException) { }
                catch(Autodesk.Revit.Exceptions.InvalidOperationException) { }
            }
            if(floating!=null)
            {
                if(floating.WindowState==WindowState.Minimized)floating.WindowState=WindowState.Normal;
                return;
            }
            var temp=new RoutePalette();
            try
            {
                var w=new Window { Title=Title+" · Bảng nổi", Content=temp.panel, Width=424,
                    Height=Math.Min(680,SystemParameters.WorkArea.Height-24),
                    ResizeMode=ResizeMode.CanMinimize, ShowActivated=false,ShowInTaskbar=false,
                    WindowStartupLocation=WindowStartupLocation.CenterOwner };
                new System.Windows.Interop.WindowInteropHelper(w).Owner=ui.MainWindowHandle;
                w.Closing+=(s,e)=>e.Cancel=temp.executing;
                w.Closed+=(s,e)=>{floating=null;fallback=null;temp.DisposeHandler();};
                w.Show();
                floating=w;fallback=temp;
            }
            catch { temp.DisposeHandler();throw; }
        }
        void DisposeHandler()
        {
            if(closed)return;
            closed=true;
            queued=null;
            externalEvent.Dispose();
        }
        static void HideRestoredPane(object sender,Autodesk.Revit.UI.Events.IdlingEventArgs e)
        {
            var ui=sender as UIApplication;
            if(ui==null || current==null || !DockablePane.PaneExists(PaneId))return;
            var pane=ui.GetDockablePane(PaneId);
            if(pane.IsShown())pane.Hide();
            if(ui.ActiveUIDocument!=null)ui.Idling-=HideRestoredPane;
        }
        internal static void Close(UIControlledApplication app)
        {
            app.Idling-=HideRestoredPane;
            floating?.Close();
            current?.DisposeHandler();
            current=null;
        }
        FireInput fire; void Queue(SystemGroup group, Operation command)
        {
            if (closed || executing || queued.HasValue) return;
            queued = (group, command);fire=FirePanel.Pending;
            SetBusy(true);
            ShowNotice(null);
            try
            {
                var result = externalEvent.Raise();
                if (result == ExternalEventRequest.Accepted || result == ExternalEventRequest.Pending) return;
                ShowNotice("Revit đang bận. Bấm lại lệnh khi thao tác hiện tại kết thúc.");
            }
            catch (Exception ex)
            {
                ShowNotice(ex.Message);
            }
            queued = null;
            SetBusy(false);
        }

        public void Execute(UIApplication app)
        {
            if (closed || !queued.HasValue) return;
            var selection = queued.Value;
            queued = null;
            executing = true;
            try
            {
                var ui = app.ActiveUIDocument;
                if (ui == null || ui.Document.IsFamilyDocument)
                {
                    ShowNotice("Mở một view của dự án Revit để dùng lệnh.");
                    return;
                }
                if(selection.Group==SystemGroup.Pipe && Plumbing.Is(selection.Command)){int id=(int)selection.Command-1000;
 if(id>=39&&id<=44){Cold.Run(app,id,ShowNotice);return;}if(Drain.Handles(id)){
 if(id==1){new Drain(ui.Document).SlopeTool(app,ShowNotice);return;} ShowNotice(Drain.Hint(id));
 try{new Drain(ui.Document).Run(app,id);}
 catch(Autodesk.Revit.Exceptions.OperationCanceledException){ShowNotice(null);}
 catch(Exception err){ShowNotice("X-MEP · "+Plumbing.Row(selection.Command)[1]+" · "+err.Message);}
 return;}
 try{new Drain(ui.Document).NativeRun(app,id,m=>ShowNotice(Plumbing.Row(selection.Command)[1]+" · "+m));}
catch(Autodesk.Revit.Exceptions.OperationCanceledException){ShowNotice(null);}
catch(Exception err){ShowNotice(Plumbing.Row(selection.Command)[1]+" · "+err.Message);}
return;}
                if(selection.Group==SystemGroup.Fire && (int)selection.Command>=2000 && (int)selection.Command<2022){if(fire==null||fire.Code!=(int)selection.Command-2000)throw new InvalidOperationException("Chọn lại kiểu nối.");ShowNotice(Command.FireRun(ui,fire));return;}run(ui, app.MainWindowHandle, selection.Group, selection.Command);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { }
            catch (OperationCanceledException) { }
            catch (Exception ex) { ShowNotice(ex.Message); }
            finally
            {
                executing=false;SetBusy(false);
            }
        }

        void SetBusy(bool busy)
        {
            if(!busy)CommandTiles.Mark(null);tools.IsEnabled = !busy;
            panel.Cursor = busy ? System.Windows.Input.Cursors.Wait : null;
        }

        void ShowNotice(string text)
        {
            notice.Text = text ?? "";
            notice.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        public string GetName() => Title;
    }
}
