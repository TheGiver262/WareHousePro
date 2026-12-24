using System.IO;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.ViewModels;

namespace QuanLyHangHoa.Tests.ViewModels;

public sealed class FirstLoginPasswordGateTests
{
    [Fact]
    public void Login_checks_mandatory_password_dialog_before_workspace_creation()
    {
        var source = File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..",
            "WarePro.Desktop", "ViewModels", "LoginViewModel.cs")));
        var guard = source.IndexOf("if (result.User.MustChangePassword)", StringComparison.Ordinal);
        var dialog = source.IndexOf("passwordDialog.ShowDialog()", StringComparison.Ordinal);
        var exit = source.IndexOf("return;", dialog, StringComparison.Ordinal);
        var workspace = source.IndexOf("new MainWindow", StringComparison.Ordinal);
        Assert.True(guard >= 0 && dialog > guard && exit > dialog && workspace > exit);
    }

    [Fact]
    public async Task Password_change_notifies_dialog_only_after_success()
    {
        var user = new AppUser { Id = 1, Username = "demo", IsActive = true, MustChangePassword = true, RowVersion = [1] };
        var calls = 0;
        var notifications = 0;
        var vm = new ChangePasswordViewModel(user,
            (_, _, _, _, _) => { calls++; return Task.CompletedTask; }, (_, _) => { });
        vm.PasswordChanged += (_, _) => notifications++;
        vm.CurrentPassword = "temporary";
        vm.NewPassword = "different-password";
        vm.ConfirmPassword = "mismatch";
        await vm.ChangePasswordCommand.ExecuteAsync(null);
        Assert.Equal(0, calls);
        Assert.Equal(0, notifications);
        vm.ConfirmPassword = vm.NewPassword;
        await vm.ChangePasswordCommand.ExecuteAsync(null);
        Assert.Equal(1, calls);
        Assert.Equal(1, notifications);
        Assert.Equal(string.Empty, vm.NewPassword);
    }
}
