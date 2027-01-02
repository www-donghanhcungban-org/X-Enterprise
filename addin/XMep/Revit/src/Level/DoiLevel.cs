using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using ComboBox = System.Windows.Controls.ComboBox;
using System.Windows.Interop;
using XamlReader = System.Windows.Markup.XamlReader;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;
using Visibility = System.Windows.Visibility;
using System.Windows.Threading;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;


namespace XMEP.DoiLevel
{
    public sealed class App : IExternalApplication
    {
        public Result OnStartup(UIControlledApplication app)
        {
            app.ControlledApplication.DocumentChanged += Rebase.InvalidatePreparedPlan;
            const string tab = "X-MEP";
            const string panelName = "Cao độ";
            try { app.CreateRibbonTab(tab); }
            catch (Autodesk.Revit.Exceptions.ArgumentException) { }
            var panel = app.GetRibbonPanels(tab).FirstOrDefault(p => p.Name == "Dựng & đổi kiểu") ??
                        app.GetRibbonPanels(tab).FirstOrDefault(p => p.Name == panelName) ??
                        app.CreateRibbonPanel(tab, panelName);
            var type = typeof(Command);
            if (!panel.GetItems().Any(i => i.Name == type.FullName))
                panel.AddItem(new PushButtonData(type.FullName, "Đổi Level\nMEP", type.Assembly.Location, type.FullName)
                {
                    ToolTip = "Đổi Reference Level theo tầng đích, kiểm giữ nguyên hình học và kết nối.",
                    Image = LevelIcon.Create(16),
                    LargeImage = LevelIcon.Create(32)
                });
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            SelectionSession.CloseCurrent();
            app.ControlledApplication.DocumentChanged -= Rebase.InvalidatePreparedPlan;
            return Result.Succeeded;
        }
    }

    public static class LevelIcon
    {
        public static BitmapSource Create(int size)
        {
            var visual = new DrawingVisual();
            double scale = size / 32.0;
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(scale, scale));
                dc.DrawRoundedRectangle(Brush(0x273642), Line(0x5A7180, 1), new Rect(1, 1, 30, 30), 6, 6);

                var datum = Line(0xA5BCCA, 1.5);
                dc.DrawLine(datum, new System.Windows.Point(12, 8), new System.Windows.Point(20, 8));
                dc.DrawLine(datum, new System.Windows.Point(12, 24), new System.Windows.Point(20, 24));

                dc.DrawRoundedRectangle(Brush(0x79BFDE), Line(0xC5EBFB, 1), new Rect(11.5, 12, 9, 8), 1.5, 1.5);
                dc.DrawLine(Line(0x355A70, 1.2), new System.Windows.Point(16, 13), new System.Windows.Point(16, 19));

                var arrow = Line(0x8CE8D4, 2.2);
                dc.DrawGeometry(null, arrow, Geometry.Parse("M7,8 L7,23 M4,20 L7,23 L10,20"));
                dc.DrawGeometry(null, arrow, Geometry.Parse("M25,24 L25,9 M22,12 L25,9 L28,12"));
                dc.Pop();
            }
            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }

        static SolidColorBrush Brush(int rgb) => new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        static Pen Line(int rgb, double thickness) => new Pen(Brush(rgb), thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class Command : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var ui = data.Application.ActiveUIDocument;
            if (ui == null || ui.Document.IsFamilyDocument) return Result.Cancelled;
            var doc = ui.Document;
            try
            {
                var levels = DestinationLevels(doc);
                if (levels.Length == 0)
                {
                    TaskDialog.Show("X-MEP · Đổi Level MEP", "Dự án chưa có mặt bằng gắn với Level.");
                    return Result.Cancelled;
                }

                var current = ui.ActiveView;
                bool allViewAvailable = FilteredElementCollector.IsViewValidForElementIteration(doc, current.Id);
                var choice = PickLevel(levels, allViewAvailable, data.Application.MainWindowHandle);
                if (choice == null) return Result.Cancelled;

                if (choice.AllView)
                {
                    SelectionSession.CloseCurrent();
                    RunChange(data.Application, doc, choice.Target, () => ElementsInView(doc, current.Id));
                }
                else
                    SelectionSession.Open(data.Application, ui, choice.Target);
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
        }

        internal static void RunChange(UIApplication app, Document doc, Level destination, Func<ElementId[]> getIds)
        {
            var progress = new LevelProgress(app.MainWindowHandle);
            progress.AllowFirstFrame();
            string outcome = "Đã hoàn tác", detail = null;
            bool complete = false;
            try
            {
                var ids = getIds();
                if (ids.Length == 0)
                    outcome = "Không có phần tử cần xử lý";
                else
                {
                    progress.SetTotal(ids.Length);
                    var audit = new List<string>();
                    var counts = Rebase.ApplyMany(doc, ids, destination, progress.Report, audit.Add);
                    // đọc lại mô hình thay vì tin số đếm: phần tử giữ nguyên là phần tử chưa ở tầng đích
                    var kept = ids.Where(id => (doc.GetElement(id) as MEPCurve)?.ReferenceLevel?.Id != destination.Id)
                        .Select(Rebase.IdNumber).ToArray();
                    var result = KetQuaDoiLevel.Lap(counts[0], counts[1], kept, audit);
                    outcome = result.Cau;
                    detail = result.ChiTiet;
                    complete = result.TronVen;
                    if (detail != null) Trace.TraceWarning("X-MEP Đổi Level giữ nguyên:\n" + detail);
                }
            }
            catch (InvalidOperationException ex) { Trace.TraceError("X-MEP Đổi Level: " + ex); }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex) { Trace.TraceError("X-MEP Đổi Level: " + ex); }
            finally { progress.Finish(outcome, complete, detail); }
        }

        internal static Level[] DestinationLevels(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                .Where(plan => !plan.IsTemplate).Select(plan => plan.GenLevel).Where(level => level != null)
                .GroupBy(level => level.Id).Select(group => group.First())
                .OrderBy(level => level.ProjectElevation)
                .ThenBy(level => level.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

        internal static ElementId[] ElementsInView(Document doc, ElementId viewId)
        {
            var classes = new[] { typeof(Duct), typeof(Pipe), typeof(CableTray), typeof(Conduit) };
            return new FilteredElementCollector(doc, viewId).WhereElementIsNotElementType()
                .WherePasses(new ElementMulticlassFilter(classes.ToList()))
                .Where(Rebase.Supported).Select(e => e.Id).ToArray();
        }

        sealed class Choice
        {
            public Level Target { get; set; }
            public bool AllView { get; set; }
        }

        static Choice PickLevel(Level[] levels, bool allViewAvailable, IntPtr owner)
        {
            var window = CreateDialog(levels, allViewAvailable);
            new WindowInteropHelper(window).Owner = owner;
            if (window.ShowDialog() != true) return null;
            var combo = (ComboBox)window.FindName("LevelList");
            var allView = (RadioButton)window.FindName("AllView");
            return new Choice { Target = (Level)combo.SelectedItem, AllView = allView.IsChecked == true };
        }

        internal static Window CreateDialog(Level[] levels, bool allViewAvailable)
        {
            const string xaml = @"<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
                xmlns:shell='clr-namespace:System.Windows.Shell;assembly=PresentationFramework'
                Title='X-MEP · Đổi Level MEP' Width='328' SizeToContent='Height'
                WindowStartupLocation='CenterOwner' WindowStyle='None' ResizeMode='NoResize'
                Background='#35404A' ShowInTaskbar='False' FontFamily='Segoe UI' FontSize='13'
                TextOptions.TextFormattingMode='Display' TextOptions.TextRenderingMode='Grayscale'
                UseLayoutRounding='True' SnapsToDevicePixels='True'>
                <shell:WindowChrome.WindowChrome>
                    <shell:WindowChrome CaptionHeight='42' CornerRadius='9' GlassFrameThickness='0' ResizeBorderThickness='0'/>
                </shell:WindowChrome.WindowChrome>
                <Window.Resources>
                    <Style x:Key='Scope' TargetType='RadioButton'>
                        <Setter Property='Background' Value='#D2D6D9'/>
                        <Setter Property='Foreground' Value='#202832'/>
                        <Setter Property='BorderBrush' Value='#8F9AA3'/>
                        <Setter Property='MinHeight' Value='30'/>
                        <Setter Property='FontWeight' Value='SemiBold'/>
                        <Setter Property='Template'>
                            <Setter.Value>
                                <ControlTemplate TargetType='RadioButton'>
                                    <Border x:Name='Surface' CornerRadius='6' BorderThickness='1'
                                        Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' Padding='10,4'>
                                        <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property='IsMouseOver' Value='True'>
                                            <Setter TargetName='Surface' Property='Background' Value='#B9C0C5'/>
                                        </Trigger>
                                        <Trigger Property='IsChecked' Value='True'>
                                            <Setter TargetName='Surface' Property='Background' Value='#286181'/>
                                            <Setter TargetName='Surface' Property='BorderBrush' Value='#286181'/>
                                            <Setter Property='Foreground' Value='#FFFFFF'/>
                                        </Trigger>
                                        <Trigger Property='IsKeyboardFocused' Value='True'>
                                            <Setter TargetName='Surface' Property='BorderBrush' Value='#202832'/>
                                        </Trigger>
                                        <Trigger Property='IsEnabled' Value='False'>
                                            <Setter TargetName='Surface' Property='Opacity' Value='.5'/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Style>
                    <Style x:Key='Action' TargetType='Button'>
                        <Setter Property='MinHeight' Value='29'/>
                        <Setter Property='FontWeight' Value='SemiBold'/>
                        <Setter Property='Padding' Value='12,3'/>
                        <Setter Property='BorderThickness' Value='1'/>
                        <Setter Property='BorderBrush' Value='#8F9AA3'/>
                        <Setter Property='Background' Value='#D2D6D9'/>
                        <Setter Property='Foreground' Value='#202832'/>
                        <Setter Property='Template'>
                            <Setter.Value>
                                <ControlTemplate TargetType='Button'>
                                    <Border x:Name='Surface' CornerRadius='7' BorderThickness='{TemplateBinding BorderThickness}'
                                        BorderBrush='{TemplateBinding BorderBrush}' Background='{TemplateBinding Background}'
                                        Padding='{TemplateBinding Padding}'>
                                        <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                                    </Border>
                                    <ControlTemplate.Triggers>
                                        <Trigger Property='IsMouseOver' Value='True'>
                                            <Setter TargetName='Surface' Property='Opacity' Value='.88'/>
                                        </Trigger>
                                        <Trigger Property='IsKeyboardFocused' Value='True'>
                                            <Setter TargetName='Surface' Property='BorderBrush' Value='#78AFD0'/>
                                        </Trigger>
                                        <Trigger Property='IsEnabled' Value='False'>
                                            <Setter TargetName='Surface' Property='Opacity' Value='.45'/>
                                        </Trigger>
                                    </ControlTemplate.Triggers>
                                </ControlTemplate>
                            </Setter.Value>
                        </Setter>
                    </Style>
                </Window.Resources>
                <Border BorderBrush='#566471' BorderThickness='1' CornerRadius='9' Background='#35404A'>
                    <StackPanel>
                        <Border Background='#29333E' CornerRadius='8,8,0,0' Height='42' Padding='11,0'>
                            <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
                                <Image x:Name='HeaderIcon' Width='22' Height='22' Margin='0,0,8,0'/>
                                <TextBlock FontSize='17' Foreground='#F7FBFD' Text='Đổi Level MEP'
                                    FontWeight='SemiBold' VerticalAlignment='Center'/>
                            </StackPanel>
                        </Border>
                        <Border Background='#CBCFD2' CornerRadius='8' Margin='8' Padding='8'>
                            <StackPanel>
                                <UniformGrid Columns='2' Rows='1'>
                                    <RadioButton x:Name='AllView' GroupName='Scope' Style='{StaticResource Scope}' Content='Cả view'
                                        Margin='0,0,3,0'/>
                                    <RadioButton x:Name='Custom' GroupName='Scope' Style='{StaticResource Scope}' Content='Tùy chọn'
                                        Margin='3,0,0,0' IsChecked='True'/>
                                </UniformGrid>
                                <Border Margin='0,8,0,0' BorderBrush='#2B6E96' BorderThickness='2'
                                    CornerRadius='7' Padding='1' Background='#F9FCFE'>
                                    <Grid>
                                        <ComboBox x:Name='LevelList' Height='33' MaxDropDownHeight='240'
                                            Background='#F9FCFE' BorderThickness='0' Foreground='#162D3E'
                                            FontWeight='SemiBold' Padding='9,4,36,4' DisplayMemberPath='Name'
                                            IsTextSearchEnabled='True' TextSearch.TextPath='Name'
                                            AutomationProperties.Name='Tầng đích'
                                            AutomationProperties.HelpText='Chọn một Level của dự án để tiếp tục.'/>
                                        <TextBlock x:Name='LevelPrompt' Text='Chọn tầng đích…' Foreground='#174B69'
                                            FontSize='14' FontWeight='SemiBold' Margin='9,0,39,0'
                                            VerticalAlignment='Center' IsHitTestVisible='False'>
                                            <TextBlock.Style>
                                                <Style TargetType='TextBlock'>
                                                    <Setter Property='Visibility' Value='Collapsed'/>
                                                    <Style.Triggers>
                                                        <DataTrigger Binding='{Binding SelectedIndex, ElementName=LevelList}' Value='-1'>
                                                            <Setter Property='Visibility' Value='Visible'/>
                                                        </DataTrigger>
                                                    </Style.Triggers>
                                                </Style>
                                            </TextBlock.Style>
                                        </TextBlock>
                                        <Border x:Name='LevelChevron' HorizontalAlignment='Right' Width='31'
                                            Margin='0,1,1,1' CornerRadius='0,4,4,0' Background='#286181'
                                            IsHitTestVisible='False'>
                                            <Path Width='12' Height='7' Stretch='Fill' Data='M 0,0 L 6,4 L 12,0'
                                                Stroke='#FFFFFF' StrokeThickness='1.8' StrokeStartLineCap='Round'
                                                StrokeEndLineCap='Round' HorizontalAlignment='Center' VerticalAlignment='Center'/>
                                        </Border>
                                    </Grid>
                                </Border>
                            </StackPanel>
                        </Border>
                        <StackPanel Orientation='Horizontal' HorizontalAlignment='Right' Margin='8,0,8,8'>
                            <Button x:Name='Apply' Style='{StaticResource Action}' Background='#286181' Foreground='White'
                                BorderBrush='#286181' IsDefault='True' MinWidth='85'/>
                            <Button Style='{StaticResource Action}' Content='Hủy' IsCancel='True' MinWidth='57' Margin='6,0,0,0'/>
                        </StackPanel>
                    </StackPanel>
                </Border>
            </Window>";

            var window = (Window)XamlReader.Parse(xaml);
            ((System.Windows.Controls.Image)window.FindName("HeaderIcon")).Source = LevelIcon.Create(32);
            var combo = (ComboBox)window.FindName("LevelList");
            var allView = (RadioButton)window.FindName("AllView");
            var pick = (RadioButton)window.FindName("Custom");
            var apply = (Button)window.FindName("Apply");
            combo.ItemsSource = levels;
            combo.SelectedIndex = -1;
            allView.IsEnabled = allViewAvailable;

            void Update()
            {
                bool entireView = allView.IsChecked == true;
                bool needsPick = !entireView;
                apply.IsEnabled = combo.SelectedItem != null;
                apply.Content = needsPick ? "Tiếp tục" : "Đổi Level";
            }

            combo.SelectionChanged += (s, e) => Update();
            allView.Checked += (s, e) => Update();
            pick.Checked += (s, e) => Update();
            apply.Click += (s, e) => { if (combo.SelectedItem != null) window.DialogResult = true; };
            Update();
            return window;
        }

    }

    sealed class SelectionSession : IExternalEventHandler
    {
        static SelectionSession active;
        readonly UIApplication app;
        readonly Document document;
        readonly ElementId levelId;
        readonly Window window;
        readonly TextBlock count;
        readonly Button apply;
        ExternalEvent request;
        bool pending, closed, executing, subscribed;

        SelectionSession(UIApplication app, Document document, Level level)
        {
            this.app = app;
            this.document = document;
            levelId = level.Id;
            window = SelectionWindow.BuildWindow(level.Name);
            count = (TextBlock)window.FindName("SelectionCount");
            apply = (Button)window.FindName("Apply");
            var cancel = (Button)window.FindName("Cancel");
            new WindowInteropHelper(window).Owner = app.MainWindowHandle;
            apply.Click += (s, e) => Request();
            cancel.Click += (s, e) => window.Close();
            window.Closed += (s, e) => Release();
        }

        public static void Open(UIApplication app, UIDocument ui, Level level)
        {
            CloseCurrent();
            var session = new SelectionSession(app, ui.Document, level);
            session.request = ExternalEvent.Create(session);
            active = session;
            try
            {
                app.Idling += session.SelectionChanged;
                app.ViewActivated += session.ViewActivated;
                session.subscribed = true;
                session.Update(ui.Selection.GetElementIds());
                session.window.Show();
            }
            catch
            {
                session.Release();
                session.Cleanup();
                throw;
            }
        }

        public static void CloseCurrent()
        {
            var session = active;
            if (session == null) return;
            session.executing = true;
            session.window.Close();
            session.Cleanup();
        }

        internal static ElementId[] SupportedSelection(Document doc, IEnumerable<ElementId> ids)
            => ids.Distinct().Where(id => Rebase.Supported(doc.GetElement(id))).ToArray();

        HashSet<ElementId> previous;
        void SelectionChanged(object sender, IdlingEventArgs args)
        {
            if (closed || pending || executing) return;
            var ui = app.ActiveUIDocument;
            if (ui == null || !Equals(ui.Document, document)) return;
            var ids = ui.Selection.GetElementIds();
            if (previous != null && previous.SetEquals(ids)) return;
            Update(ids);
        }
        void ViewActivated(object sender, ViewActivatedEventArgs args)
        {
            if (closed || pending) return;
            var ui = app.ActiveUIDocument;
            if (ui != null && Equals(ui.Document, document))
                Update(ui.Selection.GetElementIds());
            else
                window.Close();
        }

        void Update(IEnumerable<ElementId> ids)
        {
            previous = new HashSet<ElementId>(ids); int total = SupportedSelection(document, previous).Length;
            count.Text = "Đã chọn " + total + " phần tử MEP";
            apply.IsEnabled = total > 0;
        }

        void Request()
        {
            if (closed || pending) return;
            pending = true;
            apply.IsEnabled = false;
            var result = request.Raise();
            if (result == ExternalEventRequest.Accepted || result == ExternalEventRequest.Pending) return;
            pending = false;
            apply.IsEnabled = true;
            count.Text = "Revit đang bận. Bấm Đổi Level để thử lại.";
        }

        public string GetName() => "X-MEP · Chốt lựa chọn đổi Level";

        public void Execute(UIApplication current)
        {
            pending = false;
            executing = true;
            try
            {
                if (closed) return;
                var ui = current.ActiveUIDocument;
                if (ui == null || !Equals(ui.Document, document) || !(document.GetElement(levelId) is Level level))
                {
                    window.Close();
                    return;
                }

                var ids = SupportedSelection(document, ui.Selection.GetElementIds());
                if (ids.Length == 0)
                {
                    Update(ids);
                    return;
                }
                window.Close();
                Command.RunChange(current, document, level, () => ids);
            }
            finally
            {
                executing = false;
                if (closed) Cleanup();
            }
        }

        void Release()
        {
            if (closed) return;
            closed = true;
            if (ReferenceEquals(active, this)) active = null;
            if (!executing && !pending)
            {
                try { request?.Raise(); }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException ex) { Trace.TraceError("X-MEP đóng lựa chọn: " + ex); }
            }
        }

        void Cleanup()
        {
            if (subscribed)
            {
                app.Idling -= SelectionChanged;
                app.ViewActivated -= ViewActivated;
                subscribed = false;
            }
            if (request != null && !request.IsPending)
                window.Dispatcher.BeginInvoke(new Action(ReleaseRequest));
        }

        void ReleaseRequest()
        {
            request?.Dispose();
            request = null;
        }

    }

    // The selection prompt has no document or external-event dependencies.
    internal static class SelectionWindow
    {
        internal static Window BuildWindow(string levelName)
        {
            const string xaml = @"<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
                xmlns:shell='clr-namespace:System.Windows.Shell;assembly=PresentationFramework'
                Title='X-MEP · Chọn phần tử' Width='328' SizeToContent='Height' WindowStyle='None'
                WindowStartupLocation='CenterOwner' ShowActivated='False' ShowInTaskbar='False'
                ResizeMode='NoResize' FontFamily='Segoe UI' FontSize='13' Background='#35404A'
                UseLayoutRounding='True' TextOptions.TextFormattingMode='Display' TextOptions.TextRenderingMode='Grayscale'>
                <shell:WindowChrome.WindowChrome>
                    <shell:WindowChrome CaptionHeight='38' CornerRadius='8' GlassFrameThickness='0' ResizeBorderThickness='0'/>
                </shell:WindowChrome.WindowChrome>
                <Border BorderBrush='#566471' BorderThickness='1' CornerRadius='8'>
                    <StackPanel>
                        <Border Background='#29333E' CornerRadius='7,7,0,0' Height='38' Padding='11,0'>
                            <TextBlock Text='Chọn phần tử' FontSize='16' FontWeight='SemiBold' Foreground='#F7FBFD' VerticalAlignment='Center'/>
                        </Border>
                        <Border Background='#F5F9FB' CornerRadius='7' Margin='8' Padding='9,7'>
                            <StackPanel>
                                <TextBlock x:Name='TargetLevel' FontWeight='SemiBold' Foreground='#174B69' TextTrimming='CharacterEllipsis'/>
                                <TextBlock Text='Giữ Ctrl để quét thêm vùng trong Revit.' Foreground='#293846' Margin='0,5,0,2'/>
                                <TextBlock x:Name='SelectionCount' Foreground='#293846' FontWeight='SemiBold'/>
                            </StackPanel>
                        </Border>
                        <StackPanel Orientation='Horizontal' HorizontalAlignment='Right' Margin='8,0,8,8'>
                            <Button x:Name='Apply' Content='Đổi Level' FontWeight='SemiBold' Width='91' Height='28' IsEnabled='False'/>
                            <Button x:Name='Cancel' Content='Hủy' Width='57' Height='28' Margin='6,0,0,0'/>
                        </StackPanel>
                    </StackPanel>
                </Border>
            </Window>";
            var panel = (Window)XamlReader.Parse(xaml);
            ((TextBlock)panel.FindName("TargetLevel")).Text = "Tầng đích · " + levelName;
            return panel;
        }
    }


    sealed class LevelProgress
    {
        sealed class State
        {
            public readonly int Total, Done, Round;
            public readonly bool Saving;
            public readonly string Outcome, Detail;
            public readonly bool Complete;
            public State(int total, int done, int round, bool saving, string outcome = null, bool complete = false, string detail = null)
            { Total = total; Done = done; Round = round; Saving = saving; Outcome = outcome; Complete = complete; Detail = detail; }
        }

        volatile State state = new State(0, 0, 0, false);
        readonly object presented = new object();
        bool firstFrame;

        public LevelProgress(IntPtr owner)
        {
            var thread = new Thread(() => Show(owner)) { IsBackground = true, Name = "X-MEP · Tiến độ đổi Level" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        public void AllowFirstFrame()
        {
            lock (presented)
                if (!firstFrame) Monitor.Wait(presented, 220);
        }

        void SignalFirstFrame()
        {
            lock (presented)
            {
                firstFrame = true;
                Monitor.PulseAll(presented);
            }
        }

        public void SetTotal(int total) => state = new State(total, 0, 0, false);

        public void Report(int done, bool saving)
        {
            var now = state;
            state = done < 0 ? new State(now.Total, 0, now.Round + 1, false) : new State(now.Total, done, now.Round, saving);
        }

        public void Finish(string outcome, bool complete, string detail)
        {
            var now = state;
            state = new State(now.Total, now.Done, now.Round, false, outcome, complete, detail);
        }

        internal sealed class Meter
        {
            public double Value { get; private set; } = 1;
            double from = 1, goal = 1, started, duration;
            int round;

            public void Advance(double ms, int total, int done, int nextRound, bool completed)
            {
                double expected = completed ? 100 : total > 0 ? Math.Max(1, Math.Min(99, 100d * done / total)) : 1;
                if (round != nextRound)
                {
                    round = nextRound;
                    Value = from = goal = 1;
                    started = ms;
                }
                if (duration > 0)
                {
                    double t = Math.Max(0, Math.Min(1, (ms - started) / duration));
                    Value = from + (goal - from) * t * (2 - t);
                    if (t >= 1) duration = 0;
                }
                if (expected <= goal) return;
                from = Value;
                goal = expected;
                started = ms;
                duration = completed ? 160 : Math.Min(640, 100 + (goal - from) * 9);
            }
        }

        void Show(IntPtr owner)
        {
            try
            {
                var window = new Window
                {
                    Title = "Đổi Level MEP",
                    Width = 328,
                    SizeToContent = SizeToContent.Height,
                    ResizeMode = ResizeMode.NoResize,
                    WindowStyle = WindowStyle.None,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 12,
                    Background = Brush(0x35404A)
                };
                new WindowInteropHelper(window).Owner = owner;
                window.ContentRendered += (s, e) => SignalFirstFrame();
                var root = new StackPanel { Margin = new Thickness(12) };
                var title = new TextBlock { Text = "Đổi Level MEP", Foreground = Brush(0xE9EEF2), FontSize = 14, FontWeight = FontWeights.SemiBold };
                var label = new TextBlock { Text = "Đang đọc phạm vi · 1%", Foreground = Brush(0xE9EEF2), Margin = new Thickness(0, 6, 0, 5),
                    TextWrapping = TextWrapping.Wrap };
                var kept = new System.Windows.Controls.TextBox
                {
                    IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 160, Margin = new Thickness(0, 8, 0, 0),
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Brush(0xF9FCFE), Foreground = Brush(0x162D3E),
                    Visibility = Visibility.Collapsed
                };
                var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 1, Height = 8, Foreground = Brush(0x78AFD0), Background = Brush(0x566471) };
                var ok = new Button
                {
                    Content = "OK", IsDefault = true, MinWidth = 62, Height = 26,
                    HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 9, 0, 0),
                    Background = Brush(0xD2D6D9), Visibility = Visibility.Collapsed
                };
                root.Children.Add(title);
                root.Children.Add(label);
                var track = new System.Windows.Controls.Grid { Height = 8, ClipToBounds = true };
                track.Children.Add(bar);
                var cursor = new Border { Width = 24, Height = 2, HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Bottom, Background = Brush(0xCCE7F4), IsHitTestVisible = false,
                    Visibility = Visibility.Collapsed };
                var offset = new TranslateTransform();
                cursor.RenderTransform = offset;
                track.Children.Add(cursor);
                root.Children.Add(track);

                void ShowSaveMotion(bool active)
                {
                    if (active == (cursor.Visibility == Visibility.Visible)) return;
                    cursor.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                    offset.BeginAnimation(TranslateTransform.XProperty, active
                        ? new DoubleAnimation(-cursor.Width, track.ActualWidth, new System.Windows.Duration(TimeSpan.FromMilliseconds(1050)))
                            { RepeatBehavior = RepeatBehavior.Forever }
                        : null);
                }
                root.Children.Add(kept);
                root.Children.Add(ok);
                window.Content = root;

                var clock = Stopwatch.StartNew();
                var meter = new Meter();
                var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(25) };
                void Draw()
                {
                    var now = state;
                    bool completed = now.Complete;
                    meter.Advance(clock.Elapsed.TotalMilliseconds, now.Total, now.Done, now.Round, completed);
                    bar.Value = meter.Value;
                    int percent = (int)meter.Value;
                    string stage = now.Total == 0 ? "Đang đọc phạm vi" :
                        now.Saving ? "Revit đang lưu" : now.Round > 0 ? "Đang kiểm lại" : "Đang đổi Level";
                    bool finished = now.Outcome != null && (!completed || percent == 100);
                    string status = finished ? now.Outcome + (completed ? " · 100%" : "") : stage + " · " + percent + "%";
                    if (label.Text != status) label.Text = status;
                    ShowSaveMotion(now.Saving && !finished && Math.Abs(now.Done * 100d / Math.Max(1, now.Total) - meter.Value) < 1);
                    if (!finished) return;
                    if (now.Detail != null)
                    {
                        kept.Text = "Giữ nguyên:\n" + now.Detail;
                        kept.Visibility = Visibility.Visible;
                    }
                    ok.Visibility = Visibility.Visible;
                    timer.Stop();
                }
                timer.Tick += (s, e) => Draw();
                ok.Click += (s, e) => window.Close();
                window.Closing += (s, e) => e.Cancel = state.Outcome == null;
                window.Closed += (s, e) => { timer.Stop(); Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Normal); };
                window.Show();
                timer.Start();
                Dispatcher.Run();
            }
            catch (Exception ex) { System.Diagnostics.Trace.TraceError("X-MEP Level progress: " + ex); }
            finally { SignalFirstFrame(); }
        }

        static SolidColorBrush Brush(int rgb) => new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
    }


    public static partial class Rebase
    {
        const double Tolerance = .1 / 304.8;

        public static bool Supported(Element e) =>
            (e is Duct || e is Pipe || e is CableTray || e is Conduit) &&
            (e.Location as LocationCurve)?.Curve is Line;

        public static void Apply(Document doc, ElementId id, Level target)
        {
            var mep = doc.GetElement(id) as MEPCurve;
            if (!Supported(mep) || mep.ReferenceLevel == null)
                throw new InvalidOperationException("Không đọc được Reference Level của phần tử.");
            if (mep.GroupId != ElementId.InvalidElementId || mep.Pinned)
                throw new InvalidOperationException("Phần tử đang ghim hoặc thuộc Group.");
            if (mep.ReferenceLevel.Id == target.Id) return;

            var line = (Line)((LocationCurve)mep.Location).Curve;
            var before = new Snapshot(mep);
            using (var group = new TransactionGroup(doc, "X-MEP · Đổi Level một phần tử"))
            {
                if (group.Start() != TransactionStatus.Started) throw new InvalidOperationException("Không mở được giao dịch phần tử.");
                using (var tx = new Transaction(doc, "X-MEP · Gán Level và kiểm vị trí"))
                {
                    if (tx.Start() != TransactionStatus.Started) throw new InvalidOperationException("Không mở được giao dịch Revit.");
                    var failures = new FailureCapture();
                    var options = tx.GetFailureHandlingOptions();
                    options.SetClearAfterRollback(true);
                    options.SetForcedModalHandling(true);
                    options.SetFailuresPreprocessor(failures);
                    tx.SetFailureHandlingOptions(options);

                    mep.ReferenceLevel = target;
                    doc.Regenerate();
                    var location = (LocationCurve)mep.Location;
                    var after = location.Curve;
                    if (!Same(line.GetEndPoint(0), after.GetEndPoint(0)) || !Same(line.GetEndPoint(1), after.GetEndPoint(1)))
                    {
                        var dz0 = line.GetEndPoint(0).Z - after.GetEndPoint(0).Z;
                        var dz1 = line.GetEndPoint(1).Z - after.GetEndPoint(1).Z;
                        if (Math.Abs(dz0 - dz1) <= Tolerance &&
                            Same(line.GetEndPoint(0), after.GetEndPoint(0) + XYZ.BasisZ * dz0) &&
                            Same(line.GetEndPoint(1), after.GetEndPoint(1) + XYZ.BasisZ * dz0))
                            mep.LevelOffset += dz0;
                        else
                            location.Curve = line;
                        doc.Regenerate();
                    }
                    Validate(doc, id, target.Id, before);
                    if (tx.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException(failures.Message ?? "Revit từ chối đổi Level.");
                }
                Validate(doc, id, target.Id, before);
                if (group.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Không lưu được giao dịch phần tử.");
            }
        }

        sealed class PreparedPlan
        {
            public Document Document;
            public ElementId Target;
            public HashSet<ElementId> Scope;
            public Dictionary<ElementId, ElementId> OriginalLevels;
            public Snapshot OriginalGeometry;
            public List<PreparedStep> Steps;
            public int[] Counts;
        }

        sealed class PreparedStep
        {
            public readonly List<ElementId> Ids;
            public readonly bool Cautious, Intermediate;
            public PreparedStep(IEnumerable<ElementId> ids, bool cautious, bool intermediate = false)
            { Ids = ids.ToList(); Cautious = cautious; Intermediate = intermediate; }
        }

        static PreparedPlan prepared;

        public static void InvalidatePreparedPlan(object sender, DocumentChangedEventArgs args)
        {
            if (prepared != null && Equals(prepared.Document, args.GetDocument())) prepared = null;
        }

        public static object MeasureAndPrepare(Document doc, ElementId[] ids, Level target,
            Action<int, bool> progress, Action<string> audit)
        {
            Solve(doc, ids, target, progress, audit, out var plan);
            return plan;
        }

        public static bool ArmPreparedPlan(Document doc, object tested)
        {
            if (!(tested is PreparedPlan plan) || !Equals(plan.Document, doc) ||
                plan.OriginalLevels.Any(kv => (doc.GetElement(kv.Key) as MEPCurve)?.ReferenceLevel?.Id != kv.Value) ||
                !plan.OriginalGeometry.Matches(doc))
                return false;
            prepared = plan;
            return true;
        }

        public static int[] ApplyMany(Document doc, ElementId[] ids, Level target, Action<int, bool> progress, Action<string> audit = null)
        {
            var plan = prepared;
            if (plan != null && Equals(plan.Document, doc) && target.Id == plan.Target && plan.Scope.SetEquals(ids) &&
                ArmPreparedPlan(doc, plan))
            {
                prepared = null;
                if (TryPrepared(doc, target, plan, progress, audit)) return plan.Counts.ToArray();
                progress?.Invoke(-1, false);
            }
            return Solve(doc, ids, target, progress, audit, out _);
        }

        static bool TryPrepared(Document doc, Level target, PreparedPlan plan, Action<int, bool> progress, Action<string> audit)
        {
            var timings = new long[7];
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToArray();
            int done = plan.Counts[1] + plan.Counts[2];
            using (var group = new TransactionGroup(doc, "X-MEP · Đổi Level theo phương án đã kiểm"))
            {
                if (group.Start() != TransactionStatus.Started) return false;
                foreach (var step in plan.Steps)
                {
                    bool success = step.Intermediate
                        ? TryIntermediate(doc, step.Ids[0], target, plan.OriginalGeometry, levels, audit)
                        : TryBatch(doc, step.Ids, target, plan.OriginalGeometry, step.Cautious, timings, null,
                            () => progress?.Invoke(done, true), out _, out _);
                    if (!success)
                    {
                        audit?.Invoke("Thử lại tự động: lô " + IdNumber(step.Ids[0]) + " (" + step.Ids.Count + ") chưa khớp.");
                        return false;
                    }
                    done += step.Ids.Count;
                    progress?.Invoke(done, false);
                }
                if (group.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit chưa xác nhận giao dịch đổi Level.");
            }
            progress?.Invoke(done, true);
            audit?.Invoke("DÙNG PHƯƠNG ÁN ĐÃ KIỂM " + plan.Steps.Count + " lô, " + plan.Counts[2] + " giữ nguyên.");
            return true;
        }

        static int[] Solve(Document doc, ElementId[] ids, Level target, Action<int, bool> progress, Action<string> audit,
                            out PreparedPlan plan)
        {
            int done = 0, changed = 0, kept = 0;
            var candidates = new List<ElementId>(ids.Length);
            var originalLevels = new Dictionary<ElementId, ElementId>();
            var steps = new List<PreparedStep>();
            foreach (var id in ids)
            {
                var curve = doc.GetElement(id) as MEPCurve;
                originalLevels[id] = curve?.ReferenceLevel?.Id;
                if (curve?.ReferenceLevel?.Id == target.Id) done++;
                else if (CanEdit(curve)) candidates.Add(id);
                else { kept++; done++; audit?.Invoke("GIỮ " + IdNumber(id) + " | thiếu Level, phần tử ghim hoặc thuộc Group."); }
            }
            progress?.Invoke(done, false);
            var elapsed = Stopwatch.StartNew();
            var timings = new long[7];
            var source = new Snapshot(candidates.Select(id => (MEPCurve)doc.GetElement(id)));
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToArray();
            timings[0] = elapsed.ElapsedTicks;
            using (var group = new TransactionGroup(doc, "X-MEP · Đổi Level MEP"))
            {
                if (group.Start() != TransactionStatus.Started) throw new InvalidOperationException("Không mở được giao dịch đổi Level.");

                void Process(List<ElementId> batch, bool cautious)
                {
                    progress?.Invoke(done, false);
                    int count = batch.Count;
                    var singletonAudit = count == 1 && cautious ? audit : null;
                    if (TryBatch(doc, batch, target, source, cautious, timings, singletonAudit,
                        () => progress?.Invoke(done, true), out var suspects, out var tinyDrift))
                    {
                        done += count;
                        changed += count;
                        steps.Add(new PreparedStep(batch, cautious));
                    }
                    else if (count == 1 && !cautious)
                        Process(batch, true);
                    else if (count == 1)
                    {
                        if (!cautious) Process(batch, true);
                        else
                        {
                            if (tinyDrift && TryIntermediate(doc, batch[0], target, source, levels, singletonAudit))
                            { changed++; steps.Add(new PreparedStep(batch, true, true)); }
                            else
                                kept++;
                            done++;
                        }
                    }
                    else if (suspects.Count > 0 && suspects.Count < count)
                    {
                        Process(batch.Where(id => !suspects.Contains(id)).ToList(), cautious);
                        Process(batch.Where(suspects.Contains).ToList(), true);
                    }
                    else
                    {
                        int left = count / 2;
                        Process(batch.GetRange(0, left), cautious);
                        Process(batch.GetRange(left, count - left), cautious);
                    }
                    progress?.Invoke(done, false);
                }

                var ordinary = new List<ElementId>();
                var normalHosts = new List<ElementId>();
                var wideHosts = new List<ElementId>();
                foreach (var id in candidates)
                {
                    if (!source.HasHostPort(id)) ordinary.Add(id);
                    else if (HasWideOverhang((MEPCurve)doc.GetElement(id))) wideHosts.Add(id);
                    else normalHosts.Add(id);
                }

                audit?.Invoke("Phạm vi thường " + ordinary.Count + " | ống chủ có chân rẽ " + normalHosts.Count + " | nhánh tràn mép " + wideHosts.Count);
                for (int i = 0; i < ordinary.Count; i += 1200)
                    Process(ordinary.GetRange(i, Math.Min(1200, ordinary.Count - i)), false);

                void RunCautious(List<ElementId> groupIds)
                {
                    if (groupIds.Count == 0) return;
                    var pending = groupIds;
                    var review = new HashSet<ElementId>();
                    var blocked = new HashSet<ElementId>();
                    int attempts = 0;
                    while (pending.Count > 1 && attempts++ < 3)
                    {
                        bool committed = TryCautiousGroup(doc, pending, target, source, () => progress?.Invoke(done, true),
                            out var passed, out var rejected, out var failures, out var detached);
                        review.UnionWith(rejected);
                        foreach (var id in detached)
                            if (blocked.Add(id))
                            {
                                kept++;
                                done++;
                                audit?.Invoke("GIỮ " + IdNumber(id) + " | Revit báo chân rẽ rời ống chủ khi lưu lô.");
                            }
                        if (committed)
                        {
                            done += passed.Count;
                            changed += passed.Count;
                            steps.Add(new PreparedStep(pending.Where(passed.Contains), true));
                            pending = pending.Where(id => !passed.Contains(id) && !review.Contains(id)).ToList();
                            break;
                        }
                        if (failures.Count == 0) break;
                        review.UnionWith(failures);
                        pending = pending.Where(id => !review.Contains(id)).ToList();
                    }
                    var remaining = pending.Concat(review).Distinct().Where(id => !blocked.Contains(id)).ToList();
                    if (remaining.Count > 0) Process(remaining, true);
                }

                RunCautious(normalHosts);
                RunCautious(wideHosts);
                progress?.Invoke(done, true);
                var status = changed > 0 ? group.Assimilate() : group.RollBack();
                if (status != (changed > 0 ? TransactionStatus.Committed : TransactionStatus.RolledBack))
                    throw new InvalidOperationException("Revit chưa xác nhận giao dịch đổi Level.");
            }
            audit?.Invoke("MS chụp / gán / dựng / kiểm trước / commit / kiểm sau / gộp lô: " + string.Join(" / ", timings.Select(t => (1000d * t / Stopwatch.Frequency).ToString("0"))));
            var counts = new[] { changed, done - changed - kept, kept };
            plan = new PreparedPlan
            {
                Document = doc, Target = target.Id, Scope = new HashSet<ElementId>(ids),
                OriginalLevels = originalLevels, OriginalGeometry = source,
                Steps = steps, Counts = counts
            };
            return counts;
        }

        static bool HasWideOverhang(MEPCurve curve)
        {
            if (!(curve is Duct) || !(curve.Location is LocationCurve location)) return false;
            var connectors = Connectors(curve).ToArray();
            var end = connectors.FirstOrDefault(c => c.ConnectorType == ConnectorType.End &&
                c.Shape == ConnectorProfileType.Rectangular);
            if (end == null) return false;
            var frame = end.CoordinateSystem;
            var origin = location.Curve.GetEndPoint(0);
            var taps = connectors.Where(c => c.ConnectorType == ConnectorType.Curve)
                .SelectMany(Links).Select(c => c.Owner).OfType<FamilyInstance>().GroupBy(t => t.Id).Select(g => g.First());
            foreach (var tap in taps)
                foreach (var branch in Connectors(tap).Where(c => c.ConnectorType == ConnectorType.End &&
                    (c.Shape == ConnectorProfileType.Rectangular || c.Shape == ConnectorProfileType.Round) && Links(c).Any(k => k.Owner.Id != curve.Id)))
                {
                    var axes = branch.CoordinateSystem;
                    bool useHeight = Math.Abs(axes.BasisZ.DotProduct(frame.BasisX)) >= Math.Abs(axes.BasisZ.DotProduct(frame.BasisY));
                    var across = useHeight ? frame.BasisY : frame.BasisX;
                    double halfFace = (useHeight ? end.Height : end.Width) / 2;
                    double halfBranch = branch.Shape == ConnectorProfileType.Round ? branch.Radius * Math.Sqrt(Math.Pow(axes.BasisX.DotProduct(across), 2) + Math.Pow(axes.BasisY.DotProduct(across), 2)) : (Math.Abs(axes.BasisX.DotProduct(across)) * branch.Width +
                        Math.Abs(axes.BasisY.DotProduct(across)) * branch.Height) / 2;
                    double centerOffset = Math.Abs((branch.Origin - origin).DotProduct(across));
                    if (centerOffset + halfBranch - halfFace > 25 / 304.8) return true;
                }
            return false;
        }

        static bool CanEdit(MEPCurve mep) =>
            Supported(mep) && mep.ReferenceLevel != null && mep.GroupId == ElementId.InvalidElementId && !mep.Pinned;

        static bool TryBatch(Document doc, List<ElementId> ids, Level target, Snapshot source, bool cautious, long[] timings, Action<string> audit, Action saving, out HashSet<ElementId> suspects, out bool tinyDrift)
        {
            suspects = new HashSet<ElementId>();
            tinyDrift = false;
            var affected = suspects;
            var sw = Stopwatch.StartNew();
            void Mark(int step) { timings[step] += sw.ElapsedTicks; sw.Restart(); }
            void Note(string reason) => audit?.Invoke("GIỮ " + IdNumber(ids[0]) + " | " + reason);
            using (var group = new TransactionGroup(doc, "X-MEP · Lô đổi Level"))
            {
                if (group.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Không mở được lô đổi Level.");
                try
                {
                    var curves = ids.Select(id => (MEPCurve)doc.GetElement(id)).ToArray();
                    var before = source.For(ids);
                    var lines = cautious ? curves.Select(curve => (Line)((LocationCurve)curve.Location).Curve).ToArray() : null;
                    bool Matches(string stage)
                    {
                        var dirty = before.Changed(doc);
                        affected.UnionWith(before.Related(dirty));
                        affected.UnionWith(curves.Where(c => c.ReferenceLevel?.Id != target.Id).Select(c => c.Id));
                        if (affected.Count == 0 && dirty.Count == 0) return true;
                        if (audit != null)
                            Note(stage + " | " + string.Join("; ", dirty.Select(id => IdNumber(id) + " " + before.Explain(doc, id))) +
                                (dirty.Count == 0 ? "Reference Level chưa đổi." : ""));
                        return false;
                    }
                    using (var tx = new Transaction(doc, "X-MEP · Gán Level và kiểm vị trí"))
                    {
                        if (tx.Start() != TransactionStatus.Started)
                            throw new InvalidOperationException("Không mở được giao dịch Revit.");
                        var failure = new FailureCapture();
                        var options = tx.GetFailureHandlingOptions();
                        options.SetClearAfterRollback(true);
                        options.SetForcedModalHandling(true);
                        options.SetFailuresPreprocessor(failure);
                        tx.SetFailureHandlingOptions(options);
                        foreach (var curve in curves)
                        {
                            try { curve.ReferenceLevel = target; }
                            catch (Autodesk.Revit.Exceptions.ApplicationException ex) when (!(ex is Autodesk.Revit.Exceptions.RegenerationFailedException))
                            { affected.Add(curve.Id); Note(ex.Message); return false; }
                            catch (InvalidOperationException ex) { affected.Add(curve.Id); Note(ex.Message); return false; }
                        }
                        Mark(1);
                        if (cautious)
                        {
                            doc.Regenerate();
                            bool adjusted = false;
                            for (int i = 0; i < curves.Length; i++)
                                adjusted |= RestoreGeometry(curves[i], lines[i]);
                            if (adjusted) doc.Regenerate();
                            Mark(2);
                            bool matched = Matches("Trước lưu");
                            Mark(3);
                            if (!matched)
                            {
                                tinyDrift = ids.Count == 1 && before.OnlySmallDrift(doc);
                                return false;
                            }
                        }

                        saving();
                        var status = tx.Commit();
                        Mark(4);
                        if (status != TransactionStatus.Committed)
                        {
                            affected.UnionWith(before.Related(failure.Elements));
                            Note(failure.Message ?? "Revit từ chối giao dịch.");
                            return false;
                        }
                    }
                    bool stayed = Matches("Sau lưu");
                    Mark(5);
                    if (!stayed) return false;
                }
                catch (InvalidOperationException ex) { Note(ex.Message); return false; }
                catch (Autodesk.Revit.Exceptions.ApplicationException ex) when (!(ex is Autodesk.Revit.Exceptions.RegenerationFailedException))
                { Note(ex.Message); return false; }

                if (group.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit chưa lưu được lô đổi Level.");
                Mark(6);
                return true;
            }
        }

        static bool TryCautiousGroup(Document doc, List<ElementId> ids, Level target, Snapshot source, Action saving,
            out HashSet<ElementId> passed, out HashSet<ElementId> rejected, out HashSet<ElementId> failures, out HashSet<ElementId> detached)
        {
            passed = new HashSet<ElementId>();
            rejected = new HashSet<ElementId>();
            failures = new HashSet<ElementId>();
            detached = new HashSet<ElementId>();
            var accepted = passed;
            var deferred = rejected;
            using (var group = new TransactionGroup(doc, "X-MEP · Lô ống có chân rẽ"))
            {
                if (group.Start() != TransactionStatus.Started) return false;
                using (var tx = new Transaction(doc, "X-MEP · Đổi Level lô ống có chân rẽ"))
                {
                    if (tx.Start() != TransactionStatus.Started) return false;
                    var failure = new FailureCapture();
                    var options = tx.GetFailureHandlingOptions().SetClearAfterRollback(true)
                        .SetForcedModalHandling(true).SetFailuresPreprocessor(failure);
                    tx.SetFailureHandlingOptions(options);
                    bool Stage(List<ElementId> batch, out HashSet<ElementId> affected)
                    {
                        affected = new HashSet<ElementId>();
                        using (var sub = new SubTransaction(doc))
                        {
                            if (sub.Start() != TransactionStatus.Started) return false;
                            try
                            {
                                var before = source.For(batch);
                                var curves = batch.Select(id => (MEPCurve)doc.GetElement(id)).ToArray();
                                var lines = curves.Select(c => (Line)((LocationCurve)c.Location).Curve).ToArray();
                                foreach (var curve in curves) curve.ReferenceLevel = target;
                                doc.Regenerate();
                                bool adjusted = false;
                                for (int i = 0; i < curves.Length; i++) adjusted |= RestoreGeometry(curves[i], lines[i]);
                                if (adjusted) doc.Regenerate();
                                var dirty = before.Changed(doc);
                                affected.UnionWith(before.Related(dirty));
                                affected.UnionWith(curves.Where(c => c.ReferenceLevel?.Id != target.Id).Select(c => c.Id));
                                if (dirty.Count != 0 || affected.Count != 0) return false;
                                return sub.Commit() == TransactionStatus.Committed;
                            }
                            catch (InvalidOperationException) { return false; }
                            catch (Autodesk.Revit.Exceptions.ApplicationException ex) when (!(ex is Autodesk.Revit.Exceptions.RegenerationFailedException))
                            { return false; }
                        }
                    }

                    void Prepare(List<ElementId> batch)
                    {
                        if (Stage(batch, out var affected)) { accepted.UnionWith(batch); return; }
                        if (affected.Count > 0 && affected.Count < batch.Count)
                        {
                            deferred.UnionWith(affected);
                            Prepare(batch.Where(id => !affected.Contains(id)).ToList());
                        }
                        else
                            deferred.UnionWith(batch);
                    }

                    Prepare(ids);
                    if (accepted.Count == 0) return false;
                    saving();
                    if (tx.Commit() != TransactionStatus.Committed)
                    {
                        var attempted = source.For(accepted);
                        failures.UnionWith(attempted.Related(failure.Elements));
                        detached.UnionWith(attempted.ExactTapHosts(failure.Detached));
                        failures.UnionWith(detached);
                        return false;
                    }
                }
                var snapshot = source.For(ids);
                var changed = snapshot.Changed(doc);
                if (changed.Count != 0 || accepted.Any(id => ((MEPCurve)doc.GetElement(id)).ReferenceLevel?.Id != target.Id))
                {
                    failures.UnionWith(snapshot.Related(changed));
                    return false;
                }
                return group.Assimilate() == TransactionStatus.Committed;
            }
        }

        static bool TryIntermediate(Document doc, ElementId id, Level target, Snapshot source,
                                    Level[] levels, Action<string> audit)
        {
            var curve = (MEPCurve)doc.GetElement(id);
            var original = curve.ReferenceLevel;
            double midpoint = (original.ProjectElevation + target.ProjectElevation) / 2;
            var candidates = levels.Where(level => level.Id != original.Id && level.Id != target.Id)
                .OrderBy(level => Math.Abs(level.ProjectElevation - midpoint)).Take(2);
            var before = source.For(new[] { id });
            var line = (Line)((LocationCurve)curve.Location).Curve;

            foreach (var intermediate in candidates)
            {
                using (var group = new TransactionGroup(doc, "X-MEP · Đổi qua Level trung gian"))
                {
                    if (group.Start() != TransactionStatus.Started)
                        throw new InvalidOperationException("Không mở được giao dịch đổi Level trung gian.");
                    try
                    {
                        using (var tx = new Transaction(doc, "X-MEP · Kiểm lại đầu nối tại Level đích"))
                        {
                            if (tx.Start() != TransactionStatus.Started)
                                throw new InvalidOperationException("Không mở được giao dịch Revit.");
                            var options = tx.GetFailureHandlingOptions();
                            options.SetClearAfterRollback(true);
                            options.SetForcedModalHandling(true);
                            options.SetFailuresPreprocessor(new FailureCapture());
                            tx.SetFailureHandlingOptions(options);
                            curve.ReferenceLevel = intermediate;
                            doc.Regenerate();
                            curve.ReferenceLevel = target;
                            doc.Regenerate();
                            if (RestoreGeometry(curve, line)) doc.Regenerate();
                            if (curve.ReferenceLevel?.Id != target.Id || !before.Matches(doc) ||
                                tx.Commit() != TransactionStatus.Committed) continue;
                        }
                        if (curve.ReferenceLevel?.Id != target.Id || !before.Matches(doc)) continue;
                    }
                    catch (InvalidOperationException) { continue; }
                    catch (Autodesk.Revit.Exceptions.ApplicationException ex) when (!(ex is Autodesk.Revit.Exceptions.RegenerationFailedException))
                    { continue; }

                    if (group.Assimilate() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit chưa lưu được phép đổi qua Level trung gian.");
                    audit?.Invoke("ĐỔI AN TOÀN " + IdNumber(id) + " | qua " + intermediate.Name + " | giữ vị trí và kết nối sau lưu.");
                    return true;
                }
            }
            return false;
        }

        static bool RestoreGeometry(MEPCurve mep, Line original)
        {
            var location = (LocationCurve)mep.Location;
            var after = location.Curve;
            var start = original.GetEndPoint(0);
            var end = original.GetEndPoint(1);
            var afterStart = after.GetEndPoint(0);
            var afterEnd = after.GetEndPoint(1);
            if (Same(start, afterStart) && Same(end, afterEnd)) return false;
            double dz = start.Z - afterStart.Z;
            if (Same(start, afterStart + XYZ.BasisZ * dz) && Same(end, afterEnd + XYZ.BasisZ * dz))
                mep.LevelOffset += dz;
            else
                location.Curve = original;
            return true;
        }

        static void Validate(Document doc, ElementId id, ElementId level, Snapshot before)
        {
            if (!(doc.GetElement(id) is MEPCurve curve) || curve.ReferenceLevel?.Id != level)
                throw new InvalidOperationException("Reference Level chưa đổi.");
            if (!before.Matches(doc))
                throw new InvalidOperationException("Revit làm dịch hình học hoặc đổi kết nối.");
        }

        static bool Same(XYZ a, XYZ b) => a.DistanceTo(b) <= Tolerance;
        static IEnumerable<Connector> Connectors(Element e)
        {
            var manager = (e as MEPCurve)?.ConnectorManager ?? (e as FamilyInstance)?.MEPModel?.ConnectorManager;
            return manager == null ? Enumerable.Empty<Connector>() : manager.Connectors.Cast<Connector>()
                .Where(c => c.ConnectorType == ConnectorType.End || c.ConnectorType == ConnectorType.Curve ||
                    c.ConnectorType == ConnectorType.Physical);
        }

        static IEnumerable<Connector> Links(Connector c)
            => c.IsConnected ? c.AllRefs.Cast<Connector>().Where(k => k.Owner.Id != c.Owner.Id &&
                k.ConnectorType != ConnectorType.Logical && c.IsConnectedTo(k)) : Enumerable.Empty<Connector>();

        sealed class Snapshot
        {
            readonly Dictionary<ElementId, Part> parts = new Dictionary<ElementId, Part>();
            readonly Dictionary<ElementId, HashSet<ElementId>> dependents = new Dictionary<ElementId, HashSet<ElementId>>();
            readonly Dictionary<ElementId, HashSet<ElementId>> touching = new Dictionary<ElementId, HashSet<ElementId>>();
            Snapshot() { }
            public Snapshot For(IEnumerable<ElementId> ids)
            {
                var subset = new Snapshot();
                foreach (var curveId in ids)
                    foreach (var partId in touching[curveId])
                    {
                        subset.parts[partId] = parts[partId];
                        subset.Link(curveId, partId);
                    }
                return subset;
            }
            void Link(ElementId curve, ElementId part)
            {
                if (!dependents.TryGetValue(part, out var owners))
                    dependents.Add(part, owners = new HashSet<ElementId>());
                owners.Add(curve);
                if (!touching.TryGetValue(curve, out var neighbors))
                    touching.Add(curve, neighbors = new HashSet<ElementId>());
                neighbors.Add(part);
            }
            public IEnumerable<ElementId> ExactTapHosts(IEnumerable<ElementId> failedTaps)
            {
                foreach (var id in failedTaps)
                {
                    if (!parts.TryGetValue(id, out var part)) continue;
                    // Chỉ loại ngay khi lỗi gọi đúng chân rẽ và nó có đúng một ống chủ trong lô.
                    var hosts = part.TapHosts.Where(touching.ContainsKey).Distinct().Take(2).ToArray();
                    if (hosts.Length == 1) yield return hosts[0];
                }
            }
            public bool HasHostPort(ElementId id) => parts[id].HasHostPort;
            public string Explain(Document doc, ElementId id) => parts[id].Difference(doc.GetElement(id));
            public Snapshot(MEPCurve curve) : this(new[] { curve }) { }
            public Snapshot(IEnumerable<MEPCurve> curves)
            {
                foreach (var curve in curves)
                    foreach (var part in Connectors(curve).SelectMany(Links).Select(c => c.Owner).Append(curve))
                    {
                        if (!parts.ContainsKey(part.Id)) parts.Add(part.Id, new Part(part));
                        Link(curve.Id, part.Id);
                    }
            }
            public List<ElementId> Changed(Document doc) => parts.Where(p => !p.Value.Matches(doc.GetElement(p.Key))).Select(p => p.Key).ToList();
            public IEnumerable<ElementId> Related(IEnumerable<ElementId> ids) =>
                ids.Where(dependents.ContainsKey).SelectMany(id => dependents[id]);
            public bool Matches(Document doc) => Changed(doc).Count == 0;
            public bool OnlySmallDrift(Document doc) => parts.All(p => p.Value.OnlySmallDrift(doc.GetElement(p.Key)));
        }

        sealed class Part
        {
            readonly XYZ first, last, point;
            readonly ElementId type;
            readonly Dictionary<int, Port> ports;
            public readonly bool HasHostPort;
            public readonly ElementId[] TapHosts;
            public Part(Element part)
            {
                type = part.GetTypeId();
                var curve = (part.Location as LocationCurve)?.Curve;
                if (curve != null) { first = curve.GetEndPoint(0); last = curve.GetEndPoint(1); }
                point = (part.Location as LocationPoint)?.Point;
                var connectors = Connectors(part).ToArray();
                ports = connectors.ToDictionary(c => c.Id, c => new Port(c));
                HasHostPort = connectors.Any(c => c.ConnectorType == ConnectorType.Curve);
                var fitting = (part as FamilyInstance)?.MEPModel as MechanicalFitting;
                TapHosts = fitting?.PartType == PartType.TapAdjustable || fitting?.PartType == PartType.TapPerpendicular
                    ? connectors.SelectMany(Links).Where(c => c.ConnectorType == ConnectorType.Curve).Select(c => c.Owner.Id).ToArray()
                    : new ElementId[0];
            }
            public bool OnlySmallDrift(Element e)
            {
                const double maxDrift = 1 / 304.8;
                if (e == null || e.GetTypeId() != type) return false;
                var curve = (e.Location as LocationCurve)?.Curve;
                if (first != null && (curve == null ||
                    first.DistanceTo(curve.GetEndPoint(0)) > maxDrift || last.DistanceTo(curve.GetEndPoint(1)) > maxDrift))
                    return false;
                var pt = (e.Location as LocationPoint)?.Point;
                if (point != null && (pt == null || point.DistanceTo(pt) > maxDrift)) return false;
                var actual = Connectors(e).ToArray();
                return actual.Length == ports.Count &&
                    actual.All(c => ports.TryGetValue(c.Id, out var port) && port.OnlySmallDrift(c, maxDrift));
            }
            public bool Matches(Element e) => Difference(e) == null;
            public string Difference(Element e)
            {
                if (e == null || e.GetTypeId() != type) return "mất phần tử hoặc đổi type";
                var curve = (e.Location as LocationCurve)?.Curve;
                if (first != null && (curve == null || !Same(first, curve.GetEndPoint(0)) || !Same(last, curve.GetEndPoint(1)))) return "đổi điểm đầu/cuối";
                var pt = (e.Location as LocationPoint)?.Point;
                if (point != null && (pt == null || !Same(point, pt))) return "dịch family";
                var actual = Connectors(e).ToArray();
                if (actual.Length != ports.Count) return "đổi số đầu nối";
                var mismatches = actual.Where(c => !ports.TryGetValue(c.Id, out var old) || !old.Matches(c)).ToArray();
                if (mismatches.Length == 0) return null;
                // Revit có thể đánh lại mã connector phụ. Đối chiếu đầy đủ hình học và các đầu nối ở phía đối diện.
                var remapped = new HashSet<int>();
                bool SamePorts()
                {
                    foreach (var original in ports.Values)
                    {
                        var matching = actual.Where(c => !remapped.Contains(c.Id) && original.MatchesPositionAndPeers(c)).Take(2).ToArray();
                        if (matching.Length != 1) return false;
                        remapped.Add(matching[0].Id);
                    }
                    return true;
                }
                if (SamePorts()) return null;
                return string.Join(", ", mismatches.Select(c => "đầu nối " + c.Id +
                    (ports.TryGetValue(c.Id, out var old) ? " (" + old.Difference(c) + ")" : " (mã connector)")));
            }
        }

        sealed class Port
        {
            readonly XYZ position, axis;
            readonly ConnectorType type;
            readonly Dictionary<Tuple<ElementId, int>, Peer> links;
            public Port(Connector c)
            {
                position = c.Origin;
                axis = c.CoordinateSystem.BasisZ;
                type = c.ConnectorType;
                links = Links(c).ToDictionary(k => Tuple.Create(k.Owner.Id, k.Id), k => new Peer(k));
            }
            bool AtSamePosition(Connector c) => type == c.ConnectorType && Same(position, c.Origin) &&
                axis.DistanceTo(c.CoordinateSystem.BasisZ) <= 1e-5;

            public bool Matches(Connector c)
            {
                if (!AtSamePosition(c)) return false;
                var current = Links(c).ToArray();
                return current.Length == links.Count && current.All(k =>
                    links.TryGetValue(Tuple.Create(k.Owner.Id, k.Id), out var old) && old.Matches(k));
            }

            public bool OnlySmallDrift(Connector c, double maxDrift)
            {
                if (type != c.ConnectorType || position.DistanceTo(c.Origin) > maxDrift ||
                    axis.DistanceTo(c.CoordinateSystem.BasisZ) > 1e-5) return false;
                var actual = Links(c).ToArray();
                return actual.Length == links.Count &&
                    actual.All(k => links.ContainsKey(Tuple.Create(k.Owner.Id, k.Id)));
            }

            public bool MatchesPositionAndPeers(Connector c)
            {
                if (!AtSamePosition(c)) return false;
                var current = Links(c).ToArray();
                if (current.Length != links.Count) return false;
                var remapped = new HashSet<Tuple<ElementId, int>>();
                foreach (var original in links.Values)
                {
                    var matching = current.Where(k => !remapped.Contains(Tuple.Create(k.Owner.Id, k.Id)) &&
                        original.Matches(k)).Take(2).ToArray();
                    if (matching.Length != 1) return false;
                    remapped.Add(Tuple.Create(matching[0].Owner.Id, matching[0].Id));
                }
                return true;
            }

            public string Difference(Connector c) => !Same(position, c.Origin) ?
                "dịch " + (position.DistanceTo(c.Origin) * 304.8).ToString("0.###") + " mm" :
                axis.DistanceTo(c.CoordinateSystem.BasisZ) > 1e-5 ? "hướng đổi" : "liên kết đổi";
        }

        sealed class Peer
        {
            readonly ElementId owner;
            readonly int id;
            readonly XYZ origin, axis;
            readonly ConnectorType type;
            public Peer(Connector c)
            {
                owner = c.Owner.Id;
                id = c.Id;
                type = c.ConnectorType;
                try { origin = c.Origin; axis = c.CoordinateSystem.BasisZ; }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException) { }
            }
            public bool Matches(Connector c)
            {
                if (c.Owner.Id != owner || c.ConnectorType != type) return false;
                if (origin == null || axis == null) return c.Id == id;
                try { return Same(origin, c.Origin) && axis.DistanceTo(c.CoordinateSystem.BasisZ) <= 1e-5; }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException) { return false; }
            }
        }

        sealed class FailureCapture : IFailuresPreprocessor
        {
            public string Message { get; private set; }
            public readonly HashSet<ElementId> Elements = new HashSet<ElementId>();
            public readonly HashSet<ElementId> Detached = new HashSet<ElementId>();
            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            {
                var failures = accessor.GetFailureMessages();
                if (failures.Count == 0) return FailureProcessingResult.Continue;
                Message = failures[0].GetDescriptionText();
                foreach (var failure in failures)
                {
                    var ids = failure.GetFailingElementIds();
                    Elements.UnionWith(ids);
                    var definition = failure.GetFailureDefinitionId();
                    if (definition == BuiltInFailures.ConnectorFailures.FittingMustBeOnDuct ||
                        definition == BuiltInFailures.ConnectorFailures.FittingMustBeOnDuctWarn ||
                        definition == BuiltInFailures.ConnectorFailures.FittingMustBeOnPipe ||
                        definition == BuiltInFailures.ConnectorFailures.FittingMustBeOnPipeWarn)
                        Detached.UnionWith(ids);
                }
                return FailureProcessingResult.ProceedWithRollBack;
            }
        }
    }
}
