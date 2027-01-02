using System.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace SahaRehberi;

public partial class MainWindow : Window
{
    private const string UpdateButtonLabel = "Denetle ve güncelle";
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
    private static readonly TimeZoneInfo Turkey = TimeZoneInfo.FindSystemTimeZoneById("Turkey Standard Time");

    private sealed record ReportCategory(string Name, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record ArticleLine(string Marker, string Text, bool IsStep)
    {
        public static ArticleLine FromText(string text)
        {
            var separator = text.IndexOf(". ", StringComparison.Ordinal);
            return separator is > 0 and < 4 && int.TryParse(text.AsSpan(0, separator), out _)
                ? new ArticleLine(text[..separator], text[(separator + 2)..], true)
                : new ArticleLine("•", text, false);
        }
    }

    private readonly Guide _guide;
    private readonly SearchIndex _index;
    private readonly string _state;
    private readonly Dictionary<string, Button> _navigation = new(StringComparer.Ordinal);
    private readonly string[] _versions;
    private readonly string[] _questKinds;
    private readonly string[] _questRegions;
    private readonly string[] _farmRegions;
    private readonly AuditItem[] _releaseNotes;
    private readonly HashSet<string> _bookmarks;
    private AuditReport? _report;
    private CancellationTokenSource? _check;
    private CancellationTokenSource? _dungeonWatch;
    private Forms.NotifyIcon? _dungeonTray;
    private readonly CancellationTokenSource _windowLifetime = new();
    private int _versionIndex;
    private int _questKindIndex;
    private int _questRegionIndex;
    private int _farmRegionIndex;
    private string _category = "";
    private bool _savedOnly;
    private string _gameFolder;
    private bool _initialized;

    internal MainWindow(Guide guide, string? state = null)
    {
        _guide = guide;
        _index = new SearchIndex(guide.Entries);
        _state = state ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SahaRehberi");
        _versions = guide.Entries.Select(entry => entry.Version).Distinct()
            .OrderByDescending(Version.Parse).Prepend("").ToArray();
        _questKinds = guide.Entries.Select(entry => entry.QuestKind).OfType<string>()
            .Distinct().Order().Prepend("").ToArray();
        _questRegions = guide.Entries.Select(entry => entry.Region).OfType<string>()
            .Append("Unova").Distinct().Order().Prepend("").ToArray();
        _farmRegions = guide.Entries.Where(entry => entry.Category == "Region Farm")
            .Select(entry => entry.Region).OfType<string>().Distinct().Order().Prepend("").ToArray();
        _bookmarks = new HashSet<string>(Read<string[]>("bookmarks.json") ?? [], StringComparer.Ordinal);
        _bookmarks.IntersectWith(guide.Entries.Select(entry => entry.Id));
        _gameFolder = Read<string>("folder.json") ?? Audit.Detect();
        _report = Read<AuditReport>("audit.json");
        if (_report?.Reference != guide.Baseline.Version) _report = null;
        _releaseNotes = guide.Releases.SelectMany(release =>
            release.Notes.Select(note =>
            {
                var parts = note.Split(" · ", 2);
                return new AuditItem(parts.Length == 2 ? parts[0] : "Yayın notları",
                    $"{release.Version} · Yama {release.Patch}", parts[^1]);
            })).ToArray();

        InitializeComponent();
        DungeonWatchEnabled.IsChecked = Read<bool?>("dungeon-watch-enabled.json") ?? true;
        if (Read<DungeonNotice>("dungeon-notice.json") is { Announcement.Entrances.Length: > 0 } lastNotice)
            ShowDungeonNotice(lastNotice, notify: false);
        if (state is null) Loaded += (_, _) => RefreshDungeonWatch();
        DungeonDate.Text = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, NewYork)
            .ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        BuildNavigation();
        ReferenceVersion.Text = $"Oyun verisi · {guide.Baseline.Version}";
        TopBadge.Text = $"{guide.Entries.Length} kayıt";
        Footer.Text = "Rehber çevrimdışı kullanılabilir.";
        ReleaseStatus.Text = $"Saha Rehberi · {AppUpdates.Current}";
        ReleaseDetail.Text = "Denetle ve güncelle, yeni rehber sürümü varsa otomatik kurar.";
        string reportId = $"update-report-{guide.Baseline.Version}";
        PatchReportButton.Tag = reportId;
        PatchReportButton.Visibility = guide.Entries.Any(entry => entry.Id == reportId)
            ? Visibility.Visible : Visibility.Collapsed;
        _initialized = true;
        RefreshLibrary();
        RefreshUpdate();
        PreviewKeyDown += Keyboard;
        Closed += (_, _) =>
        {
            _check?.Cancel();
            _windowLifetime.Cancel();
            _dungeonTray?.Dispose();
            _windowLifetime.Dispose();
        };
    }

    private void BuildNavigation()
    {
        foreach (var category in _guide.Entries.Select(entry => entry.Category).Distinct().Where(category => category != "Görevler")
                     .Order(StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"), false)))
        {
            var button = new Button
            {
                Content = category,
                Style = (Style)FindResource("NavButton")
            };
            button.Click += (_, _) => ShowLibrary(category);
            CategoryNav.Children.Add(button);
            _navigation[category] = button;
        }
        SyncNavigation();
    }

    private void SyncNavigation()
    {
        var selected = new SolidColorBrush(Color.FromRgb(28, 55, 66));
        var selectedEdge = new SolidColorBrush(Color.FromRgb(59, 108, 117));
        foreach (var (category, button) in _navigation)
        {
            bool current = Library.Visibility == Visibility.Visible && !_savedOnly && category == _category;
            button.Background = current ? selected : Brushes.Transparent;
            button.BorderBrush = current ? selectedEdge : Brushes.Transparent;
        }
        AuditNav.Background = Updates.Visibility == Visibility.Visible ? selected : Brushes.Transparent;
        AuditNav.BorderBrush = Updates.Visibility == Visibility.Visible ? selectedEdge : Brushes.Transparent;
        bool home = Library.Visibility == Visibility.Visible && !_savedOnly && _category.Length == 0;
        bool saved = Library.Visibility == Visibility.Visible && _savedOnly;
        HomeNav.Background = home ? selected : Brushes.Transparent;
        HomeNav.BorderBrush = home ? selectedEdge : Brushes.Transparent;
        SavedNav.Background = saved ? selected : Brushes.Transparent;
        SavedNav.BorderBrush = saved ? selectedEdge : Brushes.Transparent;
        bool quests = Library.Visibility == Visibility.Visible && !_savedOnly && _category == "Görevler";
        QuestNav.Background = quests ? selected : Brushes.Transparent;
        QuestNav.BorderBrush = quests ? selectedEdge : Brushes.Transparent;
        SavedLabel.Text = _bookmarks.Count == 0 ? "Kaydedilenler" : $"Kaydedilenler · {_bookmarks.Count}";
    }

    private void HomeNav_Click(object sender, RoutedEventArgs e)
    {
        ResetSearch();
        Results.SelectedIndex = -1;
        ShowLibrary("");
    }

    private void SavedNav_Click(object sender, RoutedEventArgs e)
    {
        ResetSearch();
        ShowLibrary("", savedOnly: true);
    }

    private void QuestNav_Click(object sender, RoutedEventArgs e)
    {
        ResetSearch();
        ShowLibrary("Görevler");
    }

    private void EntryLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id }) OpenEntry(id);
    }

    private void OpenEntry(string id)
    {
        var entry = _guide.Entries.FirstOrDefault(item => item.Id == id);
        if (entry is null) return;
        ResetSearch();
        ShowLibrary(entry.Category);
        Results.SelectedItem = entry;
        Results.ScrollIntoView(entry);
    }

    private void ResetSearch()
    {
        Search.Clear();
        SelectVersion(0);
    }

    private void ShowLibrary(string category, bool savedOnly = false)
    {
        _category = category;
        _savedOnly = savedOnly;
        Library.Visibility = Visibility.Visible;
        Updates.Visibility = Visibility.Collapsed;
        PageTitle.Text = savedOnly ? "Kaydedilenler" : category.Length == 0 ? "Rehber kütüphanesi" : category;
        PageDescription.Text = savedOnly ? "Daha sonra açmak için kaydettiğin rehber kayıtları."
            : category == "Görevler" ? "Görevlerin başlangıç noktaları, tamamlanma adımları ve ödülleri."
            : category == "Region Farm" ? "Para ve nadir Pokémon avı için bölge rotaları."
            : "PokémonMMO Godot · Mekanikler, konumlar ve farm rotaları";
        TopBadge.Text = $"{_guide.Entries.Length} kayıt";
        HeaderUpdates.Visibility = Visibility.Visible;
        Footer.Text = "Rehber çevrimdışı kullanılabilir.";
        SyncNavigation();
        RefreshLibrary();
    }

    private void AuditPage_Click(object sender, RoutedEventArgs e) => ShowUpdates();

    private void ShowUpdates()
    {
        Library.Visibility = Visibility.Collapsed;
        Updates.Visibility = Visibility.Visible;
        PageTitle.Text = "Güncelleme denetimi";
        PageDescription.Text = "Oyun kurulumunu PokémonMMO sunucusuyla, rehberini GitHub yayınıyla karşılaştır.";
        TopBadge.Text = $"Oyun verisi {_guide.Baseline.Version}";
        HeaderUpdates.Visibility = Visibility.Collapsed;
        Footer.Text = "Denetim zamanı ve yayın derlemesi kaydedilen raporda yer alır.";
        SyncNavigation();
        RefreshUpdate();
    }

    private void Launcher_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string launcher = Audit.Launcher(_gameFolder);
            if (!File.Exists(launcher))
            {
                Footer.Text = "Başlatıcı bulunamadı. PokémonMMO.exe’nin bulunduğu klasörü seç.";
                return;
            }
            Process.Start(new ProcessStartInfo(launcher)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(launcher)!
            });
            Footer.Text = "PokémonMMO’nun güncellemeleri başlatıcıda yönetilir.";
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException or ArgumentException)
        {
            Footer.Text = $"Oyun başlatıcısı açılamadı. {error.Message}";
        }
    }

    private void ShowRelease(AppRelease release)
    {
        ReleaseDetail.Text = release.IsNewer
            ? $"GitHub’da yeni rehber sürümü var · {release.Version}"
            : release.Version == AppUpdates.Current ? $"Rehber güncel · GitHub {release.Version}"
            : $"GitHub’da yayımlanan son sürüm {release.Version}. Bu EXE daha yeni.";
    }

    private async Task<bool> CheckReleases(bool install, CancellationToken token)
    {
        ReleaseDetail.Text = "GitHub sürümü denetleniyor.";
        try
        {
            var release = await AppUpdates.GetLatest(token);
            ShowRelease(release);
            if (!install || !release.IsNewer) return false;
            var progress = new Progress<int>(percent => ReleaseDetail.Text = percent < 100
                ? $"Rehber {release.Version} indiriliyor · %{percent}"
                : "İndirilen EXE doğrulanıyor.");
            ReleaseDetail.Text = $"Rehber {release.Version} indiriliyor.";
            await UpdateInstall.DownloadAndStart(release, progress, token);
            ReleaseDetail.Text = "Yeni sürüm kuruluyor. Rehber yeniden açılacak.";
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            ReleaseDetail.Text = "Rehber güncellemesi iptal edildi.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or HttpRequestException
            or InvalidDataException or JsonException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            ReleaseDetail.Text = "Güncelleme tamamlanamadı. " + error.Message;
        }
        return false;
    }

    internal void ShowUpdateResult(bool success, string detail)
    {
        ShowUpdates();
        ReleaseDetail.Text = success
            ? $"Rehber {AppUpdates.Current} sürümüne güncellendi."
            : "Önceki rehber yeniden açıldı. " + detail;
    }

    private void RefreshLibrary()
    {
        if (!_initialized) return;
        var query = Search.Text.Trim();
        var version = _versions[_versionIndex];
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearSearch.Visibility = Search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        bool featured = !_savedOnly && query.Length == 0 && version.Length == 0 && _category.Length == 0;
        RouteShelf.Visibility = featured ? Visibility.Visible : Visibility.Collapsed;
        bool quests = _category == "Görevler" && !_savedOnly;
        bool farm = _category == "Region Farm" && !_savedOnly;
        QuestFilters.Visibility = quests ? Visibility.Visible : Visibility.Collapsed;
        FarmFilters.Visibility = farm ? Visibility.Visible : Visibility.Collapsed;
        var entries = featured
            ? _guide.Featured.Select(id => _guide.Entries.First(entry => entry.Id == id)).ToArray()
            : _index.Find(query, _category, version, permittedIds: _savedOnly ? _bookmarks : null,
                questKind: quests ? _questKinds[_questKindIndex] : "",
                region: farm ? _farmRegions[_farmRegionIndex] : quests ? _questRegions[_questRegionIndex] : "");
        var previous = (Results.SelectedItem as Entry)?.Id;
        Results.ItemsSource = entries;
        ResultsHeading.Text = featured ? "Sık başvurulan konular" : query.Length > 0 ? "Arama sonuçları" : "Kayıtlar";
        ResultCount.Text = featured ? $"{entries.Count} konu" : $"{entries.Count} sonuç";
        EmptyResults.Text = _savedOnly && _bookmarks.Count == 0
            ? "Bir rehber kaydını aç ve Kaydet düğmesine bas."
            : "Eşleşme bulunamadı. Arama sözcüğünü veya sürüm filtresini değiştir.";
        EmptyResults.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Results.SelectedItem = entries.FirstOrDefault(entry => entry.Id == previous) ?? entries.FirstOrDefault();
        if (Results.SelectedIndex == 0)
        {
            Results.ApplyTemplate();
            if (Results.Template.FindName("ResultScroll", Results) is ScrollViewer scroll) scroll.ScrollToHome();
        }
        else if (Results.SelectedItem is Entry selected) Results.ScrollIntoView(selected);
        SetArticle(Results.SelectedItem as Entry);
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => RefreshLibrary();

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        Search.Clear();
        Search.Focus();
    }

    private void VersionFilter_Click(object sender, RoutedEventArgs e)
        => OpenChoices(VersionFilter, _versions, "Tüm sürümler", _versionIndex, SelectVersion);

    private void QuestKind_Click(object sender, RoutedEventArgs e)
        => OpenChoices(QuestKindFilter, _questKinds, "Tüm görev türleri", _questKindIndex, SelectQuestKind);

    private void QuestRegion_Click(object sender, RoutedEventArgs e)
        => OpenChoices(QuestRegionFilter, _questRegions, "Tüm bölgeler", _questRegionIndex, SelectQuestRegion);

    private void FarmRegion_Click(object sender, RoutedEventArgs e)
        => OpenChoices(FarmRegionFilter, _farmRegions, "Tüm bölgeler", _farmRegionIndex, SelectFarmRegion);

    private void OpenChoices(Button button, string[] options, string defaultLabel, int selected, Action<int> choose)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = button,
            Background = new SolidColorBrush(Color.FromRgb(24, 37, 55)),
            Foreground = Foreground,
            BorderBrush = (Brush)FindResource("Edge")
        };
        for (int index = 0; index < options.Length; index++)
        {
            int choice = index;
            var item = new MenuItem
            {
                Header = index == 0 ? defaultLabel : options[index],
                Foreground = Foreground,
                IsCheckable = true,
                IsChecked = index == selected
            };
            item.Click += (_, _) => choose(choice);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void SelectQuestKind(int choice)
    {
        _questKindIndex = choice;
        QuestKindFilter.Content = choice == 0 ? "Tüm görev türleri" : _questKinds[choice];
        RefreshLibrary();
    }

    private void SelectQuestRegion(int choice)
    {
        _questRegionIndex = choice;
        QuestRegionFilter.Content = choice == 0 ? "Tüm bölgeler" : _questRegions[choice];
        RefreshLibrary();
    }

    private void SelectFarmRegion(int choice)
    {
        _farmRegionIndex = choice;
        FarmRegionFilter.Content = choice == 0 ? "Tüm bölgeler" : _farmRegions[choice];
        RefreshLibrary();
    }

    private void SelectVersion(int choice)
    {
        _versionIndex = choice;
        VersionFilter.Content = choice == 0 ? "Tüm sürümler" : $"Sürüm {_versions[choice]}";
        RefreshLibrary();
    }

    private void Results_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initialized) SetArticle(Results.SelectedItem as Entry);
    }

    private void SetArticle(Entry? entry)
    {
        CopyEntry.IsEnabled = entry is not null;
        BookmarkEntry.IsEnabled = entry is not null;
        UpdateBookmarkButton(entry);
        ArticleMeta.Text = entry is null ? "" : entry.QuestKind is null
            ? $"{entry.Category}  /  {entry.Version}"
            : $"{entry.QuestKind}  /  {entry.Region}";
        ArticleTitle.Text = entry?.Title ?? "Kayıt seç";
        ArticleLead.Visibility = entry is null ? Visibility.Collapsed : Visibility.Visible;
        ArticleSummary.Text = entry?.Summary ?? "";
        DungeonClock.Visibility = entry?.Id == "dungeon-scout-schedule" ? Visibility.Visible : Visibility.Collapsed;
        DungeonWatchPanel.Visibility = DungeonClock.Visibility;
        ArticleBody.ItemsSource = entry?.Details.Select(ArticleLine.FromText).ToArray();
        ArticleSource.Text = entry is null ? "" : $"Kaynak · {entry.Source}";
        ArticleScroll.ScrollToTop();
    }

    private void DungeonWatch_Click(object sender, RoutedEventArgs e)
    {
        Write("dungeon-watch-enabled.json", DungeonWatchEnabled.IsChecked == true);
        RefreshDungeonWatch();
    }

    private void RefreshDungeonWatch()
    {
        _dungeonWatch?.Cancel();
        _dungeonWatch = null;
        DungeonWatchStatus.ToolTip = null;
        if (DungeonWatchEnabled.IsChecked != true)
        {
            DungeonWatchStatus.Text = "Dungeon bildirimleri kapalı.";
            if (_dungeonTray is not null) _dungeonTray.Visible = false;
            return;
        }

        DungeonWatchStatus.Text = "Oyun penceresi bekleniyor.";
        var watch = CancellationTokenSource.CreateLinkedTokenSource(_windowLifetime.Token);
        _dungeonWatch = watch;
        _ = ObserveDungeon(watch, _gameFolder);
    }

    private async Task ObserveDungeon(CancellationTokenSource watch, string folder)
    {
        var token = watch.Token;
        var progress = new Progress<DungeonWatchUpdate>(update =>
        {
            if (_dungeonWatch != watch || token.IsCancellationRequested) return;
            DungeonWatchStatus.Text = update.Status;
            if (update.Notice is not { } notice) return;
            Write("dungeon-notice.json", notice);
            ShowDungeonNotice(notice, notify: true);
        });

        try
        {
            await Task.Run(() => DungeonWatcher.Run(folder, _state, progress, token), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception
            or Tesseract.TesseractException or TypeInitializationException or DllNotFoundException
            or InvalidOperationException or ArgumentException)
        {
            if (_dungeonWatch == watch && !token.IsCancellationRequested)
            {
                DungeonWatchStatus.Text = "Dungeon duyurusu izlenemedi. İzlemeyi kapatıp yeniden açabilirsin.";
                DungeonWatchStatus.ToolTip = error.Message;
            }
        }
        finally
        {
            if (_dungeonWatch == watch) _dungeonWatch = null;
            watch.Dispose();
        }
    }

    private void ShowDungeonNotice(DungeonNotice notice, bool notify)
    {
        DungeonWatchTitle.Text = $"Son duyuru · {notice.Announcement.Title}";
        DungeonWatchLocations.Text = notice.Announcement.Locations;
        var local = TimeZoneInfo.ConvertTime(notice.DetectedAt, Turkey);
        DungeonWatchTime.Text = $"Duyurulan süre {notice.Announcement.Minutes} dk · Okundu {local:dd.MM.yyyy HH:mm} TSİ";
        if (!notify) return;

        if (_dungeonTray is null)
        {
            _dungeonTray = new Forms.NotifyIcon
            {
                Icon = System.Drawing.SystemIcons.Information,
                Text = "PokémonMMO Dungeon bildirimleri"
            };
            _dungeonTray.BalloonTipClicked += (_, _) => OpenDungeonFromTray();
            _dungeonTray.DoubleClick += (_, _) => OpenDungeonFromTray();
        }

        _dungeonTray.Visible = true;
        _dungeonTray.ShowBalloonTip(10000, "Event Dungeon açıldı", notice.Announcement.Locations, Forms.ToolTipIcon.Info);
    }

    private void OpenDungeonFromTray()
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            OpenEntry("dungeon-scout-schedule");
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        });
    }

    private void DungeonConvert_Click(object sender, RoutedEventArgs e)
    {
        if (!DateOnly.TryParseExact(DungeonDate.Text.Trim(), "dd.MM.yyyy", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date)
            || !TimeOnly.TryParseExact(DungeonTime.Text.Trim(), ["H:mm", "HH:mm", "h:mm tt", "hh:mm tt"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            DungeonClockResult.Text = "Tarihi GG.AA.YYYY, saati 18:00 veya 6:00 PM biçiminde gir.";
            return;
        }

        DateTime local = date.ToDateTime(time);
        if (NewYork.IsInvalidTime(local))
        {
            DungeonClockResult.Text = "Yaz saatine geçiş nedeniyle bu saat New York’ta oluşmuyor.";
            return;
        }

        try
        {
            TimeSpan[] offsets = NewYork.IsAmbiguousTime(local) ? NewYork.GetAmbiguousTimeOffsets(local) : [NewYork.GetUtcOffset(local)];
            var times = offsets.Select(offset => TimeZoneInfo.ConvertTime(new DateTimeOffset(local, offset), Turkey))
                .Order().Select(value => value.ToString("dd.MM.yyyy · HH:mm", CultureInfo.InvariantCulture) + " TSİ");
            DungeonClockResult.Text = offsets.Length == 1 ? times.Single() : "Yaz saati değişimindeki iki karşılık · " + string.Join(" / ", times);
        }
        catch (ArgumentOutOfRangeException)
        {
            DungeonClockResult.Text = "Bu tarih saat dönüşümü aralığının dışında.";
        }
    }

    private void UpdateBookmarkButton(Entry? entry)
    {
        bool saved = entry is not null && _bookmarks.Contains(entry.Id);
        BookmarkEntry.Content = saved ? "★ Kaydedildi" : "☆ Kaydet";
        BookmarkEntry.Foreground = saved ? (Brush)FindResource("Gold") : Foreground;
        AutomationProperties.SetName(BookmarkEntry, saved ? "Kaydı yer imlerinden çıkar" : "Rehber kaydını kaydet");
    }

    private void BookmarkEntry_Click(object sender, RoutedEventArgs e)
    {
        if (Results.SelectedItem is not Entry entry) return;
        bool added = _bookmarks.Add(entry.Id);
        if (!added) _bookmarks.Remove(entry.Id);
        Footer.Text = added ? "Rehber kaydı Kaydedilenler’e eklendi." : "Rehber kaydı Kaydedilenler’den çıkarıldı.";
        Write("bookmarks.json", _bookmarks.Order(StringComparer.Ordinal).ToArray());
        SyncNavigation();
        if (_savedOnly) RefreshLibrary();
        else UpdateBookmarkButton(entry);
    }

    private void CopyEntry_Click(object sender, RoutedEventArgs e)
    {
        if (Results.SelectedItem is not Entry entry) return;
        var record = string.Join(Environment.NewLine,
            entry.Details.Prepend(entry.Summary).Prepend(entry.Title).Append($"Kaynak · {entry.Source}"));
        try
        {
            Clipboard.SetText(record);
            Footer.Text = "Rehber kaydı panoya kopyalandı.";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            Footer.Text = "Panoya erişilemedi.";
        }
    }

    private void Keyboard(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && KeyboardModifiers() == ModifierKeys.Control)
        {
            ShowLibrary("");
            Search.Focus();
            Search.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && Search.IsKeyboardFocusWithin)
        {
            Search.Clear();
            e.Handled = true;
        }
        else if (e.Key is Key.Down or Key.Enter && Search.IsKeyboardFocusWithin && Results.SelectedItem is Entry entry)
        {
            Results.ScrollIntoView(entry);
            Results.UpdateLayout();
            (Results.ItemContainerGenerator.ContainerFromItem(entry) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
    }

    private static ModifierKeys KeyboardModifiers() => System.Windows.Input.Keyboard.Modifiers;

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "PokémonMMO veya game klasörünü seç" };
        if (Directory.Exists(_gameFolder)) picker.InitialDirectory = _gameFolder;
        if (picker.ShowDialog(this) != true) return;
        _gameFolder = picker.FolderName;
        _report = null;
        Write("audit.json", _report);
        Write("folder.json", _gameFolder);
        RefreshUpdate();
        RefreshDungeonWatch();
    }

    private async void Check_Click(object sender, RoutedEventArgs e)
        => await CheckAllUpdates();

    private async Task CheckAllUpdates(bool install = true)
    {
        if (_check is not null)
        {
            _check.Cancel();
            return;
        }

        using var check = CancellationTokenSource.CreateLinkedTokenSource(_windowLifetime.Token);
        using var gameCheck = CancellationTokenSource.CreateLinkedTokenSource(check.Token);
        gameCheck.CancelAfter(TimeSpan.FromSeconds(45));
        _check = check;
        CheckButton.Content = "İptal et";
        try
        {
            var game = CheckGame(gameCheck.Token);
            if (await CheckReleases(install, check.Token))
            {
                gameCheck.Cancel();
                Application.Current.Shutdown();
                return;
            }
            await game;
        }
        finally
        {
            _check = null;
            CheckButton.Content = UpdateButtonLabel;
        }
    }

    private async Task CheckGame(CancellationToken token)
    {
        var folder = _gameFolder;
        AuditStatus.Text = "PokémonMMO sunucusu denetleniyor";
        AuditDetail.Text = "Kurulu oyun sürümü yayın sunucusuyla karşılaştırılıyor.";
        try
        {
            var result = await Task.Run(() => Audit.Run(_guide, folder, token));
            if (folder != _gameFolder) return;
            _report = result;
            Write("audit.json", _report);
            RefreshUpdate();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or HttpRequestException
            or JsonException or InvalidDataException or System.Security.Cryptography.CryptographicException
            or ArgumentException or FormatException or OperationCanceledException or InvalidOperationException
            or KeyNotFoundException or OverflowException)
        {
            if (folder != _gameFolder) return;
            AuditStatus.Text = "Oyun denetimi tamamlanamadı";
            string message = error switch
            {
                FileNotFoundException or DirectoryNotFoundException => "Kurulum klasörü’nden PokémonMMO.exe’nin bulunduğu yeri seç.",
                OperationCanceledException => "Denetim iptal edildi veya süre sınırına ulaştı.",
                HttpRequestException => $"Yayın sunucusuna erişilemedi. {error.Message}",
                _ => error.Message
            };
            AuditDetail.Text = _report is null ? message : message + " Aşağıda son başarılı rapor gösteriliyor.";
        }
    }

    private void RefreshUpdate()
    {
        InstalledInfo.Text = $"Kurulu oyun · {Audit.Installed(_gameFolder)}";
        FolderInfo.Text = _gameFolder;
        SaveReport.IsEnabled = _report is not null;
        AuditStatus.Text = _report?.Status ?? "Yayın geçmişi";
        AuditDetail.Text = _report is null
            ? $"Rehberin oyun verisi {_guide.Baseline.Version}. Canlı sürümü Denetle ve güncelle düğmesiyle kontrol et."
            : $"Sunucu {_report.Remote} · {_report.CheckedAt:dd.MM.yyyy HH:mm} · {_report.Detail}";
        var items = AuditItems;
        var groups = items.GroupBy(item => item.Category).OrderBy(group => group.Key)
            .Select(group => new ReportCategory(group.Key, $"{group.Key}  ·  {group.Count()}"))
            .Prepend(new ReportCategory("", $"Tüm bulgular  ·  {items.Length}")).ToArray();
        AuditCategories.ItemsSource = groups;
        AuditCategories.SelectedIndex = 0;
        RenderFindings();
    }

    private void AuditCategory_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initialized) RenderFindings();
    }

    private AuditItem[] AuditItems => _report is { Items.Length: > 0 } report ? report.Items : _releaseNotes;

    private void RenderFindings()
    {
        var category = (AuditCategories.SelectedItem as ReportCategory)?.Name ?? "";
        var matches = AuditItems.Where(item => category.Length == 0 || item.Category == category).ToArray();
        AuditHeading.Text = category.Length > 0 ? category : _report is null ? "Bilinen yayın notları" : "Denetim bulguları";
        Findings.ItemsSource = matches.Length == 0
            ? new[] { new AuditItem("Sürüm karşılaştırması", "Ek bulgu yok", "Denetim sonucu yukarıda yer alıyor.") }
            : matches;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null) return;
        var picker = new SaveFileDialog
        {
            Title = "Güncelleme raporunu kaydet", Filter = "Markdown raporu (*.md)|*.md",
            DefaultExt = ".md", FileName = $"PokemonMMO-{_report.Remote}-{_report.CheckedAt:yyyy-MM-dd}.md"
        };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(picker.FileName, _report.Markdown());
            Footer.Text = "Güncelleme raporu kaydedildi.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Footer.Text = $"Rapor kaydedilemedi. {error.Message}";
        }
    }

    private void GitHub_Click(object sender, RoutedEventArgs e) => OpenLink(AppUpdates.ReleasesPage);

    private void OpenLink(string address)
    {
        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Footer.Text = "GitHub sürümleri açılamadı.";
        }
    }

    private T? Read<T>(string name)
    {
        try
        {
            using var stream = File.OpenRead(Path.Combine(_state, name));
            return JsonSerializer.Deserialize<T>(stream, Codec.Json);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return default;
        }
    }

    private void Write<T>(string name, T data)
    {
        try
        {
            Directory.CreateDirectory(_state);
            var path = Path.Combine(_state, name);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(data, Codec.Json));
                File.Move(temp, path, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Footer.Text = "Sonuç bu oturumda açık. Yerel kayıt yazılamadı.";
        }
    }

    internal void TestLibrary()
    {
        HomeNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Search.Text = "charmlar";
        if (Results.SelectedItem is not Entry { Id: "charms" })
        {
            Search.Text = "charm";
            if (!Results.Items.OfType<Entry>().Any(entry => entry.Id == "charms"))
                throw new InvalidOperationException("Charm araması çalışmadı.");
        }
        Search.Text = "EXP Share";
        if (!Results.Items.OfType<Entry>().Any(entry => entry.Id == "exp-share"))
            throw new InvalidOperationException("EXP Share araması çalışmadı.");
        SelectVersion(Array.IndexOf(_versions, _guide.Baseline.Version));
        if (Results.Items.OfType<Entry>().Any(entry => entry.Version != _guide.Baseline.Version))
            throw new InvalidOperationException("Sürüm filtresi çalışmadı.");
        ClearSearch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        HomeNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (Search.Text.Length != 0 || RouteShelf.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Arama temizlenince hızlı rotalar görünmedi.");
    }

    internal void TestRoutesAndBookmarks()
    {
        foreach (var (button, id) in new[] { (DriftveilTile, "bp-driftveil-24"), (JohtoTile, "bp-johto-48"), (TripleTile, "pwt-triple-team") })
        {
            if (RouteShelf.Visibility != Visibility.Visible)
                throw new InvalidOperationException("Hızlı rota kartları görünmüyor.");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if ((Results.SelectedItem as Entry)?.Id != id)
                throw new InvalidOperationException($"Hızlı rota kartı kaydı açmadı. {id}");
            HomeNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        TripleTile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        const string triple = "pwt-triple-team";
        bool wasSaved = _bookmarks.Contains(triple);
        if (!wasSaved) BookmarkEntry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        SavedNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!Results.Items.OfType<Entry>().Any(entry => entry.Id == triple)
            || Read<string[]>("bookmarks.json")?.Contains(triple) != true)
            throw new InvalidOperationException("Triple kaydı Kaydedilenler’e yazılmadı.");
        if (!wasSaved)
        {
            Results.SelectedItem = Results.Items.OfType<Entry>().Single(entry => entry.Id == triple);
            BookmarkEntry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (Results.Items.OfType<Entry>().Any(entry => entry.Id == triple))
                throw new InvalidOperationException("Kaldırılan kayıt Kaydedilenler’de kaldı.");
        }
        HomeNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        TripleTile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    internal void TestQuestFilters()
    {
        QuestNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (QuestFilters.Visibility != Visibility.Visible || Results.Items.Count < 250)
            throw new InvalidOperationException("Görev kataloğu açılmadı.");
        SelectQuestKind(Array.IndexOf(_questKinds, "Guardian"));
        SelectQuestRegion(Array.IndexOf(_questRegions, "Sinnoh"));
        if (Results.Items.Count != 8 || Results.Items.OfType<Entry>().Any(entry => entry is not { QuestKind: "Guardian", Region: "Sinnoh" }))
            throw new InvalidOperationException("Görev türü ve bölge filtreleri birlikte çalışmadı.");
        Search.Text = "The Missing Minute";
        if (Results.SelectedItem is not Entry { Id: "trial-guardian_dialga" })
            throw new InvalidOperationException("Filtreli Guardian araması çalışmadı.");
        Search.Clear();
        HomeNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        _navigation["Region Farm"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (FarmFilters.Visibility != Visibility.Visible || QuestFilters.Visibility == Visibility.Visible || Results.Items.Count != 37)
            throw new InvalidOperationException("Region Farm kataloğu açılmadı.");
        SelectFarmRegion(Array.IndexOf(_farmRegions, "Unova (Black 2)"));
        if (Results.Items.Count != 9 || Results.Items.OfType<Entry>().Any(entry => entry.Region != "Unova (Black 2)"))
            throw new InvalidOperationException("Region Farm filtresi doğru bölge kayıtlarını göstermedi.");
        Search.Text = "unova para rotası";
        if (Results.SelectedItem is not Entry { Id: "field-unova-money-route" })
            throw new InvalidOperationException("Filtreli Region Farm araması çalışmadı.");
        Search.Clear();
        HomeNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        QuestNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    internal void TestDungeonClock()
    {
        ResetSearch();
        ShowLibrary("");
        Search.Text = "Dungeon Scout rota";
        Results.SelectedItem = Results.Items.OfType<Entry>().Single(entry => entry.Id == "dungeon-scout-schedule");
        if (DungeonClock.Visibility != Visibility.Visible || DungeonWatchPanel.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Dungeon Scout saat veya bildirim alanı görünmedi.");

        ShowDungeonNotice(new DungeonNotice(new DungeonAnnouncement("Crystal Cave", 60,
            [new("Johto", "Route 34"), new("Sinnoh", "Route 201")], ""),
            new DateTimeOffset(2027, 1, 2, 15, 5, 0, TimeSpan.Zero)), notify: false);
        if (DungeonWatchLocations.Text != "Johto · Route 34 / Sinnoh · Route 201" || !DungeonWatchTime.Text.Contains("18:05 TSİ"))
            throw new InvalidOperationException("Dungeon bildirimi saat veya konumu ekranda yanlış gösterdi.");

        foreach (var (date, time, expected) in new[]
        {
            ("02.01.2027", "6:00 PM", "03.01.2027 · 02:00 TSİ"),
            ("02.07.2027", "18:00", "03.07.2027 · 01:00 TSİ"),
            ("14.03.2027", "02:30", "bu saat New York’ta oluşmuyor"),
            ("07.11.2027", "01:30", "07.11.2027 · 08:30 TSİ / 07.11.2027 · 09:30 TSİ")
        })
        {
            DungeonDate.Text = date;
            DungeonTime.Text = time;
            DungeonConvert.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!DungeonClockResult.Text.Contains(expected, StringComparison.Ordinal))
                throw new InvalidOperationException($"TSİ dönüşümü başarısız. {date} {time} · {DungeonClockResult.Text}");
        }
        DungeonDate.Text = "02.01.2027";
        DungeonTime.Text = "6:00 PM";
        DungeonConvert.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    internal void TestUpdates()
    {
        HeaderUpdates.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (Updates.Visibility != Visibility.Visible || !CheckButton.IsEnabled || CheckButton.Content as string != UpdateButtonLabel)
            throw new InvalidOperationException("Ana ekrandaki güncellemeler düğmesi çalışmadı.");
        var newer = new AppRelease("v99.0.0", new Version(99, 0, 0),
            new Uri(AppUpdates.ReleasesPage + "/download/v99.0.0/PokemonMMO-Saha-Rehberi.exe"), 1, new string('0', 64));
        ShowRelease(newer);
        if (!ReleaseDetail.Text.Contains("99.0.0"))
            throw new InvalidOperationException("Yeni rehber sürümü ekranda gösterilmedi.");
        ShowRelease(newer with { Version = AppUpdates.Current });
        if (ReleaseDetail.Text != $"Rehber güncel · GitHub {AppUpdates.Current}")
            throw new InvalidOperationException("Güncel rehberin sürümü gösterilmedi.");
        if (AuditCategories.Items.Count < 2 || Findings.Items.Count == 0)
            throw new InvalidOperationException("Yayın geçmişi açılamadı.");
        AuditCategories.SelectedIndex = 1;
        if (Findings.Items.OfType<AuditItem>().Select(item => item.Category).Distinct().Count() != 1)
            throw new InvalidOperationException("Rapor filtresi çalışmadı.");
        AuditCategories.SelectedIndex = 0;
        PatchReportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (Library.Visibility != Visibility.Visible || (Results.SelectedItem as Entry)?.Id != $"update-report-{_guide.Baseline.Version}")
            throw new InvalidOperationException("Güncelleme ekranındaki yama raporu açılmadı.");
        ShowUpdates();
    }

    internal async Task<string> TestLiveUpdates(string folder, bool installed)
    {
        _gameFolder = folder;
        _report = null;
        ShowUpdates();
        await CheckAllUpdates(install: false);
        bool hasGame = _report is not null;
        if (hasGame != installed || !installed && AuditStatus.Text != "Oyun denetimi tamamlanamadı")
            throw new InvalidOperationException($"Birleşik kontrolde beklenmeyen oyun sonucu. {AuditStatus.Text} · {AuditDetail.Text}");
        if (ReleaseDetail.Text.StartsWith("Güncelleme tamamlanamadı", StringComparison.Ordinal)
            || ReleaseDetail.Text is "Rehber güncellemesi iptal edildi." or "GitHub sürümü denetleniyor."
            || CheckButton.Content as string != UpdateButtonLabel)
            throw new InvalidOperationException($"Birleşik kontrolde rehber sürümü okunamadı. {ReleaseDetail.Text}");
        return $"{AuditStatus.Text} · {AuditDetail.Text}{Environment.NewLine}{ReleaseDetail.Text}";
    }
}
