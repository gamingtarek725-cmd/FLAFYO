using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Flafyo.Desktop;

public partial class LocalizationLibraryWindow : System.Windows.Controls.UserControl
{
    public sealed class LibraryEntry
    {
        public string Title { get; init; } = "";
        public string Subtitle { get; init; } = "";
        public string KindLabel { get; init; } = "";
        public string Category { get; init; } = "";
        public string Platform { get; init; } = "";
        public string GameVersion { get; init; } = "";
        public string TranslationVersion { get; init; } = "";
        public string PublishedAt { get; init; } = "";
        public string Info { get; init; } = "";
        public string Install { get; init; } = "";
        public string Notes { get; init; } = "";
        public string SourceUrl { get; init; } = "";
        public string SourceName { get; init; } = "";
        public string CoverUrl { get; init; } = "";
        public bool IsDirectory { get; init; }
    }

    private readonly ObservableCollection<LibraryEntry> _visible = new();
    private readonly System.Collections.Generic.List<LibraryEntry> _remoteCatalog = new();
    private bool _refreshing;
    private string _categoryFilter = "all";
    private readonly LibraryEntry[] _catalog =
    {
        new()
        {
            Title = "Resident Evil 4 (2005)",
            CoverUrl = "https://cdn.akamai.steamstatic.com/steam/apps/254700/library_600x900.jpg",
            Subtitle = "PC · الإصدار المذكور في صفحة المصدر: v1.0",
            Platform = "PC",
            GameVersion = "v1.0",
            KindLabel = "تعريب موثق · مصدر خارجي",
            Category = "تعريبات موثقة",
            Info = "صفحة تعريب منشورة على Ta3reebat. الصفحة تذكر أن التعريب مجاني، وحجمه المنشور 880.90 MB، وتنسب العمل إلى IBRAHIM ALOBAIDI. تحقق من إصدار لعبتك قبل التنزيل.",
            Install = "بحسب صفحة المصدر: 1) نزّل الملف وفك ضغطه. 2) أغلق اللعبة. 3) شغّل أداة التثبيت واضغط تثبيت. 4) إذا لم يعثر المثبّت على اللعبة، اختر مجلدها يدويًا.",
            Notes = "المعلومات وطريقة التثبيت من صفحة المصدر نفسها. لا تشغّل المثبّت إلا بعد التأكد من المصدر وفحص الملف، وأنشئ نسخة احتياطية من ملفات اللعبة.",
            SourceUrl = "https://ta3reebat.com/translations/resident-evil-4-2005/",
            SourceName = "Ta3reebat"
        },
        new()
        {
            Title = "Resident Evil 4 Ultimate HD Edition",
            CoverUrl = "https://cdn.akamai.steamstatic.com/steam/apps/254700/library_600x900.jpg",
            Subtitle = "PC · عدة مشاريع تعريب مدرجة",
            Platform = "PC",
            KindLabel = "دليل تعريبات · روابط أصحاب الأعمال",
            Category = "تعريبات موثقة",
            Info = "يعرض دليل Muarrab أكثر من مشروع لهذه النسخة، مع أسماء المترجمين والمنصات ونوع الترجمة. تختلف الملفات وطريقة التثبيت بين المشاريع.",
            Install = "افتح صفحة اللعبة، واختر مشروع التعريب المناسب، ثم اتبع تعليمات فريق التعريب في صفحة التحميل. لا تستخدم تعليمات مشروع مختلف.",
            Notes = "Muarrab يوجّه إلى صفحات التحميل التابعة لأصحاب التعريبات ولا يعيد رفع الملفات. راجع توافق إصدار اللعبة قبل التثبيت.",
            SourceUrl = "https://muarrab.com/patches/resident-evil-4-ultimate-hd-edition/",
            SourceName = "Muarrab"
        },
        new()
        {
            Title = "Muarrab — دليل شامل للتعريبات",
            Subtitle = "آلاف الألعاب · رسمي ومجتمعي · منصات متعددة",
            Platform = "منصات متعددة",
            KindLabel = "مكتبة خارجية",
            Category = "مكتبات خارجية",
            Info = "دليل يجمع التعريبات الرسمية وتعريبات المجتمع، ويعرض المنصات ونوع الترجمة وروابط أصحاب التعريبات.",
            Install = "ابحث عن اسم لعبتك داخل الدليل. افتح صفحة اللعبة، ثم قسم المنصات والتحميل، واتبع تعليمات فريق التعريب المرتبط.",
            Notes = "توفر التعريب لا يعني أن كل إصدار أو منصة مدعومة. تعريبات المجتمع تختلف جودتها ومصدرها.",
            SourceUrl = "https://muarrab.com/",
            SourceName = "Muarrab",
            IsDirectory = true
        },
        new()
        {
            Title = "Ta3reb — مكتبة التعريبات",
            Subtitle = "PC · PlayStation · Nintendo Switch وغيرها",
            Platform = "PC، PlayStation، Nintendo Switch",
            KindLabel = "مكتبة خارجية",
            Category = "مكتبات خارجية",
            Info = "مكتبة عربية تعرض تعريبات ألعاب متعددة حسب المنصة، ومنها مشاريع للحاسب وأجهزة أخرى.",
            Install = "اختر اللعبة والمنصة داخل الموقع، وافتح صفحة التعريب. اتبع الملاحظات الخاصة برقم الإصدار أو Title ID إن وجدت.",
            Notes = "لا تفترض أن ملف منصة يعمل على منصة أخرى. تحقق من رقم الإصدار والمنصة قبل أي تثبيت.",
            SourceUrl = "https://ta3reb.com/",
            SourceName = "Ta3reb",
            IsDirectory = true
        },
        new()
        {
            Title = "Ta3reebat — تعريبات ألعاب الكمبيوتر",
            Subtitle = "صفحات ألعاب مع خطوات تثبيت",
            KindLabel = "مكتبة خارجية",
            Category = "مكتبات خارجية",
            Info = "موقع يعرض تعريبات PC وصفحات مستقلة للألعاب مع تفاصيل الإصدار وخطوات التثبيت عند توفرها.",
            Install = "ابحث عن اللعبة، واقرأ صفحة التعريب كاملة، ثم استخدم رابط المصدر والتعليمات المنشورة للعبة نفسها.",
            Notes = "قد تتضمن بعض الصفحات أدوات تثبيت. افحص الملفات ولا تتجاوز تحذيرات نظام الحماية لمجرد ظهورها في صفحة التحميل.",
            SourceUrl = "https://ta3reebat.com/",
            SourceName = "Ta3reebat",
            IsDirectory = true
        },
        new()
        {
            Title = "أبو يزن — تعريبات PC وSteam",
            Subtitle = "تعريبات مع صفحات تثبيت وإزالة",
            Platform = "PC، Steam",
            KindLabel = "مكتبة خارجية",
            Category = "مكتبات خارجية",
            Info = "موقع يصف تعريبات PC وSteam، ويذكر أن صفحات الألعاب تتضمن تفاصيل التعريب وأداة التثبيت وخيارات الإزالة.",
            Install = "افتح صفحة اللعبة المحددة واتبع دليلها. تحقق من النسخة المدعومة، وخذ نسخة احتياطية إذا كانت طريقة التثبيت تستبدل ملفات.",
            Notes = "استخدم صفحة اللعبة ذاتها لتأكيد التوافق، ولا تفترض أن المثبّت يدعم كل نسخ المتاجر.",
            SourceUrl = "https://www.keys25.com/",
            SourceName = "أبو يزن",
            IsDirectory = true