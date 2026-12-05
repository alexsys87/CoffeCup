using CoffeCup.App.Localization;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace CoffeCup.App.Services;

/// <summary>Confirmation dialogs as Fluent ContentDialog shown in MainWindow's ContentDialogHost.</summary>
public sealed class DialogService
{
    private readonly IContentDialogService _contentDialogs;

    public DialogService(IContentDialogService contentDialogs) => _contentDialogs = contentDialogs;

    public async Task<bool> ConfirmAsync(string title, string message, string primaryText, bool destructive = false, string? closeText = null)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new System.Windows.Controls.TextBlock { Text = message, TextWrapping = System.Windows.TextWrapping.Wrap, MaxWidth = 460 },
            PrimaryButtonText = primaryText,
            CloseButtonText = closeText ?? Loc.Get("Cancel"),
            DefaultButton = ContentDialogButton.Close,
            PrimaryButtonAppearance = destructive ? ControlAppearance.Danger : ControlAppearance.Primary,
        };

        var result = await _contentDialogs.ShowAsync(dialog, CancellationToken.None);
        return result == ContentDialogResult.Primary;
    }

    /// <summary>Long read-only text (lists, command output) that the user can select and copy.</summary>
    public Task ShowTextAsync(string title, string intro, string text)
    {
        var panel = new System.Windows.Controls.StackPanel { Width = 640 };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = intro, TextWrapping = System.Windows.TextWrapping.Wrap, Margin = new System.Windows.Thickness(0, 0, 0, 8) });
        panel.Children.Add(new System.Windows.Controls.TextBox
        {
            Text = text,
            IsReadOnly = true,
            Height = 360,
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 12,
            TextWrapping = System.Windows.TextWrapping.NoWrap,
            HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
        });
        var dialog = new ContentDialog
        {
            Title = title,
            Content = panel,
            CloseButtonText = Loc.Get("Close"),
            DefaultButton = ContentDialogButton.Close,
            DialogMaxWidth = 720,
        };

        return _contentDialogs.ShowAsync(dialog, CancellationToken.None);
    }
}
