using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Flafyo.Desktop;

/// <summary>Full-screen drag selector (all screens). Returns the region in physical screen pixels.</summary>
public partial class RegionSelectorWindow : Window
{
    private System.Windows.Point _start;
    private bool _dragging;

    public System.Drawing.Rectangle SelectedRegion { get; private set; }

    public RegionSelectorWindow(string? hint = null, bool english = false)
    {
        InitializeComponent();
        if (!string.IsNullOrEmpty(hint)) Hint.Text = hint;
        if (english)
        {
            FlowDirection = FlowDirection.LeftToRight;
            Hint.FlowDirection = PreviewCaption.FlowDirection = FlowDirection.LeftToRight;
            ConfirmationBar.FlowDirection = FlowDirection.LeftToRight;
            Hint.Text = hint ?? "Drag to select an area, then confirm. Esc to cancel.";
            PreviewCaption.Text = "Translation preview";
            ConfirmButton.Content = "Confirm area";
            RedrawButton.Content = "Redraw";
            CancelButton.Content = "Cancel";
        }
        // cover every connected screen
        Left = SystemParameters.VirtualScreenLeft; Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth; Height = SystemParameters.VirtualScreenHeight;
        Loaded += (_, _) => Activate();
        InputSurface.MouseLeftButtonDown += OnDown;
        InputSurface.MouseMove += OnMove;
        InputSurface.MouseLeftButtonUp += OnUp;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
            else if (e.Key == Key.Enter && ConfirmationBar.Visibility == Visibility.Visible)
            { DialogResult = true; e.Handled = true; }
        };
    }

    private void OnDown(object s, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(Root); _dragging = true;
        SelectedRegion = System.Drawing.Rectangle.Empty;
        ConfirmationBar.Visibility = PreviewLabel.Visibility = Visibility.Collapsed;
        Hint.Visibility = Visibility.Visible;
        Box.Visibility = Visibility.Visible;
        InputSurface.CaptureMouse();
    }

    private void OnMove(object s, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragging) return;
        var p = e.GetPosition(Root);
        Canvas.SetLeft(Box, Math.Min(_start.X, p.X)); Canvas.SetTop(Box, Math.Min(_start.Y, p.Y));
        Box.Width = Math.Abs(p.X - _start.X); Box.Height = Math.Abs(p.Y - _start.Y);
    }

    private void OnUp(object s, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false; InputSurface.ReleaseMouseCapture();
        var end = e.GetPosition(Root);
        double left = Math.Min(_start.X, end.X), top = Math.Min(_start.Y, end.Y);
        double width = Math.Abs(end.X - _start.X), height = Math.Abs(end.Y - _start.Y);
        Canvas.SetLeft(Box, left); Canvas.SetTop(Box, top);
        Box.Width = width; Box.Height = height;
        var tl = Root.PointToScreen(new System.Windows.Point(Math.Min(_start.X, end.X), Math.Min(_start.Y, end.Y)));
        var br = Root.PointToScreen(new System.Windows.Point(Math.Max(_start.X, end.X), Math.Max(_start.Y, end.Y)));
        SelectedRegion = new System.Drawing.Rectangle((int)tl.X, (int)tl.Y, (int)(br.X - tl.X), (int)(br.Y - tl.Y));
        if (SelectedRegion.Width < 20 || SelectedRegion.Height < 10)
        {
            SelectedRegion = System.Drawing.Rectangle.Empty;
            Box.Visibility = Visibility.Collapsed;
            return;
        }
        Hint.Visibility = Visibility.Collapsed;
        SelectionSize.Text = $"{SelectedRegion.Width} × {SelectedRegion.Height} px";
        ConfirmationBar.Visibility = Visibility.Visible;
        ConfirmationBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetTop(ConfirmationBar, top < ConfirmationBar.DesiredSize.Height + 48
            ? Math.Max(0, Root.ActualHeight - ConfirmationBar.DesiredSize.Height - 24) : 24);
        PreviewLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (width >= PreviewLabel.DesiredSize.Width && height >= PreviewLabel.DesiredSize.Height)
        {
            Canvas.SetLeft(PreviewLabel, left); Canvas.SetTop(PreviewLabel, top);
            PreviewLabel.Visibility = Visibility.Visible;
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (!SelectedRegion.IsEmpty) DialogResult = true;
    }

    private void Redraw_Click(object sender, RoutedEventArgs e)
    {
        SelectedRegion = System.Drawing.Rectangle.Empty;
        Box.Visibility = PreviewLabel.Visibility = ConfirmationBar.Visibility = Visibility.Collapsed;
        Hint.Visibility = Visibility.Visible;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
