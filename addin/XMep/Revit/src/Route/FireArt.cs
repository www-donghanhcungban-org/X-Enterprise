using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace XMEP.BoLenh {
internal static class FireArt {
    static readonly BitmapSource[] cache = new BitmapSource[23];
    // Each path starts at the main and ends at the sprinkler.
    static readonly string[] branches = {
        "M28,40 L51,23 V10", "M28,40 L51,23 L64,27 V9",
        "M28,40 L44,28 V39 L61,26 V12", "M39,43 V16",
        "M28,19 L9,34 V57", "M28,19 V8 L9,23 V57",
        "M28,19 V8 L46,13 L19,34 V57", "M28,19 V32 L9,47 V63",
        "M28,19 V8 L12,20 V36 L23,39 V59",
        "M28,19 L22,24 C10,7 6,20 6,41 V52", "M28,19 L24,22 C11,32 6,27 6,41 V52",
        "M28,19 L13,31 Q6,35 6,41 V52"
    };
    // Cabinet ports are at x=52 and x=108, on the lid or side.
    static readonly string[] feeds = {
        "M52,12 V50 M108,19 V57",
        "M33,10 V66 L40,67 M89,17 V73 L96,74",
        "M44,11 V49 M60,13 V51",
        "M26,9 V64 L40,66 M78,15 V71 L64,69",
        "M26,9 V72 L40,74 M26,57 L40,59",
        "M52,12 V33 M44,49 V32 L60,34 V51",
        "M44,11 V49 M44,32 L60,34 V51",
        "M52,12 V33 M40,66 L26,64 V30 L78,36 V71 L64,69",
        "M26,9 V64 L40,66 M26,30 L78,36 V71 L64,69"
    };

    static void Pipe(DrawingContext d, string path, double width) {
        var g = Geometry.Parse(path);
        foreach (var pen in new[] {
            new Pen(Brushes.Maroon, width), new Pen(Brushes.Red, width * .74)
        }) {
            pen.LineJoin = PenLineJoin.Round;
            d.DrawGeometry(null, pen, g);
        }
    }

    static void Sprinklers(DrawingContext d, int n) {
        bool up = n < 4;
        Pipe(d, up ? "M5,33 L155,78" : "M10,14 L154,54", 3);
        for (int i=0; i<2; i++) {
            d.PushTransform(new TranslateTransform(i*90, i*(up ? 27 : 25)));
            Pipe(d, branches[n], 2);
            Point end, tangent;
            Geometry.Parse(branches[n]).GetFlattenedPathGeometry().GetPointAtFractionLength(1, out end, out tangent);
            d.PushTransform(new TranslateTransform(end.X, end.Y));
            if (up) d.PushTransform(new ScaleTransform(1,-1));
            d.DrawGeometry(Brushes.Goldenrod, new Pen(Brushes.Black,.8), Geometry.Parse("M-2,0 H2 L0,5 Z M-3,5 H3 V6 H-3 Z"));
            if (up) d.Pop();
            d.Pop();
            d.Pop();
        }
    }

    static void Cabinets(DrawingContext d, int n) {
        bool single = n>=15;
        Pipe(d,"M6,6 L154,25",5);
        if (single) d.PushTransform(new TranslateTransform(28,3.6));
        Pipe(d, feeds[n-13], 2.6);
        for (int i=0; i<(single ? 1 : 2); i++) {
            d.PushTransform(new TranslateTransform(56*i,7*i));
            var edge = new Pen(Brushes.Black,1);
            d.DrawGeometry(Brushes.Maroon,edge,Geometry.Parse("M40,48 L46,45 L70,49 V80 L64,84 L40,80 Z"));
            d.DrawGeometry(Brushes.Red,edge,Geometry.Parse("M40,48 L64,52 V84 L40,80 Z"));
            d.DrawGeometry(Brushes.DarkSlateGray,edge,Geometry.Parse("M43,52 L61,55 V80 L43,77 Z"));
            d.DrawEllipse(null,new Pen(Brushes.IndianRed,3),new Point(52,62),6,6);
            Pipe(d,"M45,75 V71 H59 V77",3);
            if (n>=15) Pipe(d,"M52,71 V76",2);
            d.Pop();
        }
        if (single) d.Pop();
    }

    internal static BitmapSource For(int group,int variant) {
        int n=group<0?22:FirePanel.Base[group]+Math.Max(1,variant)-1;
        if(cache[n]!=null)return cache[n];
        var shape=new DrawingVisual();
        using(var d=shape.RenderOpen()){
            if(n==22){
                var red=new SolidColorBrush(Color.FromRgb(220,54,36));
                d.DrawGeometry(red,null,Geometry.Parse("M32,2 C34,23 6,26 11,44 C15,69 52,68 55,42 Q57,29 42,17 L41,29 Q39,9 32,2 Z"));
                d.DrawGeometry(Brushes.Orange,null,Geometry.Parse("M33,31 Q13,57 33,59 Q50,54 33,31 Z"));
            } else if(n<12) Sprinklers(d,n);
            else if(n==12) {
                // One vertical bridge between perpendicular pipes at different elevations.
                Pipe(d,"M10,40 L150,26",2.4);
                Pipe(d,"M5,49 L155,79",5);
                Pipe(d,"M80,33 V64",3);
                foreach(int y in new[]{33,64})
                    d.DrawEllipse(Brushes.Red,new Pen(Brushes.Maroon,1),new Point(80,y),3,2);
            } else Cabinets(d,n);
        }
        int w=n==22?64:160,h=n==22?64:96;
        var bmp=new RenderTargetBitmap(w*2,h*2,192,192,PixelFormats.Pbgra32);
        bmp.Render(shape);
        bmp.Freeze();
        return cache[n]=bmp;
    }
}
}
