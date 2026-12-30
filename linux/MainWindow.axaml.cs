using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace X3Pro
{
    /// <summary>The Linux window. Behaviour and texts follow src/App.cs; keep the two in step.</summary>
    public partial class MainWindow : Window
    {
        readonly Stage _stage;
        readonly Dictionary<string, RadioButton> _tabs;
        readonly Dictionary<string, StackPanel> _pages;
        readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        MouseState _saved, _edit;
        bool _busy, _filling, _recording;

        /// <summary>Settings found on the first connection, one file per model.</summary>
        static string BackupPath(Caps c) { return System.IO.Path.Combine(Mouse.DataDir, "original-settings-" + c.Key + ".txt"); }
        IBrush Res(string key) { return (IBrush)Resources[key]; }

        public MainWindow()
        {
            InitializeComponent();
            _stage = new Stage(StageCanvas, Callouts, MouseBox, MouseImage, Skins, Res("Accent"), Res("Muted"));
            _stage.SelectionChanged += () => { _recording = false; FillActions(); };
            Stage.CanFade(Readout);
            _tabs = new Dictionary<string, RadioButton> { { "Buttons", TabButtons }, { "Dpi", TabDpi }, { "Perf", TabPerf }, { "System", TabSystem } };
            _pages = new Dictionary<string, StackPanel> { { "Buttons", PageButtons }, { "Dpi", PageDpi }, { "Perf", PagePerf }, { "System", PageSystem } };
            foreach (var t in _tabs.Values) { var tab = t; tab.IsCheckedChanged += (s, e) => { if (tab.IsChecked == true) ShowPage(tab); }; }
            AddHandler(KeyDownEvent, RecordKey, RoutingStrategies.Tunnel);
            foreach (var r in MouseState.Rates) { int rate = r; RatePanel.Children.Add(Seg("rate", r.ToString(), () => { _edit.Rate = rate; ShowReadout(); })); }
            DebounceSlider.ValueChanged += (s, e) => { if (_filling || _edit == null) return; int step = _edit.Caps.DebounceStep, v = (int)Math.Round(e.NewValue / step) * step; DebounceText.Text = v + " ms"; Edit(() => _edit.Debounce = v); };
            Check(Ripple, v => _edit.RippleControl = v); Check(Snap, v => _edit.AngleSnap = v); Check(Motion, v => { if (_edit.Caps.Motion) _edit.MotionSync = v; });
            Sleep24.TextChanged += (s, e) => ParseInto(Sleep24, v => _edit.Sleep24 = v); SleepBt.TextChanged += (s, e) => ParseInto(SleepBt, v => _edit.SleepBt = v);
            AddStage.Click += (s, e) => { Edit(() => { int n = _edit.StageCount; if (_edit.GetDpi(n) < _edit.Caps.MinDpi || _edit.GetDpi(n) > _edit.Caps.MaxDpi) _edit.SetDpi(n, 800); _edit.StageCount = n + 1; }); Fill(); };
            RemoveStage.Click += (s, e) => { Edit(() => { int n = _edit.StageCount - 1; if (_edit.CurrentStage >= n) _edit.CurrentStage = n - 1; _edit.StageCount = n; }); Fill(); };
            ReloadButton.Click += (s, e) => Load();
            RevertButton.Click += (s, e) => { _edit = _saved.Clone(); Fill(); Say("", false); };
            RestoreButton.Click += (s, e) => LoadBackup();
            ApplyButton.Click += (s, e) => Apply();
            OtherModel.Click += (s, e) => { Mouse.Picked = null; _saved = _edit = null; Load(); };
            AutoStartBox.IsChecked = MediaHelper.AutoStart;
            AutoStartBox.Click += (s, e) => { try { MediaHelper.AutoStart = AutoStartBox.IsChecked == true; } catch (Exception ex) { AutoStartBox.IsChecked = MediaHelper.AutoStart; Say(ex.Message, true); } };
            SetConnected(false, "Looking for your mouse…"); ShowPage(TabButtons);
            _timer.Tick += (s, e) => { if (_saved == null && Choice.Children.Count == 0) Load(); };
            Opened += (s, e) => { Load(); _timer.Start(); };
        }

        // ---- pages
        string _page = "Buttons";
        void ShowPage(RadioButton tab)
        {
            _page = _tabs.First(t => t.Value == tab).Key; _recording = false;
            foreach (var p in _pages) p.Value.IsVisible = p.Key == _page;
            Scroll.ScrollToHome();
            ShowParts();
            if (_edit != null) { FillActions(); ShowReadout(); }
        }
        void ShowParts() { _stage.ShowParts(_page == "Buttons" && _saved != null && _saved.Caps.Buttons); }
        void ShowReadout()
        {
            Readout.Opacity = _edit != null && (_page == "Dpi" && !_edit.DpiLocked || _page == "Perf") ? 1 : 0;
            if (_edit == null) return;
            var c = _edit.GetColor(_edit.CurrentStage); _stage.SetLed(Color.FromRgb(c[0], c[1], c[2]));
            ReadoutValue.Text = (_page == "Dpi" ? _edit.GetDpi(_edit.CurrentStage) : _edit.Rate).ToString();
            ReadoutText.Text = _page == "Dpi" ? "DPI, stage " + (_edit.CurrentStage + 1) + " of " + _edit.StageCount : "Hz, one report every " + (1000.0 / _edit.Rate).ToString("0.###", CultureInfo.InvariantCulture) + " ms";
        }
        void SetConnected(bool on, string status)
        {
            StatusText.Text = on ? status : "Not connected"; Led.Fill = Res(on ? "Accent" : "Muted");
            Wake.Text = on ? "" : status; _stage.SetAwake(on); Choice.Children.Clear(); if (!on) BatteryBox.IsVisible = false;
            ModelText.Text = on && _saved != null ? _saved.Caps.Name : "Attack Shark";
            PanelBox.IsVisible = on; EmptyText.IsVisible = !on;
        }

        // ---- small UI helpers
        RadioButton Seg(string group, string text, Action set)
        {
            var b = new RadioButton { GroupName = group, Content = text }; b.Classes.Add("tile"); b.Classes.Add("seg");
            b.IsCheckedChanged += (s, e) => { if (b.IsChecked == true) Edit(set); };
            return b;
        }
        void Check(CheckBox c, Action<bool> set) { c.IsCheckedChanged += (s, e) => Edit(() => set(c.IsChecked == true)); }
        static bool Bad(TextBox t) { return t.Classes.Contains("bad"); }
        void ParseInto(TextBox t, Action<int> set)
        {
            if (_filling || _edit == null) return;
            bool ok = false; int v;
            if (int.TryParse((t.Text ?? "").Trim(), out v)) try { set(v); ok = true; } catch (ArgumentException) { }
            t.Classes.Set("bad", !ok);
            Refresh();
        }
        void Edit(Action a) { if (_filling || _edit == null) return; a(); Refresh(); }
        void Say(string text, bool error) { MessageText.Text = text; MessageText.Foreground = error ? Brushes.Salmon : Res("Accent"); }

        IEnumerable<TextBox> Boxes() { return StagesPanel.Children.OfType<DockPanel>().SelectMany(d => d.Children.OfType<TextBox>()).Concat(new[] { Sleep24, SleepBt }); }
        bool Changed() { return _edit != null && !(_edit.SameOptions(_saved) && _edit.SameDpi(_saved) && _edit.SameButtons(_saved)); }
        void Refresh()
        {
            bool bad = Boxes().Any(Bad);
            ApplyButton.IsEnabled = !_busy && !bad && Changed();
            RevertButton.IsEnabled = !_busy && (bad || Changed());
            ReloadButton.IsEnabled = !_busy;
            RestoreButton.IsEnabled = !_busy && _saved != null && File.Exists(BackupPath(_saved.Caps));
            Body.IsEnabled = !_busy && _saved != null;
        }

        void Fill()
        {
            _filling = true;
            var caps = _edit.Caps; ShowCaps(caps);
            int i = 0;
            foreach (RadioButton b in RatePanel.Children) b.IsChecked = MouseState.Rates[i++] == _edit.Rate;
            i = 0;
            foreach (RadioButton b in LiftPanel.Children) b.IsChecked = i++ == _edit.LiftOff;
            DebounceSlider.Value = _edit.Debounce; DebounceText.Text = _edit.Debounce + " ms";
            Ripple.IsChecked = _edit.RippleControl; Snap.IsChecked = _edit.AngleSnap; Motion.IsChecked = caps.Motion && _edit.MotionSync;
            Sleep24.Text = _edit.Sleep24.ToString(); SleepBt.Text = _edit.SleepBt.ToString(); Sleep24.Classes.Remove("bad"); SleepBt.Classes.Remove("bad");
            FillStages(); if (caps.Buttons) foreach (var slot in Stage.Slots) _stage.SetAction(slot, ButtonAction.FromCode(_edit.GetButton(slot)).Name); FillActions(); ShowReadout();
            AddStage.IsEnabled = !_edit.DpiLocked && _edit.StageCount < caps.MaxStages; RemoveStage.IsEnabled = !_edit.DpiLocked && _edit.StageCount > 1;
            BatteryBox.IsVisible = _edit.Battery >= 0;
            BatteryText.Text = _edit.Battery + "%"; BatteryFill.Width = 20 * Math.Max(0, Math.Min(100, _edit.Battery)) / 100.0; BatteryFill.Background = _edit.Battery <= 15 ? Brushes.Salmon : Res("Accent");
            // Avalonia raises TextChanged after this method returns, so the flag is lowered behind it.
            Dispatcher.UIThread.Post(() => { _filling = false; Refresh(); }, DispatcherPriority.Background);
        }

        /// <summary>Shows only what the connected model can do.</summary>
        void ShowCaps(Caps c)
        {
            int i = 0;
            foreach (var b in RatePanel.Children) b.IsVisible = MouseState.Rates[i++] <= c.MaxRate;
            RateHint.IsVisible = c.MaxRate > 1000;
            LiftPanel.Children.Clear(); LiftPanel.Columns = Math.Max(1, c.Lift.Length);
            for (int k = 0; k < c.Lift.Length; k++) { int v = k; LiftPanel.Children.Add(Seg("lift", c.Lift[k], () => _edit.LiftOff = v)); }
            LiftTitle.IsVisible = c.Lift.Length > 0;
            DebounceSlider.Minimum = c.DebounceMin; DebounceSlider.Maximum = c.DebounceMax; DebounceSlider.TickFrequency = c.DebounceStep;
            Motion.IsVisible = c.Motion;
            SleepLabel.Text = c.SleepLabel; Sleep2Label.Text = c.Sleep2Label ?? ""; Sleep2Row.IsVisible = c.Sleep2Label != null;
            SleepHint.Text = c.SleepMin == 0 ? "0 means it never sleeps." : "Sleep: " + c.SleepMin + " to " + c.SleepMax + ", in steps of " + c.SleepStep + ". Deep sleep: " + c.Sleep2Min + " to " + c.Sleep2Max + ", in steps of " + c.Sleep2Step + ".";
            DpiHint.Text = _edit.DpiLocked ? "The DPI table on this mouse has values this app doesn't understand, so it stays as it is."
                : c.MinDpi + " to " + c.MaxDpi + ", in steps of " + c.StepAt(c.MinDpi) + (c.SensorTable ? " (larger steps above 10000)." : ".");
            StageHint.Text = _edit.DpiLocked ? "" : "Click a colored dot to choose the active stage." + (c.StageColors ? " The color is the one the mouse shows." : "");
            HelperBox.IsVisible = c.Buttons && !c.NativeMedia;
            OtherModel.IsVisible = c.Picked;
        }

        /// <summary>Pure blue and similar are unreadable on the dark panel, so dark colours are mixed with white.</summary>
        static Color OnDark(Color c)
        {
            double k = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 70 ? 0.38 : 0; Func<byte, byte> f = v => (byte)(v + (255 - v) * k);
            return Color.FromRgb(f(c.R), f(c.G), f(c.B));
        }

        void FillStages()
        {
            StagesPanel.Children.Clear();
            for (int k = 0; !_edit.DpiLocked && k < _edit.StageCount; k++)
            {
                int i = k; var c = _edit.GetColor(i);
                var color = new SolidColorBrush(OnDark(Color.FromRgb(c[0], c[1], c[2])));
                var row = new DockPanel { Margin = new Thickness(-2, 0, 8, 10) };
                var active = new RadioButton { GroupName = "stage", Background = color, IsChecked = i == _edit.CurrentStage, VerticalAlignment = VerticalAlignment.Center }; active.Classes.Add("dot"); ToolTip.SetTip(active, "Active stage");
                active.IsCheckedChanged += (s, e) => { if (active.IsChecked == true) Edit(() => { _edit.CurrentStage = i; ShowReadout(); }); };
                var box = new TextBox { Width = 84, Text = _edit.GetDpi(i).ToString() };
                // Slider is logarithmic so that low values are easy to hit.
                var slider = new Slider { Minimum = Math.Log(_edit.Caps.MinDpi), Maximum = Math.Log(_edit.Caps.MaxDpi), Foreground = color, Margin = new Thickness(6, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, LargeChange = 0.2, SmallChange = 0.05 };
                slider.Value = Math.Log(Math.Max(_edit.Caps.MinDpi, _edit.GetDpi(i)));
                bool moving = false;   // the slider follows the box, except while the box follows the slider
                slider.ValueChanged += (s, e) => { if (moving || _filling) return; string v = _edit.Caps.Snap(Math.Exp(e.NewValue)).ToString(); if (box.Text != v) box.Text = v; };
                box.TextChanged += (s, e) =>
                {
                    if (_filling) return;
                    ParseInto(box, v => _edit.SetDpi(i, v)); if (Bad(box)) return;
                    ShowReadout(); int dpi = _edit.GetDpi(i);
                    if (_edit.Caps.Snap(Math.Exp(slider.Value)) != dpi) { moving = true; slider.Value = Math.Log(dpi); moving = false; }
                };
                DockPanel.SetDock(active, Dock.Left); DockPanel.SetDock(box, Dock.Right);
                row.Children.Add(active); row.Children.Add(box); row.Children.Add(slider);
                StagesPanel.Children.Add(row);
            }
        }

        static readonly string[] GroupNames = { "Click", "DPI", "Media", "Other" };
        static int GroupOf(ButtonAction a) { return a.Code[0] == 1 ? 0 : a.Code[0] == 20 ? 1 : ButtonAction.NeedsHelper(a.Code) ? 2 : 3; }
        static TextBlock Label(string text, string style, double right = 0) { var t = new TextBlock { Text = text }; if (right > 0) t.Margin = new Thickness(0, 0, right, 0); t.Classes.Add(style); return t; }
        void FillActions()
        {
            ActionsPanel.Children.Clear();
            PartName.Text = _stage.SelectedName;
            PartHint.Text = _stage.Selected < 0 ? "Click a button on the mouse to change what it does." : "Choose what this button does.";
            OldWarning.IsVisible = false;
            if (_edit == null) return;
            if (!_edit.Caps.Buttons) { PartHint.Text = "Changing buttons isn't available for the " + _edit.Caps.Name + " yet: its button layout hasn't been confirmed. DPI, performance and sleep settings work."; return; }
            if (_stage.Selected < 0) return;
            OldWarning.IsVisible = _edit.GetButton(_stage.Selected)[0] == 3;
            var current = ButtonAction.FromCode(_edit.GetButton(_stage.Selected));
            foreach (var g in ButtonAction.All.GroupBy(GroupOf))
            {
                ActionsPanel.Children.Add(Label(GroupNames[g.Key], "h"));
                var grid = new Avalonia.Controls.Primitives.UniformGrid { Columns = 2 }; ActionsPanel.Children.Add(grid);
                foreach (var a in g) grid.Children.Add(Tile(a, current));
                if (g.Key == 2 && !_edit.Caps.NativeMedia && (MediaHelper.Problem != null || !MediaHelper.AutoStart)) ActionsPanel.Children.Add(Label(MediaHelper.Problem ?? "These work while a small background process runs. To start it when you log in, see System.", "hint", 8));
                if (g.Key != 3) continue;
                if (!ButtonAction.All.Contains(current)) grid.Children.Add(Tile(current, current));
                var rec = new Button { Content = _recording ? "Press the key now…" : "Pick a key", Margin = new Thickness(0, 0, 8, 8), HorizontalAlignment = HorizontalAlignment.Stretch }; ToolTip.SetTip(rec, "One key, alone or with up to 2 modifiers (Ctrl, Shift, Alt, Super)");
                if (_recording) { rec.Background = Res("Accent"); rec.Foreground = Brushes.Black; }
                rec.Click += (s, e) => { _recording = !_recording; Say("", false); FillActions(); };
                grid.Children.Add(rec);
            }
        }
        RadioButton Tile(ButtonAction a, ButtonAction current)
        {
            var t = new RadioButton { GroupName = "action", IsChecked = a.Code.SequenceEqual(current.Code), Content = new TextBlock { Text = a.Name, TextTrimming = TextTrimming.CharacterEllipsis } }; t.Classes.Add("tile"); ToolTip.SetTip(t, a.Name);
            t.IsCheckedChanged += (s, e) => { if (t.IsChecked == true) { _recording = false; Assign(a); } };
            return t;
        }
        void Assign(ButtonAction a) { int slot = _stage.Selected; if (slot < 0) return; Edit(() => _edit.SetButton(slot, a.Code)); _stage.SetAction(slot, a.Name); OldWarning.IsVisible = false; }

        static readonly string[] Punctuation = { "Enter", "Escape", "Backspace", "Tab", "Space", "Minus", "Equal", "BracketLeft", "BracketRight", "Backslash" };
        static readonly string[] AfterBackslash = { "Semicolon", "Quote", "Backquote", "Comma", "Period", "Slash", "CapsLock" };
        static readonly string[] Navigation = { "PrintScreen", "ScrollLock", "Pause", "Insert", "Home", "PageUp", "Delete", "End", "PageDown", "ArrowRight", "ArrowLeft", "ArrowDown", "ArrowUp" };
        /// <summary>HID usage of a key by its place on the keyboard, or 0.</summary>
        public static int UsageFromKey(PhysicalKey key)
        {
            string n = key.ToString(); int f;
            if (n.Length == 1 && n[0] >= 'A' && n[0] <= 'Z') return n[0] - 'A' + 4;
            if (n.StartsWith("Digit")) return n == "Digit0" ? 39 : n[5] - '1' + 30;
            if (n[0] == 'F' && int.TryParse(n.Substring(1), out f)) return f <= 12 ? 57 + f : 91 + f;
            int i = Array.IndexOf(Punctuation, n); if (i >= 0) return 40 + i;
            i = Array.IndexOf(AfterBackslash, n); if (i >= 0) return 51 + i;
            i = Array.IndexOf(Navigation, n); return i >= 0 ? 70 + i : 0;
        }
        void RecordKey(object sender, KeyEventArgs e)
        {
            if (!_recording) return;
            e.Handled = true;
            int usage = UsageFromKey(e.PhysicalKey);
            if (usage == 0) return;
            var mods = new List<int>();
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) mods.Add(224);
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) mods.Add(225);
            if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) mods.Add(226);
            if (e.KeyModifiers.HasFlag(KeyModifiers.Meta)) mods.Add(227);
            var a = ButtonAction.Combo(mods, usage);
            if (a == null) { Say("Too many keys: use at most 2 modifiers and one key.", true); return; }
            _recording = false; Say("", false); Assign(a); FillActions(); Dispatcher.UIThread.Post(() => Scroll.ScrollToEnd(), DispatcherPriority.Background);
        }

        // ---- device work (always off the UI thread, one operation at a time)
        async void Load()
        {
            if (_busy) return;
            _busy = true; Refresh();
            try
            {
                bool wireless = false;
                var s = await Task.Run(() => { using (var m = Mouse.Open()) { wireless = m.Wireless; return m.Read(); } });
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
            _saved = _edit = null; SetConnected(false, e.Message); ShowPage(_tabs[_page]);
            foreach (var m in e.Models)
            {
                var key = m.Key; var b = new Button { Content = m.Name, Margin = new Thickness(6, 0, 6, 0), MinWidth = 110, FontSize = 18 };
                b.Click += (s, a) => { Choice.Children.Clear(); Mouse.Picked = key; Load(); };
                Choice.Children.Add(b);
            }
        }
        static void StartHelperIfNeeded(MouseState s) { if (s.Caps.Buttons && !s.Caps.NativeMedia && Stage.Slots.Any(b => ButtonAction.NeedsHelper(s.GetButton(b)))) MediaHelper.EnsureRunning(); }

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
                var got = await Task.Run(() => { using (var m = Mouse.Open()) return m.Write(want); });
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
