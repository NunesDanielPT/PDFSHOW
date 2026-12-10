using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PdfShow.Services;

namespace PdfShow.Views;

/// <summary>Fullscreen borderless output on the chosen screen. Shows the page, logo or black.</summary>
public partial class OutputWindow : Window
{
    private readonly PresentationController _ctl;
    private readonly Action<KeyEventArgs> _keyHandler;
    private ScreenInfo _screen;
    private int _renderGen;
    private ImageSource? _shown;
    public bool AllowClose { get; set; }

    public ScreenInfo Screen => _screen;

    public OutputWindow(PresentationController ctl, ScreenInfo screen, Action<KeyEventArgs> keyHandler)
    {
        InitializeComponent();
        _ctl = ctl;
        _screen = screen;
        _keyHandler = keyHandler;
        Left = screen.Left; Top = screen.Top; // rough position, fixed in SourceInitialized

        SourceInitialized += (_, _) => Place();
        Loaded += (_, _) =>
        {
            Dispatcher.InvokeAsync(Place, DispatcherPriority.Background); // re-place after WPF's own DPI handling
            Refresh();
            Identify();
        };
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(Place, DispatcherPriority.Background);
        SizeChanged += (_, _) => { UpdatePixelSize(); Refresh(); };
        PreviewKeyDown += (_, e) => _keyHandler(e);
        Closing += (_, e) => { if (!AllowClose) e.Cancel = true; };
        _ctl.OutputChanged += Refresh;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        Closed += (_, _) =>
        {
            _ctl.OutputChanged -= Refresh;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        };
    }

    public void MoveTo(ScreenInfo s)
    {
        _screen = s;
        Place();
        Identify();
    }

    private void Place()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) Screens.PlaceWindow(hwnd, _screen);
        UpdatePixelSize();
    }

    private void OnDisplaysChanged(object? s, EventArgs e)
    {
        // Projector re-plugged / resolution changed: find our screen again and re-fit
        Dispatcher.InvokeAsync(() =>
        {
            var again = Screens.All().FirstOrDefault(x => x.DeviceName == _screen.DeviceName);
            if (again != null) { _screen = again; Place(); Refresh(); }
        }, DispatcherPriority.Background);
    }

    private void UpdatePixelSize()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Round(ActualWidth * dpi.DpiScaleX), h = (int)Math.Round(ActualHeight * dpi.DpiScaleY);
        if (w > 100 && h > 100) _ctl.OutputPixels = (w, h);
    }

    public void Identify()
    {
        IdentText.Text = $"PDFSHOW OUTPUT · {_screen.Label}";
        Ident.Visibility = Visibility.Visible;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        t.Tick += (_, _) => { Ident.Visibility = Visibility.Collapsed; t.Stop(); };
        t.Start();
    }

    private async void Refresh()
    {
        int gen = ++_renderGen;
        try
        {
            int fade = Math.Clamp(_ctl.Settings.FadeMs, 0, 3000);
            Animate(BlackLayer, _ctl.Black ? 1 : 0, fade);
            ImgLogo.Source = _ctl.LogoImage;
            Animate(LogoLayer, _ctl.Logo ? 1 : 0, fade);

            var doc = _ctl.Doc;
            if (doc == null) { ShowImage(null, 0); return; }
            var (w, h) = _ctl.OutputPixels;
            int page = _ctl.PageIndex;
            var img = doc.TryGetCached(page, w, h) ?? await doc.RenderAsync(page, w, h);
            if (gen != _renderGen) return; // a newer slide was requested meanwhile
            if (img != null) ShowImage(img, fade);
        }
        catch (Exception ex) { Log.Error("Output refresh", ex); }
    }

    private void ShowImage(ImageSource? img, int fadeMs)
    {
        if (ReferenceEquals(img, _shown)) return;
        _shown = img;
        if (fadeMs <= 0 || img == null || ImgBack.Source == null)
        {
            ImgFront.BeginAnimation(OpacityProperty, null);
            ImgFront.Opacity = 0;
            ImgBack.Source = img;
            return;
        }
        // crossfade: new image fades in on top, then becomes the back image
        if (ImgFront.HasAnimatedProperties && ImgFront.Source != null) ImgBack.Source = ImgFront.Source; // fade interrupted
        ImgFront.BeginAnimation(OpacityProperty, null);
        ImgFront.Source = img;
        var a = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(fadeMs)) { FillBehavior = FillBehavior.Stop };
        a.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_shown, img)) return;
            ImgBack.Source = img;
            ImgFront.Opacity = 0;
        };
        ImgFront.Opacity = 1;
        ImgFront.BeginAnimation(OpacityProperty, a);
    }

    private static void Animate(UIElement el, double to, int ms)
    {
        if (Math.Abs(el.Opacity - to) < 0.001 && !el.HasAnimatedProperties) return;
        if (ms <= 0) { el.BeginAnimation(OpacityProperty, null); el.Opacity = to; return; }
        var from = el.Opacity;
        var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { FillBehavior = FillBehavior.Stop };
        a.Completed += (_, _) => el.Opacity = to;
        el.Opacity = to;
        el.BeginAnimation(OpacityProperty, a);
    }
}
