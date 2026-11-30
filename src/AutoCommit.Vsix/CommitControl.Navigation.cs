using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AutoCommit.Core;
using Microsoft.VisualStudio.Imaging;
using Task = System.Threading.Tasks.Task;

namespace AutoCommit.Vsix;

internal sealed partial class CommitControl
{
    private sealed class ToolPage : ContentControl
    {
        internal string Title { get; set; } = "";
        internal ToolPage()
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            VerticalContentAlignment = VerticalAlignment.Stretch;
            Focusable = false;
        }
    }

    private readonly ToolPage details = new ToolPage { Title = "完整变更" };
    private readonly ToolPage diagnostics = new ToolPage { Title = "运行详情" };

    private readonly ContentControl pageHost = new ContentControl {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch,
        Focusable = false
    };
    private readonly TextBlock pageTitle = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button back = new Button { Content = "返回提交说明", HorizontalAlignment = HorizontalAlignment.Left };
    private ToolPage? currentPage;

    private void Navigate(ToolPage page)
    {
        currentPage = page;
        pageHost.Content = page;
        back.Visibility = Visible(page != compose);
        pageTitle.Visibility = Visible(page != compose);
        pageTitle.Text = page.Title;
        summary.Visibility = refresh.Visibility = Visible(page == compose);
        pageHost.UpdateLayout();
    }

    private ContextMenu ConfigureNavigation(DockPanel shell)
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        var more = new Button();
        SetToolIcon(more, KnownMonikers.Ellipsis, "更多操作");
        SetToolIcon(refresh, KnownMonikers.Refresh, "读取变更 (Alt+R)");
        SetToolIcon(copy, KnownMonikers.Copy, "复制提交说明");
        SetToolIcon(back, KnownMonikers.Previous, "返回提交说明");
        actions.Children.Add(refresh);
        actions.Children.Add(more);
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        more.Click += (s, e) => { menu.PlacementTarget = more; menu.IsOpen = true; };
        back.Click += (s, e) => { Navigate(compose); result.Focus(); };
        var title = new DockPanel();
        title.Children.Add(back);
        title.Children.Add(pageTitle);
        summary.TextWrapping = TextWrapping.NoWrap;
        summary.TextTrimming = TextTrimming.CharacterEllipsis;
        summary.VerticalAlignment = VerticalAlignment.Center;
        title.Children.Add(summary);
        var navigation = ActionRow(title, actions);
        navigation.Margin = new Thickness(6, 0, 2, 0);
        DockPanel.SetDock(navigation, Dock.Top);
        shell.Children.Add(navigation);
        shell.Children.Add(pageHost);
        foreach (var page in new[] { details, settingsSection, diagnostics, CreateAbout() }) {
            var item = new MenuItem { Header = page.Title };
            item.Click += (s, e) => { Navigate(page); back.Focus(); };
            menu.Items.Add(item);
        }
        Navigate(compose);
        return menu;
    }

    private void ConfigureActionCommands(ContextMenu menu)
    {
        var generateCommand = RegisterAction("生成提交说明", generate, GenerateAsync,
            () => cancellation == null && (snapshot?.HasChanges == true || snapshot?.CanStageAll == true) &&
                CommitGenerator.ValidateSettings(CurrentSettings(), true).Length == 0);
        var copyCommand = RegisterAction("复制说明", copy, CopyDraftAsync,
            () => cancellation == null && !string.IsNullOrWhiteSpace(result.Text));
        var generateItem = new MenuItem { Header = "重新生成…", Command = generateCommand, CommandTarget = this };
        var copyItem = new MenuItem { Header = "复制说明", Command = copyCommand, CommandTarget = this };
        menu.Items.Insert(0, copyItem);
        menu.Items.Insert(0, generateItem);
        menu.Opened += (s, e) => {
            copyItem.Visibility = Visible(currentPage == compose && ActualWidth < 410 && !string.IsNullOrWhiteSpace(result.Text));
            generateItem.Visibility = Visible(copyItem.Visibility == Visibility.Visible && draft.Matches(snapshot));
        };
        SizeChanged += (s, e) => UpdateActions();
    }

    private RoutedCommand RegisterAction(string name, Button button, Func<Task> execute, Func<bool> canExecute)
    {
        var command = new RoutedUICommand(name, button == copy ? "CopyDraft" : "GenerateDraft", typeof(CommitControl));
        CommandBindings.Add(new CommandBinding(command, (s, e) => _ = execute(),
            (s, e) => e.CanExecute = canExecute()));
        button.Command = command;
        button.CommandTarget = this;
        return command;
    }
}
