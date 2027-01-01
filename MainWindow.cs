using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;

// "Start with Windows" for this user only.
static class Autostart
{
    const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "TurntableReceiver";
    static string Command { get { return "\"" + Assembly.GetExecutingAssembly().Location + "\" --minimized"; } }

    public static bool IsOn
    {
        get { using (var k = Registry.CurrentUser.OpenSubKey(KeyPath)) return k != null && k.GetValue(Name) != null; }
        set
        {
            using (var k = Registry.CurrentUser.CreateSubKey(KeyPath))
                if (value) k.SetValue(Name, Command); else k.DeleteValue(Name, false);
        }
    }
}

class MainWindow
{
    const int PairingSeconds = 180;
    // Like a real speaker, wait to be called first: a turntable may stay silent on a link the PC opened.
    const int ListenSeconds = 60;
    const float Audible = 0.002f;
    const double SpinSpeed = 200;  // degrees per second, only for show
    const string ExitTitle = "Restore default Bluetooth settings?";
    const string ExitText = "This PC still shows up as a speaker to other devices. Restoring needs administrator rights and a restart.\n\nKeep the setting if you want to play records again later.";
    const string ShowEvent = "TurntableReceiver.Show";
    static readonly string Exe = Assembly.GetExecutingAssembly().Location;

    readonly Window window;
    readonly FrameworkElement home, settings, dialog, volumeRow, glow, record, warning, level;
    readonly TextBlock status, detail, volumeText, speakerNote, dialogTitle, dialogText, warningTitle, warningText;
    readonly Button mainButton, pairButton, muteButton, dialogYes, dialogNo, dialogCancel, settingsButton, backButton, skipButton;
    readonly CheckBox startSwitch, speakerSwitch, askSwitch, sideSwitch;
    readonly ListBox sources;
    readonly Slider volume;
    readonly TextBox log;
    readonly RotateTransform spin, arm;
    readonly ScaleTransform glowScale;
    readonly TranslateTransform settingsSlide;
    readonly Rectangle[] bars = new Rectangle[48];
    readonly float[] levels = new float[48];
    readonly DispatcherTimer second = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer meter = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
    readonly string settingsFile = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "turntable.txt");

    DeviceWatcher watcher;
    AudioPlaybackConnection connection;
    readonly SideEnd side = new SideEnd();
    readonly Stopwatch clock = Stopwatch.StartNew();
    float lastVolume = -1;
    VolumeEntry entry;          // null while no sound stream exists
    string wantedId = "";       // the source we keep connected
    string pairedAddress = "";  // accepted in this pairing session, not yet seen as an audio source
    bool opening, settingUp, closed, showingVolume;
    int retryIn, pairingLeft, quietTicks = 1000;
    bool wasDiscoverable, wasConnectable;
    IntPtr authHandle = IntPtr.Zero;
    Native.AuthCallback authCallback;  // field keeps the delegate alive while Windows holds it
    TaskCompletionSource<Choice> answer;
    Tray tray;
    bool settingSwitch;  // the app moves a switch, not the user
    bool exiting;       // a real exit, not closing to the tray
    bool askingToExit;
    SpeakerMode mode;   // whether the turntable can find this PC
    bool skipWarning;   // the user chose to continue without speaker mode
    bool changingMode;
    int seconds;
    bool hintShown;     // the tray explanation is only needed once

    bool playing, rendering;
    double speed;
    TimeSpan lastFrame;

    T Get<T>(string name) { return (T)window.FindName(name); }

    static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

    public MainWindow()
    {
        using (var s = Resource("MainWindow.xaml")) window = (Window)XamlReader.Load(s);
        var icon = new IconBitmapDecoder(Resource("app.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        window.Icon = icon.Frames[0];
        Get<Image>("Logo").Source = icon.Frames.OrderBy(f => Math.Abs(f.PixelWidth - 40)).First();

        home = Get<FrameworkElement>("Home"); settings = Get<FrameworkElement>("Settings"); dialog = Get<FrameworkElement>("Dialog");
        volumeRow = Get<FrameworkElement>("VolumeRow"); glow = Get<FrameworkElement>("Glow"); record = Get<FrameworkElement>("Record"); warning = Get<FrameworkElement>("Warning");
        warningTitle = Get<TextBlock>("WarningTitle"); warningText = Get<TextBlock>("WarningText"); skipButton = Get<Button>("SkipButton");
        status = Get<TextBlock>("Status"); detail = Get<TextBlock>("Detail"); volumeText = Get<TextBlock>("VolumeText");
        speakerNote = Get<TextBlock>("SpeakerNote"); dialogTitle = Get<TextBlock>("DialogTitle"); dialogText = Get<TextBlock>("DialogText");
        mainButton = Get<Button>("MainButton"); pairButton = Get<Button>("PairButton"); muteButton = Get<Button>("MuteButton");
        dialogYes = Get<Button>("DialogYes"); dialogNo = Get<Button>("DialogNo"); dialogCancel = Get<Button>("DialogCancel");
        settingsButton = Get<Button>("SettingsButton"); backButton = Get<Button>("BackButton");
        startSwitch = Get<CheckBox>("StartSwitch"); speakerSwitch = Get<CheckBox>("SpeakerSwitch"); askSwitch = Get<CheckBox>("AskSwitch"); sideSwitch = Get<CheckBox>("SideSwitch");
        sources = Get<ListBox>("Sources"); volume = Get<Slider>("Volume"); log = Get<TextBox>("LogBox");
        spin = Get<RotateTransform>("Spin"); arm = Get<RotateTransform>("Arm");
        glowScale = Get<ScaleTransform>("GlowScale"); settingsSlide = Get<TranslateTransform>("SettingsSlide");

        var canvas = Get<Canvas>("Level");
        level = canvas;
        for (int i = 0; i < bars.Length; i++)
        {
            bars[i] = new Rectangle { Width = 4, Height = 4, RadiusX = 2, RadiusY = 2, Fill = (Brush)window.FindResource("Accent"), Opacity = 0.2 + 0.8 * i / bars.Length };
            Canvas.SetLeft(bars[i], i * 8);
            canvas.Children.Add(bars[i]);
        }
        ShowLevels();

        Get<Button>("CloseButton").Click += delegate { window.Close(); };
        Get<Button>("MinButton").Click += delegate { window.WindowState = WindowState.Minimized; };
        settingsButton.Click += delegate { ShowSettings(settings.Visibility != Visibility.Visible); };
        backButton.Click += delegate { ShowSettings(false); };
        mainButton.Click += delegate { MainAction(); };
        pairButton.Click += delegate { TogglePairing(); };
        skipButton.Click += delegate { skipWarning = true; Render(); mainButton.Focus(); };
        muteButton.Click += delegate { ToggleMute(); };
        volume.ValueChanged += delegate
        {
            if (showingVolume || entry == null) return;
            entry.Volume = (float)(volume.Value / 100);
            if (entry.MutedInWindows && entry.Volume > 0) entry.Muted = false;
            ShowVolume();
        };
        OnSwitch(startSwitch, ChangeAutostart);
        OnSwitch(speakerSwitch, ChangeIdentity);
        OnSwitch(askSwitch, SaveSettings);
        OnSwitch(sideSwitch, SaveSettings);
        Get<Button>("ExitButton").Click += delegate { AskToExit(); };
        dialogYes.Click += delegate { Answer(Choice.Yes); };
        dialogNo.Click += delegate { Answer(Choice.No); };
        dialogCancel.Click += delegate { Answer(Choice.Cancel); };
        sources.SelectionChanged += delegate { Render(); };
        window.PreviewKeyDown += (s, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (dialog.Visibility == Visibility.Visible) Answer(Choice.Cancel);
            else if (settings.Visibility == Visibility.Visible) ShowSettings(false);
        };
        window.SourceInitialized += delegate
        {
            var h = new WindowInteropHelper(window).Handle;
            int dark = 1, round = 2;
            DwmSetWindowAttribute(h, 20, ref dark, 4);
            DwmSetWindowAttribute(h, 33, ref round, 4);
        };
        window.IsVisibleChanged += delegate { StartSpinning(); };
        window.StateChanged += delegate { StartSpinning(); };
        window.Activated += delegate { if (tray != null) RefreshIdentity(); };
        second.Tick += delegate { Tick(); };
        meter.Tick += delegate { MeterTick(); };
        Render();
        ShowVolume();
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);

    public void Run(bool inTray)
    {
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent))
        {
            var wait = ThreadPool.RegisterWaitForSingleObject(show, (s, t) => OnUi(BringForward), null, -1, false);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.SessionEnding += delegate { exiting = true; };  // Windows is closing: never hold it up with a question
            app.Exit += delegate { Shutdown(); };
            window.Closing += (s, e) =>
            {
                if (exiting) return;
                e.Cancel = true;
                HideToTray();
            };
            using (tray = new Tray(Resource("app.ico"), BringForward, MainAction, ToggleMute, AskToExit))
            {
                Start();
                if (!inTray) window.Show();
                app.Run();
            }
            wait.Unregister(null);
        }
    }

    // Asks a copy that is already open to come forward.
    public static bool ShowRunning()
    {
        EventWaitHandle show;
        if (!EventWaitHandle.TryOpenExisting(ShowEvent, out show)) return false;
        using (show) show.Set();
        return true;
    }

    void HideToTray()
    {
        Answer(Choice.Cancel);
        window.Hide();
        if (hintShown) return;
        hintShown = true;
        SaveSettings();
        tray.Tell("Still running in the tray", "Your music keeps playing. Right-click the record icon to exit.");
    }

    async void AskToExit()
    {
        if (askingToExit) return;
        askingToExit = true;
        try
        {
            if (askSwitch.IsChecked == true && Identity.IsApplied)
            {
                BringForward();
                var choice = await Choose(ExitTitle, ExitText, "Keep and exit", "Restore and exit", true);
                if (choice == Choice.Cancel) return;
                if (choice == Choice.No && !await RestoreIdentity())
                {
                    RefreshIdentity();
                    if (!await Ask("The setting was not restored", "This PC still shows up as a speaker. Exit anyway?", "Exit anyway", "Go back")) return;
                }
            }
            exiting = true;
            Application.Current.Shutdown();
        }
        catch (Exception ex) { Log("Could not exit: " + ex.Message); }
        finally { askingToExit = false; }
    }

    async Task<bool> RestoreIdentity()
    {
        try { return await Task.Run(() => RunAsAdmin("--undo")) == 0; }
        catch (Win32Exception ex) { Log("Not restored: " + ex.Message); return false; }
    }

    void BringForward()
    {
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    // Saves a picture of the window in a sample state, without touching Bluetooth or any setting.
    public static void Preview(string state, string file)
    {
        var m = new MainWindow();
        m.sources.Items.Add(new SourceItem { Id = "a", Name = "Lenco LS-15" });
        m.sources.Items.Add(new SourceItem { Id = "b", Name = "iPhone" });
        m.sources.SelectedIndex = 0;
        m.Log("Listening for the turntable.");
        m.Log("Connected.");
        if (state != "idle") m.wantedId = "a";
        if (state == "setup") m.mode = SpeakerMode.Off;
        if (state == "restart") m.mode = SpeakerMode.NeedsRestart;
        if (state == "driver") m.mode = SpeakerMode.NotAccepted;
        if (state == "nobluetooth") m.mode = SpeakerMode.NoBluetooth;
        m.Render();
        if (state == "settings") { m.RefreshIdentity(); m.ShowSettings(true); }
        if (state == "dialog") { var t = m.Ask("Pair with Lenco LS-15?", "Only accept this if it is your turntable.\n\nAddress 001122334455", "Pair", "Decline"); }
        if (state == "exit") { var t = m.Choose(ExitTitle, ExitText, "Keep and exit", "Restore and exit", true); }
        if (state == "menu")
        {
            using (var t = new Tray(Resource("app.ico"), null, null, null, null)) { t.Show("Now playing", "Disconnect", true); t.ShowMute(true, false); t.SavePicture(file); }
            return;
        }
        if (state == "playing")
        {
            var r = new Random(1);
            for (int i = 0; i < m.levels.Length; i++) m.levels[i] = (float)(0.3 + 0.7 * r.NextDouble());
            m.ShowLevels();
            m.showingVolume = true; m.volume.Value = 72; m.volumeText.Text = "72%"; m.volumeRow.IsEnabled = true; m.volumeRow.Opacity = 1;
            m.SetPlaying(true);
            m.status.Text = "Now playing"; m.detail.Text = "Lenco LS-15"; m.mainButton.Content = "Disconnect";
            m.ShowGlow(0.8f);
        }
        m.window.WindowStartupLocation = WindowStartupLocation.Manual;
        m.window.Left = -20000; m.window.ShowActivated = false; m.window.ShowInTaskbar = false;
        var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        wait.Tick += delegate
        {
            wait.Stop();
            var root = m.Get<FrameworkElement>("Root");
            var bmp = new RenderTargetBitmap((int)(root.ActualWidth * 1.5), (int)(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            bmp.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(file)) png.Save(f);
            m.window.Close();
        };
        wait.Start();
        new Application().Run(m.window);
    }

    void Log(string text)
    {
        log.AppendText((log.Text == "" ? "" : "\n") + DateTime.Now.ToString("HH:mm:ss") + "  " + text);
        log.ScrollToEnd();
    }

    void OnUi(Action a) { window.Dispatcher.BeginInvoke(new Action(() => { if (!closed) a(); })); }

    void Start()
    {
        LoadSettings();

        try
        {
            SetSwitch(startSwitch, Autostart.IsOn);
            if (Autostart.IsOn) Autostart.IsOn = true;  // the app may have moved since
        }
        catch (Exception ex) { Log("Could not read the startup setting: " + ex.Message); }
        RefreshIdentity();
        ShowDevicesNeedingSetup();
        try
        {
            watcher = DeviceInformation.CreateWatcher(AudioPlaybackConnection.GetDeviceSelector());
            watcher.Added += (s, d) => { string id = d.Id, name = d.Name; OnUi(() => SourceAdded(id, name)); };
            watcher.Removed += (s, d) => { string id = d.Id; OnUi(() => SourceRemoved(id)); };
            watcher.Updated += (s, d) => { };  // the watcher needs this handler to keep reporting
            watcher.Start();
        }
        catch (Exception ex) { Log("Windows can't receive Bluetooth audio here: " + ex.Message); }
        second.Start();
        Render();
    }

    // ---- What the window shows ----

    SourceItem Selected { get { return sources.SelectedItem as SourceItem; } }

    bool IsOpen { get { return connection != null && connection.State == AudioPlaybackConnectionState.Opened; } }

    // Without speaker mode the turntable can't find this PC, so say that before anything else.
    bool Blocked
    {
        get
        {
            if (mode == SpeakerMode.Ready || IsOpen || pairingLeft > 0 || settingUp) return false;
            return !skipWarning || mode == SpeakerMode.NoBluetooth || mode == SpeakerMode.NeedsRestart;
        }
    }

    void DescribeProblem(out string title, out string head, out string text, out string button)
    {
        title = "Not ready to receive audio";
        switch (mode)
        {
            case SpeakerMode.NoBluetooth:
                head = "Bluetooth is off or missing";
                text = "Turn on Bluetooth on this PC, or plug in a Bluetooth adapter.";
                button = "Open Bluetooth settings";
                break;
            case SpeakerMode.NeedsRestart:
                head = "Step 2 of 2: restart this PC";
                text = "Speaker mode starts after a restart. Choose Restart, because Shut down may not be enough.";
                button = "Restart now";
                break;
            case SpeakerMode.NotAccepted:
                head = "The Bluetooth adapter didn't switch";
                text = "Speaker mode is on, but the adapter still doesn't show up as a speaker. Try updating its driver.";
                button = "Open Windows Update";
                break;
            default:
                head = "Step 1 of 2: turn on speaker mode";
                text = "Your turntable only connects to speakers, and this PC doesn't show up as one yet.";
                button = "Set up this PC";
                break;
        }
    }

    void Render()
    {
        var item = Selected;
        bool wanted = item != null && item.Id == wantedId;
        string title, text, button;
        bool blocked = Blocked;
        if (blocked)
        {
            string head, problem;
            DescribeProblem(out title, out head, out problem, out button);
            text = "";
            warningTitle.Text = head;
            warningText.Text = problem;
            skipButton.Visibility = mode == SpeakerMode.Off || mode == SpeakerMode.NotAccepted ? Visibility.Visible : Visibility.Collapsed;
        }
        else if (pairingLeft > 0)
        {
            title = "Looking for your turntable";
            text = "Switch it to VINYL STREAM, with other speakers off  \u00B7  " + pairingLeft / 60 + ":" + (pairingLeft % 60).ToString("00");
            button = "Stop pairing";
        }
        else if (settingUp) { title = "Setting up"; text = "Keep the turntable in VINYL STREAM"; button = "Setting up..."; }
        else if (item == null) { title = "No turntable yet"; text = "Pair your turntable to start listening"; button = "Pair turntable"; }
        else if (item.SetupAddress != 0) { title = "Almost there"; text = item.Name; button = "Finish setup"; }
        else if (wanted && IsOpen && side.Ended) { title = "Side finished"; text = "Lift the needle or flip the record"; button = "Disconnect"; }
        else if (wanted && IsOpen) { title = playing ? "Now playing" : "Connected"; text = playing ? item.Name : "Drop the needle on " + item.Name; button = "Disconnect"; }
        else if (wanted) { title = "Waiting for turntable"; text = "Switch " + item.Name + " out of VINYL STREAM and back"; button = "Stop waiting"; }
        else { title = "Ready when you are"; text = item.Name; button = "Connect"; }

        status.Text = title;
        detail.Text = text;
        detail.Visibility = blocked ? Visibility.Collapsed : Visibility.Visible;
        warning.Visibility = blocked ? Visibility.Visible : Visibility.Collapsed;
        level.Visibility = volumeRow.Visibility = blocked ? Visibility.Hidden : Visibility.Visible;
        record.Opacity = blocked ? 0.35 : 1;
        mainButton.Content = button;
        mainButton.IsEnabled = !settingUp && !changingMode;
        mainButton.Style = (Style)window.FindResource(!blocked && (wanted || pairingLeft > 0) ? "Pill" : "Primary");
        pairButton.Content = pairingLeft > 0 ? "Stop pairing (" + pairingLeft + " s)" : "Pair another device";
        pairButton.IsEnabled = !settingUp;
        if (tray != null) tray.Show(title, button, !settingUp);
    }

    void MainAction()
    {
        if (Blocked) { FixMode(); return; }
        if (pairingLeft > 0 || Selected == null) TogglePairing(); else ToggleConnection();
    }

    void ShowSettings(bool show)
    {
        var move = new DoubleAnimation(show ? 0 : 440, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        if (show) { settings.Visibility = Visibility.Visible; home.IsEnabled = false; backButton.Focus(); }
        else
        {
            home.IsEnabled = true;
            settingsButton.Focus();
            move.Completed += delegate { if (home.IsEnabled) settings.Visibility = Visibility.Collapsed; };
        }
        settingsSlide.BeginAnimation(TranslateTransform.XProperty, move);
    }

    enum Choice { Cancel, No, Yes }

    async Task<bool> Ask(string title, string text, string yes, string no)
    {
        return await Choose(title, text, yes, no, false) == Choice.Yes;
    }

    Task<Choice> Choose(string title, string text, string yes, string no, bool canCancel)
    {
        Answer(Choice.Cancel);
        answer = new TaskCompletionSource<Choice>();
        dialogCancel.Visibility = canCancel ? Visibility.Visible : Visibility.Collapsed;
        dialogTitle.Text = title; dialogText.Text = text; dialogYes.Content = yes; dialogNo.Content = no;
        dialog.Visibility = Visibility.Visible;
        dialog.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        (canCancel ? dialogCancel : dialogNo).Focus();
        return answer.Task;
    }

    void Answer(Choice choice)
    {
        dialog.Visibility = Visibility.Collapsed;
        var a = answer;
        answer = null;
        if (a != null) a.TrySetResult(choice);
    }

    // ---- Sound: level, volume and the spinning record ----

    void MeterTick()
    {
        if (entry != null && !entry.IsActive && !entry.MutedInWindows) { entry = null; ShowVolume(); }
        float peak = entry == null ? 0 : entry.Peak;
        quietTicks = peak > Audible ? 0 : quietTicks + 1;
        CheckSide(peak);
        bool now = IsOpen && quietTicks < 60 && !side.Ended;  // three seconds, so a quiet passage doesn't stop the record
        if (now != playing) { SetPlaying(now); Render(); }
        if (!OnScreen) return;
        Array.Copy(levels, 1, levels, 0, levels.Length - 1);
        levels[levels.Length - 1] = peak;
        ShowLevels();
        ShowGlow(peak);
    }

    void CheckSide(float peak)
    {
        if (entry != null)
        {
            if (entry.Muted) return;
            // A changed volume may change the measured level too, so learn the music level again.
            float v = entry.Volume;
            if (Math.Abs(v - lastVolume) > 0.01f && !side.Ended) side.Reset();
            lastVolume = v;
        }
        bool before = side.Ended;
        if (side.Add(peak, clock.Elapsed.TotalSeconds))
        {
            Log("This side seems to be finished.");
            if (sideSwitch.IsChecked == true && tray != null) tray.Tell("Side finished", "Lift the needle or flip the record.");
        }
        if (before != side.Ended) Render();
    }

    void ShowLevels()
    {
        for (int i = 0; i < bars.Length; i++)
        {
            double h = 4 + 36 * Math.Min(1, levels[i]);
            bars[i].Height = h;
            Canvas.SetTop(bars[i], (40 - h) / 2);
        }
    }

    void ShowGlow(float peak)
    {
        double target = peak > Audible ? 0.25 + 0.55 * Math.Min(1, peak) : 0;
        glow.Opacity += (target - glow.Opacity) * 0.3;
        glowScale.ScaleX = glowScale.ScaleY = 0.96 + 0.08 * glow.Opacity;
    }

    void SetPlaying(bool on)
    {
        playing = on;
        arm.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(on ? 23 : 0, TimeSpan.FromMilliseconds(900)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        StartSpinning();
    }

    bool OnScreen { get { return window.IsVisible && window.WindowState != WindowState.Minimized; } }

    void StartSpinning()
    {
        // Respect the Windows setting that turns animations off.
        if (rendering || !playing || !OnScreen || !SystemParameters.ClientAreaAnimation) return;
        rendering = true;
        lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += Frame;
    }

    void Frame(object sender, EventArgs e)
    {
        var t = ((RenderingEventArgs)e).RenderingTime;
        double dt = lastFrame == TimeSpan.Zero ? 0 : Math.Min(0.1, (t - lastFrame).TotalSeconds);
        lastFrame = t;
        speed += ((playing ? SpinSpeed : 0) - speed) * Math.Min(1, dt * 2.5);
        spin.Angle = (spin.Angle + speed * dt) % 360;
        if (OnScreen && (playing || speed > 1)) return;
        speed = 0;
        rendering = false;
        CompositionTarget.Rendering -= Frame;
    }

    void ToggleMute()
    {
        if (entry == null) return;
        entry.Muted = !entry.Muted;
        ShowVolume();
    }

    void ShowVolume()
    {
        if (tray != null) tray.ShowMute(entry != null, entry != null && entry.Muted);
        volumeRow.IsEnabled = entry != null;
        volumeRow.Opacity = entry != null ? 1 : 0.4;
        if (entry == null) { volumeText.Text = ""; return; }
        bool muted = entry.Muted;
        double v = Math.Round(entry.Volume * 100);
        if (!volume.IsMouseCaptureWithin)
        {
            showingVolume = true;
            if (Math.Abs(volume.Value - v) >= 1) volume.Value = v;
            showingVolume = false;
        }
        volumeText.Text = muted ? "Muted" : v + "%";
        muteButton.Content = muted ? "\uE74F" : "\uE767";
        muteButton.ToolTip = muted ? "Unmute" : "Mute";
        System.Windows.Automation.AutomationProperties.SetName(muteButton, muted ? "Unmute" : "Mute");
    }

    void FindEntry()
    {
        try
        {
            entry = VolumeEntry.Find(wantedId);
            if (entry != null) Log("Sound is coming in. It is listed as Turntable Receiver in the volume mixer.");
        }
        catch (Exception ex) { Log("Could not reach the volume mixer: " + ex.Message); }
    }

    // ---- Settings ----

    // Checked and Unchecked also cover keyboard and accessibility tools; Click does not.
    void OnSwitch(CheckBox box, Action changed)
    {
        RoutedEventHandler h = delegate { if (!settingSwitch) changed(); };
        box.Checked += h;
        box.Unchecked += h;
    }

    void SetSwitch(CheckBox box, bool on)
    {
        settingSwitch = true;
        box.IsChecked = on;
        settingSwitch = false;
    }

    // First line: the source to play from. Further lines: options that differ from the default.
    void LoadSettings()
    {
        try
        {
            if (!File.Exists(settingsFile)) return;
            var lines = File.ReadAllLines(settingsFile);
            wantedId = lines.Length > 0 ? lines[0].Trim() : "";
            SetSwitch(askSwitch, !lines.Contains("ask-on-exit=no"));
            SetSwitch(sideSwitch, !lines.Contains("side-alert=no"));
            hintShown = lines.Contains("tray-hint-shown=yes");
        }
        catch (Exception ex) { Log("Could not read the settings: " + ex.Message); }
    }

    void SaveSettings()
    {
        try
        {
            File.WriteAllText(settingsFile, wantedId + "\r\n" + (askSwitch.IsChecked == true ? "" : "ask-on-exit=no\r\n") +
                (sideSwitch.IsChecked == true ? "" : "side-alert=no\r\n") + (hintShown ? "tray-hint-shown=yes\r\n" : ""));
        }
        catch (Exception ex) { Log("Could not save the settings: " + ex.Message); }
    }

    void ChangeAutostart()
    {
        bool on = startSwitch.IsChecked == true;
        try { Autostart.IsOn = on; Log(on ? "Will start with Windows." : "Will not start with Windows."); }
        catch (Exception ex) { Log("Could not change the startup setting: " + ex.Message); SetSwitch(startSwitch, !on); }
    }

    void RefreshIdentity()
    {
        bool applied = Identity.IsApplied;
        var now = Identity.Mode;
        SetSwitch(speakerSwitch, applied);
        speakerNote.Text = now == SpeakerMode.NoBluetooth ? "Bluetooth is off or missing on this PC."
            : now == SpeakerMode.NotAccepted ? "The Bluetooth adapter didn't switch. Try updating its driver."
            : now == SpeakerMode.NeedsRestart || (now == SpeakerMode.Ready && !applied) ? "Restart the PC to finish this change."
            : now == SpeakerMode.Off ? (applied ? "Windows reset this. Turn it off and on again." : "The turntable can't find this PC while this is off.")
            : "Lets the turntable find it. Other devices see a speaker too.";
        if (now == mode) return;
        mode = now;
        Render();
    }

    async void FixMode()
    {
        BringForward();
        if (settings.Visibility == Visibility.Visible) ShowSettings(false);
        try
        {
            if (mode == SpeakerMode.NoBluetooth) Process.Start("ms-settings:bluetooth");
            else if (mode == SpeakerMode.NotAccepted) Process.Start("ms-settings:windowsupdate");
            else if (mode == SpeakerMode.NeedsRestart) await OfferRestart();
            else await ChangeMode(false);
        }
        catch (Exception ex) { Log("That did not work: " + ex.Message); }
    }

    async Task OfferRestart()
    {
        if (!await Ask("Restart this PC now?", "Save your work in other apps first. Open Turntable Receiver again after the restart.", "Restart now", "Later")) return;
        Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { UseShellExecute = false, CreateNoWindow = true });
    }

    async void ChangeIdentity() { await ChangeMode(Identity.IsApplied); }

    async Task ChangeMode(bool undo)
    {
        if (changingMode) return;
        SetSwitch(speakerSwitch, Identity.IsApplied);  // stays as it is until Windows confirms
        bool go = undo
            ? await Ask("Show this PC as a computer again?", "This puts back the original Bluetooth setting. The turntable may stop finding this PC.\n\nRestart the PC afterwards.", "Change it", "Cancel")
            : await Ask("Show this PC as a speaker?", "Every Bluetooth device will see this PC as a speaker. The original setting is saved, so you can switch back.\n\nRestart the PC afterwards.", "Change it", "Cancel");
        if (!go) return;
        bool changed = false;
        changingMode = true;
        Render();
        try
        {
            int code = await Task.Run(() => RunAsAdmin(undo ? "--undo" : "--apply"));
            changed = code == 0;
            Log(code != 0 ? "The device type was not changed."
                : undo ? "Original device type restored. Restart the PC." : "Device type set to speaker. Restart the PC.");
        }
        catch (Win32Exception ex) { Log("Not changed: " + ex.Message); }
        finally { changingMode = false; }
        RefreshIdentity();
        Render();
        if (changed && !undo && mode == SpeakerMode.NeedsRestart) await OfferRestart();
    }

    static int RunAsAdmin(string arguments)
    {
        using (var p = Process.Start(new ProcessStartInfo(Exe, arguments) { UseShellExecute = true, Verb = "runas" }))
        {
            p.WaitForExit();
            return p.ExitCode;
        }
    }

    // ---- Pairing ----

    void TogglePairing()
    {
        if (pairingLeft > 0) { StopPairing("Pairing stopped."); return; }
        if (settings.Visibility == Visibility.Visible) ShowSettings(false);
        StartPairing();
    }

    void StartPairing()
    {
        authCallback = OnAuthRequest;
        uint err = Native.BluetoothRegisterForAuthenticationEx(IntPtr.Zero, out authHandle, authCallback, IntPtr.Zero);
        if (err != 0) { authHandle = IntPtr.Zero; Log("Can't listen for pairing requests (error " + err + "). Is Bluetooth on?"); return; }

        wasConnectable = Native.BluetoothIsConnectable(IntPtr.Zero);
        wasDiscoverable = Native.BluetoothIsDiscoverable(IntPtr.Zero);
        // Windows requires connectable before discoverable.
        if (!wasConnectable) Native.BluetoothEnableIncomingConnections(IntPtr.Zero, true);
        if (!wasDiscoverable) Native.BluetoothEnableDiscovery(IntPtr.Zero, true);
        pairingLeft = PairingSeconds;
        pairedAddress = "";
        if (!Native.BluetoothIsDiscoverable(IntPtr.Zero)) { StopPairing("Windows refused to make this PC visible."); return; }
        Log("This PC is visible. Set the turntable to VINYL STREAM now, with other Bluetooth speakers and headphones off.");
        Render();
    }

    void StopPairing(string message)
    {
        if (authHandle != IntPtr.Zero) { Native.BluetoothUnregisterAuthentication(authHandle); authHandle = IntPtr.Zero; }
        if (!wasDiscoverable) Native.BluetoothEnableDiscovery(IntPtr.Zero, false);
        if (!wasConnectable) Native.BluetoothEnableIncomingConnections(IntPtr.Zero, false);
        pairingLeft = 0;
        if (message != null) Log(message);
        Render();
    }

    // Runs on a Windows thread; hand over to the UI and return straight away.
    bool OnAuthRequest(IntPtr param, ref Native.AuthParams p)
    {
        var copy = p;
        OnUi(() => AnswerPairing(copy));
        return true;
    }

    async void AnswerPairing(Native.AuthParams p)
    {
        string address = p.device.address.ToString("X12");
        string name = string.IsNullOrEmpty(p.device.name) ? "Unknown device" : p.device.name;
        Log(string.Format("Pairing request from {0} ({1}), type 0x{2:X6}, method {3}.", name, address, p.device.classOfDevice, p.method));

        string code = p.method == Native.NumericComparison ? "\n\nIf the device shows a code, it must be " + p.number.ToString("D6") + "." : "";
        bool accept = false;
        if (pairingLeft > 0)
        {
            BringForward();
            accept = await Ask("Pair with " + name + "?", "Only accept this if it is your turntable." + code + "\n\nAddress " + address, "Pair", "Decline");
        }

        var r = new Native.AuthResponse { address = p.device.address, method = p.method, negative = (byte)(accept ? 0 : 1) };
        if (p.method == Native.Legacy)
        {
            // PIN 0000: four ASCII zeros, then the length at offset 16 of the PIN block.
            r.data0 = 0x30303030;
            r.data16 = 4;
        }
        else r.data0 = p.number;

        uint err = await Task.Run(() => Native.BluetoothSendAuthenticationResponseEx(IntPtr.Zero, ref r));
        if (!accept) { Log("Declined."); return; }
        if (err != 0) { Log("Pairing failed (error " + err + ")."); return; }
        Log("Paired.");
        if (pairingLeft > 0) StopPairing(null);
        pairedAddress = address;
        foreach (SourceItem s in sources.Items.Cast<SourceItem>().ToList()) ClaimIfJustPaired(s);
        if (pairedAddress != "") SetUpAudio(p.device.address);
    }

    void ShowDevicesNeedingSetup()
    {
        foreach (var s in sources.Items.Cast<SourceItem>().Where(x => x.SetupAddress != 0).ToList()) sources.Items.Remove(s);
        foreach (var s in AudioService.NeedingSetup())
        {
            sources.Items.Add(s);
            if (wantedId == "") sources.SelectedItem = s;
        }
        if (Selected == null && sources.Items.Count > 0) sources.SelectedIndex = 0;
        Render();
    }

    async void SetUpAudio(ulong address)
    {
        if (settingUp) return;
        settingUp = true;
        Render();
        pairedAddress = address.ToString("X12");  // connect as soon as Windows lists it
        uint err = 0;
        try
        {
            for (int attempt = 1; attempt <= 5 && !closed; attempt++)
            {
                Log("Turning on the turntable's audio service (attempt " + attempt + ")...");
                err = await Task.Run(() => AudioService.Enable(address));
                if (err == AudioService.AccessDenied) err = await Task.Run(() => EnableAsAdmin(address));
                if (err == 0 || err == AudioService.AccessDenied) break;
                Log("Windows answered with error " + err + " (0x" + err.ToString("X8") + "): " + new Win32Exception((int)err).Message);
                await Task.Delay(4000);
            }
        }
        catch (Exception ex) { Log("Setup error: " + ex.Message); err = 1; }
        finally { settingUp = false; }
        if (closed) return;
        Log(err == 0 ? "Audio service is on." + (pairedAddress != "" ? " Waiting for Windows to list the turntable..." : "")
            : "Setup failed (error " + err + "). Put the turntable in VINYL STREAM and try again.");
        ShowDevicesNeedingSetup();
    }

    static uint EnableAsAdmin(ulong address)
    {
        try { return (uint)RunAsAdmin("--enable " + address.ToString("X12")); }
        catch (Win32Exception) { return AudioService.AccessDenied; }  // declined
    }

    void ClaimIfJustPaired(SourceItem s)
    {
        if (s.SetupAddress != 0 || pairedAddress == "" || s.Id.IndexOf(pairedAddress, StringComparison.OrdinalIgnoreCase) < 0) return;
        pairedAddress = "";
        if (pairingLeft > 0) StopPairing(null);
        sources.SelectedItem = s;
        Want(s.Id);
    }

    // ---- Connection ----

    void SourceAdded(string id, string name)
    {
        var item = sources.Items.Cast<SourceItem>().FirstOrDefault(x => x.Id == id);
        if (item == null) { item = new SourceItem { Id = id, Name = name }; sources.Items.Add(item); Log("Audio source available: " + name); }
        if (id == wantedId) { sources.SelectedItem = item; Connect(); }
        else if (sources.SelectedIndex < 0) sources.SelectedItem = item;
        ClaimIfJustPaired(item);
        ShowDevicesNeedingSetup();
    }

    void SourceRemoved(string id)
    {
        var item = sources.Items.Cast<SourceItem>().FirstOrDefault(x => x.Id == id);
        if (item != null) sources.Items.Remove(item);
        if (id == wantedId) CloseConnection();
        Render();
    }

    void ToggleConnection()
    {
        var item = Selected;
        if (item.SetupAddress != 0) { SetUpAudio(item.SetupAddress); return; }
        if (item.Id == wantedId) Want(""); else Want(item.Id);
    }

    void Want(string id)
    {
        if (id != wantedId) CloseConnection();
        wantedId = id;
        SaveSettings();
        Render();
        if (id != "") Connect();
    }

    void CloseConnection()
    {
        if (connection == null) return;
        var c = connection;
        connection = null;
        c.Dispose();
        SoundStopped();
    }

    void SoundStopped()
    {
        meter.Stop();
        if (entry != null && entry.Muted && !entry.MutedInWindows) entry.Muted = false;  // so the next connection is not silent
        entry = null;
        quietTicks = 1000;
        side.Reset();
        lastVolume = -1;
        Array.Clear(levels, 0, levels.Length);
        ShowLevels();
        glow.Opacity = 0;
        if (playing) SetPlaying(false);
        ShowVolume();
    }

    async void Connect()
    {
        if (opening || wantedId == "") return;
        opening = true;
        string id = wantedId;
        try
        {
            if (connection == null)
            {
                var c = AudioPlaybackConnection.TryCreateFromId(id);
                if (c == null) { Log("Windows can't open this source."); return; }
                connection = c;
                c.StateChanged += (s, e) => OnUi(() => StateChanged(s));
                await Async.Of(c.StartAsync());  // from here the turntable may also connect by itself
                if (connection != c) return;
                Log("Listening. If nothing happens, switch the turntable out of VINYL STREAM and back.");
                return;
            }
            // Never call the turntable from here: the LS-15 then connects but sends no sound.
        }
        catch (Exception ex)
        {
            Log("Connection error: " + ex.Message);
            CloseConnection();
        }
        finally { opening = false; retryIn = ListenSeconds; Render(); }
    }

    void StateChanged(AudioPlaybackConnection c)
    {
        if (c != connection) return;
        Log(IsOpen ? "Connected." : "Disconnected. Listening for the turntable.");
        if (IsOpen) meter.Start(); else SoundStopped();
        retryIn = ListenSeconds;
        Render();
    }

    void Tick()
    {
        seconds++;
        if (seconds % 5 == 0) RefreshIdentity();
        // Started in the tray: Bluetooth has had time to start, so a problem is real.
        if (seconds == 30 && !window.IsVisible && Blocked) tray.Tell("Not ready to receive audio", "Click here to see what this PC needs.");
        if (pairingLeft > 0)
        {
            pairingLeft--;
            if (pairingLeft == 0) StopPairing("Pairing time is over."); else Render();
        }
        if (IsOpen)
        {
            if (entry == null) FindEntry();
            ShowVolume();  // it may have been changed in the Windows mixer
        }
        bool present = sources.Items.Cast<SourceItem>().Any(x => x.Id == wantedId);
        if (present && connection == null && !opening && --retryIn <= 0) Connect();
    }

    void Shutdown()
    {
        closed = true;
        second.Stop();
        if (pairingLeft > 0) StopPairing(null);
        CloseConnection();
        if (watcher != null && (watcher.Status == DeviceWatcherStatus.Started || watcher.Status == DeviceWatcherStatus.EnumerationCompleted))
            watcher.Stop();
    }
}
