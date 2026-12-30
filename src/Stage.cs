using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace X3Pro
{
    /// <summary>The rendered mouse: colour variants, clickable parts, labels and the indicator light.</summary>
    public class Stage
    {
        class Part { public int Slot; public string Name, Mask; public double X, Y; public Point[] Line; public Rectangle Glow; public byte[] Alpha; public RadioButton Label; public TextBlock Action; }
        // Label position, then the leader line from the label to the part (picture made by art/mouse.py).
        static readonly Part[] Defs =
        {
            new Part { Slot = 0, Name = "Left click", Mask = "left", X = 14, Y = 0, Line = P(169,56, 169,265) },
            new Part { Slot = 2, Name = "Wheel", Mask = "wheel", X = 202, Y = 0, Line = P(253,56, 253,193) },
            new Part { Slot = 6, Name = "DPI button", Mask = "dpi", X = 390, Y = 0, Line = P(412,56, 412,110, 304,218) },
            new Part { Slot = 1, Name = "Right click", Mask = "right", X = 578, Y = 0, Line = P(600,56, 600,90, 396,181) },
            new Part { Slot = 3, Name = "Front side", Mask = "front", X = 14, Y = 490, Line = P(237,365, 237,518, 186,518) },
            new Part { Slot = 4, Name = "Rear side", Mask = "rear", X = 14, Y = 562, Line = P(302,411, 302,590, 186,590) },
        };
        static Point[] P(params double[] v) { return Enumerable.Range(0, v.Length / 2).Select(i => new Point(v[2 * i], v[2 * i + 1])).ToArray(); }
        public static readonly int[] Slots = { 0, 1, 2, 3, 4, 6 };

        static readonly string[] SkinFiles = { "negru", "alb", "rosu", "mov", "portocaliu" }, SkinNames = { "Black", "White", "Red", "Purple", "Orange" }, SkinColors = { "#17191C", "#EEF0F2", "#C4161C", "#7D66C9", "#EE6A14" };
        const int HitWidth = 300;

        readonly Window _w; readonly Canvas _stage, _callouts; readonly Grid _box; readonly Image _image; readonly Rectangle _led;
        readonly string _skinPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "culoare.txt");
        Part _hover; int _hitHeight; bool _picking;
        /// <summary>Slot of the chosen button, or -1.</summary>
        public int Selected { get; private set; }
        public event Action SelectionChanged;

        public Stage(Window w)
        {
            _w = w; _stage = (Canvas)w.FindName("Stage"); _callouts = (Canvas)w.FindName("Callouts"); _box = (Grid)w.FindName("MouseBox"); _image = (Image)w.FindName("MouseImage");
            var accent = (Brush)w.FindResource("Accent");
            foreach (var p in Defs)
            {
                var part = p;
                p.Alpha = Alpha(p.Mask);
                p.Glow = new Rectangle { Fill = accent, OpacityMask = new ImageBrush(Load("mask-" + p.Mask, 0)), Opacity = 0 }; _box.Children.Add(p.Glow);
                _callouts.Children.Add(new Polyline { Points = new PointCollection(p.Line), Stroke = new SolidColorBrush(Color.FromArgb(150, 235, 240, 245)), StrokeThickness = 1.2, IsHitTestVisible = false });
                var end = p.Slot > 2 && p.Slot < 6 ? p.Line[0] : p.Line[p.Line.Length - 1];
                var dot = new Ellipse { Width = 9, Height = 9, Fill = Brushes.White, IsHitTestVisible = false }; Canvas.SetLeft(dot, end.X - 4.5); Canvas.SetTop(dot, end.Y - 4.5); _callouts.Children.Add(dot);
                p.Action = new TextBlock { FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
                var text = new StackPanel(); text.Children.Add(new TextBlock { Text = p.Name, FontSize = 12.5, Foreground = (Brush)w.FindResource("Muted") }); text.Children.Add(p.Action);
                p.Label = new RadioButton { Style = (Style)w.FindResource("Callout"), Content = text }; Canvas.SetLeft(p.Label, p.X); Canvas.SetTop(p.Label, p.Y); _callouts.Children.Add(p.Label);
                p.Label.Checked += (s, e) => Select(part.Slot);
                p.Label.MouseEnter += (s, e) => Hover(part); p.Label.MouseLeave += (s, e) => Hover(null);
            }
            _led = new Rectangle { OpacityMask = new ImageBrush(Load("mask-led", 0)) }; _box.Children.Add(_led);
            _stage.MouseMove += (s, e) => { if (_picking && e.OriginalSource == _stage) Hover(At(e.GetPosition(_box))); };
            _stage.MouseLeave += (s, e) => Hover(null);
            _stage.MouseLeftButtonDown += (s, e) => { if (_picking && e.OriginalSource == _stage) Select(_hover == null ? -1 : _hover.Slot); };
            BuildSkins();
            Selected = -1;   // nothing is lit until the user picks a button
        }

        static BitmapSource Load(string name, int width)
        {
            var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; if (width > 0) b.DecodePixelWidth = width;
            b.StreamSource = Assembly.GetExecutingAssembly().GetManifestResourceStream(name + ".png"); b.EndInit(); b.Freeze(); return b;
        }
        byte[] Alpha(string mask)
        {
            var b = new FormatConvertedBitmap(Load("mask-" + mask, HitWidth), PixelFormats.Bgra32, null, 0); _hitHeight = b.PixelHeight;
            var px = new byte[HitWidth * 4 * _hitHeight]; b.CopyPixels(px, HitWidth * 4, 0);
            return Enumerable.Range(0, HitWidth * _hitHeight).Select(i => px[i * 4 + 3]).ToArray();
        }
        Part At(Point p)
        {
            int x = (int)(p.X / _box.Width * HitWidth), y = (int)(p.Y / _box.Height * _hitHeight);
            return x < 0 || y < 0 || x >= HitWidth || y >= _hitHeight ? null : Defs.FirstOrDefault(d => d.Alpha[y * HitWidth + x] > 100);
        }
        /// <summary>Slot of the button drawn at a point of the stage, or -1.</summary>
        public int SlotAt(Point stage) { var p = At(new Point(stage.X - Canvas.GetLeft(_box), stage.Y - Canvas.GetTop(_box))); return p == null ? -1 : p.Slot; }

        public static void Fade(UIElement e, double to) { e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 160 : 0))); }
        void Hover(Part p) { if (p == _hover) return; _hover = p; _stage.Cursor = p == null ? null : Cursors.Hand; Glow(); }
        void Glow() { foreach (var d in Defs) Fade(d.Glow, !_picking ? 0 : d.Slot == Selected ? 0.62 : d == _hover ? 0.3 : 0); }

        public void Select(int slot)
        {
            Selected = slot; foreach (var d in Defs) d.Label.IsChecked = d.Slot == slot; Glow();
            if (SelectionChanged != null) SelectionChanged();
        }
        public string SelectedName { get { return Selected < 0 ? "Buttons" : Defs.First(d => d.Slot == Selected).Name; } }
        public void SetAction(int slot, string text) { var d = Defs.First(x => x.Slot == slot); d.Action.Text = text.Split('(')[0].Trim(); d.Label.ToolTip = text; }
        public void SetLed(Color c) { _led.Fill = new SolidColorBrush(c); }
        /// <summary>Labels and part picking are only available on the buttons page.</summary>
        public void ShowParts(bool on) { _picking = on; _callouts.IsHitTestVisible = on; _callouts.IsEnabled = on; Hover(null); Fade(_callouts, on ? 1 : 0); Glow(); }
        public void SetAwake(bool on) { Fade(_box, on ? 1 : 0.85); }

        void BuildSkins()
        {
            string saved = "negru"; try { if (File.Exists(_skinPath)) saved = File.ReadAllText(_skinPath).Trim(); } catch (IOException) { }
            if (!SkinFiles.Contains(saved)) saved = "negru";
            var panel = (StackPanel)_w.FindName("Skins");
            for (int k = 0; k < SkinFiles.Length; k++)
            {
                string file = SkinFiles[k];
                var b = new RadioButton { Style = (Style)_w.FindResource("Swatch"), ToolTip = SkinNames[k] + " (only the picture in this app)", Background = (Brush)new BrushConverter().ConvertFromString(SkinColors[k]), IsChecked = file == saved };
                System.Windows.Automation.AutomationProperties.SetName(b, SkinNames[k]);
                b.Checked += (s, e) => { _image.Source = Load("mouse-" + file, 0); try { File.WriteAllText(_skinPath, file); } catch (Exception ex) { if (!(ex is IOException || ex is UnauthorizedAccessException)) throw; } };
                panel.Children.Add(b);
            }
            _image.Source = Load("mouse-" + saved, 0);
        }
    }
}
