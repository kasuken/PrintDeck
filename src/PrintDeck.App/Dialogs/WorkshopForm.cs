using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PrintDeck.Services;

namespace PrintDeck.Dialogs;

internal sealed class WorkshopForm(string title, string action)
{
    public StackPanel Fields { get; } = new() { Spacing = 12, MinWidth = 300 };

    public TextBox Text(string label, string value = "", int maxLength = 160, bool multiline = false)
    {
        var box = new TextBox { Header = label, Text = value, MaxLength = maxLength, AcceptsReturn = multiline, TextWrapping = TextWrapping.Wrap };
        Fields.Children.Add(box);
        return box;
    }

    public NumberBox Number(string label, decimal value)
    {
        var box = new NumberBox { Header = label, Value = (double)value, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        Fields.Children.Add(box);
        return box;
    }

    public void Note(string text) => Fields.Children.Add(new TextBlock
    {
        Text = text, TextWrapping = TextWrapping.Wrap,
        Style = (Style)Application.Current.Resources["MutedTextStyle"]
    });

    public async Task<bool> ShowAsync(Action save)
    {
        var error = new InfoBar { IsOpen = false, IsClosable = false, Severity = InfoBarSeverity.Error };
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(error);
        panel.Children.Add(new ScrollViewer { Content = Fields, MaxHeight = 520, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var dialog = new ContentDialog
        {
            Title = title, Content = panel, PrimaryButtonText = action, CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary, XamlRoot = Ui.Root
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            try { save(); }
            catch (Exception ex) when (WorkshopUi.IsDataError(ex))
            {
                args.Cancel = true;
                error.Title = "Check these details";
                error.Message = ex.Message;
                error.IsOpen = true;
                PrinterService.Instance.AddLog("warn", $"Workshop: {ex.Message}");
            }
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public static decimal Value(NumberBox box)
    {
        if (!double.IsFinite(box.Value)) throw new ArgumentException($"{box.Header} is required.");
        return checked((decimal)box.Value);
    }
}
