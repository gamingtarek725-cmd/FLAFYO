using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Flafyo.Desktop;

public partial class ModsLibraryWindow : System.Windows.Controls.UserControl
{
    public sealed class ModEntry
    {
        public string Title { get; init; } = "";
        public string Game { get; init; } = "";
        public string Platform { get; init; } = "";
        public string Category { get; init; } = "";
        public string SourceName { get; init; } = "";
        public string SourceUrl { get; init; } = "";
        public string Version { get; init; } = "";
        public string Summary { get; init; } = "";
        public string InstallMethod { get; init; } = "";
        public string SafetyNotes { get; init; } = "";
        public string CoverUrl { get; init; } = "";
        public long? DownloadCount { get; init; }
    }

    private readonly ObservableCollection<ModEntry> _visible = new();
    private readonly System.Collections.Generic.List<ModEntry> _remoteCatalog = new();
    private bool _refreshing;
    private bool _uiReady;
    private bool _updatingFilters;
    private string _platformFilter = "all";
    private string _gameFilter = "all";
    private string _sortFilter = "default";

    public ModsLibraryWindow()
    {
        InitializeComponent();
        EntriesList.ItemsSource = _visible;
        _uiReady = true;
        RefreshList();
        Loaded += async (_, _) => await InitializeCatalogAsync();
    }

    private async Task InitializeCatalogAsync()
    {
        // Read and deserialize the on-disk catalog away from the WPF UI thread.
        // The built-in entries are already visible; cached and remote entries are layered in afterward.
        var cached = await Task.Run(ModsCatalogService.LoadCache);
        ApplyCatalog(cached);
        await RefreshCatalogAsync();
    }

    private async void RefreshLibrary_Click(object sender, RoutedEventArgs e) => await RefreshCatalogAsync();

    private void BrowseGames_Click(object sender, RoutedEventArgs e)
    {
        var games = _remoteCatalog
            .GroupBy(x => x.Game, StringComparer.OrdinalIgnoreCase)
            .Where(g => !string.IsNullOrWhiteSpace(g.Key))
            .Select(g => new GameCard(g.Key, g.Count(), g.Select(x => x.CoverUrl).FirstOrDefault(url => !string.IsNullOrWhiteSpace(url)) ?? ""))
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var dialog = new GamesBrowserDialog(games, gameName =>
        {
            _gameFilter = gameName;
            if (GameFilter != null)
            {
                var option = GameFilter.Items.OfType<ComboBoxItem>()
                    .FirstOrDefault(item => string.Equals(item.Tag?.ToString(), gameName, StringComparison.OrdinalIgnoreCase));
                if (option == null)
                {
                    option = new ComboBoxItem { Content = gameName, Tag = gameName };
                    GameFilter.Items.Add(option);
                }
                GameFilter.SelectedItem = option;
            }

            var gameMods = _remoteCatalog
                .Where(x => string.Equals(x.Game, gameName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            new GameModsDialog(gameName, gameMods) { Owner = Window.GetWindow(this) }.ShowDialog();
        }) { Owner = Window.GetWindow(this) };
        dialog.ShowDialog();
    }

    public sealed record GameCard(string Name, int ModCount, string CoverUrl);

    private async Task RefreshCatalogAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        RefreshButton.IsEnabled = false;
        UpdateStatus.Text = "جارٍ تحديث فهرس مصادر المودات...";
        try
        {
            var catalog = await ModsCatalogService.FetchAsync();