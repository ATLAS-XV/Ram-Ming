// What is drawn by hand: steel plates, the live map of RAM, and the last hour.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace RamMing
{
    /// <summary>A text in the window: {a:S 'English|Greek'}</summary>
    [MarkupExtensionReturnType(typeof(string))]
    public sealed class S : MarkupExtension
    {
        readonly string both;
        public S(string both) { this.both = both; }
        public override object ProvideValue(IServiceProvider p) { return L.T(both); }
    }

    static class Paint
    {
        public static readonly Color HotC = C("#FF5A26"), MidC = C("#5A646D"), ColdC = C("#4FA3DA");
        public static readonly Brush Ink = B("#F2F5F7"), Dim = B("#9AA8B5"), Black = B("#0B0F13"), Hot = B("#FF5A26"), Cold = B("#4FA3DA"), Back = B("#0D1115"), Steel = B("#222B34"), Line = B("#2C3742"), Water = B("#11202B");
        public static readonly Typeface Bold = new Typeface(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Condensed);
        public static readonly Typeface Semi = new Typeface(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.SemiCondensed);
        public static readonly Typeface Plain = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        public static Color C(string s) { return (Color)ColorConverter.ConvertFromString(s); }
        public static Brush B(string s) { return B(C(s)); }
        public static Brush B(Color c) { SolidColorBrush b = new SolidColorBrush(c); b.Freeze(); return b; }
        public static Pen P(Brush b, double w) { Pen p = new Pen(b, w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }

        static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }

        /// <summary>1 in use (hot), 0.5 cooling (grey), 0 cold (ice).</summary>
        public static Color Heat(double h) { return h >= 0.5 ? Mix(MidC, HotC, (h - 0.5) * 2) : Mix(ColdC, MidC, h * 2); }

        public static Brush TextOn(Color c)
        {
            Func<byte, double> l = v => { double x = v / 255.0; return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); };
            double y = .2126 * l(c.R) + .7152 * l(c.G) + .0722 * l(c.B);
            return y > .19 ? Black : Ink;
        }

        public static FormattedText T(Visual v, string s, Typeface f, double size, Brush b)
        {
            return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, f, size, b, VisualTreeHelper.GetDpi(v).PixelsPerDip);
        }

        /// <summary>A plate with two corners cut off, like armour.</summary>
        public static Geometry Cut(Rect r, double cut)
        {
            cut = Math.Max(0, Math.Min(cut, Math.Min(r.Width, r.Height) * 0.45));
            return Poly(true, r.Left, r.Top, r.Right - cut, r.Top, r.Right, r.Top + cut, r.Right, r.Bottom, r.Left + cut, r.Bottom, r.Left, r.Bottom - cut);
        }

        public static Geometry Poly(bool closed, params double[] xy)
        {
            StreamGeometry g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
            {
                c.BeginFigure(new Point(xy[0], xy[1]), closed, closed);
                for (int i = 2; i < xy.Length; i += 2) c.LineTo(new Point(xy[i], xy[i + 1]), true, true);
            }
            g.Freeze();
            return g;
        }
    }

    public sealed class Plate : Decorator
    {
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(Plate), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty CutProperty = DependencyProperty.Register("Cut", typeof(double), typeof(Plate), new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public Brush Fill { get { return (Brush)GetValue(FillProperty); } set { SetValue(FillProperty, value); } }
        public double Cut { get { return (double)GetValue(CutProperty); } set { SetValue(CutProperty, value); } }
        protected override void OnRender(DrawingContext d) { d.DrawGeometry(Fill, null, Paint.Cut(new Rect(RenderSize), Cut)); }
    }

    /// <summary>All of the RAM as one picture: Windows on the left, programs in the middle, free on the right.</summary>
    public sealed class Map : FrameworkElement
    {
        sealed class Tile
        {
            public string Key, Name, Tip;
            public long Size;
            public double Heat, HeatFrom, HeatTo;
            public bool App, Free, Gone;
            public Rect From, To, Now;
            public double HitAt = -10;
        }
        sealed class Shot { public string Key; public double Start, Hit; public Point To; }

        const double Fly = .30, Move = .55, Shake = .35;
        readonly Dictionary<string, Tile> tiles = new Dictionary<string, Tile>();
        readonly List<Shot> shots = new List<Shot>();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly ToolTip tip = new ToolTip();
        Snapshot shown, waiting;
        Tile over;
        double moveStart = -10;
        bool running;
        public event Action<string> Picked;

        public Map()
        {
            ClipToBounds = true;
            ToolTip = tip;
            ToolTipService.SetInitialShowDelay(this, 150);
            Unloaded += delegate { Run(false); };
            SizeChanged += delegate { if (shown != null) Place(shown, false); };
        }

        double Now { get { return clock.Elapsed.TotalSeconds; } }

        void Run(bool on)
        {
            if (on == running) return;
            running = on;
            if (on) CompositionTarget.Rendering += Frame; else CompositionTarget.Rendering -= Frame;
        }

        public void Show(Snapshot s)
        {
            if (shots.Count > 0) { waiting = s; return; } // let the hits land first
            Place(s, SystemParameters.ClientAreaAnimation && shown != null);
        }

        /// <summary>Sends a ship into each of these programs.</summary>
        public void Strike(IEnumerable<string> keys)
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            double t = Math.Max(Now, shots.Count == 0 ? 0 : shots.Max(s => s.Start) + .12);
            foreach (string k in keys)
            {
                Tile x;
                if (!tiles.TryGetValue(k, out x) || x.Now.Width < 1) continue;
                shots.Add(new Shot { Key = k, Start = t, Hit = t + Fly, To = new Point(x.Now.Left + Math.Min(x.Now.Width / 2, 26), x.Now.Top + x.Now.Height / 2) });
                t += .12;
            }
            if (shots.Count > 0) Run(true);
        }

        void Place(Snapshot s, bool animate)
        {
            shown = s;
            double w = ActualWidth, h = ActualHeight;
            if (w < 50 || h < 50) return;
            long used = s.Ram.Total - s.Ram.Available, apps = s.Rows.Sum(r => r.Ram);
            long store = Math.Min(Math.Max(0, s.Store), Math.Max(0, used - apps)), system = Math.Max(0, used - apps - store);
            double k = w / s.Ram.Total, x = 0;
            HashSet<string> live = new HashSet<string>();
            Put(live, "#windows", L.T("Windows & shared|Windows και κοινά"), system, new Rect(0, 0, system * k, h), 0, L.T("Windows itself, drivers, security, files kept ready, and memory that apps share. Never touched|Τα ίδια τα Windows, οδηγοί, ασφάλεια, αρχεία σε ετοιμότητα και μνήμη που μοιράζονται οι εφαρμογές. Δεν αγγίζονται ποτέ"), animate);
            x += system * k;
            if (store > 0) Put(live, "#store", L.T("Packed|Συμπιεσμένα"), store, new Rect(x, 0, store * k, h), 0, L.T("Memory of idle apps, packed smaller by Windows|Μνήμη αδρανών εφαρμογών, συμπιεσμένη από τα Windows"), animate);
            x += store * k;
            double free = s.Ram.Available * k;
            Rect middle = new Rect(x, 0, Math.Max(0, w - x - free), h);
            List<Row> rows = s.Rows.Where(r => r.Ram > 0).OrderByDescending(r => r.Ram).ToList();
            List<Rect> rects = Squares(rows.Select(r => (double)r.Ram).ToList(), middle);
            for (int i = 0; i < rows.Count; i++) Put(live, rows[i].Key, rows[i].Name, rows[i].Ram, rects[i], rows[i].Heat, rows[i].Status, animate).App = true;
            Put(live, "#free", L.T("Free|Ελεύθερη RAM"), s.Ram.Available, new Rect(w - free, 0, free, h), 0, L.T("Room for whatever you open next|Χώρος για ό,τι ανοίξεις μετά"), animate).Free = true;
            foreach (Tile t in tiles.Values.Where(t => !live.Contains(t.Key)).ToList())
            {
                if (!animate) { tiles.Remove(t.Key); continue; }
                t.Gone = true; t.From = t.Now;
                t.To = new Rect(t.Now.X + t.Now.Width / 2, t.Now.Y + t.Now.Height / 2, 0, 0);
            }
            AutomationProperties.SetName(this, L.T("Map of RAM. |Χάρτης της RAM. ") + string.Join(", ", tiles.Values.Where(t => !t.Gone).OrderByDescending(t => t.Size).Select(t => t.Name + " " + Fmt.Size(t.Size))));
            if (over != null && !tiles.ContainsKey(over.Key)) Over(null);
            else if (over != null) Tell(over);
            moveStart = animate ? Now : -10;
            if (animate) Run(true);
            InvalidateVisual();
        }

        Tile Put(HashSet<string> live, string key, string name, long size, Rect r, double heat, string text, bool animate)
        {
            Tile t;
            live.Add(key);
            if (!tiles.TryGetValue(key, out t)) { tiles[key] = t = new Tile { Key = key, Heat = heat, Now = animate ? new Rect(r.X + r.Width / 2, r.Y + r.Height / 2, 0, 0) : r }; }
            t.Name = name; t.Size = size; t.Tip = text; t.Gone = false;
            t.From = animate ? t.Now : r; t.To = r; t.HeatFrom = t.Heat; t.HeatTo = heat;
            if (!animate) { t.Now = r; t.Heat = heat; }
            return t;
        }

        /// <summary>Squarified treemap: pieces as close to square as possible, area by size.</summary>
        static List<Rect> Squares(List<double> v, Rect box)
        {
            List<Rect> done = new List<Rect>();
            double sum = v.Sum(), area = box.Width * box.Height;
            if (sum <= 0 || area <= 0) { while (done.Count < v.Count) done.Add(new Rect(box.TopLeft, new Size(0, 0))); return done; }
            List<double> a = v.Select(x => x / sum * area).ToList();
            int i = 0;
            while (i < a.Count)
            {
                double side = Math.Min(box.Width, box.Height), rowSum = 0, best = double.MaxValue;
                int n = 0;
                while (i + n < a.Count)
                {
                    double s = rowSum + a[i + n], worst = Math.Max(side * side * a[i] / (s * s), s * s / (side * side * a[i + n]));
                    if (worst > best) break;
                    best = worst; rowSum = s; n++;
                }
                double thick = side > 0 ? rowSum / side : 0, at = 0;
                bool tall = box.Width >= box.Height;
                for (int j = 0; j < n; j++)
                {
                    double len = thick > 0 ? a[i + j] / thick : 0;
                    done.Add(tall ? new Rect(box.X, box.Y + at, thick, len) : new Rect(box.X + at, box.Y, len, thick));
                    at += len;
                }
                box = tall ? new Rect(box.X + thick, box.Y, Math.Max(0, box.Width - thick), box.Height) : new Rect(box.X, box.Y + thick, box.Width, Math.Max(0, box.Height - thick));
                i += n;
            }
            return done;
        }

        void Frame(object o, EventArgs e)
        {
            double now = Now;
            foreach (Shot s in shots)
            {
                Tile t;
                if (now >= s.Hit && tiles.TryGetValue(s.Key, out t) && t.HitAt < s.Start) t.HitAt = s.Hit;
            }
            if (shots.Count > 0 && now > shots.Max(s => s.Hit) + .16) { shots.Clear(); if (waiting != null) { Snapshot w = waiting; waiting = null; Place(w, true); } }
            double p = Math.Min(1, Math.Max(0, (now - moveStart) / Move)), k = 1 - Math.Pow(1 - p, 4); // Place, just above, may have started the move after 'now': a negative size is an error
            foreach (Tile t in tiles.Values.ToList())
            {
                t.Now = new Rect(t.From.X + (t.To.X - t.From.X) * k, t.From.Y + (t.To.Y - t.From.Y) * k, t.From.Width + (t.To.Width - t.From.Width) * k, t.From.Height + (t.To.Height - t.From.Height) * k);
                t.Heat = t.HeatFrom + (t.HeatTo - t.HeatFrom) * k;
                if (p >= 1 && t.Gone) tiles.Remove(t.Key);
            }
            InvalidateVisual();
            if (p >= 1 && shots.Count == 0 && tiles.Values.All(t => now - t.HitAt > Shake + .2)) Run(false);
        }

        protected override void OnRender(DrawingContext d)
        {
            double now = Now;
            d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // so the mouse is felt everywhere
            foreach (Tile t in tiles.Values.OrderBy(t => t.App))
            {
                Rect r = t.Now;
                if (r.Width < 3 || r.Height < 3) continue;
                double hit = now - t.HitAt, amp = hit >= 0 && hit < Shake ? (1 - hit / Shake) * 7 : 0;
                r = new Rect(r.X + 1 + Math.Sin(hit * 75) * amp, r.Y + 1, Math.Max(0, r.Width - 2), Math.Max(0, r.Height - 2));
                Color c = t.App ? Paint.Heat(t.Heat) : default(Color);
                Brush fill = t.App ? Paint.B(c) : t.Free ? Paint.Water : t.Key == "#store" ? Paint.Line : Paint.Steel;
                Geometry g = Paint.Cut(r, 12);
                d.DrawGeometry(fill, null, g);
                if (t == over && t.App) d.DrawGeometry(Paint.B(Color.FromArgb(46, 255, 255, 255)), null, g);
                if (amp > 0) d.DrawGeometry(Paint.B(Color.FromArgb((byte)(200 * (1 - hit / Shake)), 255, 255, 255)), null, g);
                Label(d, t, r, t.App ? Paint.TextOn(c) : Paint.Ink);
            }
            foreach (Shot s in shots) Ship(d, s, now);
        }

        void Label(DrawingContext d, Tile t, Rect r, Brush ink)
        {
            string text = t.Free ? L.T("FREE|ΕΛΕΥΘΕΡΗ") : t.Name;
            Typeface face = t.Free ? Paint.Bold : Paint.Semi;
            double size = t.Free ? 22 : Math.Min(19, Math.Max(13, Math.Sqrt(r.Width * r.Height) / 9));
            double pad = r.Width < 90 ? 7 : 9;
            if (text.IndexOf(' ') < 0) while (size > 12 && Paint.T(this, text, face, size, ink).Width + 2 * pad > r.Width) size--; // a bit smaller rather than no name
            FormattedText name = Paint.T(this, text, face, size, ink), ram = Paint.T(this, Fmt.Size(t.Size), Paint.Semi, Math.Max(12, size - 4), ink);
            if (name.Width + 2 * pad > r.Width && name.Height + ram.Height + 2 * pad <= r.Height)
            {
                name.MaxTextWidth = Math.Max(1, r.Width - 2 * pad); // two lines, but never a broken word
                name.MaxLineCount = 2;
                double longest = text.Split(' ').Max(w => Paint.T(this, w, face, size, ink).Width);
                if (longest > name.MaxTextWidth || text.IndexOf(' ') < 0 || name.Width < 1) name = null;
            }
            if (name != null && (name.Width + 2 * pad > r.Width + .5 || name.Height + 2 * pad > r.Height)) name = null;
            if (name == null) return; // a size alone says nothing; the tip has both
            d.DrawText(name, new Point(r.X + pad, r.Y + pad - 2));
            double top = name.Height;
            if (ram.Width + 2 * pad <= r.Width && top + ram.Height + 2 * pad <= r.Height + 2) d.DrawText(ram, new Point(r.X + pad, r.Y + pad - 2 + top));
        }

        /// <summary>The ram: a pointed bow that speeds up, hits, and throws sparks.</summary>
        void Ship(DrawingContext d, Shot s, double now)
        {
            double p = (now - s.Start) / Fly;
            if (p < 0) return;
            if (p < 1)
            {
                double x = -60 + (s.To.X + 60) * p * p, y = s.To.Y;
                d.DrawGeometry(Paint.B(Color.FromArgb(120, 255, 90, 38)), null, Paint.Poly(true, x - 70 - 260 * p, y, x - 40, y - 9, x - 40, y + 9));
                d.DrawGeometry(Paint.Ink, null, Paint.Poly(true, x, y + 3, x - 18, y - 6, x - 24, y - 15, x - 66, y - 12, x - 58, y + 13, x - 22, y + 13));
                return;
            }
            double q = (now - s.Hit) / .16;
            if (q > 1) return;
            Pen spark = Paint.P(Paint.B(Color.FromArgb((byte)(255 * (1 - q)), 255, 226, 200)), 3);
            for (int i = 0; i < 11; i++)
            {
                double a = i * 2.399, from = 10 + 40 * q, to = from + 14 + (i * 7 % 5) * 7;
                d.DrawLine(spark, new Point(s.To.X + Math.Cos(a) * from, s.To.Y + Math.Sin(a) * from), new Point(s.To.X + Math.Cos(a) * to, s.To.Y + Math.Sin(a) * to));
            }
        }

        void Tell(Tile t)
        {
            StackPanel p = new StackPanel();
            p.Children.Add(new TextBlock { Text = t.Name + "  " + Fmt.Size(t.Size), FontWeight = FontWeights.SemiBold });
            p.Children.Add(new TextBlock { Text = t.Tip, Foreground = Paint.Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            if (t.App) p.Children.Add(new TextBlock { Text = L.T("Click for options|Κλικ για επιλογές"), Foreground = Paint.Dim, Margin = new Thickness(0, 6, 0, 0) });
            tip.Content = p;
        }

        void Over(Tile t)
        {
            if (t == over) return;
            over = t;
            Cursor = t != null && t.App ? Cursors.Hand : Cursors.Arrow;
            tip.IsOpen = false;
            tip.Visibility = t == null ? Visibility.Collapsed : Visibility.Visible;
            if (t != null) { Tell(t); tip.PlacementTarget = this; tip.Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse; tip.IsOpen = true; }
            InvalidateVisual();
        }

        protected override void OnMouseMove(MouseEventArgs e) { Point p = e.GetPosition(this); Over(tiles.Values.FirstOrDefault(t => !t.Gone && t.Now.Contains(p))); }
        protected override void OnMouseLeave(MouseEventArgs e) { Over(null); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (over == null || !over.App || Picked == null) return;
            tip.IsOpen = false;
            Picked(over.Key);
        }
    }

    public struct Sample { public DateTime At; public long Free; }

    /// <summary>Free RAM in the last hour, with a mark for each thing done.</summary>
    public sealed class Hour : FrameworkElement
    {
        IList<Sample> data = new Sample[0];
        IList<Happening> marks = new Happening[0];
        long total = 1;
        double mouse = -1;
        const double Side = 44, B = 24, T = 6, R = 12;

        public void Show(IList<Sample> samples, IList<Happening> log, long ram) { data = samples; marks = log; total = ram; InvalidateVisual(); }

        protected override void OnMouseMove(MouseEventArgs e) { mouse = e.GetPosition(this).X; InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { mouse = -1; InvalidateVisual(); }

        protected override void OnRender(DrawingContext d)
        {
            double w = ActualWidth - Side - R, h = ActualHeight - T - B;
            if (w < 40 || h < 30) return;
            d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            DateTime now = DateTime.Now, start = now.AddHours(-1);
            double gb = 1 << 30, max = data.Count == 0 ? total / gb / 2 : data.Max(s => s.Free) / gb, step = max > 16 ? 8 : max > 8 ? 4 : max > 4 ? 2 : max > 2 ? 1 : .5;
            max = Math.Max(step, Math.Ceiling(max * 1.02 / step) * step);
            Func<DateTime, double> X = t => Side + w * (t - start).TotalMinutes / 60;
            Func<double, double> Y = v => T + h * (1 - v / max);
            for (double v = 0; v <= max + .01; v += step)
            {
                double y = Math.Round(Y(v)) + .5;
                d.DrawLine(new Pen(Paint.Line, 1), new Point(Side, y), new Point(Side + w, y));
                FormattedText t = Paint.T(this, v == 0 ? "0" : v.ToString("0.#", L.Culture) + " GB", Paint.Plain, 11, Paint.Dim);
                d.DrawText(t, new Point(Side - 8 - t.Width, y - t.Height / 2));
            }
            foreach (int m in new[] { 60, 30, 0 })
            {
                FormattedText t = Paint.T(this, m == 0 ? L.T("now|τώρα") : L.F("{0} min ago|πριν {0} λεπτά", m), Paint.Plain, 11, Paint.Dim);
                double x = X(now.AddMinutes(-m));
                d.DrawText(t, new Point(m == 60 ? x : m == 0 ? x - t.Width : x - t.Width / 2, T + h + 7));
            }
            List<Point> pts = data.Where(s => s.At >= start).Select(s => new Point(X(s.At), Y(s.Free / gb))).ToList();
            if (pts.Count == 0) return;
            if (pts.Count > 1)
            {
                List<double> xy = pts.SelectMany(p => new[] { p.X, p.Y }).ToList();
                d.DrawGeometry(Paint.B(Color.FromArgb(28, 79, 163, 218)), null, Paint.Poly(true, xy.Concat(new[] { pts.Last().X, T + h, pts[0].X, T + h }).ToArray()));
                d.DrawGeometry(null, Paint.P(Paint.Cold, 2), Paint.Poly(false, xy.ToArray()));
            }
            foreach (Happening m in marks.Where(m => m.At >= start && (m.Kind == Kind.Closed || m.Kind == Kind.Compressed)))
            {
                double x = X(m.At);
                d.DrawEllipse(Paint.Hot, new Pen(Paint.Back, 2), new Point(x, pts.OrderBy(p => Math.Abs(p.X - x)).First().Y), 5.5, 5.5);
            }
            if (mouse < pts[0].X - 10 || mouse > Side + w + 5) { d.DrawEllipse(Paint.Cold, new Pen(Paint.Back, 2), pts.Last(), 5.5, 5.5); return; }
            Point near = pts.OrderBy(p => Math.Abs(p.X - mouse)).First();
            Sample at = data.Where(s => s.At >= start).ElementAt(pts.IndexOf(near));
            Happening did = marks.Where(m => m.At >= start && Math.Abs(X(m.At) - near.X) < 7 && (m.Kind == Kind.Closed || m.Kind == Kind.Compressed)).OrderBy(m => Math.Abs(X(m.At) - near.X)).FirstOrDefault();
            d.DrawLine(new Pen(Paint.Dim, 1), new Point(near.X, T), new Point(near.X, T + h));
            d.DrawEllipse(did == null ? Paint.Cold : Paint.Hot, new Pen(Paint.Back, 2), near, 5.5, 5.5);
            FormattedText tip = Paint.T(this, at.At.ToString("HH:mm") + "   " + Fmt.Size(at.Free) + L.T(" free| ελεύθερα") + (did == null ? "" : "\n" + did.Title), Paint.Plain, 12, Paint.Ink);
            double bx = Math.Min(Math.Max(Side, near.X + 12), ActualWidth - tip.Width - 20);
            if (bx < near.X && bx + tip.Width + 20 > near.X) bx = Math.Max(0, near.X - tip.Width - 32);
            d.DrawRectangle(Paint.B("#2A343E"), new Pen(Paint.B("#4B5866"), 1), new Rect(bx, T + 4, tip.Width + 20, tip.Height + 12));
            d.DrawText(tip, new Point(bx + 10, T + 10));
        }
    }
}
