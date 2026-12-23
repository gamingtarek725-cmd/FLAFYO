using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig;
using Flafyo.Core;

namespace Flafyo.Desktop;

public partial class TranslationToolsWindow : Window
{
    private readonly TranslationResolver _resolver;
    private readonly IOcrEngine _ocr;
    private readonly IDisposable? _translatorLifetime;
    private CancellationTokenSource? _operation;
    private string? _imagePath;
    private string? _documentPath;
    private List<string> _translatedDocumentSegments = new();
    private bool _closing;

    public TranslationToolsWindow(TranslationResolver resolver, IOcrEngine ocr, IDisposable? translatorLifetime = null)
    {
        InitializeComponent();
        _resolver = resolver;
        _ocr = ocr;
        _translatorLifetime = translatorLifetime;
        Closed += (_, _) =>
        {
            _closing = true;
            _operation?.Cancel();
            if (_operation == null) ReleaseResources();
        };
    }

    private CancellationTokenSource? BeginOperation()
    {
        if (_operation != null) return null;
        _operation = new CancellationTokenSource();
        CancelButton.IsEnabled = true;
        return _operation;
    }

    private void TextDirection_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox box) return;
        foreach (var rune in box.Text.EnumerateRunes())
        {
            if (!System.Text.Rune.IsLetter(rune)) continue;
            int value = rune.Value;
            bool rtl = value is >= 0x0590 and <= 0x08FF
                or >= 0xFB1D and <= 0xFDFF
                or >= 0xFE70 and <= 0xFEFF;
            box.FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            return;
        }
    }

    private void EndOperation()
    {
        _operation?.Dispose();
        _operation = null;
        CancelButton.IsEnabled = false;
        if (_closing) ReleaseResources();
        else GlobalStatus.Text = "جاهز";
    }

    private void ReleaseResources()
    {
        (_ocr as IDisposable)?.Dispose();
        _translatorLifetime?.Dispose();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _operation?.Cancel();

    private async Task<string> TranslateAsync(string text, CancellationToken ct)
    {
        var normalized = TextNormalizer.Normalize(text);
        if (string.IsNullOrWhiteSpace(normalized)) return "";
        return (await _resolver.ResolveAsync(normalized, ct).ConfigureAwait(false)).Text;
    }

    private async Task<List<string>> TranslateSegmentsAsync(IReadOnlyList<string> segments, CancellationToken ct, Action<int, int>? progress = null)
    {
        var output = new List<string>(segments.Count);
        int done = 0;
        foreach (var segment in segments)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(segment)) { output.Add(""); done++; progress?.Invoke(done, segments.Count); continue; }
            var pieces = TextSegments.SplitLongText(segment).ToArray();
            var translatedPieces = new List<string>(pieces.Length);
            foreach (var piece in pieces)
                translatedPieces.Add(await TranslateAsync(piece, ct).ConfigureAwait(false));
            output.Add(string.Join(" ", translatedPieces.Where(x => !string.IsNullOrWhiteSpace(x))));
            done++;
            progress?.Invoke(done, segments.Count);
        }
        return output;
    }

    private async void TranslateText_Click(object sender, RoutedEventArgs e)
    {
        string source = TextInputBox.Text.Trim();
        if (source.Length == 0) { TextStatus.Text = "اكتب النص أولًا."; return; }
        var cts = BeginOperation();
        if (cts == null) return;
        try
        {
            TextStatus.Text = "جاري الترجمة…";
            var paragraphs = source.Replace("\r\n", "\n").Split("\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var translated = await TranslateSegmentsAsync(paragraphs, cts.Token);
            TextOutputBox.Text = string.Join(Environment.NewLine, translated);
            TextStatus.Text = "اكتملت الترجمة.";
        }
        catch (OperationCanceledException) { TextStatus.Text = "تم إلغاء الترجمة."; }
        catch (Exception ex) { TextStatus.Text = "فشلت الترجمة: " + ex.Message; }
        finally { EndOperation(); }
    }

    private void ClearText_Click(object sender, RoutedEventArgs e)
    {
        TextInputBox.Clear(); TextOutputBox.Clear(); TextStatus.Text = "";
    }

    private void SaveText_Click(object sender, RoutedEventArgs e) => SaveText(TextOutputBox.Text, "FLAFYO-translation.txt");

    private void ChooseImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "صور|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|كل الملفات|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        _imagePath = dialog.FileName;
        ImagePathText.Text = Path.GetFileName(_imagePath);
        try
        {
            var preview = new BitmapImage();
            preview.BeginInit(); preview.CacheOption = BitmapCacheOption.OnLoad; preview.UriSource = new Uri(_imagePath); preview.EndInit(); preview.Freeze();
            ImagePreview.Source = preview;
            ImageSourceBox.Clear(); ImageOutputBox.Clear();
        }
        catch (Exception ex) { ImagePathText.Text = "تعذر فتح الصورة: " + ex.Message; }
    }

    private static Flafyo.Core.Frame LoadGrayFrame(string path)
    {
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource source = decoder.Frames[0];
        int maxDimension = 3200;
        double scale = Math.Min(1.0, (double)maxDimension / Math.Max(source.PixelWidth, source.PixelHeight));
        if (scale < 1.0)
            source = new TransformedBitmap(source, new System.Windows.Media.ScaleTransform(scale, scale));
        if ((long)source.PixelWidth * source.PixelHeight > 20_000_000)
            throw new InvalidDataException("الصورة أكبر من الحد المسموح به للمعالجة (20 ميجابكسل).");
        var gray = new FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Gray8, null, 0);
        int width = gray.PixelWidth, height = gray.PixelHeight;
        var pixels = new byte[checked(width * height)];
        gray.CopyPixels(pixels, width, 0);
        return new Flafyo.Core.Frame(1, 1, width, height, pixels, Stopwatch.GetTimestamp());
    }

    private async void TranslateImage_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_imagePath) || !File.Exists(_imagePath)) { ImagePathText.Text = "اختار صورة أولًا."; return; }
        var cts = BeginOperation();
        if (cts == null) return;
        try
        {
            ImagePathText.Text = "جاري قراءة الصورة…";
            var frame = LoadGrayFrame(_imagePath);
            string source = await _ocr.RecognizeAsync(frame, cts.Token);
            ImageSourceBox.Text = source;
            if (string.IsNullOrWhiteSpace(source)) { ImagePathText.Text = "لم يتم العثور على نص واضح."; return; }
            ImagePathText.Text = "جاري ترجمة النص المستخرج…";
            ImageOutputBox.Text = await TranslateAsync(source, cts.Token);
            ImagePathText.Text = "اكتملت ترجمة الصورة.";
        }
        catch (OperationCanceledException) { ImagePathText.Text = "تم إلغاء العملية."; }
        catch (Exception ex) { ImagePathText.Text = "فشلت قراءة الصورة أو ترجمتها: " + ex.Message; }
        finally { EndOperation(); }
    }

    private void SaveImage_Click(object sender, RoutedEventArgs e) => SaveText(ImageOutputBox.Text, "FLAFYO-image-translation.txt");

    private void ChooseDocument_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "المستندات|*.pdf;*.docx;*.rtf;*.txt|PDF|*.pdf|Word DOCX|*.docx|Rich Text RTF|*.rtf|Text|*.txt|كل الملفات|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        _documentPath = dialog.FileName;
        DocumentPathText.Text = Path.GetFileName(_documentPath);
        DocumentOutputBox.Clear();
        _translatedDocumentSegments.Clear();
        try
        {
            var segments = ExtractDocumentSegments(_documentPath);
            DocumentSourceBox.Text = string.Join(Environment.NewLine + Environment.NewLine, segments);
            DocumentStatus.Text = $"تم استخراج {segments.Count} فقرة.";
        }
        catch (Exception ex) { DocumentStatus.Text = "تعذر قراءة المستند: " + ex.Message; }
    }

    private static List<string> ExtractDocumentSegments(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".txt")
            return File.ReadAllText(path).Replace("\r\n", "\n").Split("\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (ext == ".rtf")
        {
            var flow = new System.Windows.Documents.FlowDocument();
            var range = new System.Windows.Documents.TextRange(flow.ContentStart, flow.ContentEnd);
            using var rtf = File.OpenRead(path);
            range.Load(rtf, System.Windows.DataFormats.Rtf);
            return TextSegments.SplitLines(range.Text);
        }
        if (ext == ".pdf")
        {
            using var pdf = PdfDocument.Open(path);
            return pdf.GetPages().Select(page => page.Text.Trim())
                .Where(text => !string.IsNullOrWhiteSpace(text)).ToList();
        }
        if (ext == ".docx")
        {
            using var word = WordprocessingDocument.Open(path, false);
            var body = word.MainDocumentPart?.Document?.Body
                ?? throw new InvalidDataException("ملف Word لا يحتوي على نص قابل للقراءة.");
            return body.Descendants<Paragraph>().Select(paragraph => paragraph.InnerText.Trim())
                .Where(text => !string.IsNullOrWhiteSpace(text)).ToList();
        }
        throw new NotSupportedException("الصيغ المدعومة حاليًا: PDF النصي وWord DOCX وRTF وTXT.");
    }

    private async void TranslateDocument_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_documentPath) || !File.Exists(_documentPath)) { DocumentStatus.Text = "افتح مستندًا أولًا."; return; }
        var cts = BeginOperation();
        if (cts == null) return;
        try
        {
            var segments = ExtractDocumentSegments(_documentPath);
            if (segments.Count == 0) { DocumentStatus.Text = "المستند لا يحتوي على نص قابل للاستخراج."; return; }
            DocumentProgress.Value = 0;
            DocumentStatus.Text = "جاري ترجمة المستند…";
            _translatedDocumentSegments = await TranslateSegmentsAsync(segments, cts.Token, (done, total) =>
                Dispatcher.Invoke(() => DocumentProgress.Value = total == 0 ? 0 : done * 100d / total));
            DocumentOutputBox.Text = string.Join(Environment.NewLine + Environment.NewLine, _translatedDocumentSegments);
            DocumentStatus.Text = $"اكتملت ترجمة {segments.Count} فقرة.";
        }
        catch (OperationCanceledException) { DocumentStatus.Text = "تم إلغاء الترجمة."; }
        catch (Exception ex) { DocumentStatus.Text = "فشلت ترجمة المستند: " + ex.Message; }
        finally { EndOperation(); }
    }

    private void SaveDocumentText_Click(object sender, RoutedEventArgs e) => SaveText(DocumentOutputBox.Text, "FLAFYO-document-translation.txt");

    private void SaveDocumentWord_Click(object sender, RoutedEventArgs e)
    {
        if (_translatedDocumentSegments.Count == 0) { DocumentStatus.Text = "ترجم المستند أولًا."; return; }
        var dialog = new SaveFileDialog { Filter = "Word DOCX|*.docx", FileName = "FLAFYO-translated.docx" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            using var word = WordprocessingDocument.Create(dialog.FileName, WordprocessingDocumentType.Document);
            var main = word.AddMainDocumentPart();
            var body = new Body();
            foreach (string paragraph in _translatedDocumentSegments)
                body.Append(new Paragraph(new Run(new DocumentFormat.OpenXml.Wordprocessing.Text(paragraph)
                { Space = SpaceProcessingModeValues.Preserve })));
            main.Document = new Document(body);
            main.Document.Save();
            DocumentStatus.Text = "تم حفظ نسخة Word المترجمة.";
        }
        catch (Exception ex) { DocumentStatus.Text = "تعذر حفظ Word: " + ex.Message; }
    }

    private static void SaveText(string text, string defaultName)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var dialog = new SaveFileDialog { Filter = "ملف نصي|*.txt", FileName = defaultName };
        if (dialog.ShowDialog() != true) return;
        try { File.WriteAllText(dialog.FileName, text); }
        catch (Exception ex) { MessageBox.Show("تعذر حفظ الملف: " + ex.Message, "FLAFYO", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
}
