using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace X3Pro
{
    /// <summary>The rendered mouse: colour variants, clickable parts, labels and the indicator light. Same layout as src/Stage.cs.</summary>
    public class Stage
    {
        class Part { public int Slot; public string Name, Mask; public double X, Y; public Point[] Line; public Rectangle Glow; public byte[] Alpha; public RadioButton Label; public TextBlock Action; }
        readonly Part[] _parts =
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

        readonly Canvas _stage, _callouts; readonly Panel _box; readonly Image _image; readonly Rectangle _led;
        static string SkinPath { get { return System.IO.Path.Combine(Mouse.DataDir, "color.txt"); } }
        Part _hover; int _hitHeight; bool _picking, _selecting;
        /// <summary>Slot of the chosen button, or -1.</summary>
        public int Selected { get; private set; } = -1;
        public event Action SelectionChanged;

        public Stage(Canvas stage, Canvas callouts, Panel box, Image image, Panel skins, IBrush accent, IBrush muted)
        {
            _stage = stage; _callouts = callouts; _box = box; _image = image;
            CanFade(_box, _callouts);
            foreach (var p in _parts)
            {
                var part = p;
                p.Alpha = Alpha(p.Mask);
                p.Glow = new Rectangle { Fill = accent, OpacityMask = Mask(p.Mask), Opacity = 0 }; CanFade(p.Glow); _box.Children.Add(p.Glow);
                _callouts.Children.Add(new Polyline { Points = p.Line.ToList(), Stroke = new SolidColorBrush(Color.FromArgb(150, 235, 240, 245)), StrokeThickness = 1.2, IsHitTestVisible = false });
                var end = p.Slot > 2 && p.Slot < 6 ? p.Line[0] : p.Line[p.Line.Length - 1];
                var dot = new Ellipse { Width = 9, Height = 9, Fill = Brushes.White, IsHitTestVisible = false }; Canvas.SetLeft(dot, end.X - 4.5); Canvas.SetTop(dot, end.Y - 4.5); _callouts.Children.Add(dot);
                p.Action = new TextBlock { FontSize = 14.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
                var text = new StackPanel(); text.Children.Add(new TextBlock { Text = p.Name, FontSize = 12.5, Foreground = muted }); text.Children.Add(p.Action);
                p.Label = new RadioButton { Content = text, GroupName = "part" }; p.Label.Classes.Add("callout"); AutomationProperties.SetName(p.Label, p.Name);
                Canvas.SetLeft(p.Label, p.X); Canvas.SetTop(p.Label, p.Y); _callouts.Children.Add(p.Label);
                p.Label.IsCheckedChanged += (s, e) => { if (!_selecting && part.Label.IsChecked == true) Select(part.Slot); };
                p.Label.PointerEntered += (s, e) => Hover(part); p.Label.PointerExited += (s, e) => Hover(null);
            }
            _led = new Rectangle { OpacityMask = Mask("led") }; _box.Children.Add(_led);
            _stage.PointerMoved += (s, e) => { if (_picking && e.Source == _stage) Hover(At(e.GetPosition(_box))); };
            _stage.PointerExited += (s, e) => Hover(null);
            _stage.PointerPressed += (s, e) => { if (!_picking || e.Source != _stage) return; Hover(At(e.GetPosition(_box))); Select(_hover == null ? -1 : _hover.Slot); };
            BuildSkins(skins);
        }

        static Stream Asset(string name) { return AssetLoader.Open(new Uri("avares://attack-shark-control/Assets/" + name + ".png")); }
        static Bitmap Load(string name) { using (var s = Asset(name)) return new Bitmap(s); }
        static ImageBrush Mask(string name) { return new ImageBrush(Load("mask-" + name)) { Stretch = Stretch.Fill }; }
        byte[] Alpha(string mask)
        {
            using (var s = Asset("mask-" + mask)) using (var b = WriteableBitmap.DecodeToWidth(s, HitWidth)) using (var f = b.Lock())
            {
                _hitHeight = f.Size.Height; var px = new byte[f.RowBytes * _hitHeight]; Marshal.Copy(f.Address, px, 0, px.Length); int row = f.RowBytes;
                return Enumerable.Range(0, HitWidth * _hitHeight).Select(i => px[i / HitWidth * row + i % HitWidth * 4 + 3]).ToArray();   // alpha is last in both RGBA and BGRA
            }
        }
        Part At(Point p)
        {
            int x = (int)Math.Floor(p.X / _box.Width * HitWidth), y = (int)Math.Floor(p.Y / _box.Height * _hitHeight);
            return x < 0 || y < 0 || x >= HitWidth || y >= _hitHeight ? null : _parts.FirstOrDefault(d => d.Alpha[y * HitWidth + x] > 100);
        }

        public static void CanFade(params Visual[] all) { foreach (var v in all) v.Transitions = new Transitions { new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(160) } }; }
        void Hover(Part p) { if (p == _hover) return; _hover = p; _stage.Cursor = p == null ? Cursor.Default : new Cursor(StandardCursorType.Hand); Glow(); }
        void Glow() { foreach (var d in _parts) d.Glow.Opacity = !_picking ? 0 : d.Slot == Selected ? 0.62 : d == _hover ? 0.3 : 0; }

        public void Select(int slot)
        {
            Selected = slot; _selecting = true; foreach (var d in _parts) d.Label.IsChecked = d.Slot == slot; _selecting = false; Glow();
            if (SelectionChanged != null) SelectionChanged();
        }
        public string SelectedName { get { return Selected < 0 ? "Buttons" : _parts.First(d => d.Slot == Selected).Name; } }
        public void SetAction(int slot, string text) { var d = _parts.First(x => x.Slot == slot); d.Action.Text = text.Split('(')[0].Trim(); ToolTip.SetTip(d.Label, text); }
        public void SetLed(Color c) { _led.Fill = new SolidColorBrush(c); }
        /// <summary>Labels and part picking are only available on the buttons page.</summary>
        public void ShowParts(bool on) { _picking = on; _callouts.IsHitTestVisible = on; _callouts.IsEnabled = on; Hover(null); _callouts.Opacity = on ? 1 : 0; Glow(); }
        public void SetAwake(bool on) { _box.Opacity = on ? 1 : 0.85; }

        void BuildSkins(Panel panel)
        {
            string saved = "Black"; try { if (File.Exists(SkinPath)) saved = File.ReadAllText(SkinPath).Trim(); } catch (IOException) { }
            int chosen = Math.Max(0, Array.IndexOf(SkinNames, saved));
            for (int k = 0; k < SkinFiles.Length; k++)
            {
                int i = k; var b = new RadioButton { GroupName = "skin", Background = Brush.Parse(SkinColors[k]), IsChecked = k == chosen }; b.Classes.Add("swatch");
                ToolTip.SetTip(b, SkinNames[k] + " (only the picture in this app)"); AutomationProperties.SetName(b, SkinNames[k]);
                b.IsCheckedChanged += (s, e) => { if (b.IsChecked != true) return; _image.Source = Load("mouse-" + SkinFiles[i]); try { File.WriteAllText(SkinPath, SkinNames[i]); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { } };
                panel.Children.Add(b);
            }
            _image.Source = Load("mouse-" + SkinFiles[chosen]);
        }
    }
}
