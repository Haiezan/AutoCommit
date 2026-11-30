using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Task = System.Threading.Tasks.Task;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Documents;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;
using System.Windows.Interop;
using System.Windows.Media;
using AutoCommit.Core;
using Microsoft.VisualStudio.Shell;

namespace AutoCommit.Vsix;

internal sealed partial class CommitControl
{
    private readonly Dictionary<TextBox, Window> views = new Dictionary<TextBox, Window>();
    private readonly Hyperlink openRules = Link("在编辑器中打开");
    private const string OldViewSuffix = "（上次查看的快照）";

    private void ConfigureChangeViews(StackPanel changes)
    {
        diff.TextWrapping = TextWrapping.NoWrap;
        diff.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        var rulePanel = new StackPanel();
        openRules.IsEnabled = false;
        rulePanel.Children.Add(ruleSource);
        rulePanel.Children.Add(new TextBlock(openRules) { Margin = new Thickness(0, 2, 0, 6) });
        rulePanel.Children.Add(rules);
        AddView("变更文件清单", files, files, false);
        AddView("差异预览", diff, diff, true);
        AddView("提交规范", rules, rulePanel, true);
        openRules.Click += (s, e) => {
            ThreadHelper.ThrowIfNotOnUIThread();
            try {
                if (snapshot == null || !File.Exists(loadedRulePath)) {
                    openRules.IsEnabled = false;
                    status.Text = "项目规范文件尚不存在，请重新读取变更。";
                    return;
                }
                VsShellUtilities.OpenDocument(ServiceProvider.GlobalProvider, loadedRulePath);
            } catch (Exception ex) { status.Text = "无法打开规范文件：" + ex.Message; }
        };
        ToolTipService.SetShowOnDisabled(openRules, true);
        UpdateRuleSource();

        void AddView(string title, TextBox source, FrameworkElement content, bool collapsible)
        {
            var enlarge = new Button();
            SetToolIcon(enlarge, KnownMonikers.PopOut, "在独立窗口查看" + title);
            enlarge.Click += (s, e) => _ = OpenViewAsync(title, source);
            var label = ThemeLabel(title);
            FrameworkElement heading = label;
            if (collapsible) {
                var toggle = new Expander { Header = label };
                AutomationProperties.SetName(toggle, title);
                BindExpandedContent(content, toggle);
                heading = toggle;
            }
            var header = ActionRow(heading, enlarge);
            header.Margin = new Thickness(0, 8, 0, 3);
            changes.Children.Add(header);
            changes.Children.Add(content);
        }
    }

    private void UpdateRuleSource()
    {
        ruleSource.Text = "本次规范来源：" + ruleOrigin + (rules.Text != loadedRuleText ? " · 使用临时修改" : "");
        openRules.ToolTip = openRules.IsEnabled ? "打开当前项目规范：" + loadedRulePath : "请先读取含 .auto/commit-rules.md 的项目范围。";
    }

    private async Task OpenViewAsync(string title, TextBox source)
    {
        try {
            if (views.TryGetValue(source, out var previous)) {
                if (!previous.Title.EndsWith(OldViewSuffix, StringComparison.Ordinal)) {
                    if (previous.WindowState == WindowState.Minimized) previous.WindowState = WindowState.Normal;
                    previous.Activate();
                    return;
                }
                previous.Close();
            }
            IReadOnlyList<FileDiffPreview>? previews = null;
            var notice = "";
            if (source == diff) {
                var selected = snapshot;
                if (selected == null || !IsLoaded) return;
                var revision = previewRevision;
                var ruleText = rules.Text;
                var budget = inputBudget;
                (previews, notice) = await Task.Run(() => (FileDiffPreview.FromSnapshot(selected),
                    CommitGenerator.PreviewNotice(selected, ruleText, budget).TrimEnd()));
                if (!IsLoaded || snapshot != selected || previewRevision != revision || views.ContainsKey(source)) return;
            }
            OpenView(title, source, previews, notice);
        } catch (Exception ex) { status.Text = "无法打开放大视图：" + ex.Message; }
    }

    private void OpenView(string title, TextBox source, IReadOnlyList<FileDiffPreview>? previews, string notice)
    {
        var owner = Window.GetWindow(this);
        var area = CurrentWorkArea();
        var window = new Window {
            Title = title + (snapshot == null ? "" : " — " + snapshot.Root),
            Width = Math.Min(1000, area.Width * 0.94), Height = Math.Min(720, area.Height * 0.90),
            Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, UseLayoutRounding = true
        };
        window.SetResourceReference(BackgroundProperty, VsBrushes.WindowKey);
        window.SetResourceReference(ForegroundProperty, VsBrushes.WindowTextKey);
        var panel = new DockPanel { Margin = new Thickness(12) };
        var caption = new TextBlock { Text = source == rules ? ruleSource.Text : summary.Text,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        if (notice.Length != 0) caption.Text += "\n" + notice;
        DockPanel.SetDock(caption, Dock.Top);
        panel.Children.Add(caption);
        var text = new TextBox { Text = previews == null ? source.Text : "当前范围没有变更文件。", IsReadOnly = true, IsUndoEnabled = false,
            FontFamily = source.FontFamily, TextWrapping = source == rules ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        text.SetResourceReference(BackgroundProperty, VsBrushes.WindowKey);
        text.SetResourceReference(ForegroundProperty, VsBrushes.WindowTextKey);
        AutomationProperties.SetName(text, title);
        ComboBox? filePicker = null;
        if (previews != null && previews.Count > 0) {
            filePicker = new ComboBox { ItemsSource = previews, DisplayMemberPath = nameof(FileDiffPreview.Path),
                Margin = new Thickness(0, 0, 0, 8) };
            AutomationProperties.SetName(filePicker, "选择差异文件");
            filePicker.SelectionChanged += (s, e) => {
                if (filePicker.SelectedItem is FileDiffPreview file) {
                    text.Text = file.Text;
                    text.ScrollToHome();
                    filePicker.ToolTip = file.Path;
                }
            };
            DockPanel.SetDock(filePicker, Dock.Top);
            panel.Children.Add(filePicker);
            filePicker.SelectedIndex = 0;
        }
        panel.Children.Add(text);
        StyleWindow(window);
        window.Content = panel;
        window.PreviewKeyDown += (s, e) => {
            if (e.Key == Key.Escape && filePicker?.IsDropDownOpen != true) { e.Handled = true; window.Close(); }
        };
        window.Closed += (s, e) => views.Remove(source);
        views.Add(source, window);
        window.Show();
    }

    private Size CurrentWorkArea()
    {
        var area = SystemParameters.WorkArea.Size;
        if (PresentationSource.FromVisual(this) is HwndSource host) {
            var monitor = System.Windows.Forms.Screen.FromHandle(host.Handle).WorkingArea;
            var dpi = VisualTreeHelper.GetDpi(this);
            area = new Size(monitor.Width / dpi.DpiScaleX, monitor.Height / dpi.DpiScaleY);
        }
        return area;
    }

    private void StyleWindow(Window window)
    {
        var area = CurrentWorkArea();
        window.MaxWidth = area.Width * 0.96;
        window.MaxHeight = area.Height * 0.94;
        window.UseLayoutRounding = true;
        window.ShowInTaskbar = false;
        window.Resources.MergedDictionaries.Add(CreateResources());
        window.SetResourceReference(BackgroundProperty, VsBrushes.WindowKey);
        window.SetResourceReference(ForegroundProperty, VsBrushes.WindowTextKey);
        window.FontFamily = FontFamily;
        window.FontSize = FontSize;
    }

    private static TextBlock ThemeLabel(string title)
    {
        var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, VsBrushes.WindowTextKey);
        return label;
    }

    private static ResourceDictionary CreateResources()
    {
        var resources = new ResourceDictionary();
        var button = new Style(typeof(Button), Application.Current?.TryFindResource(VsResourceKeys.ButtonStyleKey) as Style);
        button.Setters.Add(new Setter(PaddingProperty, new Thickness(8, 3, 8, 3)));
        button.Setters.Add(new Setter(MarginProperty, new Thickness(0, 2, 4, 2)));
        resources.Add(typeof(Button), button);
        var editor = new Style(typeof(TextBox), Application.Current?.TryFindResource(VsResourceKeys.TextBoxStyleKey) as Style);
        editor.Setters.Add(new Setter(BackgroundProperty, new DynamicResourceExtension(VsBrushes.WindowKey)));
        editor.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension(VsBrushes.WindowTextKey)));
        resources.Add(typeof(TextBox), editor);
        resources.Add(typeof(ComboBox), new Style(typeof(ComboBox), Application.Current?.TryFindResource(VsResourceKeys.ComboBoxStyleKey) as Style));
        resources.Add(typeof(CheckBox), new Style(typeof(CheckBox), Application.Current?.TryFindResource(VsResourceKeys.ThemedDialogCheckBoxStyleKey) as Style));
        return resources;
    }

    private static Grid ActionRow(FrameworkElement label, FrameworkElement action)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(label);
        Grid.SetColumn(action, 1);
        action.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(action);
        return row;
    }

    private static void BindExpandedContent(FrameworkElement content, Expander toggle)
    {
        content.SetBinding(VisibilityProperty, new Binding(nameof(Expander.IsExpanded)) {
            Source = toggle, Converter = new BooleanToVisibilityConverter()
        });
    }

    private static Hyperlink Link(string title)
    {
        var link = new Hyperlink(new Run(title));
        link.SetResourceReference(FrameworkContentElement.StyleProperty, VsResourceKeys.ThemedDialogHyperlinkStyleKey);
        AutomationProperties.SetName(link, title);
        return link;
    }

    private static void SetToolIcon(Button button, ImageMoniker moniker, string name)
    {
        button.SetResourceReference(StyleProperty, ToolBar.ButtonStyleKey);
        button.Content = new CrispImage { Moniker = moniker, Width = 16, Height = 16 };
        button.MinWidth = button.MinHeight = 26;
        button.Padding = new Thickness(4);
        button.Margin = new Thickness(1, 0, 1, 0);
        button.ToolTip = name;
        AutomationProperties.SetName(button, name);
    }

    private void MarkViewOld(TextBox source)
    {
        if (views.TryGetValue(source, out var window) && !window.Title.EndsWith(OldViewSuffix, StringComparison.Ordinal))
            window.Title += OldViewSuffix;
    }

    private void InvalidateViews()
    {
        foreach (var source in views.Keys) MarkViewOld(source);
    }

    private void CloseViews()
    {
        foreach (var window in views.Values.ToArray()) window.Close();
    }
}
