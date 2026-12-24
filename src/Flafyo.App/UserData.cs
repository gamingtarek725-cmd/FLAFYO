using System.IO;
using System.Text.Json;

namespace Flafyo.Desktop;

/// <summary>Per-user files in %LOCALAPPDATA%\FLAFYO (editable without admin rights, survives updates).</summary>
internal static class UserData
{
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FLAFYO");
    public static string DictionaryFile => Path.Combine(Dir, "dictionary.txt");
    public static string IdiomsFile => Path.Combine(Dir, "idioms.txt");
    public static string MasculineFile => Path.Combine(Dir, "masculine.txt");
    public static string ErrorLog => Path.Combine(Dir, "error.log");
    public static string OcrLog => Path.Combine(Dir, "ocr-diagnostics.log");
    public static string HistoryFile => Path.Combine(Dir, "history.txt");
    public static string SettingsFile => Path.Combine(Dir, "settings.json");
    public static string AudioModelFile => Path.Combine(Dir, "models", "whisper", "ggml-base.bin");

    public static void EnsureTemplates()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            if (!File.Exists(DictionaryFile))
                File.WriteAllText(DictionaryFile,
                    "# قاموس الألعاب: كل سطر بالشكل  كلمة_إنجليزي = الترجمة\n# مثال:\n# Reload = إعادة التلقيم\n", System.Text.Encoding.UTF8);
            if (!File.Exists(IdiomsFile))
                File.WriteAllText(IdiomsFile,
                    "# الاصطلاحات: اكتب العبارة الإنجليزي = معناها بإنجليزي بسيط (بتتبدل قبل الترجمة)\n" +
                    "# النجمة * تعني كلمة واحدة وتتكرر في الناحية التانية. الشرطة المائلة / للبدائل.\n" +
                    "# مثال:\n# get/got round * = persuade *\n# kick the bucket = die\n", System.Text.Encoding.UTF8);
            if (!File.Exists(MasculineFile))
                File.WriteAllText(MasculineFile,
                    "# تحويل صيغة المؤنث للمذكر: المؤنث = المذكر (بتتضاف لقائمة البرنامج الجاهزة)\n# مثال:\n# اجلسي = اجلس\n", System.Text.Encoding.UTF8);
        }
        catch { /* never block the app because of files */ }
    }
}

public sealed class AppSettings
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public List<CaptureRegionSettings> CaptureRegions { get; set; } = new();
    public int SpeedIndex { get; set; } = 1;
    public int TextSizeIndex { get; set; } = 1;
    public int PackIndex { get; set; } = 0;
    public bool Masculine { get; set; } = true;
    public bool TranslateBrands { get; set; } = false;
    public bool Precise { get; set; } = false;
    public bool HighAccuracyOcr { get; set; } = true;
    public int OcrEngineIndex { get; set; } = 0; // 0 = Windows OCR (safe default), 1 = PP-OCRv5, 2 = PP-OCRv6 small (experimental).
    public bool OcrTranslation { get; set; } = true;
    public bool AudioTranslation { get; set; } = false;
    public OverlayStyle Style { get; set; } = new();
    public int ModeIndex { get; set; }                     // 0 = one text region, 1 = whole screen
    public int CaptureIndex { get; set; }                  // 0 = normal, 1 = advanced (DXGI) for fullscreen games
    public bool Continuous { get; set; } = true;
    public string GameFolder { get; set; } = "";
    public int MonitorIndex { get; set; }
    public bool Speak { get; set; }
    public bool AutoProfile { get; set; } = true;
    public List<string> Glossaries { get; set; } = new();
    public int AiProviderIndex { get; set; }
    public string AiApiKey { get; set; } = "";
    public string AiModel { get; set; } = "";
    public string AiBaseUrl { get; set; } = "";
    public bool UseAiApi { get; set; }
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public string UiLanguage { get; set; } = "ar";
    // Translation language pair. Existing settings files safely receive these defaults.
    public string SourceLanguage { get; set; } = "en";
    public string TargetLanguage { get; set; } = "ar";
    public bool PlayStationRemotePlayMode { get; set; }

    public static AppSettings Load() => LoadFrom(UserData.SettingsFile);

    internal static AppSettings LoadFrom(string path)
    {
        if (TryLoad(path, out var settings))
            return settings;

        var backupPath = path + ".bak";
        if (TryLoad(backupPath, out settings))
        {
            // Recover the last known-good settings file after an interrupted or malformed write.
            try
            {
                Flafyo.Core.AtomicFile.WriteAllText(path, File.ReadAllText(backupPath));
            }
            catch { }
            return settings;
        }

        return new AppSettings();
    }

    private static bool TryLoad(string path, out AppSettings settings)
    {
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
                if (loaded != null)
                {
                    // Older or hand-edited JSON can explicitly contain null for
                    // properties whose initializers normally supply defaults.
                    loaded.Style ??= new OverlayStyle();
                    loaded.Glossaries ??= new List<string>();
                    loaded.CaptureRegions ??= new List<CaptureRegionSettings>();
                    if (loaded.CaptureRegions.Count == 0 && loaded.Width >= 20 && loaded.Height >= 10)
                        loaded.CaptureRegions.Add(CaptureRegionSettings.From(new System.Drawing.Rectangle(loaded.X, loaded.Y, loaded.Width, loaded.Height)));
                    loaded.CaptureRegions = loaded.CaptureRegions.Where(region => region.IsValid).Take(8).ToList();
                    settings = loaded;
                    return true;
                }
            }
        }
        catch { }

        settings = new AppSettings();
        return false;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(UserData.Dir);
            Flafyo.Core.AtomicFile.WriteAllText(
                UserData.SettingsFile,
                JsonSerializer.Serialize(this),
                keepBackup: File.Exists(UserData.SettingsFile));
        }
        catch { }
    }
}

public sealed class CaptureRegionSettings
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool IsValid => Width is >= 20 and <= 32768 && Height is >= 10 and <= 32768 && X is >= -32768 and <= 32768 && Y is >= -32768 and <= 32768;
    public System.Drawing.Rectangle ToRectangle() => new(X, Y, Width, Height);
    public static CaptureRegionSettings From(System.Drawing.Rectangle r) => new() { X = r.X, Y = r.Y, Width = r.Width, Height = r.Height };
}

/// <summary>How the translation strip looks and where it appears (saved in settings.json).</summary>
public sealed class OverlayStyle
{
    public string FontFamily { get; set; } = "Segoe UI";
    public double FontSize { get; set; } = 22;
    public bool Bold { get; set; }
    public string TextColor { get; set; } = "#FFFFFF";
    public string BackColor { get; set; } = "#101018";
    public int BackOpacity { get; set; } = 90;            // percent
    public bool Border { get; set; } = true;
    public string BorderColor { get; set; } = "#00D9A5";
    public int Align { get; set; }                         // 0 = start (right for Arabic), 1 = center, 2 = end (left)
    public bool Shadow { get; set; } = true;
    public int OverlayMode { get; set; }                   // 0 = above the text region, 1 = below it, 2 = fixed area chosen by the user
    public int AreaX { get; set; }
    public int AreaY { get; set; }
    public int AreaW { get; set; }
    public int AreaH { get; set; }
    public int AutoWidthPx { get; set; }                   // 0 = same width as the text region
    public int AutoHideSeconds { get; set; }               // 0 = stays until the text changes
    public bool ShowOriginal { get; set; }
    public bool IslandEnabled { get; set; } = true;
    public bool IslandShowToggleButton { get; set; } = true;
    public double IslandCollapseSeconds { get; set; } = 4.5;
    // whole-screen mode: titles/headings get their own look
    public string HeadingTextColor { get; set; } = "#FFC857";
    public string SpeakerTextColor { get; set; } = "#4DE1FF"; // speaker names are visually distinct from Arabic dialogue
    public int HeadingScalePercent { get; set; } = 130;
    public bool HeadingBold { get; set; } = true;
    public bool AutoFit { get; set; } = true;              // font size follows the size of the original text

    public void CopyFrom(OverlayStyle o)
    {
        FontFamily = o.FontFamily; FontSize = o.FontSize; Bold = o.Bold; TextColor = o.TextColor; BackColor = o.BackColor;
        BackOpacity = o.BackOpacity; Border = o.Border; BorderColor = o.BorderColor; Align = o.Align; Shadow = o.Shadow;
        OverlayMode = o.OverlayMode; AreaX = o.AreaX; AreaY = o.AreaY; AreaW = o.AreaW; AreaH = o.AreaH;
        AutoWidthPx = o.AutoWidthPx; AutoHideSeconds = o.AutoHideSeconds; ShowOriginal = o.ShowOriginal;
        HeadingTextColor = o.HeadingTextColor; SpeakerTextColor = o.SpeakerTextColor; HeadingScalePercent = o.HeadingScalePercent; HeadingBold = o.HeadingBold; AutoFit = o.AutoFit;
    }
}

