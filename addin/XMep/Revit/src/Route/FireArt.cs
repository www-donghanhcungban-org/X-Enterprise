using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace XMEP.BoLenh {
internal static class FireArt {
    static readonly BitmapSource[] cache = new BitmapSource[23];
    // Each path starts at the main and ends at the sprinkler.
    static readonly string[] branches = {
        "M28,40 L51,23 V10", "M28,40 L39,31 L49,34 L62,22 V8",
        "M28,40 L44,28 V39 L61,26 V12", "M39,43 V16",
        "M28,19 L9,34 V57", "M28,19 V8 L9,23 V57",
        "M28,19 V8 L46,13 L19,34 V57", "M28,19 V32 L9,47 V63",
        "M28,19 V8 L12,20 V36 L23,39 V59",
        "M28,19 V12 Q4,15 13,49", "M28,19 C28,45 8,27 10,55",
        "M28,19 V31 L16,40 Q8,46 11,61"
    };
    // Cabinet ports are at x=52 and x=108, on the lid or side.
    static readonly string[] feeds = {
        "M52,12 V50 M108,19 V57",
        "M33,10 V66 L40,67 M89,17 V73 L96,74",
        "M47,11 V50 M57,12 V51 M103,18 V57 M113,19 V58",
        "M31,9 V60 L40,61 M36,10 V73 L40,74 M87,16 V67 L96,68 M92,17 V80 L96,81",
        "M31,9 V73 L40,74 M31,60 L40,61 M87,16 V80 L96,81 M87,67 L96,68",
        "M52,12 V35 M47,50 V34 L57,36 V51 M108,19 V42 M103,57 V41 L113,43 V58",
        "M47,11 V50 M47,34 L57,36 V51 M103,18 V57 M103,41 L113,43 V58",
        "M52,12 V34 M40,66 L32,65 V31 L72,37 V70 L64,69 M108,19 V41 M96,73 L88,72 V38 L128,44 V77 L120,76",
        "M32,9 V65 L40,66 M32,31 L72,37 V70 L64,69 M88,16 V72 L96,73 M88,38 L128,44 V77 L120,76"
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
        if (single) {
            d.PushTransform(new TranslateTransform(28,3.6));
            d.PushClip(new RectangleGeometry(new Rect(0,0,80,96)));
        }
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
        if (single) { d.Pop(); d.Pop(); }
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
                Pipe(d,"M4,29 L156,61",5);
                Pipe(d,"M5,46 L155,78",3);
                Pipe(d,"M32,35 L22,49 M79,45 L69,60 M126,55 L116,70",2);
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
