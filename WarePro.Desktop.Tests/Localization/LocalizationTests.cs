using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using QuanLyHangHoa.Localization;
using QuanLyHangHoa.ViewModels;
using QuanLyHangHoa.Views;

namespace QuanLyHangHoa.Tests.Localization;

public sealed class LocalizationTests
{
    [Fact]
    public void Language_is_local_profile_preference_with_vietnamese_default()
    {
        var path = Path.Combine(Path.GetTempPath(), "WarePro-localization-test-" + Guid.NewGuid().ToString("N"), "language.txt");
        try
        {
            var loc = new Localizer(path);
            Assert.Equal("vi", loc.Language);
            Assert.Equal("Ngôn ngữ giao diện", loc["shell.language"]);
            loc.Language = "en";
            Assert.Equal("Interface language", loc["shell.language"]);
            Assert.Equal("en", new Localizer(path).Language);
            loc.Language = "unrecognized";
            Assert.Equal("en", loc.Language);
            Assert.Equal("Ngôn ngữ giao diện", new Localizer(null).Translate("Interface language"));
            Assert.Equal("Customer-entered value", loc.Translate("Customer-entered value"));
            loc.Language = "vi";
            Assert.Equal("vi", new Localizer(path).Language);
        }
        finally
        {
            File.Delete(path);
            if (Directory.Exists(Path.GetDirectoryName(path))) Directory.Delete(Path.GetDirectoryName(path)!);
        }
    }

    [Fact]
    public void Message_templates_translate_only_literals_preserving_even_known_user_labels()
    {
        var loc = new Localizer(null);
        const string userValue = "Đã ghi sổ"; // also a known application label; do not change inside a capture
        const string code = "Q{2}-Á";
        var original = $"{userValue}\n\nMã lỗi: {code}";
        loc.Language = "en";
        Assert.Equal($"{userValue}\n\nError code: {code}", loc.Message(original));
        Assert.Equal("user content without matching template", loc.Message("user content without matching template"));
        loc.Language = "vi";
        Assert.Equal(original, loc.Message($"{userValue}\n\nError code: {code}"));
    }

    [Fact]
    public void Language_events_and_display_labels_do_not_modify_identifiers()
    {
        var loc = new Localizer(null);
        var languageChanges = 0;
        var indexerChanges = 0;
        loc.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Localizer.Language)) languageChanges++; if (e.PropertyName == "Item[]") indexerChanges++; };
        var raw = "Draft";
        Assert.Equal("Nháp", loc.Display(raw));
        loc.Language = "en";
        Assert.Equal("Draft", loc.Display(raw));
        Assert.Equal("Draft", raw);
        loc.Language = "en";
        Assert.Equal(1, languageChanges);
        Assert.Equal(1, indexerChanges);
    }

    [Fact]
    public void Actual_Wpf_login_form_and_existing_themed_badges_switch_in_place()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var old = Loc.Current;
            Loc.Current = new Localizer(null);
            SmokeWpfApplication? app = null;
            try
            {
                app = new SmokeWpfApplication { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.InitializeComponent(); // No App.OnStartup/DB read; load actual production resource dictionaries.
                var view = new LoginView();
                var loginRoot = Assert.IsAssignableFrom<FrameworkElement>(view.Content);
                Layout(loginRoot, 460, 600);
                var vm = Assert.IsType<LoginViewModel>(view.DataContext);
                var form = Children<TextBox>(loginRoot).Single(t => BindingOperations.GetBindingExpression(t, TextBox.TextProperty)?.ParentBinding.Path.Path == "Username");
                var password = Children<PasswordBox>(loginRoot).Single();
                var picker = Children<LanguagePicker>(loginRoot).Single();
                form.SetCurrentValue(TextBox.TextProperty, "QA user - Đà Nẵng");
                password.Password = "QA-local-only";
                vm.ErrorMessage = "Vui lòng nhập tên tài khoản và mật khẩu!";
                Layout(loginRoot, 460, 600);
                Assert.Equal("Đăng nhập - WarePro", view.Title);
                Assert.Contains(Children<TextBlock>(loginRoot), t => t.Text == vm.ErrorMessage);

                var badgeTemplate = Assert.IsType<DataTemplate>(app.FindResource("BooleanStatusBadgeTemplate"));
                var badge = Assert.IsAssignableFrom<FrameworkElement>(badgeTemplate.LoadContent());
                badge.DataContext = new { IsActive = true };
                Layout(badge, 160, 40);
                Assert.Contains(Children<TextBlock>(badge), t => t.Text == "HOẠT ĐỘNG");

                var timer = Stopwatch.StartNew();
                picker.SetCurrentValue(ComboBox.SelectedValueProperty, "en");
                Layout(loginRoot, 460, 600);
                Layout(badge, 160, 40);
                timer.Stop();
                Assert.Equal("en", Loc.Current.Language);
                Assert.Equal("Sign in - WarePro", view.Title);
                Assert.Contains(Children<TextBlock>(loginRoot), t => t.Text == "Enter your username and password.");
                Assert.Contains(Children<TextBlock>(badge), t => t.Text == "ACTIVE");
                Assert.Same(form, Children<TextBox>(loginRoot).Single(t => BindingOperations.GetBindingExpression(t, TextBox.TextProperty)?.ParentBinding.Path.Path == "Username"));
                Assert.Same(vm, view.DataContext);
                Assert.Equal("QA user - Đà Nẵng", form.Text);
                Assert.Equal("QA-local-only", password.Password);
                Assert.Equal("Vui lòng nhập tên tài khoản và mật khẩu!", vm.ErrorMessage);
                Assert.True(timer.ElapsedMilliseconds < 1000, $"Switch/re-layout took {timer.ElapsedMilliseconds}ms");

                var credential = new SqlCredentialPromptView();
                var credentialRoot = Assert.IsAssignableFrom<FrameworkElement>(credential.Content);
                Layout(credentialRoot, 460, 445);
                Assert.Equal("Database connection - WarePro", credential.Title);
                var sqlName = Assert.IsType<TextBox>(credential.FindName("UserNameInput"));
                sqlName.Text = "QA_account";
                var credentialPicker = Children<LanguagePicker>(credentialRoot).Single();
                credentialPicker.SetCurrentValue(ComboBox.SelectedValueProperty, "vi");
                Layout(credentialRoot, 460, 445);
                Layout(loginRoot, 460, 600);
                Assert.Equal("Kết nối cơ sở dữ liệu - WarePro", credential.Title);
                Assert.Equal("QA_account", sqlName.Text);
                Assert.Equal("Đăng nhập - WarePro", view.Title);
                Assert.Equal("QA-local-only", password.Password);
                Assert.Equal("vi", picker.SelectedValue);
            }
            catch (Exception ex) { failure = ex; }
            finally { Loc.Current = old; if (app is not null) app.Shutdown(); Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "WPF isolated form test did not finish.");
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void Layout(FrameworkElement element, double width, double height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    }
    private static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var item = VisualTreeHelper.GetChild(root, i);
            if (item is T match) yield return match;
            foreach (var child in Children<T>(item)) yield return child;
        }
    }
}
