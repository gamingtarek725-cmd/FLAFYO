using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Flafyo.Core;
using Flafyo.Windows;

namespace Flafyo.Desktop;

public partial class MainWindow : Window
{
    private void Plans_Click(object sender, RoutedEventArgs e) =>
        new PlansWindow(_settings.UiLanguage == "en") { Owner = this }.ShowDialog();

    private const int HotkeyToggle = 0xF1A, HotkeyScan = 0xF1B, HotkeyCards = 0xF1C, HotkeySpeak = 0xF1D, WmHotkey = 0x0312;
    private const uint ModAlt = 0x1, ModControl = 0x2, ModNoRepeat = 0x4000, VkT = 0x54, VkS = 0x53, VkH = 0x48, VkR = 0x52;

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool ClientToScreen(IntPtr hwnd, ref System.Drawing.Point point);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);

    private object _regionBox = System.Drawing.Rectangle.Empty;   // boxed so reads/writes are atomic across threads
    private volatile int _intervalMs = 200;
    private volatile bool _masculine = true;
    private volatile string _lastArabic = "";
    private IReadOnlyDictionary<string, string> _masculineMap = new Dictionary<string, string>();
    private readonly AppSettings _settings = AppSettings.Load();
    private bool _ready;
    private OverlayWindow? _overlay;
    private ScreenOverlayWindow? _screenWindow;
    private TranslationPipeline? _pipeline;
    private ScreenPipeline? _screen;
    private GameAudioTranslator? _audio;
    private bool _startingTranslation;
    private RegionCaptureWorker? _capture;
    private readonly List<RegionCaptureWorker> _additionalCaptures = new();
    private IScreenGrabber? _grabber;
    private ITranslator? _translator;
    private IDisposable? _ocrDisposable;
    private ArabicSpeaker? _speaker;
    private List<MonitorInfo> _monitors = new();
    private List<GameProfile> _profiles = new();
    private List<string> _runningExes = new();
    private GameProfile? _activeProfile;
    private GameTranslationMemory? _gameMemory;
    private readonly HashSet<string> _loggedBlocks = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _watcher = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private readonly DispatcherTimer _remotePlayWatcher = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private string _lastRemotePlayState = "";
    private bool _downloading;
    private CancellationTokenSource? _audioDownloadCts;
    private IntPtr _hwnd;
    private Forms.NotifyIcon? _trayIcon;
    private System.Drawing.Icon? _trayIconImage;
    private bool _regionSelectionOpen;
    private SessionPerformance _performance = new();

    private void InitializeTrayIcon()
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/flafyo.ico"));
            if (resource != null)
            {
                using (resource.Stream)
                    _trayIconImage = new System.Drawing.Icon(resource.Stream);
            }
        }
        catch (Exception ex) { AppLog.Write("Tray icon resource could not be loaded: " + ex.Message); }

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _trayIconImage ?? System.Drawing.SystemIcons.Application,
            Text = "FLAFYO Game Translator",
            Visible = false
        };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("فتح FLAFYO", null, (_, _) => Dispatcher.BeginInvoke(new Action(RestoreFromTray)));
        menu.Items.Add("تحديد منطقة الترجمة فقط", null, (_, _) => SelectRegionFromTray());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("خروج", null, (_, _) => Dispatcher.BeginInvoke(new Action(Close)));
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                SelectRegionFromTray();
        };
    }

    private void RestoreFromTray()
    {
        if (_windowClosed) return;
        ShowInTaskbar = true;
        if (!IsVisible) Show();
        WindowState = WindowState.Normal;
        Activate();
        if (_trayIcon != null) _trayIcon.Visible = false;
    }

    private void SelectRegionFromTray()
    {
        if (_regionSelectionOpen || _windowClosed) return;
        _regionSelectionOpen = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                var selector = new RegionSelectorWindow(english: _settings.UiLanguage == "en");
                if (selector.ShowDialog() == true)
                {
                    SaveSelectedRegion(selector.SelectedRegion);
                    _trayIcon?.ShowBalloonTip(2500, "FLAFYO",
                        "تم حفظ المنطقة. لبدء الترجمة اضغط Ctrl + Alt + T.",
                        Forms.ToolTipIcon.Info);
                }
            }
            catch (Exception ex) { AppLog.Write(ex); }
            finally { _regionSelectionOpen = false; }
        }));
    }

    private void SaveSelectedRegion(System.Drawing.Rectangle region)
    {
        if (region.Width < 20 || region.Height < 10) return;
        Volatile.Write(ref _regionBox, (object)region);
        RegionText.Text = $"المنطقة: {region.Width}×{region.Height}";
        _settings.X = region.X; _settings.Y = region.Y;
        _settings.Width = region.Width; _settings.Height = region.Height;
        if (_settings.CaptureRegions.Count == 0) _settings.CaptureRegions.Add(CaptureRegionSettings.From(region));
        else _settings.CaptureRegions[0] = CaptureRegionSettings.From(region);
        _settings.Save();
    }

    private void AddCaptureRegion_Click(object sender, RoutedEventArgs e)
    {
        if (_settings.CaptureRegions.Count >= 8) { StatusText.Text = "الحد الأقصى 8 مناطق التقاط."; return; }
        var selector = new RegionSelectorWindow(english: _settings.UiLanguage == "en");
        if (selector.ShowDialog() != true) return;
        var region = selector.SelectedRegion;
        if (region.Width < 20 || region.Height < 10 || _settings.CaptureRegions.Any(item => item.ToRectangle() == region)) return;
        _settings.CaptureRegions.Add(CaptureRegionSettings.From(region));
        _settings.Save();
        RegionText.Text = $"مناطق الالتقاط: {_settings.CaptureRegions.Count} — آخر منطقة {region.Width}×{region.Height}";
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState != WindowState.Minimized || _allowClose || _windowClosed) return;

        // Minimize to the notification area instead of leaving FLAFYO on the taskbar.
        ShowInTaskbar = false;
        if (_trayIcon != null) _trayIcon.Visible = true;
        Hide();
        WindowState = WindowState.Normal;
    }


    private bool _changingUiLanguage;

    // Central fallback catalog for the existing XAML labels while the full resource-dictionary migration is pending.
    private static readonly IReadOnlyDictionary<string, string> ArabicUiText = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["★   الخطط والاشتراك"] = "★   Plans and subscription",
        ["نسخ تقرير الأداء"] = "Copy performance report",
        ["مساحة العمل"] = "WORKSPACE", ["⌂   الرئيسية"] = "⌂   Home",
        ["◉   الترجمة الفورية"] = "◉   Live translation", ["文   ترجمة الصور والنصوص والمستندات"] = "文   Text, image & document tools",
        ["▤   تعريب ملفات الألعاب — قريبًا"] = "▤   Game file localization — coming soon",
        ["▦   مكتبة التعريبات"] = "▦   Localization library", ["▧   مكتبة المودات"] = "▧   Mod library",
        ["文   حزم اللغات"] = "文   Language packs", ["⌘   ملفات تعريف الألعاب"] = "⌘   Game profiles",
        ["الأدوات"] = "TOOLS", ["✦   مظهر الترجمة"] = "✦   Translation appearance",
        ["◷   سجل الترجمة"] = "◷   Translation history", ["⌕   قواميس الألعاب"] = "⌕   Game dictionaries",
        ["⚙   التشخيص والسجلات"] = "⚙   Diagnostics & logs", ["حالة التطبيق"] = "APP STATUS",
        ["● جاهز"] = "● Ready", ["المعالجة المحلية · Windows"] = "Local processing · Windows",
        ["مترجم الألعاب"] = "Game Translator", ["ترجمة فورية أثناء اللعب — مساحة عمل موحّدة"] = "Real-time translation while you play — one unified workspace",
        ["الإصدار"] = "Version", ["التحقق من التحديثات"] = "Check for updates",
        ["الرئيسية"] = "Home", ["خلّي عالم اللعبة بلغتك."] = "Play games in your language.",
        ["ترجمة فورية فوق اللعبة، وحزم لغات محلية، ومكتبة ألعاب في مكان واحد."] = "Live overlays, offline language packs, and a game library in one place.",
        ["ابدأ الترجمة الفورية  ←"] = "Start live translation  →", ["نظرة عامة"] = "OVERVIEW",
        ["محرك الترجمة"] = "Translation engine", ["حالة المحرك"] = "Engine status",
        ["حالة الجلسة"] = "Session status", ["جاهز"] = "Ready",
        ["ابدأ أو أوقف الترجمة من صفحة الترجمة"] = "Start or stop translation from the Live Translation page",
        ["اختصار سريع"] = "QUICK SHORTCUT", ["تشغيل / إيقاف أثناء اللعب"] = "Toggle while playing",
        ["أدوات FLAFYO"] = "FLAFYO TOOLS", ["التقاط النصوص وترجمتها فوق اللعبة"] = "Capture and translate on-screen text",
        ["حزم ترجمة محلية تعمل دون اتصال"] = "Offline translation packs",
        ["مكتبة الألعاب والتعريبات ومعلومات المصادر"] = "Games, localizations, and source information",
        ["الترجمة الفورية"] = "Live translation",
        ["حدد مصدر النص وطريقة التقاطه، ثم شغّل الترجمة. لن تتوقف اللعبة أثناء المعالجة."] = "Choose the source language and capture method, then start translation. Processing runs in the background.",
        ["ترجمة ألعاب PlayStation 4 وPlayStation 5"] = "PlayStation 4 & PlayStation 5 translation",
        ["طريقة الالتقاط"] = "CAPTURE METHOD", ["منطقة محددة"] = "Selected region",
        ["للحوار أو النصوص التي تظهر في مكان ثابت"] = "For dialogue or text in a fixed position",
        ["الشاشة كاملة"] = "Full screen", ["اكتشاف النصوص الظاهرة وترجمتها فوق مواضعها"] = "Detect visible text and translate over its position",
        ["إضافة منطقة التقاط أخرى (حتى 8)"] = "Add another capture region (up to 8)", ["تحديد منطقة النص"] = "Select text region", ["لم يتم اختيار منطقة بعد"] = "No region selected",
        ["مصادر الترجمة"] = "TRANSLATION SOURCES", ["لغة النص الأصلي"] = "Source language",
        ["لغة الترجمة"] = "Target language", ["محرك قراءة النصوص (OCR)"] = "Text recognition engine (OCR)",
        ["Windows OCR — مستقر"] = "Windows OCR — stable", ["PP-OCRv5 — تجريبي (CPU)"] = "PP-OCRv5 — experimental (CPU)",
        ["PP-OCRv6 Small — تجريبي (CPU)"] = "PP-OCRv6 Small — experimental (CPU)",
        ["ترجمة النص الظاهر بالصورة (OCR)"] = "Translate visible text (OCR)",
        ["ترجمة الكلام المسموع في اللعبة"] = "Translate game audio",
        ["إيقاف مؤقت"] = "Pause", ["حالة جلسة الترجمة"] = "TRANSLATION SESSION",
        ["جاهز. حدد مكان النص ثم ابدأ الترجمة."] = "Ready. Select the text area, then start translation.",
        ["ابدأ الترجمة"] = "Start translation", ["إيقاف"] = "Stop",
        ["الإعدادات"] = "Settings", ["مركز الإعدادات"] = "SETTINGS CENTER",
        ["كل إعداد في قسم واضح. لا توجد قوائم مكررة أو حقول متداخلة."] = "Settings are grouped into clear sections.",
        ["حزم الترجمة بدون إنترنت"] = "OFFLINE TRANSLATION PACKS",
        ["بتتنزّل مرة واحدة وبعد كده كل حاجة بتشتغل من غير إنترنت."] = "Download once, then translate offline.",
        ["حذف الحزمة"] = "Remove pack", ["الحزمة المستخدمة"] = "Active model pack",
        ["الخفيفة: أسرع وتناسب الأجهزة الضعيفة"] = "Light: faster, suitable for low-end PCs",
        ["التقيلة NLLB-600M: توازن بين الحجم والتنوع"] = "Heavy NLLB-600M: larger multilingual model",
        ["صيغة المذكر في الترجمة"] = "Use masculine Arabic forms",
        ["ترجمة الشعارات والعلامات التجارية"] = "Translate brands and trademarks",
        ["OCR عالي الدقة (محاولتان ومقارنة جودة القراءة)"] = "High-accuracy OCR (two-pass comparison)",
        ["سرعة المعالجة"] = "Processing speed", ["جهاز ضعيف (أخف)"] = "Low-end PC (lightest)",
        ["متوازن"] = "Balanced", ["أسرع"] = "Fastest", ["حجم النص في اللعبة"] = "Game text size",
        ["كبير وواضح"] = "Large", ["عادي"] = "Normal", ["صغير (تكبير أكتر قبل القراءة)"] = "Small (extra OCR enlargement)",
        ["التصوير والشاشة"] = "CAPTURE & DISPLAY", ["طريقة التصوير"] = "Capture method",
        ["عادي (Windowed / Borderless)"] = "Normal (Windowed / Borderless)",
        ["متقدم DXGI (لألعاب Fullscreen والصورة السودة)"] = "Advanced DXGI (fullscreen / black capture)",
        ["الشاشة (لوضع الشاشة كاملة)"] = "Monitor (full-screen mode)",
        ["تحديث مستمر (لو قفلته: الترجمة بتحصل لما تضغط الاختصار بس)"] = "Continuous scanning",
        ["اللعبة"] = "Game", ["تحديث القايمة"] = "Refresh list",
        ["حوّلها لشاشة كاملة"] = "Make borderless fullscreen", ["رجّعها زي ما كانت"] = "Restore window",
        ["الشكل والصوت"] = "APPEARANCE & AUDIO", ["شكل الترجمة"] = "Translation appearance",
        ["الصوت"] = "AUDIO", ["اقرأ الترجمة بصوت عربي"] = "Read translation aloud",
        ["السجل والتصحيح"] = "HISTORY & CORRECTION", ["الألعاب والملفات"] = "GAMES & PROFILES",
        ["إعدادات لكل لعبة"] = "Per-game settings", ["اللعبة الشغالة دلوقتي"] = "Currently running game",
        ["احفظ إعداداتي للعبة دي"] = "Save settings for this game", ["الألعاب المحفوظة"] = "Saved games",
        ["تحميل"] = "Load", ["حذف"] = "Delete", ["تصدير الإعدادات"] = "Export settings",
        ["استيراد إعدادات"] = "Import settings", ["مكتبة التعريبات"] = "Localization library",
        ["مكتبة المودات"] = "Mod library",

        ["اعرض اللعبة في تطبيق PS Remote Play الرسمي. يستطيع FLAFYO متابعة مساحة نافذة التطبيق تلقائيًا؛ ويمكنك اختيار منطقة يدوية كبديل."] = "Display the game in the official PS Remote Play app. FLAFYO can follow its window automatically, with manual region selection as a fallback.",
        ["إعداد PS Remote Play الرسمي"] = "Official PS Remote Play setup",
        ["التحقق من Remote Play"] = "Check Remote Play",
        ["تحديد مساحة اللعبة"] = "Select game area",
        ["إلغاء وضع PlayStation"] = "Exit PlayStation mode",
        ["الحالة: لم يتم إعداد مصدر PlayStation بعد."] = "Status: PlayStation source is not configured yet.",
        ["مهم: الربط وتسجيل الدخول داخل تطبيق Sony الرسمي فقط. FLAFYO لا يطلب بيانات PSN. الالتقاط يتبع مساحة نافذة Remote Play الظاهرة، ويعتمد على بكسلات سطح المكتب؛ لذلك لا تصغّر النافذة أو تغطّها. يمكنك اختيار منطقة يدوية كبديل."] = "Important: pair and sign in only in Sony's official app. FLAFYO never requests PSN credentials. Capture reads visible desktop pixels, so do not minimize or cover the Remote Play window. Manual region selection is available as a fallback.",
        ["حزمة الترجمة الخفيفة تعمل للإنجليزية ← العربية. نموذج NLLB يدعم أزواج لغات إضافية عند تنزيله. الترجمة عبر الإنترنت تستخدم خدمة خارجية."] = "The light translation pack supports English → Arabic. NLLB supports additional language pairs when downloaded. Online translation uses an external service.",
        ["PP-OCRv5 وPP-OCRv6 Small يقرآن النصوص الإنجليزية/اللاتينية حاليًا. PP-OCRv6 أحدث ومتعدد اللغات، لكنه تجريبي ويحتاج اختبارًا على لقطات ألعابك. دعم قراءة العربية يحتاج نموذجًا عربيًا منفصلًا."] = "PP-OCRv5 and PP-OCRv6 Small currently recognize English/Latin text. PP-OCRv6 is newer and multilingual, but experimental and requires game-screenshot testing. Arabic OCR requires a separate Arabic model.",
        ["الصوت يُلتقط من مخرج Windows، ولا يحتاج ميكروفونًا. قد يلتقط أصوات البرامج الأخرى التي تعمل على نفس مخرج الصوت أيضًا."] = "Audio is captured from the Windows output device, not a microphone. Other apps using the same output may also be captured.",
        ["تنزيل / استئناف نموذج التعرف على الكلام (حوالي 145 ميجا)"] = "Download / resume the speech recognition model (about 145 MB)",
        ["ترجمة الصوت اختيارية. نزّل النموذج مرة واحدة لتفعيلها."] = "Audio translation is optional. Download the model once to enable it.",
        ["اختصار التشغيل والإيقاف: Ctrl + Alt + T"] = "Toggle shortcut: Ctrl + Alt + T",
        ["تنزيل الحزمة الخفيفة (حوالي 145 ميجا)"] = "Download light pack (about 145 MB)",
        ["تنزيل الحزمة التقيلة (حوالي 0.9 جيجا)"] = "Download heavy pack (about 0.9 GB)",
        ["MADLAD-400 3B — متوقف مؤقتًا"] = "MADLAD-400 3B — temporarily unavailable",
        ["تنبيه: الحزمة الأكبر تحتاج مساحة وتنزيلًا كبيرًا، وقد تكون أبطأ وتستهلك ذاكرة ومعالجًا أكثر أثناء اللعب."] = "Warning: the larger pack requires substantial storage and download time, and may use more memory and CPU while gaming.",
        ["MADLAD-400 3B: غير متاح حاليًا لحين دمج بنية ONNX متوافقة واختبارها"] = "MADLAD-400 3B: unavailable until a compatible ONNX architecture is integrated and tested.",
        ["دقة أعلى (أبطأ 2 لـ 4 مرات، للحزمة الخفيفة)"] = "Higher accuracy (2–4x slower, light pack)",
        ["عند التفعيل، يجرب التطبيق معالجة ثانية للصورة عندما تكون القراءة الأولى غير واضحة، ثم يختار النتيجة الأكثر قابلية للقراءة. قد يزيد زمن فحص الإطار قليلًا."] = "When enabled, the app runs a second image pass if the first OCR result is unclear, then selects the more readable result. Frame processing may take slightly longer.",
        ["عند التفعيل، يستخدم قاموسًا لأسماء العلامات التجارية المعروفة وتجربة OCR إضافية عالية التباين عند الحاجة. قد تزيد المعالجة قليلًا، ولا يضمن قراءة الشعارات المرسومة بلا حروف واضحة."] = "When enabled, the app uses a known-brand dictionary and an additional high-contrast OCR pass when needed. Processing may take longer; logos without clear lettering may not be recognized.",
        ["ترجمة الذكاء الاصطناعي — قريبًا"] = "AI translation — coming soon",
        ["ميزة AI قيد التطوير والاختبار. سيتم الإعلان عن مزودي الخدمة المدعومين وطريقة الربط عند إتاحتها. الترجمة المحلية وحزم اللغات تظل متاحة بشكل مستقل."] = "AI translation is under development and testing. Supported providers and connection steps will be announced when available. Local translation packs remain available independently.",
        ["الخدمة"] = "Service",
        ["OpenAI أو خدمة متوافقة معاها"] = "OpenAI or a compatible service",
        ["Anthropic (Claude)"] = "Anthropic (Claude)",
        ["مفتاح API"] = "API key",
        ["اسم النموذج (مثال: gpt-4o-mini أو claude-3-5-sonnet-latest)"] = "Model name (e.g. gpt-4o-mini or claude-3-5-sonnet-latest)",
        ["رابط مخصص (اختياري، لخدمة متوافقة مع OpenAI غير openai.com نفسها)"] = "Custom endpoint (optional, for an OpenAI-compatible service other than openai.com)",
        ["اربط الحساب واختبر الاتصال"] = "Connect account and test connection",
        ["COMING SOON — ربط الذكاء الاصطناعي غير متاح في هذا الإصدار."] = "COMING SOON — AI provider connection is not available in this version.",
        ["استخدم حساب الذكاء الاصطناعي ده بدل الحزمتين فوق"] = "Use this AI provider instead of the packs above",
        ["لإدارة قواميس الألعاب، استخدم قسم «قواميس الألعاب» في شريط التنقل الرئيسي."] = "Manage game dictionaries from the Game Dictionaries section in the main navigation.",
        ["لو لعبتك Fullscreen والترجمة مش بتظهر أو الصورة سودة: جرّب «متقدم»."] = "If a fullscreen game shows a black capture or no translation, try Advanced capture.",
        ["لألعاب Fullscreen: شاشة كاملة بدون حدود"] = "For fullscreen games: borderless fullscreen",
        ["Windows مبتسمحش لأي برنامج يرسم فوق لعبة Fullscreen الحصري أو يصوّرها. الحل: 1) شغّل اللعبة Windowed من إعداداتها. 2) اختارها هنا واضغط «حوّلها». هتبان Fullscreen كاملة، والترجمة هتشتغل (حتى لو اخترت جزء من الشاشة بس)."] = "Windows does not allow ordinary apps to draw over or capture every exclusive-fullscreen game. Workaround: 1) Set the game to Windowed in its settings. 2) Select it here and choose Make Borderless. It will fill the screen while allowing FLAFYO to capture and display translations.",
        ["للألعاب الفردية. الألعاب الأونلاين اللي عليها حماية ممكن تعتبر ده تعديل. بعض الألعاب بترجّع شكلها لوحدها: كرّر الضغط."] = "For single-player games. Protected online games may treat this as a modification. Some games restore their own window style; repeat the action if needed.",
        ["اختصارات من جوه اللعبة:&#10;Ctrl+Alt+T تشغيل / إيقاف&#10;Ctrl+Alt+S ترجمة الشاشة الآن&#10;Ctrl+Alt+H إخفاء / إظهار المستطيلات&#10;Ctrl+Alt+R قراءة آخر ترجمة بصوت"] = "In-game shortcuts:&#10;Ctrl+Alt+T Toggle&#10;Ctrl+Alt+S Translate screen now&#10;Ctrl+Alt+H Hide / show rectangles&#10;Ctrl+Alt+R Read last translation aloud",
        ["غيّر الخط واللون والحجم ومكان الشريط. كل تغيير بيظهر فورًا في معاينة."] = "Change the font, color, size, and overlay position. Each change appears immediately in the preview.",
        ["إعدادات الخط واللون والموضع موجودة في قسم «مظهر الترجمة» بالشريط الجانبي."] = "Font, color, and position settings are in Translation Appearance in the sidebar.",
        ["افتح «سجل الترجمة» من شريط التنقل الرئيسي لمراجعة النتائج وتصحيحها."] = "Open Translation History from the main navigation to review and correct results.",
        ["FLAFYO Island — قريبًا"] = "FLAFYO Island — coming soon",
        ["قريبًا"] = "Coming soon",
        ["تم إيقاف هذه الميزة مؤقتًا لحين استكمال تطويرها واختبارها. الترجمة الفورية الأساسية تعمل بشكل مستقل عنها."] = "This feature is temporarily disabled pending further development and testing. Core live translation works independently.",
        ["وابدأ الترجمة تلقائي مع اللعبة دي"] = "Start translation automatically for this game",
        ["حمّل إعدادات اللعبة تلقائي لما تفتحها"] = "Load this game's settings automatically when it opens",
        ["تظهر أقسام الترجمة والتعريبات والتشخيص في شريط التنقل الرئيسي، لتجنب تكرار الاختصارات داخل الإعدادات."] = "Translation, localization, and diagnostics sections are available in the main navigation to avoid duplicate shortcuts in Settings."
    };

    private static readonly IReadOnlyDictionary<string, string> EnglishUiText =
        ArabicUiText.GroupBy(pair => pair.Value, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Key, StringComparer.Ordinal);

    private void ApplyStaticUiLanguage(bool english)
    {
        var translations = english ? ArabicUiText : EnglishUiText;
        var pending = new Stack<DependencyObject>();
        var seen = new HashSet<DependencyObject>();
        pending.Push(this);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!seen.Add(current)) continue;

            if (current is TextBlock textBlock && translations.TryGetValue(textBlock.Text, out var translatedText))
                textBlock.Text = translatedText;

            if (current is ContentControl contentControl && contentControl.Content is string content &&
                translations.TryGetValue(content, out var translatedContent))
                contentControl.Content = translatedContent;

            if (current is HeaderedContentControl headered && headered.Header is string header &&
                translations.TryGetValue(header, out var translatedHeader))
                headered.Header = translatedHeader;

            if (current is FrameworkElement element && element.ToolTip is string tip &&
                translations.TryGetValue(tip, out var translatedTip))
                element.ToolTip = translatedTip;

            foreach (var child in LogicalTreeHelper.GetChildren(current))
                if (child is DependencyObject dependencyChild) pending.Push(dependencyChild);
        }
    }

    private void UiLanguage_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_changingUiLanguage || !IsInitialized) return;
        var language = UiLanguageBox.SelectedIndex == 1 ? "en" : "ar";
        ApplyUiLanguage(language);
        _settings.UiLanguage = language;
        _settings.Save();
    }

    private void ApplyUiLanguage(string language)
    {
        bool english = language == "en";
        _changingUiLanguage = true;
        try
        {
            UiLanguageBox.SelectedIndex = english ? 1 : 0;
            FlowDirection = english ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
            WorkspaceLabel.Text = english ? "WORKSPACE" : "مساحة العمل";
            DashboardNavButton.Content = english ? "⌂   Home" : "⌂   الرئيسية";
            LiveNavButton.Content = english ? "◉   Live translation" : "◉   الترجمة الفورية";
            ToolsNavButton.Content = english ? "文   Text, image & document tools" : "文   ترجمة الصور والنصوص والمستندات";
            ToolsLabel.Text = english ? "TOOLS" : "الأدوات";
            TopTitleText.Text = english ? "Game Translator" : "مترجم الألعاب";
            TopSubtitleText.Text = english ? "Real-time translation while you play — one unified workspace" : "ترجمة فورية أثناء اللعب — مساحة عمل موحّدة";
            CheckUpdatesButton.Content = english ? "Check for updates" : "التحقق من التحديثات";
            UpdateStatusText.Text = english ? "Version" : "الإصدار";
            DashboardNavButton.HorizontalContentAlignment = english ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            LiveNavButton.HorizontalContentAlignment = english ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            ToolsNavButton.HorizontalContentAlignment = english ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            SourceLanguageLabel.Text = english ? "Source language" : "لغة النص الأصلي";
            TargetLanguageLabel.Text = english ? "Translation language" : "لغة الترجمة";
            LanguageSupportNote.Text = english
                ? "The small offline pack supports English → Arabic. The NLLB pack supports the listed multilingual pairs when installed. Other pairs use the online translation service."
                : "حزمة الترجمة الخفيفة تدعم الإنجليزية ← العربية. حزمة NLLB تدعم أزواج اللغات المعروضة عند تنزيلها. الأزواج الأخرى تستخدم خدمة الترجمة عبر الإنترنت.";
            PlayStationTitle.Text = english ? "PlayStation 4 & PlayStation 5 game translation" : "ترجمة ألعاب PlayStation 4 وPlayStation 5";
            PlayStationDescription.Text = english ? "Display your game in Sony’s official PS Remote Play app. FLAFYO can follow the app window area automatically, with a manually selected desktop region as a fallback." : "اعرض اللعبة في تطبيق PS Remote Play الرسمي. يستطيع FLAFYO متابعة مساحة نافذة التطبيق تلقائيًا، ويمكنك اختيار منطقة يدوية كبديل.";
            PlayStationGuideButton.Content = english ? "Official PS Remote Play setup" : "إعداد PS Remote Play الرسمي";
            PlayStationCheckButton.Content = english ? "Check Remote Play" : "التحقق من Remote Play";
            PlayStationAreaButton.Content = english ? "Select game area" : "تحديد مساحة اللعبة";
            PlayStationResetButton.Content = english ? "Exit PlayStation mode" : "إلغاء وضع PlayStation";
            PlayStationNoteText.Text = english ? "Pair and sign in only inside Sony’s official app. FLAFYO never asks for PSN credentials. Capture follows the visible Remote Play client area and reads desktop pixels, so do not minimize or cover the window. You can select a manual region as a fallback." : "الربط وتسجيل الدخول داخل تطبيق Sony الرسمي فقط. FLAFYO لا يطلب بيانات PSN. الالتقاط يتبع مساحة نافذة Remote Play الظاهرة ويقرأ بكسلات سطح المكتب؛ لذلك لا تصغّر النافذة أو تغطّها. يمكنك اختيار منطقة يدوية كبديل.";
            ApplyStaticUiLanguage(english);
            CopyPerformanceButton.Content = english ? "Copy performance report" : "نسخ تقرير الأداء";
            UpdatePerformanceSummary(_performance, english);
        }
        finally { _changingUiLanguage = false; }
    }


    private const string PlayStationRemotePlayGuideUrl = "https://www.playstation.com/en-us/support/games/playstation-remote-play-on-pc-and-mac/";

    private void PlayStationGuide_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(PlayStationRemotePlayGuideUrl) { UseShellExecute = true });
            PlayStationStatusText.Text = _settings.UiLanguage == "en"
                ? "Open Sony's guide, install PS Remote Play, and connect your PS4 or PS5 there."
                : "افتح دليل Sony وثبّت PS Remote Play، ثم اربط جهاز PS4 أو PS5 من داخل التطبيق الرسمي.";
        }
        catch (Exception ex)
        {
            PlayStationStatusText.Text = (_settings.UiLanguage == "en" ? "Could not open the guide: " : "تعذر فتح الدليل: ") + ex.Message;
        }
    }

    private void PlayStationCheck_Click(object sender, RoutedEventArgs e)
    {
        bool found = false;
        try
        {
            foreach (var process in Process.GetProcessesByName("RemotePlay"))
            {
                found = true;
                process.Dispose();
            }
        }
        catch (Exception ex) { AppLog.Write("Remote Play process check: " + ex.Message); }

        PlayStationStatusText.Text = found
            ? (_settings.UiLanguage == "en"
                ? "PS Remote Play appears to be running. Connect your console there, keep the game visible, then select its picture area below."
                : "يبدو أن PS Remote Play يعمل. اربط جهازك من داخله واترك صورة اللعبة ظاهرة، ثم حدد مساحة اللعبة.")
            : (_settings.UiLanguage == "en"
                ? "PS Remote Play was not detected. Open the official app first; you can still select the capture area after the game appears."
                : "لم يتم العثور على PS Remote Play. افتح التطبيق الرسمي أولًا، ثم حدد مساحة الالتقاط بعد ظهور اللعبة.");
    }

    private void PlayStationArea_Click(object sender, RoutedEventArgs e)
    {
        RegionRadio.IsChecked = true;
        WindowState = WindowState.Minimized;
        var selector = new RegionSelectorWindow(english: _settings.UiLanguage == "en");
        bool ok = selector.ShowDialog() == true;
        RestoreFromTray();
        if (!ok)
        {
            PlayStationStatusText.Text = _settings.UiLanguage == "en"
                ? "Area selection cancelled. No PlayStation capture area was changed."
                : "تم إلغاء التحديد. لم يتم تغيير منطقة التقاط PlayStation.";
            return;
        }

        SaveSelectedRegion(selector.SelectedRegion);
        _settings.PlayStationRemotePlayMode = true;
        _settings.ModeIndex = 0;
        _settings.Save();
        PlayStationStatusText.Text = _settings.UiLanguage == "en"
            ? "PlayStation capture area saved. Keep the Remote Play game visible and press Start translation."
            : "تم حفظ منطقة التقاط PlayStation. اترك صورة اللعبة ظاهرة في Remote Play ثم اضغط «ابدأ الترجمة».";
    }

    private void PlayStationReset_Click(object sender, RoutedEventArgs e)
    {
        _settings.PlayStationRemotePlayMode = false;
        _settings.Save();
        PlayStationStatusText.Text = _settings.UiLanguage == "en"
            ? "PlayStation mode is off. FLAFYO is back to normal desktop-game capture."
            : "تم إيقاف وضع PlayStation. عاد FLAFYO إلى التقاط ألعاب الكمبيوتر العادي.";
    }

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyResponsiveLayout();

    private void ApplyResponsiveLayout()
    {
        if (!IsInitialized) return;

        // Keep the sidebar usable while giving the content area more room on compact windows.
        SidebarColumn.Width = new GridLength(ActualWidth < 1120 ? 210 : 252);

        // Each dashboard card gets roughly 300 DIPs. The number of columns follows
        // the actual content width, not the monitor's nominal pixel resolution.
        var contentWidth = MainScrollViewer.ActualWidth;
        var columns = Math.Clamp((int)Math.Floor(contentWidth / 300d), 1, 3);
        OverviewCardsGrid.Columns = columns;
        ToolsCardsGrid.Columns = columns;
    }

    public MainWindow()
    {
        InitializeComponent();
        UiLanguageBox.SelectedIndex = _settings.UiLanguage == "en" ? 1 : 0;
        ApplyUiLanguage(_settings.UiLanguage == "en" ? "en" : "ar");
        if (_settings.PlayStationRemotePlayMode)
        {
            PlayStationStatusText.Text = _settings.UiLanguage == "en"
                ? "PlayStation mode is saved. Open Remote Play, show the game, and verify the selected capture area."
                : "وضع PlayStation محفوظ. افتح Remote Play وأظهر اللعبة وتأكد من منطقة الالتقاط المحددة.";
        }
        InitializeTrayIcon();
        MainTabs.SelectedIndex = 0; // Always open on the dashboard.
        Loaded += (_, _) =>
        {
            // Respect the usable desktop area so the window opens fully on smaller displays.
            var workArea = SystemParameters.WorkArea;
            if (WindowState != WindowState.Maximized)
            {
                Width = Math.Min(Width, Math.Max(MinWidth, workArea.Width - 32));
                Height = Math.Min(Height, Math.Max(MinHeight, workArea.Height - 32));
                Left = workArea.Left + (workArea.Width - Width) / 2;
                Top = workArea.Top + (workArea.Height - Height) / 2;
            }

            MainTabs.SelectedIndex = 0;
            MainScrollViewer.ScrollToTop();
            ApplyResponsiveLayout();
        };
        UpdateStatusText.Text = $"الإصدار {typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "غير معروف"}";
        UserData.EnsureTemplates();
        if (_settings.Width >= 20 && _settings.Height >= 10)
        {
            Volatile.Write(ref _regionBox, (object)new System.Drawing.Rectangle(_settings.X, _settings.Y, _settings.Width, _settings.Height));
            RegionText.Text = $"المنطقة المحفوظة: {_settings.Width}×{_settings.Height}";
        }
        SpeedBox.SelectedIndex = Math.Clamp(_settings.SpeedIndex, 0, 2);
        TextSizeBox.SelectedIndex = Math.Clamp(_settings.TextSizeIndex, 0, 2);
        PackBox.SelectedIndex = Math.Clamp(_settings.PackIndex, 0, 2);
        if (PackBox.Items.Count > 2 && PackBox.Items[2] is ComboBoxItem madladOption)
            madladOption.IsEnabled = false; // MADLAD export is not compatible with the current ONNX decoder.
        if (PackBox.SelectedIndex == 2)
        {
            PackBox.SelectedIndex = 1;
            _settings.PackIndex = 1;
            _settings.Save();
        }
        ModeIndexValue = Math.Clamp(_settings.ModeIndex, 0, 1);
        CaptureBox.SelectedIndex = Math.Clamp(_settings.CaptureIndex, 0, 1);
        ContinuousBox.IsChecked = _settings.Continuous;
        OcrEnabledBox.IsChecked = _settings.OcrTranslation;
        AudioEnabledBox.IsChecked = _settings.AudioTranslation;
        HighAccuracyOcrBox.IsChecked = _settings.HighAccuracyOcr;
        OcrEngineBox.SelectedIndex = Math.Clamp(_settings.OcrEngineIndex, 0, 2);
        SourceLanguageBox.ItemsSource = TranslationLanguageCatalog.All;
        TargetLanguageBox.ItemsSource = TranslationLanguageCatalog.All;
        SourceLanguageBox.SelectedValue = _settings.SourceLanguage;
        if (SourceLanguageBox.SelectedValue == null) SourceLanguageBox.SelectedValue = "en";
        TargetLanguageBox.SelectedValue = _settings.TargetLanguage;
        if (TargetLanguageBox.SelectedValue == null) TargetLanguageBox.SelectedValue = "ar";
        _settings.SourceLanguage = (string)SourceLanguageBox.SelectedValue;
        _settings.TargetLanguage = (string)TargetLanguageBox.SelectedValue;
        MasculineBox.IsChecked = _settings.Masculine;
        PreciseBox.IsChecked = _settings.Precise;
        TranslateBrandsBox.IsChecked = _settings.TranslateBrands;
        SpeakBox.IsChecked = _settings.Speak;
        AutoProfileBox.IsChecked = _settings.AutoProfile;
        _masculine = _settings.Masculine;
        // FLAFYO Island is temporarily disabled and presented as Coming Soon.
        _settings.Style.IslandEnabled = false;
        _settings.Style.IslandShowToggleButton = false;
        _settings.Save();

        try { _monitors = Monitors.GetAll(); } catch { }
        MonitorBox.ItemsSource = _monitors.Select(m => m.Name).ToList();
        MonitorBox.SelectedIndex = _monitors.Count == 0 ? -1 : Math.Clamp(_settings.MonitorIndex, 0, _monitors.Count - 1);

        // restore the last window size, but never bigger than the screen
        if (_settings.WindowWidth >= MinWidth && _settings.WindowHeight >= MinHeight)
        {
            Width = _settings.WindowWidth; Height = _settings.WindowHeight;
        }
        var work = SystemParameters.WorkArea;
        Width = Math.Min(Width, work.Width - 20);
        Height = Math.Min(Height, work.Height - 20);
        LoadAiSettingsIntoUi();
        // AI integration is intentionally disabled until its Coming Soon release.
        _settings.UseAiApi = false;
        UseAiBox.IsChecked = false;
        _settings.Save();
        AiStatusText.Text = "COMING SOON — ربط الذكاء الاصطناعي غير متاح في هذا الإصدار.";
        _ready = true;
        ApplyModeControls();
        ModeRadios.IsEnabled = _settings.OcrTranslation;
        SelectButton.IsEnabled = _settings.OcrTranslation && !ScreenMode;
        UpdatePackStatus();
        UpdateAudioModelStatus();
        RefreshProfiles();
        RefreshRunning();
        RefreshBorderless();
        _watcher.Tick += (_, _) =>
        {
            WatcherTick();
            if (_pipeline != null) _performance.SetDropped(_pipeline.Stats.DroppedFrames);
            if (_screen != null) _performance.SetDropped(_screen.DroppedFrames);
            if (_pipeline != null || _screen != null) UpdatePerformanceSummary(_performance);
        };
        _watcher.Start();
        _remotePlayWatcher.Tick += (_, _) => UpdateRemotePlayStatus();
        _remotePlayWatcher.Start();
        SourceInitialized += OnSourceInitialized;
    }

    private void DashboardHome_Click(object sender, RoutedEventArgs e)
    {
        MainTabs.SelectedIndex = 0;
        MainScrollViewer.ScrollToTop();
    }

    private System.Drawing.Rectangle Region => (System.Drawing.Rectangle)Volatile.Read(ref _regionBox);
    private bool ScreenMode => ModeIndexValue == 1;

    /// <summary>Updates the PlayStation panel when the official Remote Play window appears, disappears, or is minimized.</summary>
    private void UpdateRemotePlayStatus()
    {
        if (!_ready || !_settings.PlayStationRemotePlayMode) return;

        var bounds = TryGetRemotePlayClientBounds();
        string state;
        if (bounds is not null)
        {
            state = "visible";
        }
        else
        {
            bool processRunning = false;
            try
            {
                foreach (var process in Process.GetProcessesByName("RemotePlay"))
                {
                    using (process) processRunning = true;
                    if (processRunning) break;
                }
            }
            catch (Exception ex) { AppLog.Write("Remote Play status check: " + ex.Message); }
            state = processRunning ? "unavailable" : "missing";
        }

        if (string.Equals(state, _lastRemotePlayState, StringComparison.Ordinal)) return;
        _lastRemotePlayState = state;
        bool english = _settings.UiLanguage == "en";
        PlayStationStatusText.Text = state switch
        {
            "visible" => english
                ? "Remote Play window detected. FLAFYO is following its visible client area; keep the game view unobstructed."
                : "تم اكتشاف نافذة Remote Play. يتابع FLAFYO مساحة العرض الظاهرة؛ اترك صورة اللعبة دون تغطية.",
            "unavailable" => english
                ? "Remote Play is running, but its game window is minimized or unavailable. Restore it or use the manual capture area."
                : "تطبيق Remote Play يعمل، لكن نافذة اللعبة مصغّرة أو غير متاحة. أظهرها أو استخدم منطقة الالتقاط اليدوية.",
            _ => english
                ? "Remote Play is not running. Open Sony's official app, or use the manual capture area."
                : "تطبيق Remote Play غير مفتوح. شغّل تطبيق Sony الرسمي أو استخدم منطقة الالتقاط اليدوية."
        };
    }

    /// <summary>
    /// Tracks the visible client area of Sony's official Remote Play window.
    /// This follows move/resize changes, but still captures desktop pixels and cannot see an occluded/minimized window.
    /// </summary>
    private System.Drawing.Rectangle? TryGetRemotePlayClientBounds()
    {
        try
        {
            foreach (var process in Process.GetProcessesByName("RemotePlay"))
            {
                using (process)
                {
                    IntPtr hwnd = process.MainWindowHandle;
                    if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd)) continue;
                    if (!GetClientRect(hwnd, out var rect)) continue;

                    var topLeft = new System.Drawing.Point(rect.Left, rect.Top);
                    var bottomRight = new System.Drawing.Point(rect.Right, rect.Bottom);
                    if (!ClientToScreen(hwnd, ref topLeft) || !ClientToScreen(hwnd, ref bottomRight)) continue;

                    var bounds = System.Drawing.Rectangle.FromLTRB(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
                    if (bounds.Width >= 160 && bounds.Height >= 90) return bounds;
                }
            }
        }
        catch (Exception ex) { AppLog.Write("Remote Play client bounds: " + ex.Message); }
        return null;
    }

    private System.Drawing.Rectangle CurrentCaptureRegion()
    {
        if (_settings.PlayStationRemotePlayMode)
            return TryGetRemotePlayClientBounds() ?? Region;
        return Region;
    }

    private int ModeIndexValue
    {
        get => ScreenRadio.IsChecked == true ? 1 : 0;
        set { if (value == 1) ScreenRadio.IsChecked = true; else RegionRadio.IsChecked = true; }
    }

    private void SetState(bool running)
    {
        StateText.Text = running ? "● شغّال" : "● متوقف";
        StateText.Foreground = (System.Windows.Media.Brush)FindResource(running ? "Ok" : "Muted");
        DashboardState.Text = running ? "الترجمة تعمل" : "متوقف";
        DashboardState.Foreground = (System.Windows.Media.Brush)FindResource(running ? "Ok" : "Muted");
        // FLAFYO Island is paused; the live translation overlay remains independent.
    }

    private void SetStatus(string s) => Dispatcher.InvokeAsync(() => StatusText.Text = s);

    private static string EngineLabel(string engine, string? error, string label) => engine switch
    {
        "loading" => $"المحرك: جاري تحميل الحزمة {label}…",
        "offline" => $"المحرك: الذكاء الاصطناعي المحلي — الحزمة {label} ✅",
        "fallback" => $"⚠️ الحزمة {label} فشلت، فبيستخدم البديل. السبب: {error}",
        "online" => "المحرك: ترجمة أونلاين مؤقتة (مفيش حزمة مثبتة)",
        _ => $"⚠️ فشل تحميل المحرك: {error}"
    };

    private void ShowEngine(string engine, string? error, string label) =>
        Dispatcher.InvokeAsync(() => EngineText.Text = EngineLabel(engine, error, label));

    // ---- global hotkeys (registered with Windows; no keyboard hook, game input is untouched) ----
    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var src = (HwndSource)PresentationSource.FromVisual(this);
        _hwnd = src.Handle;
        src.AddHook(WndProc);
        const uint mods = ModControl | ModAlt | ModNoRepeat;
        bool ok = RegisterHotKey(_hwnd, HotkeyToggle, mods, VkT);
        RegisterHotKey(_hwnd, HotkeyScan, mods, VkS);
        RegisterHotKey(_hwnd, HotkeyCards, mods, VkH);
        RegisterHotKey(_hwnd, HotkeySpeak, mods, VkR);
        if (!ok) HotkeyText.Text = "تعذّر تسجيل الاختصارات (برنامج تاني بيستخدمها). استخدم الأزرار.";
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            switch (wParam.ToInt32())
            {
                case HotkeyToggle: handled = true; ToggleTranslation(); break;
                case HotkeyScan: handled = true; _screen?.ScanNow(); break;
                case HotkeyCards: handled = true; _screenWindow?.ToggleVisible(); break;
                case HotkeySpeak: handled = true; _ = SpeakAsync(_lastArabic); break;
            }
        }
        return IntPtr.Zero;
    }

    private async void ToggleTranslation()
    {
        if (_startingTranslation) return;
        if (_pipeline == null && _screen == null && _audio == null) StartTranslation(); else await StopAsync();
    }

    // ---- reading the translation aloud ----
    private ArabicSpeaker? EnsureSpeaker()
    {
        try { return _speaker ??= new ArabicSpeaker(); } catch { return null; }
    }

    private async Task SpeakAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try { var s = EnsureSpeaker(); if (s != null) await s.SpeakAsync(text); } catch { }
    }

    private void Speak_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.Speak = SpeakBox.IsChecked == true; _settings.Save();
        if (!_settings.Speak) { SpeakText.Text = ""; _speaker?.Stop(); return; }
        var s = EnsureSpeaker();
        SpeakText.Text = s is { HasArabicVoice: true }
            ? $"الصوت: {s.VoiceName}"
            : "مفيش صوت عربي على جهازك. ضيفه من: Settings ← Time & language ← Speech ← Add voices ← Arabic.";
    }

    // ---- language packs ----
    private void UpdatePackStatus()
    {
        bool light = LanguagePack.Light.IsInstalled(), heavy = LanguagePack.Heavy.IsInstalled();
        bool madlad = LanguagePack.Madlad.IsInstalled();
        LightText.Text = light ? "✅ الحزمة الخفيفة مثبتة (سريعة)" : "الحزمة الخفيفة (حوالي 145 ميجا): مش مثبتة";
        HeavyText.Text = heavy ? "✅ الحزمة التقيلة مثبتة (حوالي 0.9 جيجا)" : "الحزمة التقيلة NLLB-600M (حوالي 0.9 جيجا): مش مثبتة";
        MadladText.Text = "MADLAD-400 3B متوقفة مؤقتًا: نسخة ONNX الحالية لا تطابق محرك فك الترميز. لن يبدأ تنزيل غير قابل للتشغيل.";
        LightButton.Visibility = light ? Visibility.Collapsed : Visibility.Visible;
        HeavyButton.Visibility = heavy ? Visibility.Collapsed : Visibility.Visible;
        MadladButton.Visibility = Visibility.Visible;
        LightButton.IsEnabled = HeavyButton.IsEnabled = !_downloading;
        MadladButton.IsEnabled = false;
        LightRemoveButton.Visibility = light ? Visibility.Visible : Visibility.Collapsed;
        HeavyRemoveButton.Visibility = heavy ? Visibility.Visible : Visibility.Collapsed;
        bool canRemove = !_downloading && !_startingTranslation && _pipeline == null && _screen == null && _audio == null;
        LightRemoveButton.IsEnabled = canRemove;
        HeavyRemoveButton.IsEnabled = canRemove;
    }

    private async Task DownloadPackAsync(LanguagePack pack, TextBlock text)
    {
        if (pack.Kind == PackKind.Madlad)
        {
            text.Text = "MADLAD متوقف مؤقتًا لحين توافق ملفات ONNX مع محرك التشغيل.";
            return;
        }
        if (_downloading) return;
        if (pack.Kind == PackKind.Heavy)
        {
            string notice = _settings.UiLanguage == "en"
                ? "NLLB is licensed CC BY-NC 4.0 for noncommercial use. Review the model license before downloading. Continue?"
                : "نموذج NLLB مرخّص وفق CC BY-NC 4.0 للاستخدام غير التجاري. راجع ترخيص النموذج قبل التنزيل. هل تريد المتابعة؟";
            if (MessageBox.Show(notice, "FLAFYO", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
                return;
        }
        _downloading = true;
        LightButton.IsEnabled = HeavyButton.IsEnabled = MadladButton.IsEnabled = false;
        string? error = null;
        var progress = new Progress<double>(v => text.Text = $"جاري تنزيل الحزمة {pack.ShortName}… {v * 100:0}%");
        try { await pack.DownloadAsync(progress, CancellationToken.None); }
        catch (Exception ex) { error = "فشل التنزيل: " + ex.Message + " (جرّب تاني)"; }
        finally { _downloading = false; UpdatePackStatus(); }
        if (error != null) text.Text = error;
    }

    private async Task RemovePackAsync(LanguagePack pack, TextBlock status)
    {
        if (_downloading || _startingTranslation || _pipeline != null || _screen != null || _audio != null)
        {
            status.Text = _settings.UiLanguage == "en"
                ? "Stop translation before removing a model pack."
                : "أوقف الترجمة قبل حذف حزمة النموذج.";
            return;
        }

        string prompt = _settings.UiLanguage == "en"
            ? $"Delete the downloaded {pack.ShortName} model files? This does not delete your history or settings."
            : $"هل تريد حذف ملفات نموذج {pack.ShortName}؟ لن يتم حذف سجل الترجمة أو الإعدادات.";
        if (MessageBox.Show(prompt, "FLAFYO", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try
        {
            if (Directory.Exists(pack.Dir)) Directory.Delete(pack.Dir, recursive: true);
            status.Text = _settings.UiLanguage == "en" ? "Model pack removed." : "تم حذف حزمة النموذج.";
        }
        catch (Exception ex)
        {
            status.Text = (_settings.UiLanguage == "en" ? "Could not remove model pack: " : "تعذر حذف الحزمة: ") + ex.Message;
        }
        UpdatePackStatus();
    }

    private async void LightRemove_Click(object sender, RoutedEventArgs e) => await RemovePackAsync(LanguagePack.Light, LightText);
    private async void HeavyRemove_Click(object sender, RoutedEventArgs e) => await RemovePackAsync(LanguagePack.Heavy, HeavyText);

    private async void Light_Click(object sender, RoutedEventArgs e) => await DownloadPackAsync(LanguagePack.Light, LightText);
    private async void Heavy_Click(object sender, RoutedEventArgs e) => await DownloadPackAsync(LanguagePack.Heavy, HeavyText);
    private async void Madlad_Click(object sender, RoutedEventArgs e) => await DownloadPackAsync(LanguagePack.Madlad, MadladText);

    private void Pack_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        _settings.PackIndex = PackBox.SelectedIndex; _settings.Save();
    }

    private bool _aiTested;

    private void LoadAiSettingsIntoUi()    {
        AiProviderBox.SelectedIndex = Math.Clamp(_settings.AiProviderIndex, 0, 1);
        AiKeyBox.Password = _settings.AiApiKey;
        AiModelBox.Text = _settings.AiModel;
        AiUrlBox.Text = _settings.AiBaseUrl;
        UseAiBox.IsChecked = _settings.UseAiApi;
    }

    private void SaveAiSettings()
    {
        _settings.AiProviderIndex = AiProviderBox.SelectedIndex;
        _settings.AiApiKey = AiKeyBox.Password;
        _settings.AiModel = AiModelBox.Text.Trim();
        _settings.AiBaseUrl = AiUrlBox.Text.Trim();
        _settings.Save();
    }

    private void AiSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _aiTested = false;
        SaveAiSettings();
    }

    private AiApiTranslator? BuildAiTranslator(out string? error)
    {
        error = "ميزة الذكاء الاصطناعي ستتوفر في إصدار قادم.";
        return null;
    }

    private void AiTest_Click(object sender, RoutedEventArgs e)
    {
        AiStatusText.Text = "COMING SOON — اختبار الاتصال غير متاح حاليًا.";
    }

    private void UseAi_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.UseAiApi = false;
        UseAiBox.IsChecked = false;
        _settings.Save();
        AiStatusText.Text = "COMING SOON — استخدام AI غير متاح حاليًا.";
        if (_settings.UseAiApi && !_aiTested) AiStatusText.Text = "اضغط «اربط الحساب واختبر الاتصال» الأول عشان تتأكد إنه شغال.";
    }

    private void TranslateBrands_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.TranslateBrands = TranslateBrandsBox.IsChecked == true;
        _settings.Save();
    }

    private void Masculine_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _masculine = MasculineBox.IsChecked == true;
        _settings.Masculine = _masculine; _settings.Save();
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        ApplyModeControls();
        _settings.ModeIndex = ModeIndexValue; _settings.Save();
    }

    private void ApplyModeControls()
    {
        bool wholeScreen = ScreenMode;
        ContinuousBox.IsEnabled = !wholeScreen;
        ContinuousBox.Content = wholeScreen
            ? "تحديث مستمر (مطلوب لترجمة صفحات اللعبة تلقائيًا)"
            : "تحديث مستمر (لو قفلته: الترجمة بتحصل لما تضغط الاختصار بس)";

        if (wholeScreen && ContinuousBox.IsChecked != true)
        {
            ContinuousBox.IsChecked = true;
            _settings.Continuous = true;
            _settings.Save();
        }
    }

    private void Capture_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        _settings.CaptureIndex = CaptureBox.SelectedIndex; _settings.Save();
    }

    private void Monitor_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || MonitorBox.SelectedIndex < 0) return;
        _settings.MonitorIndex = MonitorBox.SelectedIndex; _settings.Save();
    }

    private void Continuous_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.Continuous = ContinuousBox.IsChecked == true; _settings.Save();
    }

    private void Precise_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.Precise = PreciseBox.IsChecked == true; _settings.Save();
    }

    private void AutoProfile_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.AutoProfile = AutoProfileBox.IsChecked == true; _settings.Save();
    }

    // ---- per-game profiles ----
    private string CurrentDictionaryFile() =>
        _activeProfile != null ? ProfileStore.DictionaryFile(_activeProfile.ExeName) : UserData.DictionaryFile;

    private void RefreshProfiles()
    {
        _profiles = ProfileStore.LoadAll();
        var keep = ProfileBox.SelectedIndex;
        ProfileBox.ItemsSource = _profiles.Select(p => p.ExeName).ToList();
        ProfileBox.SelectedIndex = _profiles.Count == 0 ? -1 : Math.Clamp(keep, 0, _profiles.Count - 1);
        ProfileText.Text = _activeProfile != null
            ? $"ملف اللعبة الشغال: {_activeProfile.ExeName}"
            : _profiles.Count == 0 ? "مفيش ألعاب محفوظة لسه." : $"{_profiles.Count} لعبة محفوظة.";
    }

    private void RefreshRunning()
    {
        var list = ActiveWindow.RunningWindows();
        _runningExes = list.Select(x => x.Exe).ToList();
        RunningBox.ItemsSource = list.Select(x => $"{x.Exe} — {x.Title}").ToList();
        if (list.Count > 0) RunningBox.SelectedIndex = 0;
    }

    private List<(string Exe, string Title, IntPtr Hwnd)> _windowTargets = new();
    private readonly Dictionary<IntPtr, WindowRestoreInfo> _restoreInfos = new();

    private void RefreshBorderless()
    {
        _windowTargets = ActiveWindow.RunningWindowsEx();
        BorderlessBox.ItemsSource = _windowTargets.Select(x => $"{x.Exe} — {x.Title}").ToList();
        if (_windowTargets.Count > 0) BorderlessBox.SelectedIndex = 0;
    }

    private void RefreshBorderless_Click(object sender, RoutedEventArgs e) => RefreshBorderless();

    private void Borderless_Click(object sender, RoutedEventArgs e)
    {
        int idx = BorderlessBox.SelectedIndex;
        if (idx < 0 || idx >= _windowTargets.Count) { BorderlessText.Text = "شغّل اللعبة Windowed، واضغط «تحديث القايمة»، واختارها."; return; }
        var t = _windowTargets[idx];
        try
        {
            var info = WindowTools.MakeBorderless(t.Hwnd);
            if (info == null) { BorderlessText.Text = "معرفتش أغيّر نافذة اللعبة دي (ممكن تكون Fullscreen حصري أو عليها حماية)."; return; }
            _restoreInfos[t.Hwnd] = info;
            BorderlessText.Text = $"اتحوّلت {t.Exe} لشاشة كاملة بدون حدود. دلوقتي حدد منطقة النص وابدأ الترجمة.";
        }
        catch (Exception ex) { BorderlessText.Text = "فشل: " + ex.Message; AppLog.Write(ex); }
    }

    private void BorderlessRestore_Click(object sender, RoutedEventArgs e)
    {
        int idx = BorderlessBox.SelectedIndex;
        if (idx < 0 || idx >= _windowTargets.Count) return;
        var t = _windowTargets[idx];
        if (!_restoreInfos.TryGetValue(t.Hwnd, out var info)) { BorderlessText.Text = "اللعبة دي ما اتحوّلتش من البرنامج ده."; return; }
        BorderlessText.Text = WindowTools.Restore(info) ? "اترجّعت النافذة زي ما كانت." : "النافذة مبقتش موجودة.";
        _restoreInfos.Remove(t.Hwnd);
    }

    private void RefreshRunning_Click(object sender, RoutedEventArgs e) => RefreshRunning();

    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        int idx = RunningBox.SelectedIndex;
        if (idx < 0 || idx >= _runningExes.Count) { ProfileText.Text = "شغّل اللعبة الأول، واضغط «تحديث القايمة»، واختارها."; return; }
        var exe = _runningExes[idx];
        var r = Region;
        var p = new GameProfile
        {
            ExeName = exe, Title = RunningBox.SelectedItem?.ToString() ?? exe,
            X = r.X, Y = r.Y, Width = r.Width, Height = r.Height,
            CaptureRegions = _settings.CaptureRegions.ToList(),
            ModeIndex = ModeIndexValue, CaptureIndex = CaptureBox.SelectedIndex, MonitorIndex = Math.Max(0, MonitorBox.SelectedIndex),
            SpeedIndex = SpeedBox.SelectedIndex, TextSizeIndex = TextSizeBox.SelectedIndex, PackIndex = PackBox.SelectedIndex,
            Continuous = ContinuousBox.IsChecked == true, Masculine = MasculineBox.IsChecked == true, Precise = PreciseBox.IsChecked == true,
            AutoStart = AutoStartBox.IsChecked == true,
        };
        p.Style.CopyFrom(_settings.Style);
        try
        {
            ProfileStore.Save(p);
            _activeProfile = p;
            RefreshProfiles();
            ProfileText.Text = $"اتحفظت إعدادات {exe}. القاموس والاصطلاحات الخاصة بيها: {Path.GetFileName(ProfileStore.DictionaryFile(exe))}";
        }
        catch (Exception ex) { ProfileText.Text = "فشل الحفظ: " + ex.Message; }
    }

    private void LoadProfile_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileBox.SelectedIndex < 0 || ProfileBox.SelectedIndex >= _profiles.Count) return;
        LoadProfile(_profiles[ProfileBox.SelectedIndex]);
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileBox.SelectedIndex < 0 || ProfileBox.SelectedIndex >= _profiles.Count) return;
        var p = _profiles[ProfileBox.SelectedIndex];
        ProfileStore.Delete(p.ExeName);
        if (_activeProfile?.ExeName == p.ExeName) _activeProfile = null;
        RefreshProfiles();
    }

    private void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        if (ProfileBox.SelectedIndex < 0 || ProfileBox.SelectedIndex >= _profiles.Count)
        {
            ProfileText.Text = "اختار لعبة محفوظة الأول عشان تصدّر إعداداتها.";
            return;
        }

        var profile = _profiles[ProfileBox.SelectedIndex];
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "تصدير إعدادات اللعبة",
            Filter = "FLAFYO Game Profile (*.flafyoprofile)|*.flafyoprofile|JSON (*.json)|*.json",
            DefaultExt = ".flafyoprofile",
            AddExtension = true,
            FileName = profile.ExeName + ".flafyoprofile",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            ProfileStore.Export(profile, dialog.FileName);
            ProfileText.Text = $"تم تصدير إعدادات {profile.ExeName} بنجاح.";
        }
        catch (Exception ex)
        {
            ProfileText.Text = "فشل تصدير الإعدادات: " + ex.Message;
            AppLog.Write(ex);
        }
    }

    private void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "استيراد إعدادات لعبة",
            Filter = "ملفات إعدادات FLAFYO (*.flafyoprofile;*.json)|*.flafyoprofile;*.json|كل الملفات (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var imported = ProfileStore.Import(dialog.FileName);
            var existing = _profiles.FirstOrDefault(p =>
                p.ExeName.Equals(imported.ExeName, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                var answer = MessageBox.Show(this,
                    $"فيه إعدادات محفوظة بالفعل للعبة {imported.ExeName}.\nهل تريد استبدالها؟ سيتم الاحتفاظ بنسخة احتياطية.",
                    "استبدال إعدادات اللعبة", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes) return;
            }

            if (imported.AutoStart)
            {
                var answer = MessageBox.Show(this,
                    $"الملف المستورد يفعّل بدء الترجمة تلقائيًا عند فتح {imported.ExeName}.\nهل تريد الإبقاء على هذا الاختيار؟",
                    "بدء الترجمة تلقائيًا", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes) imported.AutoStart = false;
            }

            ProfileStore.Save(imported);
            RefreshProfiles();
            var importedIndex = _profiles.FindIndex(p =>
                p.ExeName.Equals(imported.ExeName, StringComparison.OrdinalIgnoreCase));
            if (importedIndex >= 0) ProfileBox.SelectedIndex = importedIndex;
            ProfileText.Text = $"تم استيراد إعدادات {imported.ExeName}. اختار «تحميل» لتطبيقها.";
        }
        catch (Exception ex)
        {
            ProfileText.Text = "تعذّر استيراد الملف: " + ex.Message;
            AppLog.Write(ex);
        }
    }

    private void LoadProfile(GameProfile p)
    {
        _activeProfile = p;
        Volatile.Write(ref _regionBox, (object)new System.Drawing.Rectangle(p.X, p.Y, p.Width, p.Height));
        _settings.CaptureRegions = p.CaptureRegions.Count > 0 ? p.CaptureRegions.Where(region => region.IsValid).Take(8).ToList() : new List<CaptureRegionSettings> { CaptureRegionSettings.From(new System.Drawing.Rectangle(p.X, p.Y, p.Width, p.Height)) };
        if (p.Width >= 20 && p.Height >= 10) RegionText.Text = $"المنطقة: {p.Width}×{p.Height}";
        _settings.X = p.X; _settings.Y = p.Y; _settings.Width = p.Width; _settings.Height = p.Height;
        ModeIndexValue = Math.Clamp(p.ModeIndex, 0, 1);        CaptureBox.SelectedIndex = Math.Clamp(p.CaptureIndex, 0, 1);
        if (_monitors.Count > 0) MonitorBox.SelectedIndex = Math.Clamp(p.MonitorIndex, 0, _monitors.Count - 1);
        SpeedBox.SelectedIndex = Math.Clamp(p.SpeedIndex, 0, 2);
        TextSizeBox.SelectedIndex = Math.Clamp(p.TextSizeIndex, 0, 2);
        PackBox.SelectedIndex = Math.Clamp(p.PackIndex, 0, 2);
        ContinuousBox.IsChecked = p.Continuous; MasculineBox.IsChecked = p.Masculine; PreciseBox.IsChecked = p.Precise;
        AutoStartBox.IsChecked = p.AutoStart;
        _settings.Style.CopyFrom(p.Style);
        _settings.Save();
        ProfileText.Text = $"اتحمّلت إعدادات اللعبة: {p.ExeName}";
    }

    private void WatcherTick()
    {
        if (!_ready || AutoProfileBox.IsChecked != true || _pipeline != null || _screen != null) return;
        var exe = ActiveWindow.ForegroundExe();
        if (exe == null) return;
        var p = _profiles.FirstOrDefault(x => x.ExeName.Equals(exe, StringComparison.OrdinalIgnoreCase));
        if (p == null || _activeProfile?.ExeName == p.ExeName) return;
        LoadProfile(p);
        if (p.AutoStart) StartTranslation();
    }

    // ---- other windows ----
    private void Glossary_Click(object sender, RoutedEventArgs e) => new GlossaryWindow(_settings) { Owner = this }.Show();
    private void History_Click(object sender, RoutedEventArgs e) => new HistoryWindow(CurrentDictionaryFile) { Owner = this }.Show();

    private void TranslationTools_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            int threads = SpeedBox.SelectedIndex == 0 ? 1 : 2;
            int beams = SpeedBox.SelectedIndex != 0 && PreciseBox.IsChecked == true ? 3 : 1;
            var (resolver, translator, _) = BuildTranslation(threads, beams);
            IOcrEngine ocr = OcrEngineBox.SelectedIndex switch
            {
                1 => new RapidOcrEngine(),
                2 => new RapidOcrEngine(useV6: true),
                _ => new WindowsOcrEngine(
                    TranslationLanguageCatalog.TryGetWindowsOcrTag(_settings.SourceLanguage, out var tag) ? tag : "en-US", 2)
            };
            var window = new TranslationToolsWindow(resolver, ocr, translator as IDisposable) { Owner = this };
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "تعذّر فتح أدوات الترجمة: " + ex.Message, "FLAFYO", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private OverlayWindow EnsureOverlay()
    {
        _overlay ??= new OverlayWindow();
        _overlay.ToggleRequested -= ToggleTranslation;
        _overlay.ToggleRequested += ToggleTranslation;
        _overlay.ApplyStyle(_settings.Style);
        return _overlay;
    }

    private ScreenOverlayWindow EnsureScreenWindow() => _screenWindow ??= new ScreenOverlayWindow();

    private System.Drawing.Rectangle PreviewRegion() =>
        Region.Width >= 20 && Region.Height >= 10 ? Region : OverlayWindow.DefaultPreviewRegion();

    private System.Drawing.Rectangle? PickOverlayArea()
    {
        var selector = new RegionSelectorWindow(
            _settings.UiLanguage == "en" ? "Drag to position and size the translation bar. Esc to cancel."
                : "اسحب بالماوس لتحديد مكان وحجم شريط الترجمة. Esc للإلغاء",
            _settings.UiLanguage == "en");
        return selector.ShowDialog() == true ? selector.SelectedRegion : (System.Drawing.Rectangle?)null;
    }

    private void PreviewScreenCards()
    {
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        var heading = new ScreenBlock(" ", new System.Drawing.Rectangle(w / 2 - 300, h / 3, 360, 40), BlockKind.Heading, 34);
        var body1 = new ScreenBlock("Tommy: We need to move now.", new System.Drawing.Rectangle(w / 2 - 300, h / 3 + 56, 420, 26), BlockKind.Body, 22);
        var body2 = new ScreenBlock("Find the exit before they return.", new System.Drawing.Rectangle(w / 2 - 300, h / 3 + 90, 420, 26), BlockKind.Body, 22);
        var sample = new List<TranslatedBlock>
        {
            new(heading, "المهام المطلوبة"),
            new(body1, "لازم نتحرك دلوقتي."),
            new(body2, "اعثر على المخرج قبل عودتهم."),
        };
        var win = EnsureScreenWindow();
        win.ShowBlocks(sample, new System.Drawing.Rectangle(0, 0, w, h), _settings.Style);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(7) };
        timer.Tick += (_, _) => { timer.Stop(); if (_screen == null) win.ClearAll(); };
        timer.Start();
    }

    private void Appearance_Click(object sender, RoutedEventArgs e)
    {
        var overlay = EnsureOverlay();
        var win = new AppearanceWindow(_settings.Style, PickOverlayArea,
            changed: () => { _settings.Save(); overlay.ApplyStyle(_settings.Style); overlay.ShowPreview(PreviewRegion()); },
            preview: () => overlay.ShowPreview(PreviewRegion()),
            previewScreen: PreviewScreenCards)
        { Owner = this };
        win.Closed += (_, _) => { if (_pipeline == null && _screen == null && !_settings.Style.IslandEnabled) overlay.Hide(); };
        win.Show();
    }

    private void GameLibrary_Click(object sender, RoutedEventArgs e)
    {
        MainTabs.SelectedIndex = 3;
    }

    private void GameFiles_Click(object sender, RoutedEventArgs e)
    {
        var win = new GameFilesWindow(_settings, onEngine =>
        {
            var (resolver, translator, _) = BuildTranslation(4, 1, onEngine);
            return (resolver, translator);
        }) { Owner = this };
        win.Show();
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(UserData.ErrorLog)) { StatusText.Text = "مفيش أخطاء متسجلة. كويس!"; return; }
        try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{UserData.ErrorLog}\"") { UseShellExecute = true }); } catch { }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        UserData.EnsureTemplates();
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{UserData.Dir}\"") { UseShellExecute = true }); } catch { }
    }

    // ---- region + speed + text size ----
    private void Select_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
        var selector = new RegionSelectorWindow(english: _settings.UiLanguage == "en");
        bool ok = selector.ShowDialog() == true;
        RestoreFromTray();
        if (ok) SaveSelectedRegion(selector.SelectedRegion);
    }

    private void Speed_Changed(object sender, SelectionChangedEventArgs e)
    {
        _intervalMs = SpeedBox.SelectedIndex switch { 0 => 400, 2 => 100, _ => 200 };
        if (!_ready) return;
        _settings.SpeedIndex = SpeedBox.SelectedIndex; _settings.Save();
    }

    private void TextSize_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        _settings.TextSizeIndex = TextSizeBox.SelectedIndex; _settings.Save();
    }

    private int TextScale() => TextSizeBox.SelectedIndex switch { 0 => 1, 2 => 3, _ => 2 };

    // ---- the translator (shared by region mode, screen mode and game files) ----
    private (TranslationResolver Resolver, ITranslator Translator, string Mode) BuildTranslation(int threads, int beams, Action<string>? onEngine = null)
    {
        string source = string.IsNullOrWhiteSpace(_settings.SourceLanguage) ? "en" : _settings.SourceLanguage;
        string target = string.IsNullOrWhiteSpace(_settings.TargetLanguage) ? "ar" : _settings.TargetLanguage;

        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
        {
            source = "en";
            target = "ar";
            _settings.SourceLanguage = source;
            _settings.TargetLanguage = target;
            SourceLanguageBox.SelectedValue = source;
            TargetLanguageBox.SelectedValue = target;
            _settings.Save();
            SetStatus(_settings.UiLanguage == "en"
                ? "Source and target languages must be different. English → Arabic was selected."
                : "يجب اختيار لغتين مختلفتين. تم اختيار الإنجليزية ← العربية.");
        }

        if (_settings.UseAiApi && _settings.AiApiKey.Length > 0 && _settings.AiModel.Length > 0)
        {
            var provider = _settings.AiProviderIndex == 1 ? AiProvider.Anthropic : AiProvider.OpenAiCompatible;
            var apiTranslator = new AiApiTranslator(provider, _settings.AiApiKey, _settings.AiModel, _settings.AiBaseUrl);
            ShowEngine("offline", null, provider == AiProvider.Anthropic ? "Anthropic (حسابك)" : "OpenAI (حسابك)");
            onEngine?.Invoke(EngineLabel("offline", null, provider == AiProvider.Anthropic ? "Anthropic (حسابك)" : "OpenAI (حسابك)"));
            return BuildWithInner(apiTranslator, "عن طريق حسابك");
        }

        // NLLB supports the listed multilingual pairs. The smaller Marian pack is English → Arabic only.
        if (TranslationLanguageCatalog.TryGetNllbCode(source, out var nllbSource) &&
            TranslationLanguageCatalog.TryGetNllbCode(target, out var nllbTarget) &&
            LanguagePack.Heavy.IsInstalled() &&
            (source != "en" || target != "ar" || PackBox.SelectedIndex == 1))
        {
            var lazyNllb = new LazyTranslator(
                () => OnnxNllbTranslator.Load(LanguagePack.Heavy.Dir, threads, nllbSource, nllbTarget),
                () => new OnlineTranslator(source, target));
            lazyNllb.EngineReady += (eng, err) =>
            {
                ShowEngine(eng, err, LanguagePack.Heavy.ShortName);
                onEngine?.Invoke(EngineLabel(eng, err, LanguagePack.Heavy.ShortName));
            };
            ShowEngine(lazyNllb.Engine, lazyNllb.Error, LanguagePack.Heavy.ShortName);
            onEngine?.Invoke(EngineLabel(lazyNllb.Engine, lazyNllb.Error, LanguagePack.Heavy.ShortName));
            return BuildWithInner(lazyNllb, "NLLB — " + source + " → " + target);
        }

        if (source == "en" && target == "ar")
        {
            var ordered = PackBox.SelectedIndex switch
            {
                1 => new[] { LanguagePack.Heavy, LanguagePack.Light },
                _ => new[] { LanguagePack.Light, LanguagePack.Heavy }
            };
            var installed = ordered.Where(p => p.IsInstalled()).ToArray();
            var pack = installed.FirstOrDefault();

            if (pack != null)
            {
                var backup = installed.Skip(1).FirstOrDefault();
                var lazy = new LazyTranslator(
                    () => pack.CreateTranslator(threads, beams),
                    () => backup != null ? backup.CreateTranslator(threads, beams) : new OnlineTranslator(source, target));
                lazy.EngineReady += (eng, err) => { ShowEngine(eng, err, pack.ShortName); onEngine?.Invoke(EngineLabel(eng, err, pack.ShortName)); };
                ShowEngine(lazy.Engine, lazy.Error, pack.ShortName);
                onEngine?.Invoke(EngineLabel(lazy.Engine, lazy.Error, pack.ShortName));
                return BuildWithInner(lazy, "بدون إنترنت — " + pack.ShortName);
            }
        }

        var online = new OnlineTranslator(source, target);
        ShowEngine("online", null, "");
        onEngine?.Invoke(EngineLabel("online", null, ""));
        return BuildWithInner(online, "Online — " + source + " → " + target);
    }

    private (TranslationResolver Resolver, ITranslator Translator, string Mode) BuildWithInner(ITranslator inner, string mode)
    {
        bool englishToArabic = _settings.SourceLanguage == "en" && _settings.TargetLanguage == "ar";
        var exe = _activeProfile?.ExeName;
        _gameMemory = exe == null ? null : new GameTranslationMemory(ProfileStore.MemoryFile(exe, _settings.SourceLanguage, _settings.TargetLanguage), _settings.SourceLanguage, _settings.TargetLanguage);

        // Existing game dictionaries, phrasebook entries, brand mappings and idiom rules are English → Arabic.
        // Do not accidentally inject those translations into other language pairs.
        if (englishToArabic)
        {
            try { _masculineMap = ArabicGender.ParseUserFile(File.ReadAllLines(UserData.MasculineFile)); } catch { }
        }

        var translator = new PostProcessTranslator(
            inner,
            s => englishToArabic && _masculine ? ArabicGender.MakeMasculine(s, _masculineMap) : s);

        UserData.EnsureTemplates();
        var dictionary = englishToArabic
            ? BuiltInDictionary.Load(UserData.DictionaryFile)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (_gameMemory != null)
            foreach (var kv in _gameMemory.Snapshot()) dictionary[kv.Key] = kv.Value;

        if (englishToArabic && _settings.TranslateBrands)
            foreach (var kv in BrandDictionary.Load()) dictionary.TryAdd(kv.Key, kv.Value);
        if (englishToArabic)
        {
            foreach (var kv in Glossaries.Load(_settings.Glossaries)) dictionary.TryAdd(kv.Key, kv.Value);
            if (exe != null)
                foreach (var kv in BuiltInDictionary.Load(ProfileStore.DictionaryFile(exe))) dictionary[kv.Key] = kv.Value;
        }

        var idioms = englishToArabic
            ? IdiomRewriter.LoadMany(exe != null ? ProfileStore.IdiomsFile(exe) : null, UserData.IdiomsFile)
            : new IdiomRewriter();
        var phrasebook = englishToArabic ? Phrasebook.LoadEmbedded() : null;

        var resolver = new TranslationResolver(translator, new TranslationCache(), dictionary, idioms, phrasebook);
        return (resolver, translator, mode);
    }

    private IScreenGrabber MakeGrabber() => CaptureBox.SelectedIndex == 1 ? new DxgiScreenGrabber() : new GdiScreenGrabber();

    // ---- start / stop ----
    private void Start_Click(object sender, RoutedEventArgs e) => StartTranslation();

    private async void StartTranslation()
    {
        if (_closeRequested || _windowClosed || _stopTask is { IsCompleted: false } ||
            _startingTranslation || _pipeline != null || _screen != null || _audio != null) return;

        bool screen = ScreenMode;
        bool ocrEnabled = OcrEnabledBox.IsChecked == true;
        bool audioEnabled = AudioEnabledBox.IsChecked == true;
        if (!ocrEnabled && !audioEnabled)
        {
            StatusText.Text = "فعّل OCR أو ترجمة الصوت على الأقل.";
            return;
        }
        if (ocrEnabled && !screen && _settings.PlayStationRemotePlayMode &&
            TryGetRemotePlayClientBounds() is null && (Region.Width < 20 || Region.Height < 10))
        {
            StatusText.Text = _settings.UiLanguage == "en"
                ? "Open Sony PS Remote Play and keep its game window visible, or select a manual desktop region."
                : "افتح PS Remote Play الرسمي واترك نافذة اللعبة ظاهرة، أو حدد منطقة التقاط يدويًا.";
            return;
        }
        if (ocrEnabled && !screen && !_settings.PlayStationRemotePlayMode && (Region.Width < 20 || Region.Height < 10))
        {
            StatusText.Text = "اختر منطقة النص أولًا (الزر الأول).";
            return;
        }
        if (audioEnabled && !GameAudioTranslator.IsModelInstalled(UserData.AudioModelFile))
        {
            AudioStatusText.Text = "نموذج الصوت غير مثبت. اضغط زر تنزيل نموذج التعرف على الكلام أولًا.";
            StatusText.Text = "نزّل نموذج الصوت قبل تشغيل ترجمة الكلام.";
            return;
        }

        _startingTranslation = true;
        _performance = new SessionPerformance();
        UpdatePerformanceSummary(_performance);
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = false;
        StatusText.Text = "جاري تجهيز محركات الترجمة...";
        try
        {
            IOcrEngine? ocr = null;
            if (ocrEnabled)
            {
                if (OcrEngineBox.SelectedIndex == 1 || OcrEngineBox.SelectedIndex == 2)
                {
                    bool useV6 = OcrEngineBox.SelectedIndex == 2;
                    var rapid = new RapidOcrEngine(useV6);
                    ocr = rapid;
                    _ocrDisposable = rapid;
                    StatusText.Text = useV6
                        ? "PP-OCRv6 Small محدد — سيتم تحميل النماذج عند أول قراءة للنص (CPU)."
                        : "PP-OCRv5 محدد — سيتم تحميل النماذج عند أول قراءة للنص (CPU).";
                }
                else
                {
                    int ocrScale = screen
                        ? (_settings.HighAccuracyOcr ? 2 : 1)
                        : TextScale();
                    if (!TranslationLanguageCatalog.TryGetWindowsOcrTag(_settings.SourceLanguage, out var ocrLanguageTag))
                        throw new InvalidOperationException("لغة OCR المحددة غير موجودة في سجل قدرات FLAFYO.");
                    var windowsOcr = new WindowsOcrEngine(ocrLanguageTag, ocrScale)
                    {
                        EnhancedRecognition = _settings.HighAccuracyOcr
                    };
                    if (!windowsOcr.IsAvailable || !windowsOcr.IsRequestedLanguageAvailable)
                        throw new InvalidOperationException((_settings.UiLanguage == "en"
                            ? $"The Windows OCR language pack {ocrLanguageTag} is not installed. Add that language's OCR capability in Windows Settings, or choose another OCR engine."
                            : $"حزمة OCR الخاصة باللغة {ocrLanguageTag} غير مثبتة في Windows. أضف ميزة OCR لهذه اللغة من إعدادات Windows أو اختر محرك OCR آخر."));
                    if (screen) windowsOcr.AutoInvert = false; // Whole-screen images contain both light and dark text.
                    ocr = windowsOcr;
                }
            }

            int threads = SpeedBox.SelectedIndex == 0 ? 1 : 2;
            int beams = SpeedBox.SelectedIndex != 0 && PreciseBox.IsChecked == true ? 3 : 1;
            var (resolver, translator, mode) = BuildTranslation(threads, beams);
            _translator = translator;

            if (ocrEnabled && ocr != null)
            {
                _grabber = MakeGrabber();
                if (screen)
                {
                    if (ocr is not IOcrLayoutEngine layoutOcr)
                        throw new InvalidOperationException("محرك OCR المحدد لا يدعم تحديد مواقع النصوص على الشاشة.");
                    StartScreen(layoutOcr, resolver);
                }
                else StartRegion(ocr, resolver);            }

            if (audioEnabled)
            {
                var audio = new GameAudioTranslator(UserData.AudioModelFile, resolver);
                _audio = audio;
                var audioArea = GetAudioOverlayArea(screen, ocrEnabled);
                audio.StatusChanged += message => Dispatcher.InvokeAsync(() => AudioStatusText.Text = message);
                audio.Translated += (source, arabic) =>
                {
                    _lastArabic = arabic;
                    AppendHistory("[AUDIO] " + source, arabic);
                    Dispatcher.InvokeAsync(() =>
                    {
                        EnsureScreenWindow().ShowAudioCaption(source, arabic, audioArea, _settings.Style);
                        LastText.Text = $"الصوت المسموع: {source}\nالترجمة: {arabic}";
                    });
                    if (_settings.Speak) _ = SpeakAsync(arabic);
                };
                await audio.StartAsync();
            }

            string channels = ocrEnabled && audioEnabled ? "OCR + الصوت" : ocrEnabled ? "OCR" : "الصوت";
            StatusText.Text = $"{channels} شغّال — {mode}";
            StartButton.IsEnabled = false;
            StopButton.IsEnabled = true;
            SelectButton.IsEnabled = ocrEnabled && !screen;
            ModeRadios.IsEnabled = false;
            OcrEnabledBox.IsEnabled = false;
            OcrEngineBox.IsEnabled = false;
            AudioEnabledBox.IsEnabled = false;
            SetState(true);
        }
        catch (Exception ex)
        {
            AppLog.Write(ex);
            string failure = "تعذر بدء الترجمة: " + ex.Message;
            await StopAsync();
            StatusText.Text = failure;
        }
        finally
        {
            _startingTranslation = false;
        }
    }

    private System.Drawing.Rectangle GetAudioOverlayArea(bool screen, bool ocrEnabled)
    {
        if (screen && _monitors.Count > 0 && MonitorBox.SelectedIndex >= 0)
            return _monitors[Math.Min(MonitorBox.SelectedIndex, _monitors.Count - 1)].Bounds;

        if (ocrEnabled && Region.Width >= 20 && Region.Height >= 10)
            return Region;

        return new System.Drawing.Rectangle(0, 0, GetSystemMetrics(0), GetSystemMetrics(1));
    }

    private void UpdateAudioModelStatus()
    {
        bool installed = GameAudioTranslator.IsModelInstalled(UserData.AudioModelFile);
        AudioModelButton.IsEnabled = !installed && !_downloading;
        CancelAudioDownloadButton.IsEnabled = _downloading;
        AudioDownloadProgress.Visibility = Visibility.Visible;
        if (installed)
        {
            AudioDownloadProgress.Value = 100;
            AudioStatusText.Text = "نموذج Whisper متعدد اللغات جاهز. فعّل «ترجمة الكلام المسموع» لبدء الاستخدام.";
        }
        else
        {
            var partial = UserData.AudioModelFile + ".download";
            long saved = File.Exists(partial) ? new FileInfo(partial).Length : 0;
            AudioDownloadProgress.Value = 0;
            AudioStatusText.Text = saved > 0
                ? $"يوجد تنزيل محفوظ: {saved / 1024d / 1024d:0.0} ميجابايت. اضغط استئناف لإكماله."
                : "نموذج الصوت غير مثبت. يحتاج تنزيلًا أول مرة بحجم يقارب 145 ميجابايت.";
        }
    }

    private async void AudioModel_Click(object sender, RoutedEventArgs e)
    {
        if (_downloading || GameAudioTranslator.IsModelInstalled(UserData.AudioModelFile)) return;
        _downloading = true;
        _audioDownloadCts = new CancellationTokenSource();
        AudioModelButton.IsEnabled = false;
        CancelAudioDownloadButton.IsEnabled = true;
        AudioModelButton.Content = "استئناف تنزيل نموذج التعرف على الكلام";
        var started = Stopwatch.StartNew();
        try
        {
            await GameAudioTranslator.DownloadModelAsync(UserData.AudioModelFile,
                (bytes, total) => Dispatcher.InvokeAsync(() =>
                {
                    if (total is > 0)
                    {
                        AudioDownloadProgress.Value = Math.Clamp(bytes * 100d / total.Value, 0, 100);
                        double elapsed = Math.Max(0.1, started.Elapsed.TotalSeconds);
                        double speed = bytes / elapsed;
                        double remaining = speed > 0 ? Math.Max(0, total.Value - bytes) / speed : 0;
                        var eta = TimeSpan.FromSeconds(Math.Min(remaining, 7 * 24 * 3600));
                        AudioStatusText.Text = $"تنزيل Whisper: {bytes / 1048576d:0.0} / {total.Value / 1048576d:0.0} ميجابايت ({AudioDownloadProgress.Value:0.0}%) — السرعة {speed / 1048576d:0.00} MB/s — المتبقي {eta:mm\\:ss}";
                    }
                    else
                    {
                        AudioStatusText.Text = $"تم تنزيل {bytes / 1048576d:0.0} ميجابايت. جاري حساب الحجم والوقت المتبقي...";
                    }
                }), _audioDownloadCts.Token);
            AudioStatusText.Text = "تم تنزيل نموذج الصوت والتحقق منه. فعّل ترجمة الصوت وابدأ.";
            AudioDownloadProgress.Value = 100;
        }
        catch (OperationCanceledException)
        {
            var partial = UserData.AudioModelFile + ".download";
            long saved = File.Exists(partial) ? new FileInfo(partial).Length : 0;
            AudioStatusText.Text = $"تم إيقاف التنزيل مؤقتًا وحفظ {saved / 1048576d:0.0} ميجابايت. اضغط استئناف للمتابعة.";
        }
        catch (Exception ex)
        {
            AppLog.Write(ex);
            AudioStatusText.Text = "تعذر إكمال التنزيل: " + ex.Message + " — يمكنك المحاولة مجددًا وسيُستأنف من الجزء المحفوظ.";
        }
        finally
        {
            started.Stop();
            _audioDownloadCts?.Dispose();
            _audioDownloadCts = null;
            _downloading = false;
            AudioModelButton.Content = "استئناف تنزيل نموذج التعرف على الكلام";
            UpdateAudioModelStatus();
        }
    }

    private void CancelAudioDownload_Click(object sender, RoutedEventArgs e)
    {
        _audioDownloadCts?.Cancel();
        AudioStatusText.Text = "جارٍ إيقاف التنزيل وحفظ الجزء المكتمل...";
        CancelAudioDownloadButton.IsEnabled = false;
    }

    private void TranslationSource_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.OcrTranslation = OcrEnabledBox.IsChecked == true;
        _settings.AudioTranslation = AudioEnabledBox.IsChecked == true;
        _settings.Save();
        bool ocrEnabled = OcrEnabledBox.IsChecked == true;
        ModeRadios.IsEnabled = ocrEnabled;
        SelectButton.IsEnabled = ocrEnabled && !ScreenMode;
    }

    private void TranslationLanguage_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        if (SourceLanguageBox.SelectedValue is not string source ||
            TargetLanguageBox.SelectedValue is not string target) return;

        _settings.SourceLanguage = source;
        _settings.TargetLanguage = target;
        _settings.Save();

        string message = source == target
            ? (_settings.UiLanguage == "en" ? "Choose two different languages." : "اختر لغتين مختلفتين.")
            : (_settings.UiLanguage == "en"
                ? $"Language pair saved: {source} → {target}. Stop and restart translation to apply it."
                : $"تم حفظ زوج اللغات: {source} ← {target}. أوقف الترجمة وأعد تشغيلها لتطبيق التغيير.");
        StatusText.Text = message;
    }

    private void OcrEngine_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        _settings.OcrEngineIndex = Math.Clamp(OcrEngineBox.SelectedIndex, 0, 2);
        _settings.Save();
        StatusText.Text = _settings.OcrEngineIndex switch
        {
            1 => "تم اختيار PP-OCRv5. سيعمل على المعالج CPU، ويُحمّل النموذج عند بدء OCR.",
            2 => "تم اختيار PP-OCRv6 Small. سيعمل على المعالج CPU، ويُحمّل النموذج عند بدء OCR.",
            _ => "تم اختيار Windows OCR — المحرك المستقر."
        };
    }

    private void HighAccuracyOcr_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        _settings.HighAccuracyOcr = HighAccuracyOcrBox.IsChecked == true;
        _settings.Save();
    }

    private void StartRegion(IOcrEngine ocr, TranslationResolver resolver)
    {
        var performance = _performance;
        Func<System.Drawing.Rectangle> regionProvider = CurrentCaptureRegion;
        var sink = new WpfRegionOverlaySink(EnsureScreenWindow(), regionProvider, () => _settings.Style);

        // wait a little before translating so half-typed lines are not translated on their own
        var options = new PipelineOptions
        {
            SettleDelay = TimeSpan.FromMilliseconds(SpeedBox.SelectedIndex switch { 0 => 350, 2 => 100, _ => 200 })
        };
        var p = new TranslationPipeline(ocr, resolver, sink, options, s => SetStatus(s));

        string lastRawLines = "";
        if (ocr is WindowsOcrEngine windowsOcr) windowsOcr.RawLinesRecognized += lines =>
        {
            var payload = string.Join(" | ", lines.Select(line => DiagnosticText(line, 220)));
            if (string.Equals(payload, lastRawLines, StringComparison.Ordinal)) return;
            lastRawLines = payload;
            AppLog.WriteOcr($"MODE=REGION RAW_LINES={lines.Count} TEXT=[{payload}]");
        };

        string lastRegionObservation = "";
        p.OcrObserved += (regionId, raw, normalized, source, translatorInput, decision) =>
        {
            var entry = $"MODE=REGION DECISION={decision} RAW=[{DiagnosticText(raw, 1200)}] NORMALIZED=[{DiagnosticText(normalized, 1200)}] SOURCE=[{DiagnosticText(source, 1200)}] TRANSLATOR_INPUT=[{DiagnosticText(translatorInput, 1200)}]";
            if (string.Equals(entry, lastRegionObservation, StringComparison.Ordinal)) return;
            lastRegionObservation = entry;
            AppLog.WriteOcr(entry);
        };

        AppLog.WriteOcr("SESSION_START MODE=REGION");
        p.Latency += l =>
        {
            performance.Add(l.OcrMs, l.TranslationMs, l.TotalMs);
            performance.SetDropped(p.Stats.DroppedFrames);
            Dispatcher.InvokeAsync(() =>
            {
                LatencyText.Text = $"OCR {l.OcrMs:0} ms | ترجمة {l.TranslationMs:0} ms | الإجمالي {l.TotalMs:0} ms";
                UpdatePerformanceSummary(performance);
            });
        };
        p.Translated += (regionId, src, ar) =>
        {
            RememberGameTranslation(src, ar);
            _lastArabic = ar;
            Dispatcher.InvokeAsync(() => LastText.Text = $"المقروء: {src}\nالترجمة: {ar}");
            AppendHistory(src, ar);
            if (_settings.Speak) _ = SpeakAsync(ar);
        };
        p.Start();
        _pipeline = p;

        _capture = new RegionCaptureWorker(p, _grabber!, regionProvider, () => _intervalMs, 1, s => SetStatus(s));
        _capture.Start();
        _additionalCaptures.Clear();
        if (!_settings.PlayStationRemotePlayMode)
            foreach (var (region, index) in _settings.CaptureRegions.Skip(1).Select((item, index) => (item.ToRectangle(), index)))
            {
                var worker = new RegionCaptureWorker(p, _grabber!, () => region, () => _intervalMs, index + 2, s => SetStatus(s));
                _additionalCaptures.Add(worker);
                worker.Start();
            }
    }

    private void StartScreen(IOcrLayoutEngine ocr, TranslationResolver resolver)
    {
        var performance = _performance;
        var area = _monitors.Count > 0 && MonitorBox.SelectedIndex >= 0
            ? _monitors[Math.Min(MonitorBox.SelectedIndex, _monitors.Count - 1)].Bounds
            : new System.Drawing.Rectangle(0, 0, GetSystemMetrics(0), GetSystemMetrics(1));
        var overlay = new WpfScreenOverlay(EnsureScreenWindow(), () => _settings.Style);
        // Whole-screen mode must keep watching for the next dialogue/menu/page without a hotkey.
        ContinuousBox.IsChecked = true;
        ContinuousBox.IsEnabled = false;
        _settings.Continuous = true;
        _settings.Save();

        var options = new ScreenPipelineOptions
        {
            Continuous = true,
            // Fullscreen scenes often contain idle character animation. Scan at a bounded cadence
            // instead of waiting for a perfectly static frame that may never arrive.
            Interval = TimeSpan.FromMilliseconds(SpeedBox.SelectedIndex switch { 0 => 450, 2 => 180, _ => 250 }),
            Settle = TimeSpan.FromMilliseconds(SpeedBox.SelectedIndex switch { 0 => 220, 2 => 80, _ => 130 }),
            MaxWait = TimeSpan.FromMilliseconds(SpeedBox.SelectedIndex switch { 0 => 900, 2 => 400, _ => 600 }),
            RefreshInterval = TimeSpan.FromMilliseconds(350),
            ClearDelay = TimeSpan.FromSeconds(6),
            TextSettleDelay = TimeSpan.FromMilliseconds(SpeedBox.SelectedIndex switch { 0 => 220, 2 => 80, _ => 120 }),
        };
        var sp = new ScreenPipeline(_grabber!, ocr, resolver, overlay, () => area, options, s => SetStatus(s));

        string lastScreenObservation = "";
        sp.OcrDiagnosed += (lines, blocks) =>
        {
            var fingerprint = string.Join("|", lines.Select(line => line.Text)) + "||" +
                              string.Join("|", blocks.Select(block => block.Text));
            if (string.Equals(fingerprint, lastScreenObservation, StringComparison.Ordinal)) return;
            lastScreenObservation = fingerprint;

            var rawLines = lines.Take(40).Select(line =>
                $"({line.Box.X},{line.Box.Y},{line.Box.Width},{line.Box.Height}) {DiagnosticText(line.Text, 220)}");
            var groupedBlocks = blocks.Take(30).Select(block =>
                $"({block.Box.X},{block.Box.Y},{block.Box.Width},{block.Box.Height}) {block.Kind}: {DiagnosticText(block.Text, 300)}");
            AppLog.WriteOcr(
                $"MODE=FULLSCREEN OCR_LINES={lines.Count} BLOCKS={blocks.Count}\n" +
                "RAW_LINES:\n" + string.Join("\n", rawLines) + "\nGROUPED_BLOCKS:\n" + string.Join("\n", groupedBlocks));
        };

        AppLog.WriteOcr("SESSION_START MODE=FULLSCREEN");
        sp.Updated += blocks =>
        {
            foreach (var b in blocks)
                if (_loggedBlocks.Add(b.Block.Text))
                {
                    RememberGameTranslation(b.Block.Text, b.Arabic);
                    AppendHistory(b.Block.Text, b.Arabic);     // new texts go to the history for correction
                }
            Dispatcher.InvokeAsync(() => LastText.Text = $"عدد النصوص المترجمة على الشاشة: {blocks.Count}");
        };
        sp.Scanned += (lines, blocks, ms) => Dispatcher.InvokeAsync(() =>
        {
            if (lines == 0) LastText.Text = "الـ OCR ما قرأش أي نص من الصورة. جرّب طريقة التصوير المتقدم، أو تأكد إن اللغة الإنجليزية مثبتة في Windows.";
        });
        sp.Performance += (lines, blocks, ocrMs, translationMs, totalMs) =>
        {
            performance.Add(ocrMs, translationMs, totalMs);
            Dispatcher.InvokeAsync(() =>
            {
                LatencyText.Text = $"LIVE | OCR {ocrMs:0} ms | ترجمة {translationMs:0} ms | الإجمالي {totalMs:0} ms | النصوص {blocks}";
                UpdatePerformanceSummary(performance);
            });
        };
        sp.QueueMetrics += (active, queued, dropped) =>
        {
            performance.SetDropped(dropped);
            Dispatcher.InvokeAsync(() =>
            {
                QueueText.Text = $"طابور الترجمة: {active} نشطة | {queued} منتظرة | إطارات متجاوزة: {dropped}";
                UpdatePerformanceSummary(performance);
            });
        };
        sp.Start();
        _screen = sp;
        if (!options.Continuous) sp.ScanNow();
    }

    private void UpdatePerformanceSummary(SessionPerformance performance, bool? english = null)
    {
        if (!ReferenceEquals(performance, _performance)) return;
        bool en = english ?? _settings.UiLanguage == "en";
        var s = performance.Snapshot();
        PerformanceSummaryText.Text = s.Samples == 0
            ? (en ? "No timing samples yet." : "لا توجد قياسات أداء بعد.")
            : (en
                ? $"Session average · OCR {s.AverageOcrMs:0} ms · Translation {s.AverageTranslationMs:0} ms · Total {s.AverageTotalMs:0} ms · Dropped {s.DroppedItems}"
                : $"متوسط الجلسة · OCR {s.AverageOcrMs:0} ms · الترجمة {s.AverageTranslationMs:0} ms · الإجمالي {s.AverageTotalMs:0} ms · المتجاوزة {s.DroppedItems}");
    }

    private void CopyPerformance_Click(object sender, RoutedEventArgs e)
    {
        var snapshot = _performance.Snapshot();
        if (snapshot.Samples == 0)
        {
            StatusText.Text = _settings.UiLanguage == "en" ? "Run translation to collect timing samples." : "شغّل الترجمة لجمع قياسات الأداء.";
            return;
        }
        try
        {
            Clipboard.SetText(snapshot.ToReport());
            StatusText.Text = _settings.UiLanguage == "en" ? "Performance report copied." : "تم نسخ تقرير الأداء.";
        }
        catch (Exception ex)
        {
            StatusText.Text = (_settings.UiLanguage == "en" ? "Could not copy report: " : "تعذر نسخ التقرير: ") + ex.Message;
        }
    }

    private static string DiagnosticText(string? value, int maxLength)
    {
        var text = TextNormalizer.Normalize(value);
        return text.Length <= maxLength ? text : text[..maxLength] + "…";
    }

    private void RememberGameTranslation(string source, string translation)
    {
        try { _gameMemory?.Remember(source, translation); }
        catch (Exception ex) { AppLog.Write("Game memory save failed: " + ex.Message); }
    }

    private static void AppendHistory(string src, string ar) => Task.Run(() =>
    {
        try
        {
            var f = new FileInfo(UserData.HistoryFile);
            if (f.Exists && f.Length > 1_000_000) f.Delete();   // keep it small
            File.AppendAllText(UserData.HistoryFile, $"{DateTime.Now:HH:mm:ss}  {src}  =>  {ar}{Environment.NewLine}", System.Text.Encoding.UTF8);
        }
        catch { }
    });

    private async void Stop_Click(object sender, RoutedEventArgs e) => await StopAsync();

    // Concurrent Stop button / window-close requests must await the same shutdown operation.
    // The previous implementation nulled worker fields before awaiting disposal, so a second
    // caller could return early while the first stop was still draining its workers.
    private Task? _stopTask;

    private Task StopAsync()
    {
        if (_stopTask is { IsCompleted: false })
        {
            AppLog.Write("StopFlow: joining an existing stop operation.");
            return _stopTask;
        }

        _stopTask = StopCoreAsync();
        return _stopTask;
    }

    private async Task StopCoreAsync()
    {
        var c = _capture; var p = _pipeline; var s = _screen; var g = _grabber; var a = _audio;
        _capture = null; _pipeline = null; _screen = null; _grabber = null; _audio = null;
        c?.Dispose();
        foreach (var worker in _additionalCaptures) worker.Dispose();
        _additionalCaptures.Clear();
        if (p != null) await p.DisposeAsync();
        if (s != null) await s.DisposeAsync();
        if (a != null) await a.DisposeAsync();
        g?.Dispose();
        (_ocrDisposable as IDisposable)?.Dispose(); _ocrDisposable = null;
        (_translator as IDisposable)?.Dispose(); _translator = null;
        _speaker?.Stop();
        _screenWindow?.ClearAudioCaption();
        _screenWindow?.ClearAll();
        _loggedBlocks.Clear();
        EngineText.Text = "";
        LastText.Text = "";
        StatusText.Text = "متوقف";
        SetState(false);
        StartButton.IsEnabled = true; StopButton.IsEnabled = false;
        OcrEnabledBox.IsEnabled = true; OcrEngineBox.IsEnabled = true; AudioEnabledBox.IsEnabled = true;
        SelectButton.IsEnabled = OcrEnabledBox.IsChecked == true && !ScreenMode;
        ModeRadios.IsEnabled = OcrEnabledBox.IsChecked == true;
        UpdatePackStatus();
        UpdateAudioModelStatus();
    }

    private bool _closeRequested;
    private bool _allowClose;
    private bool _closeFinalizerQueued;
    private bool _windowClosed;

    protected override void OnClosing(CancelEventArgs e)
    {
        AppLog.Write($"CloseFlow: OnClosing allow={_allowClose}, requested={_closeRequested}, finalizerQueued={_closeFinalizerQueued}.");
        if (_allowClose)
        {
            base.OnClosing(e);
            return;
        }

        // Cancel the current WPF close cycle. Worker shutdown is asynchronous and a second
        // Close() must only be issued from a later dispatcher turn, after this event unwinds.
        e.Cancel = true;
        if (_closeRequested)
        {
            AppLog.Write("CloseFlow: duplicate close request ignored; shutdown is already running.");
            return;
        }

        _closeRequested = true;
        IsEnabled = false; // Prevent a new Start/Stop action while the close sequence drains.
        _watcher.Stop();
        StatusText.Text = "جاري إيقاف الترجمة وإغلاق FLAFYO...";
        AppLog.Write("CloseFlow: stopping capture and translation workers before closing.");
        _ = CloseAfterStopAsync();
    }

    private async Task CloseAfterStopAsync()
    {
        try
        {
            await StopAsync();
            AppLog.Write("CloseFlow: worker shutdown completed.");
        }
        catch (Exception ex)
        {
            AppLog.Write("CloseFlow: worker shutdown failed; continuing with final close. " + ex);
        }

        QueueFinalClose(DispatcherPriority.ApplicationIdle, retry: false);
    }

    private void QueueFinalClose(DispatcherPriority priority, bool retry)
    {
        if (_windowClosed) return;
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            AppLog.Write("CloseFlow: dispatcher is shutting down; final close callback was not queued.");
            return;
        }        if (_closeFinalizerQueued) return;

        _closeFinalizerQueued = true;
        // Do not await an InvokeAsync continuation here. BeginInvoke at ApplicationIdle ensures
        // the first Closing/InternalClose stack has fully returned before Close() is attempted.
        Dispatcher.BeginInvoke(priority, new Action(() =>
        {
            _closeFinalizerQueued = false;
            if (_windowClosed) return;

            _allowClose = true;
            AppLog.Write($"CloseFlow: invoking final Close at dispatcher priority {priority}.");
            try
            {
                Close();
                if (!_windowClosed)
                {
                    _allowClose = false;
                    AppLog.Write("CloseFlow: Close returned without OnClosed; scheduling one SystemIdle retry.");
                    if (!retry) QueueFinalClose(DispatcherPriority.SystemIdle, retry: true);
                }
            }
            catch (Exception ex)
            {
                _allowClose = false;
                AppLog.Write("CloseFlow: final Close threw an exception. " + ex);
                if (!retry) QueueFinalClose(DispatcherPriority.SystemIdle, retry: true);
                else AppLog.Write("CloseFlow: final SystemIdle retry also failed.");
            }
        }));
    }

    protected override void OnClosed(EventArgs e)
    {
        _windowClosed = true;
        _watcher.Stop();
        _remotePlayWatcher.Stop();
        if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); _trayIcon = null; }
        _trayIconImage?.Dispose(); _trayIconImage = null;
        if (WindowState == WindowState.Normal && ActualWidth > 0)
        {
            _settings.WindowWidth = ActualWidth; _settings.WindowHeight = ActualHeight; _settings.Save();
        }
        if (_hwnd != IntPtr.Zero)
        {
            UnregisterHotKey(_hwnd, HotkeyToggle); UnregisterHotKey(_hwnd, HotkeyScan);
            UnregisterHotKey(_hwnd, HotkeyCards); UnregisterHotKey(_hwnd, HotkeySpeak);
        }
        _capture?.Dispose();
        foreach (var worker in _additionalCaptures) worker.Dispose();
        _additionalCaptures.Clear();
        _grabber?.Dispose();
        foreach (var info in _restoreInfos.Values.ToArray())
        {
            try { WindowTools.Restore(info); }
            catch (Exception ex) { AppLog.Write(ex); }
        }
        _restoreInfos.Clear();
        _speaker?.Dispose();
        _overlay?.Close();
        _screenWindow?.Close();
        base.OnClosed(e);
    }
}
