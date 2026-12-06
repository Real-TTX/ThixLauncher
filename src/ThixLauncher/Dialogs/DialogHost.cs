using Avalonia.Controls;

namespace ThixLauncher.Dialogs;

/// <summary>Shows a dialog: modal on its owner while that is visible, else (from the tray) as a window of its own in the middle of the screen.</summary>
internal static class DialogHost
{
    /// <summary>Shows <paramref name="dialog"/> and returns when it is closed.</summary>
    public static async Task ShowAsync(Window dialog, Window? owner)
    {
        if (owner is { IsVisible: true })
        {
            await dialog.ShowDialog(owner);
            return;
        }

        var closed = new TaskCompletionSource();
        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dialog.Topmost = true;
        dialog.ShowInTaskbar = true;
        dialog.Closed += (_, _) => closed.TrySetResult();
        dialog.Show();
        dialog.Activate();
        await closed.Task;
    }
}
