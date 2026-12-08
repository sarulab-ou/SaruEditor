using System.Windows;
using System.Windows.Controls;

namespace SaruEditor;

public sealed class UpdateProgressWindow : Window
{
    private readonly CancellationTokenSource cancellation = new();
    private readonly TextBlock message = new() { Text = "新しいバージョンを確認しています…", Margin = new Thickness(0, 0, 0, 16) };
    public CancellationToken Token => cancellation.Token;

    public UpdateProgressWindow()
    {
        Title = "SaruEditor の更新";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(message);
        panel.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 5, Margin = new Thickness(0, 0, 0, 20) });
        var cancel = new Button { Content = "キャンセル", HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(16, 5, 16, 5) };
        cancel.Click += (_, _) => { cancellation.Cancel(); cancel.IsEnabled = false; };
        panel.Children.Add(cancel);
        Content = panel;
        Closing += (_, _) => cancellation.Cancel();
    }

    public void SetMessage(string text) => message.Text = text;
}
