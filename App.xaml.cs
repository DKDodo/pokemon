using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace SahaRehberi;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.FirstOrDefault() == "--apply-update")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(await UpdateInstall.Apply(e.Args));
            return;
        }
        if (e.Args.Length >= 2 && e.Args[0] is "--self-test" or "--audit-test" or "--ui-test" or "--release-test" or "--updates-test" or "--download-test" or "--dungeon-ocr-test")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var destination = e.Args[1];
            try
            {
                var guide = Guide.Load();
                switch (e.Args[0])
                {
                    case "--self-test":
                        await File.WriteAllTextAsync(destination, TestData(guide));
                        break;
                    case "--dungeon-ocr-test":
                        await File.WriteAllTextAsync(destination, TestDungeonOcr(destination));
                        break;
                    case "--audit-test":
                        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(42)))
                        {
                            var folder = e.Args.Length > 2 ? e.Args[2] : Audit.Detect();
                            var report = await Audit.Run(guide, folder, timeout.Token);
                            await File.WriteAllTextAsync(destination, report.Markdown());
                        }
                        break;
                    case "--ui-test":
                        TestWindow(guide, destination);
                        break;
                    case "--updates-test":
                        await File.WriteAllTextAsync(destination, await TestLiveUpdates(guide, destination));
                        break;
                    case "--release-test":
                        var installed = AppUpdates.Current;
                        var latest = await AppUpdates.GetLatest(CancellationToken.None);
                        await File.WriteAllTextAsync(destination,
                            $"Yerel {installed} · GitHub {latest.Version} · Yeni sürüm {latest.IsNewer}\n{latest.Download}");
                        break;
                    case "--download-test":
                        var target = await AppUpdates.GetLatest(CancellationToken.None);
                        await AppUpdates.Download(target, destination + ".exe", null, CancellationToken.None);
                        await File.WriteAllTextAsync(destination, $"PASS · {target.Tag} · {target.Size} bayt · SHA-256 {target.Sha256}");
                        break;
                }
                Shutdown(0);
            }
            catch (Exception error)
            {
                var path = e.Args[0] == "--ui-test" ? destination + ".error.txt" : destination;
                await File.WriteAllTextAsync(path, error.ToString());
                Shutdown(1);
            }
            return;
        }

        var window = new MainWindow(Guide.Load());
        MainWindow = window;
        window.Show();
        await UpdateInstall.Finish(e.Args, window);
    }

    private static string TestData(Guide guide)
    {
        var search = new SearchIndex(guide.Entries);
        var cases = new Dictionary<string, string>
        {
            ["charmlar"] = "charms", ["exp share"] = "exp-share", ["6x31"] = "breeding-current",
            ["dark lord"] = "dark-lord", ["ability capsule"] = "capsule", ["leftovers"] = "field-",
            ["npc yumurta kaç saatte"] = "egg-reset", ["günlük yumurta farmı"] = "egg-farm-route",
            ["sinnoh farm threadkeeper"] = "egg-farm-sinnoh", ["driftveil 24 bp"] = "bp-driftveil-24",
            ["johto 48 bp"] = "bp-johto-48", ["triple rotom nature"] = "pwt-triple-team",
            ["kanto celadon take down"] = "sv_tm001", ["sevii mt ember"] = "guardian_moltres",
            ["garchomp dragon claw lv 42"] = "learn-move-early", ["machine part power plant"] = "side-power-plant",
            ["sinnoh roark oreburgh"] = "story-sinnoh-", ["unova black 2 plasma frigate"] = "story-unova2-",
            ["bug catcher sammy rematch"] = "bounty-viridian_sherman", ["mew vivi viridian"] = "trial-guardian_mew",
            ["heart scale nerden edinilir"] = "heart-scale", ["en iyi kazı yapılacak yerler"] = "underground-dig-places",
            ["kazı fossilized drake"] = "underground-dig-items", ["explorer kit underground man"] = "side-explorer-kit",
            ["0.988.0 güncelleme raporu"] = "update-report-0.988.0", ["dungeon 60 token"] = "event-dungeon",
            ["sinnoh honey tree munchlax"] = "sinnoh-honey", ["altering cave smeargle"] = "altering-cave",
            ["newmoon night ferry 25 19"] = "sinnoh-travel", ["vs seeker rare candy"] = "sinnoh-vs-seeker",
            ["regigigas lv 70"] = "sinnoh-legend-regigigas", ["rotom old chateau lv 55"] = "sinnoh-legend-rotom",
            ["blaine ember 11 7"] = "journal-boss-guardian_moltres", ["zuki bell tower 15 16"] = "trial-guardian_ho-oh",
            ["dungeon scout route 209"] = "dungeon-scout-schedule", ["dungeon ne zaman açılıyor"] = "dungeon-scout-schedule",
            ["fenomen iv 31"] = "field-phenomenon-ivs", ["reversal mountain shard"] = "field-dust-shards",
            ["white flute route 47"] = "field-white-flute", ["adamant synchronize"] = "field-synchronize",
            ["suction cups olta"] = "field-targeted-encounters", ["timer ball 30 tur"] = "field-ball-multipliers",
            ["kritik yakalama 151"] = "field-critical-capture", ["kurt friend ball"] = "field-kurt-friend-ball",
            ["heracross headbutt route 42"] = "field-headbutt-trees", ["honey gather combee"] = "field-honey-gather",
            ["power anklet speed 252"] = "field-ev-reserve",
            ["violet rock smash heart scale"] = "field-violet-rock-heart-scale",
            ["dark cave dunsparce route 31"] = "field-dark-cave-dunsparce",
            ["national park 240 sun stone"] = "field-national-park-contest",
            ["goldenrod berber dostluk"] = "field-goldenrod-haircuts",
            ["raikou entei güncel rota"] = "field-johto-beast-tracking",
            ["juniper lucky egg 220"] = "field-lucky-egg-exp-stack",
            ["ruins unown omanyte"] = "field-ruins-unown-forms",
            ["rotom shopping mall nine"] = "field-rotom-shopping-mall",
            ["tetramon great card pack"] = "field-tetramon-legendary-packs",
            ["johto derek nugget"] = "field-johto-derek-nugget",
            ["johto flash fire magmar"] = "field-johto-safari-habitats",
            ["johto para rotası"] = "field-johto-money-route",
            ["johto nadir pokemon av rotası"] = "field-johto-rare-hunt-route",
            ["kanto saffron dojo cumartesi"] = "field-kanto-dojo-calendar",
            ["kanto chansey tauros"] = "field-kanto-safari-rare-grass",
            ["kanto para rotası"] = "field-kanto-money-route",
            ["kanto nadir pokemon av rotası"] = "field-kanto-rare-hunt-route",
            ["sinnoh amity square amulet coin"] = "field-sinnoh-amity-amulet-coin",
            ["sinnoh seven stars restaurant"] = "field-sinnoh-seven-stars-cash",
            ["sinnoh iron island 19600"] = "field-sinnoh-iron-island-star-pieces",
            ["sinnoh wayward cave gible"] = "field-sinnoh-wayward-gible",
            ["sinnoh drifloon cuma"] = "field-sinnoh-windworks-drifloon",
            ["sinnoh route 209 spiritomb"] = "field-sinnoh-route-209-spiritomb",
            ["sinnoh great marsh yanma"] = "field-sinnoh-great-marsh-yanma",
            ["sinnoh para rotası"] = "field-sinnoh-money-route",
            ["sinnoh nadir pokemon av rotası"] = "field-sinnoh-rare-hunt-route",
            ["region farm"] = "region-farm",
            ["unova nimbasa small court para"] = "field-unova-nimbasa-sports-cash",
            ["unova icirrus ladislas nugget"] = "field-unova-collector-prices",
            ["unova white treehollow victini meloetta"] = "field-unova-black-white-daily",
            ["unova route 5 minccino skill link"] = "field-unova-grotto-hidden-ability",
            ["unova perşembe mandibuzz"] = "field-unova-route-4-mandibuzz",
            ["unova pwt volcarona"] = "field-unova-relic-passage-volcarona",
            ["unova rood zorua"] = "field-unova-driftveil-zorua",
            ["unova para rotası"] = "field-unova-money-route",
            ["unova nadir pokemon av rotası"] = "field-unova-rare-hunt-route"
        };
        foreach (var (query, expected) in cases)
            if (!search.Find(query, "", "").Any(entry => entry.Id.StartsWith(expected)))
                throw new InvalidOperationException($"Arama kaydı eksik: {query}.");
        var tm = search.Find("TM 001", "TM ve Hareket", guide.Baseline.Version);
        if (tm.Count != 1 || tm[0].Title.IndexOf("TM001", StringComparison.Ordinal) < 0
            && !tm[0].Details.Any(line => line.Contains("TM001")))
            throw new InvalidOperationException("Tam TM numarası araması çalışmadı.");
        var tms = guide.Entries.Count(entry => entry.Id.StartsWith("sv_tm"));
        var old = guide.Entries.Count(entry => entry.Id.StartsWith("oldtm-"));
        var catalogueCount = guide.Baseline.Metrics.GetValueOrDefault("TM ve Hareket|TM kataloğundaki kayıt sayısı");
        if (tms.ToString(System.Globalization.CultureInfo.InvariantCulture) != catalogueCount || old != 119)
            throw new InvalidOperationException("TM kataloğu veya arşivi eksik.");
        var bp = guide.Entries.Single(entry => entry.Id == "battle-points");
        if (!bp.Summary.Contains("36 galibiyet") || !bp.Summary.Contains("42 galibiyet")
            || bp.Details.Any(line => line.Contains("3 galibiyetle 3 BP", StringComparison.Ordinal)))
            throw new InvalidOperationException("BP rotası düzeltilmiş savaş sayılarını içermiyor.");
        var quickRoute = guide.Entries.Single(entry => entry.Id == "egg-farm-route");
        if (quickRoute.Details.Take(8).Count(line => line.Contains(". Johto · ") || line.Contains(". Kanto · ")) != 8)
            throw new InvalidOperationException("Hızlı yumurta rotasında bir durak bölgesiz kaldı.");
        var quests = guide.Entries.Where(entry => entry.Category == "Görevler").ToArray();
        if (quests.Length < 250 || quests.Select(entry => entry.Id).Distinct().Count() != quests.Length
            || quests.Any(entry => entry.Details.Length == 0 || entry.QuestKind is null || entry.Region is null))
            throw new InvalidOperationException("Görev kataloğu eksik veya yinelenen kayıt içeriyor.");
        if (search.Find("", "Görevler", "", questKind: "Guardian", region: "Sinnoh").Count != 8)
            throw new InvalidOperationException("Görev türü ve bölge filtresi yanlış kayıtları içeriyor.");
        var fieldNotes = search.Find("", "Az Bilinenler", guide.Baseline.Version);
        if (fieldNotes.Count != 21 || fieldNotes.Any(entry => entry.Details.Length == 0 || string.IsNullOrWhiteSpace(entry.Source))
            || !guide.Featured.Contains("field-notes"))
            throw new InvalidOperationException("Az Bilinenler kategorisi veya ana sayfa bağlantısı eksik.");
        var farm = search.Find("", "Region Farm", guide.Baseline.Version);
        if (farm.Count != 37 || !guide.Featured.Contains("region-farm")
            || farm.Any(entry => entry.Details.Length == 0 || string.IsNullOrWhiteSpace(entry.Source)))
            throw new InvalidOperationException("Region Farm kataloğu veya ana sayfa bağlantısı eksik.");
        foreach (var region in new[] { "Johto", "Kanto", "Sinnoh", "Unova" })
        {
            var regionalFarm = search.Find("", "Region Farm", guide.Baseline.Version, region: region);
            if (regionalFarm.Count != 9 || regionalFarm.Count(entry => entry.Id.EndsWith("-route")) != 2)
                throw new InvalidOperationException($"Region Farm bölge kayıtları veya rotaları eksik. {region}");
        }
        var server = Version.Parse(guide.Baseline.Version);
        if (Audit.InstalledStatus("0.938.0", server) != "Oyun güncellemesi var"
            || Audit.InstalledStatus(guide.Baseline.Version, server) != "Kurulu oyun sürümü sunucuyla aynı"
            || Audit.InstalledStatus("Bulunamadı", server) != "Kurulu oyun sürümü okunamadı")
            throw new InvalidOperationException("Oyun sürümü durumları ayrıştırılamadı.");
        if (!guide.Baseline.Packs.Contains("patches/0070.pck") || !guide.Releases.Any(release => release.Version == "0.988.0")
            || !guide.Entries.Single(entry => entry.Id == "egg-farm-sinnoh").Details.Any(line => line.Contains("Night Ferry (8, 18)")))
            throw new InvalidOperationException("0.988.0 yayın verisi veya güncel feribot rotası eksik.");
        TestReleaseDocument();
        TestRewardMetrics();
        TestDungeonAnnouncements();
        return $"PASS · {guide.Entries.Length} rehber kaydı · {quests.Length} görev · {tms} güncel TM · {old} arşiv TM · {cases.Count + 1} arama ve GitHub sürüm verisi doğrulandı";
    }

    private const string DungeonOpening = "[Announcement] Server: A Crystal Cave has opened for one hour!\nAsk a Dungeon Scout: Route 34 (Johto), Route 201 (Sinnoh).";

    private static void TestDungeonAnnouncements()
    {
        var notice = DungeonAnnouncement.Read("18:05 " + DungeonOpening).Single();
        if (notice.Minutes != 60 || notice.Clock != "18:05" || notice.Locations != "Johto · Route 34 / Sinnoh · Route 201")
            throw new InvalidOperationException("Dungeon duyurusundaki süre veya konum ayrıştırılamadı.");
        if (DungeonAnnouncement.Read(DungeonOpening.Replace("(Johto)", "Vohto)")).Single().Locations != notice.Locations)
            throw new InvalidOperationException("OCR birleşik parantez düzeltmesi çalışmadı.");

        var named = DungeonAnnouncement.Read("[Announcement] Server: A Dark Den has opened for 35 minutes!\nAsk a Dungeon Scout: Pinwheel Forest (Unova).").Single();
        if (named.Minutes != 35 || named.Locations != "Unova · Pinwheel Forest")
            throw new InvalidOperationException("İsimli Dungeon haritası ayrıştırılamadı.");

        foreach (var chat in new[] { "Player: " + DungeonOpening, DungeonOpening.Split(',')[0] + ",",
            "[Announcement] Server: A Crystal Cave has closed.", DungeonOpening.Replace("Scout:", "Scout?") })
            if (DungeonAnnouncement.Read(chat).Count != 0)
                throw new InvalidOperationException("Geçersiz Dungeon duyurusu algılandı.");

        var tracker = new DungeonAnnouncements();
        var now = DateTimeOffset.UtcNow;
        if (tracker.Observe([notice], now) is not null || tracker.Observe([notice, named], now.AddSeconds(3))?.Announcement != named
            || tracker.Observe([notice, named], now.AddSeconds(6)) is not null)
            throw new InvalidOperationException("Dungeon izleme ilk tarama veya yinelenen bildirim kontrolü başarısız.");
    }

    private static string TestDungeonOcr(string destination)
    {
        using var ocr = new DungeonOcr(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!, "ocr-test"));
        using var bitmap = new Drawing.Bitmap(570, 210);
        using (var graphics = Drawing.Graphics.FromImage(bitmap))
        using (var font = new Drawing.Font("Segoe UI", 14, Drawing.GraphicsUnit.Pixel))
        {
            graphics.Clear(Drawing.Color.FromArgb(29, 33, 38));
            graphics.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            graphics.DrawString("[Local] Player: Event Dungeon?", font, Drawing.Brushes.LightGray, 10, 20);
            graphics.DrawString(DungeonOpening, font, Drawing.Brushes.LightGoldenrodYellow, 10, 43);
        }

        string chat = ocr.ReadText(bitmap);
        var notice = DungeonAnnouncement.Read(chat).SingleOrDefault();
        if (notice is null || notice.Title != "Crystal Cave" || notice.Minutes != 60 || notice.Locations != "Johto · Route 34 / Sinnoh · Route 201")
            throw new InvalidOperationException($"Paketlenmiş OCR yanlış duyuru okudu.\n{chat}");
        return $"PASS · Tek EXE ile yerel OCR · {notice.Title} · {notice.Locations}";
    }

    private static void TestRewardMetrics()
    {
        using var tuning = JsonDocument.Parse("""
            {"daily_bosses":[{"name":"Red","egg_chance":30.0,"rewards":{"money_min":5000.0,"money_max":12000.00}},
            {"name":"Ghetsis","egg_chance":0.0,"raid_egg":5.0}],"facilities":{}}
            """);
        var metrics = MetricReader.Read("WorldData/game_tuning.json", tuning.RootElement);
        if (metrics["Yumurtalar|Red yumurta şansı"] != "%30" || metrics["Yumurtalar|Ghetsis yumurta şansı"] != "%5"
            || metrics["Boss ve Raid|Red nakit ödülü"] != "5000–12000")
            throw new InvalidOperationException("Aynı oyun değerinin farklı sayı biçimi değişiklik olarak göründü.");
    }

    private static void TestReleaseDocument()
    {
        var trusted = AppUpdates.Read("""
           {"tag_name":"v99.0.0","assets":[{"name":"PokemonMMO-Saha-Rehberi.exe","browser_download_url":"https://github.com/DKDodo/pokemon/releases/download/v99.0.0/PokemonMMO-Saha-Rehberi.exe","size":1234,"digest":"sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"}]}
           """u8.ToArray());
        if (!trusted.IsNewer || trusted.Version != new Version(99, 0, 0) || trusted.Size != 1234 || trusted.Sha256.Length != 64)
            throw new InvalidOperationException("Yeni sürüm karşılaştırması çalışmadı.");
        foreach (var invalid in new[]
        {
            """{"tag_name":"v99.0.0","assets":[{"name":"PokemonMMO-Saha-Rehberi.exe","browser_download_url":"https://example.invalid/PokemonMMO-Saha-Rehberi.exe"}]}""",
            """{"tag_name":"v99.0.0","assets":[{"name":"PokemonMMO-Saha-Rehberi.exe","browser_download_url":"https://github.com/DKDodo/pokemon/releases/download/v99.0.0/PokemonMMO-Saha-Rehberi.exe","size":1234}]}"""
        })
        {
            try { AppUpdates.Read(System.Text.Encoding.UTF8.GetBytes(invalid)); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("Yayın belgesinde doğrulanamayan bir indirme kabul edildi.");
        }
    }

    private static void TestWindow(Guide guide, string folder)
    {
        Directory.CreateDirectory(folder);
        var window = PreviewWindow(guide, folder);
        window.TestLibrary();
        Capture(window, Path.Combine(folder, "library.png"));
        window.TestRoutesAndBookmarks();
        Capture(window, Path.Combine(folder, "triple.png"));
        window.TestDungeonClock();
        Capture(window, Path.Combine(folder, "dungeon.png"));
        window.TestQuestFilters();
        Capture(window, Path.Combine(folder, "quests.png"));
        window.TestUpdates();
        Capture(window, Path.Combine(folder, "updates.png"));
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.TestLibrary();
        Capture(window, Path.Combine(folder, "compact.png"));
        window.Close();
        File.WriteAllText(Path.Combine(folder, "status.txt"), "PASS · arama, görev filtreleri, kartlar, Dungeon Scout ve TSİ, güncelleme ekranı, kompakt pencere");
    }

    private static async Task<string> TestLiveUpdates(Guide guide, string outputPath)
    {
        var state = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputPath))!, "combined-preview");
        var window = PreviewWindow(guide, state);
        try
        {
            var both = await window.TestLiveUpdates(Audit.Detect(), installed: true);
            var withoutGame = await window.TestLiveUpdates(Path.Combine(state, "missing-installation"), installed: false);
            return $"PASS · Kurulu oyun{Environment.NewLine}{both}{Environment.NewLine}{Environment.NewLine}PASS · Kurulum olmadan{Environment.NewLine}{withoutGame}";
        }
        finally { window.Close(); }
    }

    private static MainWindow PreviewWindow(Guide guide, string state)
    {
        var window = new MainWindow(guide, state)
        {
            Left = -18000,
            Top = -18000,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        window.Show();
        return window;
    }

    private static void Capture(Window window, string path)
    {
        window.UpdateLayout();
        var visual = (UIElement)window.Content;
        var bmp = new RenderTargetBitmap((int)visual.RenderSize.Width, (int)visual.RenderSize.Height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var codec = new PngBitmapEncoder();
        codec.Frames.Add(BitmapFrame.Create(bmp));
        using var stream = File.Create(path);
        codec.Save(stream);
    }
}
