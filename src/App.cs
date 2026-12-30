using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace X3Pro
{
    public class App
    {
        readonly Window _w;
        readonly Stage _stage;
        bool _recording;
        readonly Dictionary<string, RadioButton> _tabs;
        readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        MouseState _saved, _edit;
        bool _busy, _filling;
        T F<T>(string n) where T : class { return (T)_w.FindName(n); }

        /// <summary>Settings found on the first connection, one file per model.</summary>
        static string BackupPath(Caps c) { return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, c.Key == Caps.X3Pro.Key ? "setari-initiale.txt" : "original-settings-" + c.Key + ".txt"); }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Contains(Helper.Arg)) return Helper.Run();
            bool created;
            using (var mutex = new System.Threading.Mutex(true, "X3ProSettings", out created))
            {
                if (!created) { MessageBox.Show("The app is already open.", "Attack Shark"); return 1; }
                new Application().Run(new App()._w);
                return 0;
            }
        }

        App()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml")) _w = (Window)XamlReader.Load(s);
            _stage = new Stage(_w);
            _stage.SelectionChanged += () => { _recording = false; FillActions(); };
            _tabs = new[] { "Buttons", "Dpi", "Perf", "System" }.ToDictionary(n => n, n => F<RadioButton>("Tab" + n));
            foreach (var t in _tabs) { t.Value.Checked += (s, e) => ShowPage(); }
            _w.PreviewKeyDown += RecordKey;
            F<Button>("Min").Click += (s, e) => _w.WindowState = WindowState.Minimized;
            F<Button>("Max").Click += (s, e) => _w.WindowState = _w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            F<Button>("Close").Click += (s, e) => _w.Close();
            // A maximized window with its own title bar hangs over the screen edge by the frame width.
            _w.StateChanged += (s, e) => { bool m = _w.WindowState == WindowState.Maximized; F<Grid>("Root").Margin = new Thickness(m ? 7 : 0); F<Button>("Max").Content = m ? "\uE923" : "\uE922"; };
            foreach (var r in MouseState.Rates) { int rate = r; F<System.Windows.Controls.Primitives.UniformGrid>("RatePanel").Children.Add(Seg("rate", r.ToString(), () => { _edit.Rate = rate; ShowReadout(); })); }
            F<Slider>("Debounce").ValueChanged += (s, e) => { if (_filling || _edit == null) return; int step = _edit.Caps.DebounceStep, v = (int)Math.Round(e.NewValue / step) * step; F<TextBlock>("DebounceText").Text = v + " ms"; Edit(() => _edit.Debounce = v); };
            Check("Ripple", v => _edit.RippleControl = v); Check("Snap", v => _edit.AngleSnap = v); Check("Motion", v => _edit.MotionSync = v);
            Number("Sleep24", v => _edit.Sleep24 = v); Number("SleepBt", v => _edit.SleepBt = v);
            F<Button>("AddStage").Click += (s, e) => { Edit(() => { int n = _edit.StageCount; if (_edit.GetDpi(n) < _edit.Caps.MinDpi || _edit.GetDpi(n) > _edit.Caps.MaxDpi) _edit.SetDpi(n, 800); _edit.StageCount = n + 1; }); Fill(); };
            F<Button>("RemoveStage").Click += (s, e) => { Edit(() => { int n = _edit.StageCount - 1; if (_edit.CurrentStage >= n) _edit.CurrentStage = n - 1; _edit.StageCount = n; }); Fill(); };
            F<Button>("Reload").Click += (s, e) => Load();
            F<Button>("Revert").Click += (s, e) => { _edit = _saved.Clone(); Fill(); Say("", false); };
            F<Button>("Restore").Click += (s, e) => LoadBackup();
            F<Button>("Apply").Click += (s, e) => Apply();
            F<Button>("OtherModel").Click += (s, e) => { X3Pro.Mouse.Picked = null; _saved = _edit = null; Load(); };
            var auto = F<CheckBox>("AutoStart");
            auto.IsChecked = Helper.AutoStart;
            auto.Click += (s, e) => { try { Helper.AutoStart = auto.IsChecked == true; } catch (Exception ex) { auto.IsChecked = Helper.AutoStart; Say(ex.Message, true); } };
            ShowPage(); SetConnected(false, "Looking for your mouse…");
            _timer.Tick += (s, e) => { if (_saved == null && F<StackPanel>("Choice").Children.Count == 0) Load(); };
            _w.Loaded += (s, e) => { Load(); _timer.Start(); };
        }

        // ---- pages
        string Page { get { return _tabs.First(t => t.Value.IsChecked == true).Key; } }
        void ShowPage()
        {
            string page = Page; _recording = false;
            foreach (var t in _tabs) F<StackPanel>("Page" + t.Key).Visibility = t.Key == page ? Visibility.Visible : Visibility.Collapsed;
            F<ScrollViewer>("Scroll").ScrollToTop();
            ShowParts();
            if (_edit != null) { FillActions(); ShowReadout(); }
        }
        void ShowParts() { _stage.ShowParts(Page == "Buttons" && _saved != null && _saved.Caps.Buttons); }
        void ShowReadout()
        {
            string page = Page;
            Stage.Fade(F<StackPanel>("Readout"), _edit != null && (page == "Dpi" && !_edit.DpiLocked || page == "Perf") ? 1 : 0);
            if (_edit == null) return;
            var c = _edit.GetColor(_edit.CurrentStage); _stage.SetLed(Color.FromRgb(c[0], c[1], c[2]));
            F<TextBlock>("ReadoutValue").Text = (page == "Dpi" ? _edit.GetDpi(_edit.CurrentStage) : _edit.Rate).ToString();
            F<TextBlock>("ReadoutText").Text = page == "Dpi" ? "DPI, stage " + (_edit.CurrentStage + 1) + " of " + _edit.StageCount : "Hz, one report every " + (1000.0 / _edit.Rate).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " ms";
        }
        void SetConnected(bool on, string status)
        {
            F<TextBlock>("Status").Text = on ? status : "Not connected"; F<Ellipse>("Led").Fill = on ? (Brush)_w.FindResource("Accent") : (Brush)_w.FindResource("Muted");
            F<TextBlock>("Wake").Text = on ? "" : status; _stage.SetAwake(on); F<StackPanel>("Choice").Children.Clear(); if (!on) F<StackPanel>("BatteryBox").Visibility = Visibility.Collapsed;
            F<TextBlock>("Model").Text = on && _saved != null ? _saved.Caps.Name : "Attack Shark";
            F<DockPanel>("PanelBox").Visibility = on ? Visibility.Visible : Visibility.Hidden; F<TextBlock>("Empty").Visibility = on ? Visibility.Hidden : Visibility.Visible;
        }

        // ---- small UI helpers
        RadioButton Seg(string group, string text, Action set)
        {
            var b = new RadioButton { GroupName = group, Content = text, Style = (Style)_w.FindResource("Seg") };
            b.Checked += (s, e) => Edit(set);
            return b;
        }
        void Check(string name, Action<bool> set)
        {
            var c = F<CheckBox>(name);
            RoutedEventHandler h = (s, e) => Edit(() => set(c.IsChecked == true));
            c.Checked += h; c.Unchecked += h;
        }
        void Number(string name, Action<int> set) { var t = F<TextBox>(name); t.TextChanged += (s, e) => ParseInto(t, set); }
        void ParseInto(TextBox t, Action<int> set)
        {
            if (_filling) return;
            bool ok = false; int v;
            if (int.TryParse(t.Text.Trim(), out v)) try { set(v); ok = true; } catch (ArgumentException) { }
            t.Tag = ok ? null : "bad";
            t.BorderBrush = ok ? (Brush)_w.FindResource("Line") : Brushes.IndianRed;
            Refresh();
        }
        void Edit(Action a) { if (_filling || _edit == null) return; a(); Refresh(); }
        void Say(string text, bool error) { var m = F<TextBlock>("Message"); m.Text = text; m.Foreground = error ? Brushes.Salmon : (Brush)_w.FindResource("Accent"); }

        IEnumerable<TextBox> Boxes() { return F<StackPanel>("Stages").Children.OfType<DockPanel>().SelectMany(d => d.Children.OfType<TextBox>()).Concat(new[] { F<TextBox>("Sleep24"), F<TextBox>("SleepBt") }); }
        bool Changed() { return _edit != null && !(_edit.SameOptions(_saved) && _edit.SameDpi(_saved) && _edit.SameButtons(_saved)); }
        void Refresh()
        {
            bool bad = Boxes().Any(b => b.Tag != null);
            F<Button>("Apply").IsEnabled = !_busy && !bad && Changed();
            F<Button>("Revert").IsEnabled = !_busy && (bad || Changed());
            F<Button>("Reload").IsEnabled = !_busy;
            F<Button>("Restore").IsEnabled = !_busy && _saved != null && File.Exists(BackupPath(_saved.Caps));
            F<Grid>("Body").IsEnabled = !_busy && _saved != null;
        }

        void Fill()
        {
            _filling = true;
            var caps = _edit.Caps; ShowCaps(caps);
            int i = 0;
            foreach (RadioButton b in F<System.Windows.Controls.Primitives.UniformGrid>("RatePanel").Children) b.IsChecked = MouseState.Rates[i++] == _edit.Rate;
            i = 0;
            foreach (RadioButton b in F<System.Windows.Controls.Primitives.UniformGrid>("LiftPanel").Children) b.IsChecked = i++ == _edit.LiftOff;
            F<Slider>("Debounce").Value = _edit.Debounce; F<TextBlock>("DebounceText").Text = _edit.Debounce + " ms";
            F<CheckBox>("Ripple").IsChecked = _edit.RippleControl; F<CheckBox>("Snap").IsChecked = _edit.AngleSnap; F<CheckBox>("Motion").IsChecked = caps.Motion && _edit.MotionSync;
            F<TextBox>("Sleep24").Text = _edit.Sleep24.ToString(); F<TextBox>("SleepBt").Text = _edit.SleepBt.ToString();
            foreach (var n in new[] { "Sleep24", "SleepBt" }) { F<TextBox>(n).Tag = null; F<TextBox>(n).BorderBrush = (Brush)_w.FindResource("Line"); }
            FillStages(); if (caps.Buttons) foreach (var slot in Stage.Slots) _stage.SetAction(slot, ButtonAction.FromCode(_edit.GetButton(slot)).Name); FillActions(); ShowReadout();
            F<Button>("AddStage").IsEnabled = !_edit.DpiLocked && _edit.StageCount < caps.MaxStages; F<Button>("RemoveStage").IsEnabled = !_edit.DpiLocked && _edit.StageCount > 1;
            F<StackPanel>("BatteryBox").Visibility = _edit.Battery < 0 ? Visibility.Collapsed : Visibility.Visible;
            F<TextBlock>("Battery").Text = _edit.Battery + "%"; F<Border>("BatteryFill").Width = 20 * Math.Max(0, Math.Min(100, _edit.Battery)) / 100.0; F<Border>("BatteryFill").Background = _edit.Battery <= 15 ? Brushes.Salmon : (Brush)_w.FindResource("Accent");
            _filling = false;
            Refresh();
        }

        static Visibility Vis(bool on) { return on ? Visibility.Visible : Visibility.Collapsed; }
        /// <summary>Shows only what the connected model can do.</summary>
        void ShowCaps(Caps c)
        {
            int i = 0;
            foreach (UIElement b in F<System.Windows.Controls.Primitives.UniformGrid>("RatePanel").Children) b.Visibility = Vis(MouseState.Rates[i++] <= c.MaxRate);
            F<TextBlock>("RateHint").Visibility = Vis(c.MaxRate > 1000);
            var lift = F<System.Windows.Controls.Primitives.UniformGrid>("LiftPanel"); lift.Children.Clear(); lift.Columns = Math.Max(1, c.Lift.Length);
            for (int k = 0; k < c.Lift.Length; k++) { int v = k; lift.Children.Add(Seg("lift", c.Lift[k], () => _edit.LiftOff = v)); }
            F<TextBlock>("LiftTitle").Visibility = Vis(c.Lift.Length > 0);
            var d = F<Slider>("Debounce"); d.Minimum = c.DebounceMin; d.Maximum = c.DebounceMax; d.TickFrequency = c.DebounceStep;
            F<CheckBox>("Motion").Visibility = Vis(c.Motion);
            F<TextBlock>("SleepLabel").Text = c.SleepLabel; F<TextBlock>("Sleep2Label").Text = c.Sleep2Label ?? ""; F<DockPanel>("Sleep2Row").Visibility = Vis(c.Sleep2Label != null);
            F<TextBlock>("SleepHint").Text = c.SleepMin == 0 ? "0 means it never sleeps." : "Sleep: " + c.SleepMin + " to " + c.SleepMax + ", in steps of " + c.SleepStep + ". Deep sleep: " + c.Sleep2Min + " to " + c.Sleep2Max + ", in steps of " + c.Sleep2Step + ".";
            F<TextBlock>("DpiHint").Text = _edit.DpiLocked ? "The DPI table on this mouse has values this app doesn't understand, so it stays as it is."
                : c.MinDpi + " to " + c.MaxDpi + ", in steps of " + c.StepAt(c.MinDpi) + (c.SensorTable ? " (larger steps above 10000)." : ".");
            F<TextBlock>("StageHint").Text = _edit.DpiLocked ? "" : "Click a colored dot to choose the active stage." + (c.StageColors ? " The color is the one the mouse shows." : "");
            F<StackPanel>("HelperBox").Visibility = Vis(c.Buttons && !c.NativeMedia);
            F<Button>("OtherModel").Visibility = Vis(c.Picked);
        }

        /// <summary>Pure blue and similar are unreadable on the dark panel, so dark colours are mixed with white.</summary>
        static Color OnDark(Color c)
        {
            double k = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 70 ? 0.38 : 0; Func<byte, byte> f = v => (byte)(v + (255 - v) * k);
            return Color.FromRgb(f(c.R), f(c.G), f(c.B));
        }

        void FillStages()
        {
            var p = F<StackPanel>("Stages"); p.Children.Clear();
            for (int k = 0; !_edit.DpiLocked && k < _edit.StageCount; k++)
            {
                int i = k; var c = _edit.GetColor(i);
                var color = new SolidColorBrush(OnDark(Color.FromRgb(c[0], c[1], c[2])));
                var row = new DockPanel { Margin = new Thickness(-2, 0, 8, 10) };
                var active = new RadioButton { Style = (Style)_w.FindResource("Dot"), Background = color, IsChecked = i == _edit.CurrentStage, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Active stage" };
                active.Checked += (s, e) => Edit(() => { _edit.CurrentStage = i; ShowReadout(); });
                var box = new TextBox { Width = 84, Text = _edit.GetDpi(i).ToString() };
                // Slider is logarithmic so that low values are easy to hit.
                var slider = new Slider { Minimum = Math.Log(_edit.Caps.MinDpi), Maximum = Math.Log(_edit.Caps.MaxDpi), Value = Math.Log(Math.Max(_edit.Caps.MinDpi, _edit.GetDpi(i))), Foreground = color, Margin = new Thickness(6, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, LargeChange = 0.2, SmallChange = 0.05 };
                bool sync = false;
                slider.ValueChanged += (s, e) => { if (sync) return; sync = true; box.Text = _edit.Caps.Snap(Math.Exp(e.NewValue)).ToString(); sync = false; };
                box.TextChanged += (s, e) => { ParseInto(box, v => _edit.SetDpi(i, v)); if (box.Tag == null) ShowReadout(); if (!sync && box.Tag == null) { sync = true; slider.Value = Math.Log(_edit.GetDpi(i)); sync = false; } };
                DockPanel.SetDock(active, Dock.Left); DockPanel.SetDock(box, Dock.Right);
                row.Children.Add(active); row.Children.Add(box); row.Children.Add(slider);
                p.Children.Add(row);
            }
        }

        static readonly string[] GroupNames = { "Click", "DPI", "Media", "Other" };
        static int GroupOf(ButtonAction a) { return a.Code[0] == 1 ? 0 : a.Code[0] == 20 ? 1 : ButtonAction.NeedsHelper(a.Code) ? 2 : 3; }
        void FillActions()
        {
            var p = F<StackPanel>("Actions"); p.Children.Clear();
            F<TextBlock>("PartName").Text = _stage.SelectedName;
            var hint = F<TextBlock>("PartHint"); hint.Text = _stage.Selected < 0 ? "Click a button on the mouse to change what it does." : "Choose what this button does.";
            F<TextBlock>("OldWarning").Visibility = Visibility.Collapsed;
            if (_edit == null) return;
            if (!_edit.Caps.Buttons) { hint.Text = "Changing buttons isn't available for the " + _edit.Caps.Name + " yet: its button layout hasn't been confirmed. DPI, performance and sleep settings work."; return; }
            if (_stage.Selected < 0) return;
            F<TextBlock>("OldWarning").Visibility = Vis(_edit.GetButton(_stage.Selected)[0] == 3);
            var current = ButtonAction.FromCode(_edit.GetButton(_stage.Selected));
            foreach (var g in ButtonAction.All.GroupBy(GroupOf))
            {
                p.Children.Add(new TextBlock { Text = GroupNames[g.Key], Style = (Style)_w.FindResource("H") });
                var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 }; p.Children.Add(grid);
                foreach (var a in g) grid.Children.Add(Tile(a, current));
                if (g.Key == 2 && !_edit.Caps.NativeMedia && !Helper.AutoStart) p.Children.Add(new TextBlock { Text = "These work while the app's icon is next to the clock. To start it with Windows, see System.", Style = (Style)_w.FindResource("Hint") });
                if (g.Key != 3) continue;
                if (!ButtonAction.All.Contains(current)) grid.Children.Add(Tile(current, current));
                var rec = new Button { Content = _recording ? "Press the key now…" : "Pick a key", Margin = new Thickness(0, 0, 8, 8), ToolTip = "One key, alone or with up to 2 modifiers (Ctrl, Shift, Alt, Win)" };
                if (_recording) { rec.Background = (Brush)_w.FindResource("Accent"); rec.Foreground = Brushes.Black; }
                rec.Click += (s, e) => { _recording = !_recording; Say("", false); FillActions(); };
                grid.Children.Add(rec);
            }
        }
        RadioButton Tile(ButtonAction a, ButtonAction current)
        {
            var t = new RadioButton { Style = (Style)_w.FindResource("Tile"), GroupName = "action", IsChecked = a.Code.SequenceEqual(current.Code), Content = new TextBlock { Text = a.Name, TextTrimming = TextTrimming.CharacterEllipsis }, ToolTip = a.Name };
            t.Checked += (s, e) => { _recording = false; Assign(a); };
            return t;
        }
        void Assign(ButtonAction a) { int slot = _stage.Selected; if (slot < 0) return; Edit(() => _edit.SetButton(slot, a.Code)); _stage.SetAction(slot, a.Name); F<TextBlock>("OldWarning").Visibility = Visibility.Collapsed; }

        void RecordKey(object sender, KeyEventArgs e)
        {
            if (!_recording) return;
            e.Handled = true;
            int usage = ButtonAction.UsageFromVk(KeyInterop.VirtualKeyFromKey(e.Key == Key.System ? e.SystemKey : e.Key));
            if (usage == 0) return;
            var mods = new List<int>();
            if (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl)) mods.Add(224);
            if (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift)) mods.Add(225);
            if (Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt)) mods.Add(226);
            if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) mods.Add(227);
            var a = ButtonAction.Combo(mods, usage);
            if (a == null) { Say("Too many keys: use at most 2 modifiers and one key.", true); return; }
            _recording = false; Say("", false); Assign(a); FillActions(); F<ScrollViewer>("Scroll").ScrollToBottom();
        }

        // ---- device work (always off the UI thread, one operation at a time)
        async void Load()
        {
            if (_busy) return;
            _busy = true; Refresh();
            try
            {
                bool wireless = false;
                var s = await Task.Run(() => { using (var m = Mouse_Open(out wireless)) return m.Read(); });
                _saved = s; _edit = s.Clone();
                SetConnected(true, wireless ? "Connected over 2.4G" : "Connected by cable"); ShowParts();
                if (!File.Exists(BackupPath(s.Caps))) File.WriteAllLines(BackupPath(s.Caps), new[] { s.Options, s.Dpi, s.Buttons }.Select(b => BitConverter.ToString(b)));
                Say("", false);
                StartHelperIfNeeded(s);
                _busy = false; Fill();
            }
            catch (Exception ex)
            {
                if (_saved == null) SetConnected(false, ex.Message); else Say(ex.Message, true);
                var pick = ex as PickModelException; if (pick != null) AskModel(pick);
            }
            finally { _busy = false; Refresh(); }
        }
        void AskModel(PickModelException e)
        {
            _saved = _edit = null; SetConnected(false, e.Message); ShowPage();
            foreach (var m in e.Models)
            {
                var key = m.Key; var b = new Button { Content = m.Name, Margin = new Thickness(6, 0, 6, 0), MinWidth = 110, FontSize = 18 };
                b.Click += (s, a) => { F<StackPanel>("Choice").Children.Clear(); X3Pro.Mouse.Picked = key; Load(); };
                F<StackPanel>("Choice").Children.Add(b);
            }
        }
        static void StartHelperIfNeeded(MouseState s) { if (s.Caps.Buttons && !s.Caps.NativeMedia && Stage.Slots.Any(b => ButtonAction.NeedsHelper(s.GetButton(b)))) Helper.EnsureRunning(); }
        static Mouse Mouse_Open(out bool wireless) { var m = X3Pro.Mouse.Open(); wireless = m.Wireless; return m; }

        void Apply()
        {
            if (Stage.Slots.All(s => _edit.GetButton(s).SequenceEqual(_saved.GetButton(s)))) { Write(); return; }
            var left = new byte[] { 1, 0, 240, 0 };
            if (!Stage.Slots.Any(s => _edit.GetButton(s).SequenceEqual(left))) { Say("Keep “Left click” on at least one button.", true); return; }
            Write();
        }
        async void Write()
        {
            _busy = true; Refresh(); Say("Writing to the mouse…", false);
            var want = _edit.Clone();
            try
            {
                var got = await Task.Run(() => { using (var m = X3Pro.Mouse.Open()) return m.Write(want); });
                StartHelperIfNeeded(got); _saved = got; _edit = got.Clone(); _busy = false; Fill(); Say("Saved to the mouse and verified.", false);
            }
            catch (Exception ex) { Say(ex.Message, true); }
            finally { _busy = false; Refresh(); }
        }

        void LoadBackup()
        {
            try
            {
                var b = File.ReadAllLines(BackupPath(_saved.Caps)).Select(l => l.Split('-').Select(x => Convert.ToByte(x, 16)).ToArray()).ToArray();
                if (b.Length != 3 || b.Any(x => x.Length != 64)) throw new FormatException("The file with the original settings is damaged.");
                _edit = _saved.Clone(); _edit.Options = b[0]; _edit.Dpi = b[1]; _edit.Buttons = b[2];
                Fill(); Say("Original settings loaded. Press “Apply to mouse” to use them.", false);
            }
            catch (Exception ex) { Say(ex.Message, true); }
        }
    }
}
