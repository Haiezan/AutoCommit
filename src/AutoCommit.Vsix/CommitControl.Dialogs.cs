using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using AutoCommit.Core;

namespace AutoCommit.Vsix;

internal sealed partial class CommitControl
{
    private bool Confirm(string title, string message, string accept, string decline = "取消")
    {
        var dialog = new Window { Title = title, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var owner = Window.GetWindow(this); if (owner != null) dialog.Owner = owner;
        StyleWindow(dialog);
        var panel = new StackPanel { Margin = new Thickness(12) }; dialog.Content = Scroll(panel);
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) });
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var no = new Button { Content = decline, IsCancel = true, IsDefault = true, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
        var yes = new Button { Content = accept, Padding = new Thickness(14, 6, 14, 6) }; yes.Click += (s, e) => dialog.DialogResult = true;
        buttons.Children.Add(no); buttons.Children.Add(yes); panel.Children.Add(buttons); dialog.Loaded += (s, e) => no.Focus();
        return dialog.ShowDialog() == true;
    }

    private enum CopyChoice { Cancel, Reload, Copy }

    private CopyChoice ConfirmStaleCopy(string reason)
    {
        var choice = CopyChoice.Cancel;
        var dialog = new Window { Title = "复制前核对说明", Width = 500, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = Window.GetWindow(this) };
        StyleWindow(dialog);
        var panel = new StackPanel { Margin = new Thickness(12) }; dialog.Content = Scroll(panel);
        panel.Children.Add(new TextBlock { Text = reason + "\n你可以重新读取变更，或明确选择复制当前说明。", TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 18) });
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var cancelButton = new Button { Content = "取消", IsCancel = true, IsDefault = true };
        var reloadButton = new Button { Content = "重新读取" };
        var copyButton = new Button { Content = "仍复制此说明" };
        foreach (var button in new[] { cancelButton, reloadButton, copyButton }) {
            button.Padding = new Thickness(12, 6, 12, 6); button.Margin = new Thickness(4);
            buttons.Children.Add(button);
        }
        cancelButton.Click += (s, e) => dialog.DialogResult = false;
        reloadButton.Click += (s, e) => { choice = CopyChoice.Reload; dialog.DialogResult = true; };
        copyButton.Click += (s, e) => { choice = CopyChoice.Copy; dialog.DialogResult = true; };
        panel.Children.Add(buttons); dialog.Loaded += (s, e) => cancelButton.Focus();
        dialog.ShowDialog(); return choice;
    }

    private bool ConfirmCommit(ChangeSnapshot selected, string message)
    {
        var tfvc = selected.Branch.StartsWith("TFVC / ", StringComparison.Ordinal);
        var dialog = new Window { Title = tfvc ? "确认签入 TFS 服务器" : "确认提交到本地 Git",
            Width = 620, Height = 590, ResizeMode = ResizeMode.CanResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = Window.GetWindow(this) };
        StyleWindow(dialog);
        var shell = new DockPanel { Margin = new Thickness(12) }; dialog.Content = shell;
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Bottom); shell.Children.Add(buttons);
        var no = new Button { Content = "取消", IsCancel = true, IsDefault = true };
        var yes = new Button { Content = tfvc ? "签入服务器" : "提交到本地" };
        foreach (var button in new[] { no, yes }) {
            button.Padding = new Thickness(14, 6, 14, 6); button.Margin = new Thickness(4); buttons.Children.Add(button);
        }
        no.Click += (s, e) => dialog.DialogResult = false;
        yes.Click += (s, e) => dialog.DialogResult = true;
        var panel = new Grid();
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star),
                                      GridLength.Auto, new GridLength(1, GridUnitType.Star) })
            panel.RowDefinitions.Add(new RowDefinition { Height = height });
        var scroll = Scroll(panel);
        shell.Children.Add(scroll);
        panel.RowDefinitions[2].MinHeight = 80;
        panel.RowDefinitions[4].MinHeight = 80;
        scroll.SizeChanged += (s, e) => panel.Height = Math.Max(320, scroll.ActualHeight);
        panel.Children.Add(new TextBlock { Text = (tfvc ? "工作区：" + selected.Branch.Substring("TFVC / ".Length) : "分支：" + selected.Branch) + "\n范围：" + selected.Root +
            "\n" + selected.Files.Count + (tfvc ? " 项 Team Explorer 包含的更改，均位于所选目录范围内。" : " 个暂存文件；提交后不会推送。"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        panel.Children.Add(new TextBlock { Text = "变更文件", FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBox { Text = FormatFiles(selected), IsReadOnly = true,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto });
        panel.Children.Add(new TextBlock { Text = "提交说明", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) });
        panel.Children.Add(new TextBox { Text = message, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        AutomationProperties.SetName(panel.Children[2], "待写入的变更文件");
        AutomationProperties.SetName(panel.Children[4], "待写入的提交说明");
        for (var row = 0; row < panel.Children.Count; row++) Grid.SetRow(panel.Children[row], row);
        dialog.Loaded += (s, e) => no.Focus();
        return dialog.ShowDialog() == true;
    }
}
