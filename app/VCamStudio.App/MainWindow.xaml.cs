using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VCamStudio;

public partial class MainWindow : Window
{
    sealed record Preset(string Label, int W, int H);

    static readonly Preset[] Presets =
    {
        new("640 × 360   ·  16:9",              640,  360),
        new("960 × 540   ·  16:9",              960,  540),
        new("1280 × 720   ·  16:9  (HD)",       1280, 720),
        new("1920 × 1080   ·  16:9  (Full HD)", 1920, 1080),
        new("2560 × 1440   ·  16:9  (2K)",      2560, 1440),
        new("640 × 480   ·  4:3",               640,  480),
        new("1024 × 768   ·  4:3",              1024, 768),
        new("720 × 720   ·  1:1",               720,  720),
        new("1080 × 1080   ·  1:1",             1080, 1080),
        new("720 × 1280   ·  9:16  (vertical)", 720,  1280),
        new("1080 × 1920   ·  9:16  (vertical)",1080, 1920),
    };
    static readonly int[] FpsOptions = { 15, 24, 30, 60 };

    readonly ObservableCollection<MediaItem> items = new();
    readonly StageEngine engine = new();
    readonly CameraHost camera = new();
    readonly AppSettings settings = new();
    readonly DispatcherTimer uiTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };

    SharedFrameWriter? writer;
    bool ready, suppressCombo, suppressSelection, seeking, dragging, cameraOn;
    Point lastPos;
    DateTime shownAt = DateTime.UtcNow;

    [DllImport("user32.dll")]
    static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint msg, uint action, IntPtr changeInfo);

    public MainWindow()
    {
        InitializeComponent();

        Library.ItemsSource = items;
        items.CollectionChanged += (_, _) => UpdateLibraryUi();
        ListOptions.DataContext = settings;
        settings.PropertyChanged += (_, _) => UpdateTransportUi();

        ResCombo.ItemsSource = Presets;
        ResCombo.DisplayMemberPath = "Label";
        ResCombo.SelectedIndex = 2;                                    // 1280x720
        FpsCombo.ItemsSource = FpsOptions.Select(f => f + " fps").ToArray();
        FpsCombo.SelectedIndex = 2;                                    // 30 fps
        QualityCombo.ItemsSource = new[] { "Alta calidad", "Equilibrada", "Rápida" };
        QualityCombo.SelectedIndex = 0;

        engine.PreviewChanged += () => PreviewImage.Source = engine.Preview;
        engine.VideoEnded += OnVideoEnded;
        engine.VideoOpened += OnVideoOpened;
        engine.MediaError += msg => SetStatus(msg, true);
        engine.StatsUpdated += fps => ResBadge.Text = $"{engine.OutW}×{engine.OutH} · {engine.Fps} fps  (real {fps:0})";
        camera.Exited += () => Dispatcher.BeginInvoke(new Action(OnCameraExited));

        ready = true;
        ApplyOutput(Presets[2].W, Presets[2].H);
        engine.Start();

        uiTimer.Tick += UiTimer_Tick;
        uiTimer.Start();

        DragOver += Window_DragOver;
        Drop += Window_Drop;
        StateChanged += Window_StateChanged;
        Closing += Window_Closing;

        UpdateLibraryUi();
        SetStatus("Listo. Añade fotos o vídeos y pulsa «Iniciar cámara virtual».");
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // La app se ejecuta como administrador: se permite recibir archivos arrastrados desde el Explorador normal.
        IntPtr h = new WindowInteropHelper(this).Handle;
        foreach (uint msg in new uint[] { 0x233 /*WM_DROPFILES*/, 0x4A /*WM_COPYDATA*/, 0x49 /*WM_COPYGLOBALDATA*/ })
            ChangeWindowMessageFilterEx(h, msg, 1 /*MSGFLT_ALLOW*/, IntPtr.Zero);
    }

    // ---------------------------------------------------------------- barra de título
    void Minimize_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize_Click(object s, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object s, RoutedEventArgs e) => Close();

    void Window_StateChanged(object? s, EventArgs e)
    {
        bool max = WindowState == WindowState.Maximized;
        RootGrid.Margin = max ? new Thickness(8) : new Thickness(0);
        MaxButton.Content = max ? "\uE923" : "\uE922";
    }

    void Window_Closing(object? s, System.ComponentModel.CancelEventArgs e)
    {
        uiTimer.Stop();
        StopCamera(null);
        engine.Dispose();
        camera.Dispose();
    }

    // ---------------------------------------------------------------- biblioteca
    void AddFiles_Click(object s, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Añadir fotos y vídeos",
            Multiselect = true,
            Filter = MediaKinds.DialogFilter
        };
        if (dlg.ShowDialog(this) == true) AddFiles(dlg.FileNames);
    }

    static IEnumerable<string> Expand(IEnumerable<string> paths)
    {
        foreach (string p in paths)
        {
            if (Directory.Exists(p))
                foreach (string f in Directory.EnumerateFiles(p).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    yield return f;
            else
                yield return p;
        }
    }

    void AddFiles(IEnumerable<string> paths)
    {
        var failed = new List<string>();
        int firstNew = items.Count, skipped = 0;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            foreach (string p in Expand(paths))
            {
                if (!MediaKinds.IsSupported(p)) { skipped++; continue; }
                try { items.Add(MediaItem.Create(p)); }
                catch (Exception ex)
                {
                    Log.Write("No se pudo añadir " + p + ": " + ex.Message);
                    failed.Add(Path.GetFileName(p) + " — " + ex.Message);
                }
            }
        }
        finally { Mouse.OverrideCursor = null; }

        if (items.Count > firstNew && Library.SelectedItem == null) Library.SelectedIndex = firstNew;
        int added = items.Count - firstNew;
        if (failed.Count > 0)
            MessageBox.Show(this, "Estos archivos no se pudieron abrir:\n\n" + string.Join("\n", failed) +
                            "\n\n(Los formatos HEIC/HEVC/AVIF pueden requerir las extensiones gratuitas de Microsoft Store.)",
                            "VCam Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
        else if (added == 0 && skipped > 0)
            SetStatus("Ningún archivo era una foto o un vídeo compatible.", true);
        else if (added > 0)
            SetStatus($"Se añadieron {added} elemento(s).");
    }

    void Window_DragOver(object s, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Window_Drop(object s, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) AddFiles(files);
        e.Handled = true;
    }

    void Library_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (suppressSelection) return;
        var item = Library.SelectedItem as MediaItem;
        if (ReferenceEquals(item, engine.Current)) return;
        engine.Load(item);
        EditPanel.DataContext = item;
        EditPanel.IsEnabled = item != null;
        LoopChip.DataContext = item;
        shownAt = DateTime.UtcNow;
        UpdateTransportUi();
        if (item != null) SetStatus("Mostrando: " + item.Name + (cameraOn ? "  (en directo)" : ""));
    }

    void MoveUp_Click(object s, RoutedEventArgs e) => MoveSelected(-1);
    void MoveDown_Click(object s, RoutedEventArgs e) => MoveSelected(+1);

    void MoveSelected(int delta)
    {
        int i = Library.SelectedIndex, j = i + delta;
        if (i < 0 || j < 0 || j >= items.Count) return;
        var it = items[i];
        suppressSelection = true;
        try { items.Move(i, j); Library.SelectedItem = it; }
        finally { suppressSelection = false; }
    }

    void Remove_Click(object s, RoutedEventArgs e)
    {
        if (Library.SelectedItem is not MediaItem it) return;
        int i = Library.SelectedIndex;
        items.Remove(it);
        if (items.Count > 0) Library.SelectedIndex = Math.Min(i, items.Count - 1);
    }

    void Clear_Click(object s, RoutedEventArgs e)
    {
        if (items.Count == 0) return;
        if (MessageBox.Show(this, "¿Vaciar toda la lista?", "VCam Studio", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            items.Clear();
    }

    void UpdateLibraryUi()
    {
        CountText.Text = items.Count == 1 ? "1 elemento" : items.Count + " elementos";
        EmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateTransportUi();
    }

    // ---------------------------------------------------------------- transporte
    void Play_Click(object s, RoutedEventArgs e)
    {
        if (engine.Current == null) return;
        if (engine.Current.IsVideo) engine.TogglePlay();
        else settings.AutoAdvance = !settings.AutoAdvance;
        shownAt = DateTime.UtcNow;
        UpdateTransportUi();
    }

    void Prev_Click(object s, RoutedEventArgs e) => Step(-1);
    void Next_Click(object s, RoutedEventArgs e) => Step(+1);

    void Step(int delta)
    {
        if (items.Count == 0) return;
        int i = Library.SelectedIndex;
        Library.SelectedIndex = i < 0 ? 0 : ((i + delta) % items.Count + items.Count) % items.Count;
    }

    void AdvanceAuto()
    {
        if (items.Count == 0) return;
        int i = Library.SelectedIndex, n = i + 1;
        if (n >= items.Count)
        {
            if (!settings.LoopPlaylist) { SetStatus("Fin de la lista."); settings.AutoAdvance = false; return; }
            n = 0;
        }
        if (n == i) { engine.Restart(); shownAt = DateTime.UtcNow; return; }
        Library.SelectedIndex = n;
    }

    void OnVideoEnded()
    {
        if (settings.AutoAdvance) AdvanceAuto();
        else { SetStatus("Fin del vídeo."); UpdateTransportUi(); }
    }

    void OnVideoOpened(MediaItem item, int w, int h, TimeSpan d)
    {
        item.Info = $"Vídeo · {w}×{h} · {Fmt(d)}";
    }

    void Seek_Down(object s, MouseButtonEventArgs e) => seeking = true;
    void Seek_Up(object s, MouseButtonEventArgs e)
    {
        if (!seeking) return;
        engine.SeekFraction(SeekSlider.Value / 1000.0);
        seeking = false;
    }
    void Seek_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (seeking) engine.SeekFraction(e.NewValue / 1000.0);
    }

    static string Fmt(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";

    void UiTimer_Tick(object? s, EventArgs e)
    {
        var cur = engine.Current;
        if (cur != null && cur.IsVideo)
        {
            var d = engine.Duration; var p = engine.Position;
            TimeLeft.Text = Fmt(p);
            TimeRight.Text = d > TimeSpan.Zero ? Fmt(d) : "--:--";
            if (!seeking && d > TimeSpan.Zero) SeekSlider.Value = Math.Clamp(p.TotalSeconds / d.TotalSeconds * 1000, 0, 1000);
            PlayGlyph.Text = engine.IsPlaying ? "\uE769" : "\uE768";
        }
        else if (cur != null && settings.AutoAdvance && items.Count > 1 &&
                 (DateTime.UtcNow - shownAt).TotalSeconds >= settings.PhotoSeconds)
        {
            shownAt = DateTime.UtcNow;
            AdvanceAuto();
        }
    }

    void UpdateTransportUi()
    {
        var cur = engine.Current;
        bool video = cur?.IsVideo == true;
        SeekSlider.IsEnabled = video;
        LoopChip.Visibility = video ? Visibility.Visible : Visibility.Collapsed;
        PrevButton.IsEnabled = NextButton.IsEnabled = items.Count > 1;
        PlayButton.IsEnabled = cur != null;
        PlayGlyph.Text = video ? (engine.IsPlaying ? "\uE769" : "\uE768") : (settings.AutoAdvance ? "\uE769" : "\uE768");
        if (!video)
        {
            TimeLeft.Text = TimeRight.Text = "--:--";
            if (!seeking) SeekSlider.Value = 0;
        }
        ModeHint.Text = cur == null ? "" : video ? "" : (settings.AutoAdvance ? "Pase de fotos activado" : "Foto fija");
    }

    // ---------------------------------------------------------------- ratón sobre la vista previa
    double DisplayedWidth()
    {
        double aw = StageHost.ActualWidth, ah = StageHost.ActualHeight;
        double aspect = (double)engine.OutW / engine.OutH;
        return Math.Min(aw, ah * aspect);
    }

    void Stage_MouseDown(object s, MouseButtonEventArgs e)
    {
        var it = engine.Current;
        if (it == null) return;
        if (e.ClickCount >= 2) { it.ResetFraming(); return; }
        dragging = true;
        lastPos = e.GetPosition(StageHost);
        StageHost.CaptureMouse();
    }

    void Stage_MouseMove(object s, MouseEventArgs e)
    {
        var it = engine.Current;
        if (!dragging || it == null) return;
        Point p = e.GetPosition(StageHost);
        double dw = DisplayedWidth();
        if (dw <= 1) return;
        double dh = dw * engine.OutH / engine.OutW;
        it.OffsetX += (p.X - lastPos.X) / dw * 100;
        it.OffsetY += (p.Y - lastPos.Y) / dh * 100;
        lastPos = p;
    }

    void Stage_MouseUp(object s, MouseButtonEventArgs e)
    {
        dragging = false;
        StageHost.ReleaseMouseCapture();
    }

    void Stage_MouseWheel(object s, MouseWheelEventArgs e)
    {
        var it = engine.Current;
        if (it == null) return;
        it.ZoomPercent *= Math.Pow(1.0015, e.Delta);
        e.Handled = true;
    }

    // ---------------------------------------------------------------- edición
    void Rotate_Click(object s, RoutedEventArgs e)
    {
        if (engine.Current is MediaItem it && s is Button b && int.TryParse(b.Tag as string, out int dir)) it.Rotate90(dir);
    }
    void ResetFraming_Click(object s, RoutedEventArgs e) => engine.Current?.ResetFraming();
    void ResetCrop_Click(object s, RoutedEventArgs e) => engine.Current?.ResetCrop();
    void ResetImage_Click(object s, RoutedEventArgs e) => engine.Current?.ResetImage();

    // ---------------------------------------------------------------- salida
    void Res_Changed(object s, SelectionChangedEventArgs e)
    {
        if (!ready || suppressCombo) return;
        if (ResCombo.SelectedItem is Preset p) ApplyOutput(p.W, p.H);
    }

    void Output_Changed(object s, SelectionChangedEventArgs e)
    {
        if (!ready || suppressCombo) return;
        ApplyOutput();
    }

    void Orientation_Click(object s, RoutedEventArgs e)
    {
        int w = engine.OutH, h = engine.OutW;
        ApplyOutput(w, h);
        suppressCombo = true;
        try { ResCombo.SelectedIndex = Array.FindIndex(Presets, p => p.W == engine.OutW && p.H == engine.OutH); }
        finally { suppressCombo = false; }
    }

    void ApplyOutput(int? w = null, int? h = null)
    {
        if (!ready) return;
        int fps = FpsOptions[Math.Clamp(FpsCombo.SelectedIndex, 0, FpsOptions.Length - 1)];
        engine.Quality = QualityCombo.SelectedIndex switch
        {
            1 => BitmapScalingMode.Linear,
            2 => BitmapScalingMode.NearestNeighbor,
            _ => BitmapScalingMode.HighQuality
        };
        engine.SetOutput(w ?? engine.OutW, h ?? engine.OutH, fps);

        static int Gcd(int a, int b) { while (b != 0) { (a, b) = (b, a % b); } return a; }
        int g = Gcd(engine.OutW, engine.OutH);
        ResBadge.Text = $"{engine.OutW}×{engine.OutH} · {engine.Fps} fps";
        OutInfoText.Text = $"Salida actual: {engine.OutW}×{engine.OutH} ({engine.OutW / g}:{engine.OutH / g}) a {engine.Fps} fps. " +
                           "Cada aplicación pide su propio tamaño (por ejemplo, Chrome suele pedir 1280×720) y VCam Studio adapta la imagen.";
    }

    // ---------------------------------------------------------------- cámara virtual
    async void CameraButton_Click(object s, RoutedEventArgs e)
    {
        if (cameraOn) { StopCamera("Cámara virtual detenida."); return; }

        CameraButton.IsEnabled = false;
        SetStatus("Iniciando la cámara virtual…");
        try
        {
            writer = SharedFrameWriter.Create();
            engine.Writer = writer;
            var (ok, msg) = await camera.StartAsync();
            if (!ok)
            {
                StopCamera(null);
                SetStatus(msg, true);
                MessageBox.Show(this, msg + "\n\nDetalles técnicos en " + Log.Dir, "No se pudo iniciar la cámara virtual",
                                MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            SetCameraUi(true);
            SetStatus("Cámara virtual activa. En Chrome, Zoom, Discord… elige la cámara «VCam Studio».");
        }
        catch (Exception ex)
        {
            Log.Write("Error iniciando cámara: " + ex);
            StopCamera(null);
            SetStatus(ex.Message, true);
            MessageBox.Show(this, ex.Message, "No se pudo iniciar la cámara virtual", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { CameraButton.IsEnabled = true; }
    }

    void StopCamera(string? status)
    {
        engine.Writer = null;
        writer?.Dispose();
        writer = null;
        camera.Stop();
        SetCameraUi(false);
        if (status != null) SetStatus(status);
    }

    void OnCameraExited()
    {
        if (!cameraOn) return;
        StopCamera(null);
        SetStatus("La cámara virtual se detuvo de forma inesperada. Pulsa de nuevo «Iniciar cámara virtual».", true);
    }

    void SetCameraUi(bool on)
    {
        cameraOn = on;
        CameraButton.Content = on ? "Detener cámara" : "Iniciar cámara virtual";
        CameraButton.Style = (Style)FindResource(on ? "DangerButton" : "AccentButton");
        LiveBadge.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- varios
    void SetStatus(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = (Brush)FindResource(error ? "DangerBrush" : "DimBrush");
    }

    void OpenLogs_Click(object s, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Log.Dir);
            Process.Start(new ProcessStartInfo("explorer.exe", Log.Dir) { UseShellExecute = true });
        }
        catch (Exception ex) { SetStatus(ex.Message, true); }
    }
}
