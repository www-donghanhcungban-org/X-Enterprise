using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using F=System.Windows.Forms;
using G=System.Drawing;

namespace XMEP.DimMEP
{
    internal sealed class ScanPlacement
    {
        internal readonly Chain[] Chains;
        readonly XYZ[] axes;
        readonly double[] lows, highs;

        internal ScanPlacement(View view,IEnumerable<MEPCurve> curves,Chain[] chains)
        {
            Chains=chains;
            axes=chains.Select(c=>c.Across(view)).ToArray();
            var ends=curves.Select(Marks.Axis).SelectMany(line=>new[]{line.GetEndPoint(0),line.GetEndPoint(1)}).ToArray();
            lows=axes.Select(axis=>ends.Min(p=>p.DotProduct(axis))).ToArray();
            highs=axes.Select(axis=>ends.Max(p=>p.DotProduct(axis))).ToArray();
        }

        internal Chain At(XYZ point)
        {
            if(Chains.Length==1)return Chains[0];
            var x=OutsideDistance(point,0);
            var y=OutsideDistance(point,1);
            if(Math.Abs(x-y)<1e-9)return Chains[1].Marks.Length>Chains[0].Marks.Length?Chains[1]:Chains[0];
            return y>x?Chains[1]:Chains[0];
        }

        double OutsideDistance(XYZ point,int index)
        {
            var position=point.DotProduct(axes[index]);
            return Math.Max(lows[index]-position,position-highs[index]);
        }
    }

    internal sealed class ScanViewport
    {
        internal readonly G.Rectangle Screen;
        readonly XYZ right,up;
        readonly double left,top,width,height;

        internal ScanViewport(G.Rectangle screen,XYZ first,XYZ last,XYZ right,XYZ up)
        {
            Screen=screen;
            this.right=right;
            this.up=up;
            var x1=first.DotProduct(right);
            var x2=last.DotProduct(right);
            var y1=first.DotProduct(up);
            var y2=last.DotProduct(up);
            left=Math.Min(x1,x2);
            top=Math.Max(y1,y2);
            width=Math.Abs(x2-x1);
            height=Math.Abs(y2-y1);
        }

        internal bool Ready { get { return Screen.Width>0 && Screen.Height>0 && width>1e-9 && height>1e-9; } }

        internal XYZ ModelPoint(G.Point cursor)
        {
            var x=left+(cursor.X-Screen.Left)*width/Screen.Width;
            var y=top-(cursor.Y-Screen.Top)*height/Screen.Height;
            return right*x+up*y;
        }

        internal G.PointF LocalPoint(XYZ point)
        {
            return new G.PointF((float)((point.DotProduct(right)-left)*Screen.Width/width),
                (float)((top-point.DotProduct(up))*Screen.Height/height));
        }

        internal float Pixels(double modelFeet) { return (float)(modelFeet*Screen.Height/height); }

        internal bool SameWindow(ScanViewport other)
        {
            return other!=null && Screen==other.Screen && left==other.left && top==other.top &&
                width==other.width && height==other.height;
        }
    }

    internal sealed class ScanPreview : F.Form
    {
        // Layered and transparent input let Revit own every click and Esc.
        const int WsExTransparent=0x20, WsExNoActivate=0x08000000;
        static readonly G.Color Ink=G.Color.FromArgb(73,224,255);
        readonly UIView uiView;
        readonly XYZ right,up;
        readonly ScanPlacement placement;
        readonly Dictionary<Chain,string[]> labels;
        readonly F.Timer timer;
        readonly string fontName;
        readonly double textSize, textGap;
        G.Font textFont;
        ScanViewport viewport;
        G.Point lastCursor;
        bool hasFrame;
        Chain chain;
        XYZ point;
        int frames;
        internal int Frames { get { return frames; } }

        internal static ScanPreview Open(UIDocument ui,View view,DimensionType style,ScanPlacement placement)
        {
            var source=ui.GetOpenUIViews().FirstOrDefault(v=>v.ViewId==view.Id);
            if(source==null)throw new InvalidOperationException("Không thấy cửa sổ mặt bằng để hiện dim xem trước.");
            var preview=new ScanPreview(source,view,style,placement);
            try
            {
                preview.UpdateFrame(F.Cursor.Position);
                preview.Show(new WindowOwner(ui.Application.MainWindowHandle));
                preview.timer.Start();
                return preview;
            }
            catch
            {
                preview.Dispose();
                throw;
            }
        }

        ScanPreview(UIView source,View view,DimensionType style,ScanPlacement placement)
        {
            uiView=source;
            right=view.RightDirection;
            up=view.UpDirection;
            this.placement=placement;
            var fontParameter=style.get_Parameter(BuiltInParameter.TEXT_FONT);
            var fontFamily=fontParameter==null?null:fontParameter.AsString();
            fontName=string.IsNullOrWhiteSpace(fontFamily)?"Arial":fontFamily;
            textSize=GetPaperLength(style,BuiltInParameter.TEXT_SIZE,2.5)*view.Scale;
            textGap=GetPaperLength(style,BuiltInParameter.TEXT_DIST_TO_LINE,0.8)*view.Scale;
            var units=view.Document.GetUnits();
            var format=new FormatValueOptions();
            var options=style.GetUnitsFormatOptions();
            if(options!=null && !options.UseDefault)format.SetFormatOptions(options);
            labels=placement.Chains.ToDictionary(c=>c,c=>c.Distances().Select(d=>
                UnitFormatUtils.Format(units,SpecTypeId.Length,d,false,format)).ToArray());

            AccessibleName="X-MEP dim xem trước theo chuột";
            FormBorderStyle=F.FormBorderStyle.None;
            StartPosition=F.FormStartPosition.Manual;
            ShowInTaskbar=false;
            AutoScaleMode=F.AutoScaleMode.None;
            DoubleBuffered=true;
            BackColor=G.Color.Magenta;
            TransparencyKey=BackColor;
            timer=new F.Timer{Interval=25};
            timer.Tick+=(sender,args)=>UpdateFrame(F.Cursor.Position);
        }

        static double GetPaperLength(DimensionType style,BuiltInParameter id,double mm)
        {
            var value=style.get_Parameter(id);
            return value!=null && value.StorageType==StorageType.Double && value.HasValue?value.AsDouble():mm/Chain.Mm;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override F.CreateParams CreateParams
        {
            get
            {
                var options=base.CreateParams;
                options.ExStyle|=WsExTransparent|WsExNoActivate;
                return options;
            }
        }

        protected override void WndProc(ref F.Message message)
        {
            if(message.Msg==0x84)
            {
                message.Result=new IntPtr(-1); // HTTRANSPARENT
                return;
            }
            base.WndProc(ref message);
        }

        internal void UpdateFrame(G.Point cursor)
        {
            ScanViewport next;
            try
            {
                // UI thread inside Revit's native PickPoint loop. Read viewport only so zoom/pan follows the view.
                var rectangle=uiView.GetWindowRectangle();
                var corners=uiView.GetZoomCorners();
                next=new ScanViewport(G.Rectangle.FromLTRB(rectangle.Left,rectangle.Top,rectangle.Right,rectangle.Bottom),
                    corners[0],corners[1],right,up);
            }
            catch(Autodesk.Revit.Exceptions.ApplicationException)
            {
                ClearFrame();
                return;
            }
            if(!next.Ready || !next.Screen.Contains(cursor))
            {
                ClearFrame();
                return;
            }
            if(hasFrame && cursor==lastCursor && next.SameWindow(viewport))return;
            if(Bounds!=next.Screen)Bounds=next.Screen;
            viewport=next;
            lastCursor=cursor;
            point=next.ModelPoint(cursor);
            chain=placement.At(point);
            hasFrame=true;
            frames++;
            Invalidate();
        }

        void ClearFrame()
        {
            if(!hasFrame)return;
            hasFrame=false;
            Invalidate();
        }

        protected override void OnPaint(F.PaintEventArgs e)
        {
            base.OnPaint(e);
            PaintPreview(e.Graphics);
        }

        internal void PaintPreview(G.Graphics canvas)
        {
            if(!hasFrame)return;
            var screen=viewport;
            var steps=chain.Marks;
            var axis=chain.Direction;
            var modelStart=screen.LocalPoint(point);
            var modelEnd=screen.LocalPoint(point+axis);
            var dx=modelEnd.X-modelStart.X;
            var dy=modelEnd.Y-modelStart.Y;
            var length=(float)Math.Sqrt(dx*dx+dy*dy);
            if(length<1e-6f)return;
            var across=new G.PointF(dy/length,-dx/length);
            var angle=(float)(Math.Atan2(dy,dx)*180/Math.PI);
            var pixelSize=Math.Max(7,Math.Min(90,screen.Pixels(textSize)));
            if(textFont==null || Math.Abs(textFont.Size-pixelSize)>0.05f)
            {
                if(textFont!=null)textFont.Dispose();
                textFont=new G.Font(fontName,pixelSize,G.GraphicsUnit.Pixel);
            }
            var list=new G.PointF[steps.Length];

            using(var line=new G.Pen(Ink,1))
            using(var witness=new G.Pen(G.Color.FromArgb(42,157,184),1))
            using(var text=new G.SolidBrush(Ink))
            using(var shade=new G.SolidBrush(G.Color.FromArgb(25,34,46)))
            using(var format=new G.StringFormat(G.StringFormat.GenericTypographic){Alignment=G.StringAlignment.Center})
            {
                for(int i=0;i<steps.Length;i++)
                {
                    var anchor=steps[i].Point;
                    var onLine=point+axis*(anchor-point).DotProduct(axis);
                    list[i]=screen.LocalPoint(onLine);
                    canvas.DrawLine(witness,screen.LocalPoint(anchor),list[i]);
                }
                canvas.DrawLine(line,list[0],list[list.Length-1]);
                foreach(var tick in list)
                    canvas.DrawLine(line,tick.X-across.X*4,tick.Y-across.Y*4,tick.X+across.X*4,tick.Y+across.Y*4);
                var numbers=labels[chain];
                for(int i=0;i<numbers.Length;i++)
                {
                    var a=list[i];
                    var b=list[i+1];
                    var size=canvas.MeasureString(numbers[i],textFont,G.PointF.Empty,G.StringFormat.GenericTypographic);
                    if(Math.Abs(a.X-b.X)+Math.Abs(a.Y-b.Y)<size.Width+4 && numbers.Length>1)continue;
                    var position=canvas.Save();
                    try
                    {
                        canvas.TranslateTransform((a.X+b.X)/2,(a.Y+b.Y)/2);
                        canvas.RotateTransform(angle);
                        var y=-size.Height-Math.Max(2,screen.Pixels(textGap));
                        canvas.FillRectangle(shade,-size.Width/2-2,y,size.Width+4,size.Height);
                        canvas.DrawString(numbers[i],textFont,text,new G.PointF(0,y),format);
                    }
                    finally { canvas.Restore(position); }
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing)
            {
                if(timer!=null)timer.Dispose();
                if(textFont!=null)textFont.Dispose();
            }
            base.Dispose(disposing);
        }

        sealed class WindowOwner : F.IWin32Window
        {
            internal WindowOwner(IntPtr handle){Handle=handle;}
            public IntPtr Handle { get; private set; }
        }
    }
}
