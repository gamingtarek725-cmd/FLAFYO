using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Flafyo.Desktop;

/// <summary>Controls for the look and place of the translation strip. Every change is applied and previewed immediately.</summary>
public partial class AppearanceWindow : Window
{
    private static readonly (string Name, string Hex)[] TextColors =
    {
        ("أبيض", "#FFFFFF"), ("أصفر", "#FFE14D"), ("ذهبي", "#FFC857"), ("برتقالي", "#FF9F43"), ("أحمر فاتح", "#FF6B6B"),
        ("وردي", "#FF8AD8"), ("سماوي", "#4DE1FF"), ("أزرق فاتح", "#7AB8FF"), ("أخضر", "#5CFF9D"), ("ليموني", "#C6FF4D"),
        ("رمادي فاتح", "#D0D4E0"), ("أسود", "#000000"), ("أخضر الشعار", "#00D9A5"),
    };

    private static readonly (string Name, string Hex)[] BackColors =
    {
        ("أسود", "#000000"), ("كحلي غامق", "#101018"), ("رمادي غامق", "#2B2D36"), ("أزرق غامق", "#0B1F3A"),
        ("أحمر غامق", "#3A0B0B"), ("أخضر غامق", "#0B3A1E"), ("بنفسجي غامق", "#25103A"), ("أبيض", "#FFFFFF"),
    };

    private readonly OverlayStyle _s;
    private readonly Func<System.Drawing.Rectangle?> _pickArea;
    private readonly Action _changed, _preview, _previewScreen;
    private bool _loading = true;

    public AppearanceWindow(OverlayStyle style, Func<System.Drawing.Rectangle?> pickArea, Action changed, Action preview, Action previewScreen)
    {
        InitializeComponent();
        _s = style; _pickArea = pickArea; _changed = changed; _preview = preview; _previewScreen = previewScreen;
        FillFonts();
        FillColors(TextColorBox, TextColors);
        FillColors(BackColorBox, BackColors);
        FillColors(BorderColorBox, TextColors);
        FillColors(HeadingColorBox, TextColors);
        FillColors(SpeakerColorBox, TextColors);
        LoadFromStyle();
        _loading = false;
        UpdateLivePreview();
        Loaded += (_, _) => { UpdateLivePreview(); _preview(); };
    }

    private static SolidColorBrush Brush(string hex)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); } catch { return Brushes.White; }
    }

    private static System.Windows.Controls.ComboBoxItem ColorItem(string name, string hex) => new()
    {
        Tag = hex,
        Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new Border { Width = 18, Height = 18, Background = Brush(hex), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) },
                new TextBlock { Text = name, Margin = new Thickness(8, 0, 0, 0) },
            }
        }
    };

    private static void FillColors(System.Windows.Controls.ComboBox box, (string Name, string Hex)[] colors)
    {
        foreach (var (n, h) in colors) box.Items.Add(ColorItem(n, h));
    }

    private static void SelectColor(System.Windows.Controls.ComboBox box, string hex)
    {
        foreach (System.Windows.Controls.ComboBoxItem it in box.Items)
            if (string.Equals(it.Tag as string, hex, StringComparison.OrdinalIgnoreCase)) { box.SelectedItem = it; return; }
        var custom = ColorItem(hex, hex);
        box.Items.Add(custom); box.SelectedItem = custom;
    }

    private static string ColorOf(System.Windows.Controls.ComboBox box, string fallback) => (box.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Tag as string ?? fallback;

    private void FillFonts()
    {
        var installed = new HashSet<string>(Fonts.SystemFontFamilies.Select(f => f.Source), StringComparer.OrdinalIgnoreCase);        var curated = new[] { "Segoe UI", "Tahoma", "Arial", "Traditional Arabic", "Simplified Arabic", "Sakkal Majalla",
                              "Arabic Typesetting", "Times New Roman", "Verdana", "Calibri", "Cambria", "Courier New", "Trebuchet MS" };
        foreach (var f in curated) if (installed.Contains(f)) FontBox.Items.Add(f);
        foreach (var f in installed.OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase))
            if (!FontBox.Items.Contains(f)) FontBox.Items.Add(f);
    }

    private void LoadFromStyle()
    {
        if (!FontBox.Items.Contains(_s.FontFamily)) FontBox.Items.Insert(0, _s.FontFamily);
        FontBox.SelectedItem = _s.FontFamily;
        SizeSlider.Value = _s.FontSize;
        BoldCheck.IsChecked = _s.Bold;
        ShadowCheck.IsChecked = _s.Shadow;
        AlignBox.SelectedIndex = Math.Clamp(_s.Align, 0, 2);
        SelectColor(TextColorBox, _s.TextColor);
        SelectColor(BackColorBox, _s.BackColor);
        SelectColor(BorderColorBox, _s.BorderColor);
        OpacitySlider.Value = _s.BackOpacity;
        BorderCheck.IsChecked = _s.Border;
        ModeBox.SelectedIndex = Math.Clamp(_s.OverlayMode, 0, 2);
        WidthSlider.Value = _s.AutoWidthPx;
        HideSlider.Value = _s.AutoHideSeconds;
        OriginalCheck.IsChecked = _s.ShowOriginal;
        SelectColor(HeadingColorBox, _s.HeadingTextColor);
        SelectColor(SpeakerColorBox, _s.SpeakerTextColor);
        HeadingScaleSlider.Value = _s.HeadingScalePercent;
        HeadingBoldCheck.IsChecked = _s.HeadingBold;
        AutoFitCheck.IsChecked = _s.AutoFit;
        UpdateLabels();
    }

    private void ReadToStyle()
    {
        _s.FontFamily = FontBox.SelectedItem as string ?? _s.FontFamily;
        _s.FontSize = SizeSlider.Value;
        _s.Bold = BoldCheck.IsChecked == true;
        _s.Shadow = ShadowCheck.IsChecked == true;
        _s.Align = Math.Max(0, AlignBox.SelectedIndex);
        _s.TextColor = ColorOf(TextColorBox, _s.TextColor);
        _s.BackColor = ColorOf(BackColorBox, _s.BackColor);
        _s.BorderColor = ColorOf(BorderColorBox, _s.BorderColor);
        _s.BackOpacity = (int)OpacitySlider.Value;
        _s.Border = BorderCheck.IsChecked == true;
        _s.OverlayMode = Math.Max(0, ModeBox.SelectedIndex);
        _s.AutoWidthPx = (int)WidthSlider.Value;
        _s.AutoHideSeconds = (int)HideSlider.Value;
        _s.ShowOriginal = OriginalCheck.IsChecked == true;
        _s.HeadingTextColor = ColorOf(HeadingColorBox, _s.HeadingTextColor);
        _s.SpeakerTextColor = ColorOf(SpeakerColorBox, _s.SpeakerTextColor);
        _s.HeadingScalePercent = (int)HeadingScaleSlider.Value;
        _s.HeadingBold = HeadingBoldCheck.IsChecked == true;
        _s.AutoFit = AutoFitCheck.IsChecked == true;
    }

    private void UpdateLabels()
    {
        SizeLabel.Text = $"{SizeSlider.Value:0}";
        OpacityLabel.Text = $"{OpacitySlider.Value:0}%";
        WidthLabel.Text = WidthSlider.Value < 1 ? "نفس عرض منطقة النص" : $"{WidthSlider.Value:0} بكسل";
        HeadingScaleLabel.Text = $"{HeadingScaleSlider.Value:0}%";
        HideLabel.Text = HideSlider.Value < 1 ? "لا تختفي" : $"{HideSlider.Value:0} ثانية";
        AreaText.Text = _s.AreaW >= 100 ? $"المكان المحدد: {_s.AreaW}×{_s.AreaH} بكسل" : "لم يتم تحديد مكان بعد";
        AreaButton.IsEnabled = true;
    }

    private static SolidColorBrush PreviewBrush(string hex, int opacity = 100)
    {
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            color.A = (byte)(255 * Math.Clamp(opacity, 0, 100) / 100);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
        catch { return Brushes.White; }
    }

    private void UpdateLivePreview()    {
        try
        {
            FontFamily family;
            try { family = new FontFamily(_s.FontFamily); }
            catch { family = new FontFamily("Segoe UI"); }

            PreviewCard.Background = PreviewBrush(_s.BackColor, _s.BackOpacity);
            PreviewCard.BorderBrush = PreviewBrush(_s.BorderColor);
            PreviewCard.BorderThickness = _s.Border ? new Thickness(1) : new Thickness(0);

            PreviewText.Inlines.Clear();
            PreviewText.FontFamily = family;
            // With AutoFit enabled, the real overlay derives size from the source line height.
            PreviewText.FontSize = _s.AutoFit ? 24 : Math.Clamp(_s.FontSize, 10, 64);
            PreviewText.FontWeight = _s.Bold ? FontWeights.Bold : FontWeights.Normal;
            PreviewText.TextAlignment = _s.Align switch
            {
                1 => TextAlignment.Center,
                2 => TextAlignment.Right,
                _ => TextAlignment.Left
            };
            PreviewText.Effect = _s.Shadow
                ? new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black, BlurRadius = 4, ShadowDepth = 1.2, Opacity = 0.9
                }
                : null;
            PreviewText.Inlines.Add(new System.Windows.Documents.Run("Tommy: ")
            {
                Foreground = PreviewBrush(_s.SpeakerTextColor),
                FontWeight = FontWeights.Bold
            });
            PreviewText.Inlines.Add(new System.Windows.Documents.Run("لازم نتحرك دلوقتي قبل ما الطريق يتقفل.")
            {
                Foreground = PreviewBrush(_s.TextColor)
            });

            PreviewOriginal.FontFamily = family;
            PreviewOriginal.FontSize = Math.Clamp(_s.FontSize * 0.55, 9, 16);
            PreviewOriginal.Foreground = PreviewBrush(_s.TextColor, 72);
            PreviewOriginal.Visibility = _s.ShowOriginal ? Visibility.Visible : Visibility.Collapsed;
            PreviewOriginal.TextAlignment = TextAlignment.Left;
        }
        catch { /* A failed preview must never block applying the selected style. */ }
    }

    private void Apply()
    {
        if (_loading) return;
        ReadToStyle();
        UpdateLabels();
        UpdateLivePreview();
        _changed();
    }

    private void OnSelect(object sender, SelectionChangedEventArgs e) => Apply();
    private void OnToggle(object sender, RoutedEventArgs e) => Apply();
    private void OnSlide(object sender, RoutedPropertyChangedEventArgs<double> e) => Apply();

    private void Area_Click(object sender, RoutedEventArgs e)
    {
        var r = _pickArea();
        if (r is not { } rect || rect.Width < 100) return;
        _s.AreaX = rect.X; _s.AreaY = rect.Y; _s.AreaW = rect.Width; _s.AreaH = rect.Height;
        _loading = true; ModeBox.SelectedIndex = 2; _loading = false;
        Apply();
    }

    private void Preview_Click(object sender, RoutedEventArgs e) { UpdateLivePreview(); _preview(); }
    private void PreviewScreen_Click(object sender, RoutedEventArgs e) { UpdateLivePreview(); _previewScreen(); }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _loading = true;
        _s.CopyFrom(new OverlayStyle());
        LoadFromStyle();
        _loading = false;
        UpdateLivePreview();
        _changed();    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}