using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Flafyo.Desktop;

// The desktop has no verified commerce provider configured yet.
public sealed class PlansWindow : Window
{
    public PlansWindow(bool english)
    {
        string T(string ar, string en) => english ? en : ar;
        Title = T("الخطط والاشتراك", "Plans and subscription");
        Width = 520;
        Height = 490;
        MinWidth = 380;
        MinHeight = 360;
        FlowDirection = english ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(25, 27, 35));
        Foreground = Brushes.White;
        var content = new StackPanel { Margin = new Thickness(24) };
        void Add(string text, double size, bool bold = false)
        {
            content.Children.Add(new TextBlock
            {
                Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                Margin = new Thickness(0, 0, 0, 14)
            });
        }
        Add(Title, 24, true);
        Add(T("الحالة الحالية: مجاني", "Current status: Free"), 17, true);
        Add(T("الترجمة الأساسية وترجمة الشاشة متاحتان مجانًا.", "Basic translation and screen translation remain free."), 14);
        Add(T("Premium", "Premium"), 17, true);
        Add(T("الخطة المقترحة تشمل اشتراكًا شهريًا أو سنويًا دون إعلانات. الأسعار والدفع غير متاحين حتى اعتماد مزود الدفع.", "The planned monthly or annual subscription includes ad-free access. Pricing and checkout await a verified payment provider."), 14);
        Add(T("المكافآت الاختيارية", "Optional rewards"), 17, true);
        Add(T("بعد ربط مزود معتمد، يمنح الإعلان المكتمل الأول 60 دقيقة، وكل إعلان لاحق 30 دقيقة، بحد أقصى 180 دقيقة متبقية. لن تظهر إعلانات أثناء اللعب أو الترجمة.", "Once a verified provider is connected, the first completed ad grants 60 minutes and later ads grant 30 minutes, up to 180 minutes remaining. Ads will not interrupt gameplay or translation."), 14);
        var close = new Button { Content = T("إغلاق", "Close"), Padding = new Thickness(18, 8, 18, 8), HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        content.Children.Add(close);
        Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
