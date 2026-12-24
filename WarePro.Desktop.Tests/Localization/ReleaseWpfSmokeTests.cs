using System.Diagnostics;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Moq;
using QuanLyHangHoa.Localization;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Services.DataImport;
using QuanLyHangHoa.Tests.Infrastructure;
using QuanLyHangHoa.Updates;
using QuanLyHangHoa.ViewModels;
using WarePro.Database;

namespace QuanLyHangHoa.Tests.Localization;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class ReleaseWpfSmokeFactAttribute : FactAttribute
{
    public ReleaseWpfSmokeFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WAREPRO_WPF_SMOKE_OUTPUT")))
            Skip = "Run installer/release/Invoke-WareProWpfSmoke.ps1 against a disposable SQL Server.";
    }
}

public sealed class ReleaseWpfSmokeTests
{
    [ReleaseWpfSmokeFact]
    public async Task Real_main_navigation_switches_both_languages_without_recreating_forms()
    {
        var output = Path.GetFullPath(Required("WAREPRO_WPF_SMOKE_OUTPUT"));
        var commit = Required("WAREPRO_WPF_SMOKE_COMMIT");
        var version = Required("WAREPRO_WPF_SMOKE_VERSION");
        Assert.Matches("^[a-f0-9]{40}$", commit);
        Assert.Matches("^[0-9]+\\.[0-9]+\\.[0-9]+(?:[-.][A-Za-z0-9.-]+)?$", version);
        Assert.True(Directory.Exists(output));
        var compiledInfo = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        Assert.False(string.IsNullOrWhiteSpace(compiledInfo));
        var compiledVersion = compiledInfo!.Split('+', 2)[0];
        Assert.Equal(version, compiledVersion);
        if (compiledInfo.Contains('+')) Assert.Contains(commit, compiledInfo, StringComparison.OrdinalIgnoreCase);
        var evidencePath = Path.Combine(output, "wpf-smoke.json");
        Assert.False(File.Exists(evidencePath), "Refusing to accept stale WPF smoke evidence.");

        // Only an explicit disposable, port-addressed loopback SQL master is accepted.
        // The fixture creates and drops only its generated WarePro_ConcurrencyTest_* database.
        var sql = new SqlConnectionStringBuilder(Required(SqlServerTestDatabase.ConnectionStringEnvironmentVariable));
        Assert.Equal("master", sql.InitialCatalog, ignoreCase: true);
        Assert.Matches(@"^(?:tcp:)?(?:127\.0\.0\.1|localhost),[0-9]{2,5}$", sql.DataSource);
        Assert.InRange(int.Parse(sql.DataSource[(sql.DataSource.LastIndexOf(',') + 1)..]), 1024, 65535);
        List<RouteEvidence> routes;
        int productCount;
        await using (var database = SqlServerTestDatabase.FromEnvironment())
        {
            await database.InitializeAsync();
            var schema = DatabaseCompatibilityService.CurrentSchemaVersion;
            AppUser admin;
            await using (var db = database.CreateContext())
            {
                foreach (var batch in DatabaseSchemaScripts.BaselineBatches)
                    await db.Database.ExecuteSqlRawAsync(batch);
                await db.Database.ExecuteSqlRawAsync(DatabaseSchemaScripts.BuildUpgradeSql(schema, version));
                admin = new AppUser
                {
                    Username = "qa-wpf-smoke-admin", FullName = "QA Synthetic Administrator",
                    RoleCode = "Quản trị viên", IsActive = true, MustChangePassword = false,
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N")), CreatedAt = DateTime.UtcNow
                };
                db.AppUsers.Add(admin);
                await db.SaveChangesAsync();
                await db.Database.ExecuteSqlRawAsync(DatabaseSchemaScripts.BuildFinalizeSql(schema, version));
            }
            var workbook = Path.Combine(RepoRoot(), "Database", "warepro_database_seed.xlsx");
            Assert.True(File.Exists(workbook));
            await new DatabaseSeeder(database.CreateContext, workbook).SeedAsync();
            await using (var db = database.CreateContext())
            {
                productCount = await db.Products.CountAsync();
                Assert.Equal(50, productCount);
                admin = await db.AppUsers.AsNoTracking().SingleAsync(u => u.Username == admin.Username);
            }
            routes = RunSta(() => Sweep(database, admin, output, version));
        }
        // File is emitted only after every route passed and the disposable database was removed.
        var result = new
        {
            status = "Passed", commit, version, compiledInfo, actualWpf = true, languageSwitchVerified = true,
            evidenceMode = "Real production WPF views/commands and bound controls on STA, offscreen layout; no physical printer/input or app updater network",
            fixture = "New guarded synthetic SQL Server database seeded from sanitized workbook and disposed",
            productCount, routeCount = routes.Count, maxSwitchMilliseconds = routes.Max(r => Math.Max(r.SwitchMilliseconds, r.ReverseSwitchMilliseconds)), routes
        };
        await File.WriteAllTextAsync(evidencePath, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static List<RouteEvidence> Sweep(SqlServerTestDatabase database, AppUser admin, string output, string version)
    {
        var previousSync = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var previous = Loc.Current;
        Loc.Current = new Localizer(null); // deliberately do not read/write the user's preference
        SmokeWpfApplication? app = null;
        MainViewModel? vm = null;
        try
        {
            app = new SmokeWpfApplication { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent(); // production BAML, overridden startup callback: never read real SQL credentials
            var contextCalls = 0;
            var switchPhase = 0;
            var switchSources = new ConcurrentQueue<string>();
            var host = new MainWindow(admin, () =>
            {
                Interlocked.Increment(ref contextCalls);
                if (Volatile.Read(ref switchPhase) != 0)
                {
                    var calls = new StackTrace(false).GetFrames().Select(f => f.GetMethod())
                        .Where(m => m?.DeclaringType?.FullName?.StartsWith("QuanLyHangHoa", StringComparison.Ordinal) == true)
                        .Take(8).Select(m => m!.DeclaringType!.Name + "." + m.Name);
                    switchSources.Enqueue(string.Join(" <- ", calls));
                }
                return database.CreateContext();
            });
            app.MainWindow = host;
            var loadedModels = new List<object>();
            vm = Assert.IsType<MainViewModel>(host.DataContext);
            // Opening update settings exercises the actual view with a deliberately inert updater.
            // No installed-app settings, release check, download or installer process is accessed.
            var updater = new UpdateViewModel(new Mock<IUpdateOperations>(MockBehavior.Strict).Object,
                version, DatabaseCompatibilityService.CurrentSchemaVersion, output, Path.Combine(output, "unused-installer.log"),
                networkAvailable: () => false);
            typeof(MainViewModel).GetField("_updateViewModel", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(vm, updater);
            var root = Assert.IsAssignableFrom<FrameworkElement>(host.Content);
            Layout(root, 1440, 900);
            Pump(vm.LoadInitialViewAsync());
            Layout(root, 1440, 900);
            var picker = Children<LanguagePicker>(root).Single();
            var menu = Children<RadioButton>(root).Where(b =>
                BindingOperations.GetBindingExpression(b, ButtonBase.CommandProperty)?.ParentBinding.Path.Path.StartsWith("Open", StringComparison.Ordinal) == true).ToList();
            Assert.Equal(24, menu.Count);
            var routes = new List<RouteEvidence>(menu.Count);
            foreach (var radio in menu)
            {
                var route = BindingOperations.GetBindingExpression(radio, ButtonBase.CommandProperty)!.ParentBinding.Path.Path;
                Console.WriteLine("WPF route: " + route);
                Assert.True(radio.IsEnabled, "Synthetic admin route disabled: " + route);
                typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(radio, null);
                Pump(Task.Delay(140));
                Layout(root, 1440, 900);
                var view = Assert.IsAssignableFrom<UserControl>(vm.CurrentView);
                var viewModel = view.DataContext;
                if (viewModel is not null && !loadedModels.Contains(viewModel)) loadedModels.Add(viewModel);
                WaitQuiet(loadedModels, () => Volatile.Read(ref contextCalls), route);
                var selected = radio.IsChecked;
                var rawUser = vm.CurrentUser!.RoleCode;
                var viMenu = radio.Content?.ToString();
                if (viewModel is DashboardViewModel dashboard)
                {
                    for (int wait = 0; dashboard.IsLoading && wait < 50; wait++) Pump(Task.Delay(100));
                    Assert.False(dashboard.IsLoading, "Dashboard initial load did not settle.");
                }
                if (viewModel is ReportViewModel report)
                {
                    for (int wait = 0; report.Categories.Count == 0 && wait < 50; wait++) Pump(Task.Delay(100));
                    Assert.NotEmpty(report.Categories);
                    Pump(report.RefreshCommand.ExecuteAsync(null));
                }
                Layout(root, 1440, 900);
                var before = Labels(view);
                Assert.NotEmpty(before);
                var contextBefore = contextCalls;
                var grid = Children<DataGrid>(view).FirstOrDefault(g => g.Items.Count > 0);
                object? row = null;
                if (grid is not null)
                {
                    row = grid.Items.Cast<object>().FirstOrDefault(x => x != CollectionView.NewItemPlaceholder);
                    if (row is not null) grid.SelectedItem = row;
                }
                var search = Children<TextBox>(view).FirstOrDefault(t =>
                    BindingOperations.GetBindingExpression(t, TextBox.TextProperty)?.ParentBinding.Path.Path.StartsWith("Search", StringComparison.Ordinal) == true);
                var preservedText = search?.Text;
                // Set a distinct unsaved search input only where it is a normal filter command.
                if (search is not null)
                {
                    search.SetCurrentValue(TextBox.TextProperty, "QA");
                    preservedText = search.Text;
                    Pump(Task.Delay(350));
                    WaitQuiet(loadedModels, () => Volatile.Read(ref contextCalls), route + " filter");
                    Layout(root, 1440, 900);
                    before = Labels(view);
                }
                if (route is "OpenDashboardCommand" or "OpenStockTransferViewCommand" or "OpenProductViewCommand")
                    Capture(root, Path.Combine(output, route + "-vi.png"));
                switchSources.Clear();
                var contextBeforeSwitch = Volatile.Read(ref contextCalls);
                Volatile.Write(ref switchPhase, 1);
                var clock = Stopwatch.StartNew();
                picker.SetCurrentValue(ComboBox.SelectedValueProperty, "en");
                var notificationMs = clock.ElapsedMilliseconds;
                Layout(root, 1440, 900);
                clock.Stop();
                Volatile.Write(ref switchPhase, 0);
                var switchContexts = Volatile.Read(ref contextCalls) - contextBeforeSwitch;
                File.AppendAllText(Path.Combine(output, "wpf-route-progress.log"), $"{route} notificationMs={notificationMs} fullMs={clock.ElapsedMilliseconds} switchContexts={switchContexts}{Environment.NewLine}");
                Assert.Equal("en", Loc.Current.Language);
                Assert.True(switchContexts == 0, "Context created during language switch: " + route + " " + string.Join(" | ", switchSources));
                Assert.Same(view, vm.CurrentView);
                Assert.Same(viewModel, view.DataContext);
                Assert.Equal(selected, radio.IsChecked);
                Assert.Equal(rawUser, vm.CurrentUser!.RoleCode);
                Assert.NotEqual(viMenu, radio.Content?.ToString());
                if (search is not null) Assert.Equal(preservedText, search.Text);
                if (row is not null && search is null && grid!.Items.Contains(row)) Assert.Same(row, grid.SelectedItem);
                var after = Labels(view);
                Assert.True(before.Except(after).Any() && after.Except(before).Any(), "No view labels changed: " + route);
                Assert.True(clock.ElapsedMilliseconds < 2000, "Switch/re-layout exceeded 2 seconds: " + route);
                Layout(root, 1024, 768);
                if (route is "OpenDashboardCommand" or "OpenStockTransferViewCommand" or "OpenProductViewCommand")
                    Capture(root, Path.Combine(output, route + "-en.png"));
                WaitQuiet(loadedModels, () => Volatile.Read(ref contextCalls), route + " reverse");
                switchSources.Clear();
                var reverseBefore = Volatile.Read(ref contextCalls);
                Volatile.Write(ref switchPhase, 2);
                var reverse = Stopwatch.StartNew();
                picker.SetCurrentValue(ComboBox.SelectedValueProperty, "vi");
                Layout(root, 1024, 768);
                reverse.Stop();
                Volatile.Write(ref switchPhase, 0);
                var reverseContexts = Volatile.Read(ref contextCalls) - reverseBefore;
                File.AppendAllText(Path.Combine(output, "wpf-route-progress.log"), $"{route} reverseMs={reverse.ElapsedMilliseconds} reverseContexts={reverseContexts}{Environment.NewLine}");
                Assert.True(reverse.ElapsedMilliseconds < 2000, "Reverse switch/re-layout exceeded 2 seconds: " + route);
                Assert.True(reverseContexts == 0, "Context created during reverse switch: " + route + " " + string.Join(" | ", switchSources));
                Layout(root, 1440, 900);
                Assert.Same(view, vm.CurrentView);
                Assert.Equal("vi", Loc.Current.Language);
                Assert.Equal(viMenu, radio.Content?.ToString());
                if (search is not null) Assert.Equal(preservedText, search.Text);
                routes.Add(new RouteEvidence(route, view.GetType().Name, before.Count, after.Count,
                    clock.ElapsedMilliseconds, notificationMs, switchContexts, reverse.ElapsedMilliseconds, reverseContexts, contextCalls - contextBefore, search is not null, row is not null && search is null && grid!.Items.Contains(row)));
            }
            Loc.Current.Language = "en";
            Assert.Equal("Cancelled", Loc.Display("Cancelled"));
            Assert.Equal("Voided", Loc.Display("Voided"));
            File.WriteAllText(Path.Combine(output, "wpf-startup-guard.txt"), $"Production startup override installed; deferred callback observed={app.StartupCallbackObserved}");
            return routes;
        }
        finally
        {
            vm?.StopAutomaticUpdates();
            Loc.Current = previous;
            app?.Shutdown();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
            SynchronizationContext.SetSynchronizationContext(previousSync);
        }
    }

    private sealed record RouteEvidence(string Route, string View, int VietnameseLabels, int EnglishLabels,
        long SwitchMilliseconds, long NotificationMilliseconds, int ContextFactoryCallsDuringSwitch, long ReverseSwitchMilliseconds, int ContextFactoryCallsDuringReverseSwitch, int ContextFactoryCallsDuringRouteCheck, bool SearchPreserved, bool RowSelectionVerified);

    private static string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
        ? value : throw new InvalidOperationException("Missing smoke environment variable: " + name);
    private static string RepoRoot() => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
    private static T RunSta<T>(Func<T> operation)
    {
        T? result = default;
        Exception? failure = null;
        var thread = new Thread(() => { try { result = operation(); } catch (Exception e) { failure = e; } }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(3)), "WPF route smoke exceeded 3 minutes.");
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        return result!;
    }
    private static void Layout(FrameworkElement root, double width, double height)
    {
        root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    }
    // A new navigation/filter can start multiple async DB reads independently of language.
    // Measure language only after all accumulated cached views finish pending loads and the
    // context factory is quiet for longer than the production 300ms debounce interval.
    private static void WaitQuiet(IReadOnlyList<object> models, Func<int> count, string route)
    {
        var overall = Stopwatch.StartNew(); var quiet = Stopwatch.StartNew(); var last = count();
        while (overall.Elapsed < TimeSpan.FromSeconds(12))
        {
            Pump(Task.Delay(50));
            var now = count();
            bool busy = models.Any(model =>
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var type = model.GetType();
                return type.GetField("_isLoading", flags)?.GetValue(model) is true
                    || type.GetField("_isBusy", flags)?.GetValue(model) is true
                    || type.GetField("_isInitializing", flags)?.GetValue(model) is true
                    || type.GetField("_isInitialized", flags)?.GetValue(model) is false;
            });
            if (busy || now != last) { quiet.Restart(); last = now; }
            else if (quiet.ElapsedMilliseconds >= 450) return;
        }
        throw new TimeoutException("Pending asynchronous navigation/filter work did not settle: " + route);
    }
    private static void Pump(Task task)
    {
        var timer = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException("WPF async operation exceeded 30 seconds.");
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame); Thread.Sleep(5);
        }
        task.GetAwaiter().GetResult();
    }
    private static List<string> Labels(DependencyObject view) => Children<TextBlock>(view).Select(t => t.Text)
        .Concat(Children<ContentControl>(view).Select(x => x.Content as string ?? ""))
        .Concat(Children<DataGrid>(view).SelectMany(g => g.Columns).Select(c => c.Header as string ?? ""))
        .Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.Ordinal).ToList();
    private static IEnumerable<T> Children<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var nested in Children<T>(child)) yield return nested;
        }
    }
    private static void Capture(FrameworkElement root, string path)
    {
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); encoder.Save(file);
    }
}
