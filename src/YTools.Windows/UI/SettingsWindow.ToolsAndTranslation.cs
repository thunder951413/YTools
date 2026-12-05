using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using YTools.Core;
using YTools.Infrastructure;
using YTools.Models;
using YTools.Services;

namespace YTools.UI;

public partial class SettingsWindow
{
    private UserControl BuildTranslationPage()
    {
        var page = new UserControl();
        var stack = new StackPanel();
        var settings = _preferences?.AITranslation ?? AITranslationSettings.Default;
        void Update(Func<AITranslationSettings, AITranslationSettings> change)
        {
            if (_preferences is not null) { _preferences.AITranslation = change(_preferences.AITranslation); }
        }

        stack.Children.Add(Header("AI 翻译"));
        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("HintText"),
            TextWrapping = TextWrapping.Wrap,
            Text = "默认关闭。启用后，在启动器输入关键词加文字（如 fy hello）或按快捷键打开翻译窗口，"
                + "待译文本会发送到下方配置的接口（仅 HTTPS；http 只允许本机 localhost 模型）。不跟随重定向、不保存 Cookie，API Key 使用 Windows 数据保护加密保存。"
        });
        var enabled = new CheckBox
        {
            Content = "启用 AI 翻译",
            Margin = new Thickness(0, 6, 0, 6),
            IsChecked = settings.Enabled,
            ToolTip = "关闭时不会发出任何翻译请求"
        };
        enabled.Click += (_, _) => Update(current => current with { Enabled = enabled.IsChecked == true });
        stack.Children.Add(RegisterTarget("AITranslationEnabled", enabled));

        stack.Children.Add(SubHeader("接口"));
        var baseUrl = new TextBox { Text = settings.BaseUrl, Margin = new Thickness(0, 2, 0, 4) };
        var model = new TextBox { Text = settings.Model, Margin = new Thickness(0, 2, 0, 4) };
        var endpointStatus = new TextBlock { Style = (Style)FindResource("HintText"), TextWrapping = TextWrapping.Wrap };
        var apiKey = new PasswordBox { Margin = new Thickness(0, 2, 0, 4) };
        var keyStatus = new TextBlock { Style = (Style)FindResource("HintText") };
        string? displayedEndpoint = null;
        var keyStatusGeneration = 0;
        async Task RefreshKeyStatusAsync(AITranslationSettings current)
        {
            var generation = ++keyStatusGeneration;
            keyStatus.Text = "正在读取当前接口的 API Key 状态…";
            var hasKey = await Task.Run(() => AITranslationService.Shared.HasApiKey(current));
            if (generation != keyStatusGeneration) { return; }
            keyStatus.Text = hasKey
                ? "已为当前接口加密保存 API Key。留空并保存可清除。"
                : "当前接口尚未保存 API Key。升级前保存的 Key 需重新填写（本机 Ollama 可无 Key）。";
        }

        void ValidateEndpoint()
        {
            var current = _preferences?.AITranslation ?? settings;
            var valid = TranslationEndpointPolicy.TryCreateRequestUri(current.BaseUrl, current.Format, out var url, out var rejection);
            endpointStatus.Text = valid ? $"请求地址：{url}" : rejection.Message();
            endpointStatus.SetResourceReference(TextBlock.ForegroundProperty, valid ? "TextSecondaryBrush" : "ErrorBrush");
            var endpoint = valid ? url.AbsoluteUri : "";
            if (displayedEndpoint != endpoint)
            {
                displayedEndpoint = endpoint;
                apiKey.Clear();
                apiKey.IsEnabled = valid;
                _ = RefreshKeyStatusAsync(current);
            }
        }

        var format = new ComboBox
        {
            ItemsSource = Enum.GetValues<TranslationApiFormat>()
                .Select(value => new EnumOption(value == TranslationApiFormat.Anthropic ? "Anthropic" : "OpenAI 兼容", value)).ToList(),
            DisplayMemberPath = nameof(EnumOption.Title),
            SelectedValuePath = nameof(EnumOption.Value),
            SelectedValue = settings.Format
        };
        format.SelectionChanged += (_, _) =>
        {
            if (format.SelectedValue is TranslationApiFormat value) { Update(current => current with { Format = value }); ValidateEndpoint(); }
        };
        var provider = new ComboBox
        {
            ItemsSource = Enum.GetValues<AITranslationProvider>().Select(value => new EnumOption(value.Title(), value)).ToList(),
            DisplayMemberPath = nameof(EnumOption.Title),
            SelectedValuePath = nameof(EnumOption.Value),
            SelectedValue = settings.Provider
        };
        provider.SelectionChanged += (_, _) =>
        {
            if (provider.SelectedValue is not AITranslationProvider value) { return; }
            // A preset only fills the editable fields; "custom" keeps what is there.
            Update(current => value == AITranslationProvider.Custom
                ? current with { Provider = value }
                : current with { Provider = value, BaseUrl = value.BaseUrl(), Model = value.DefaultModel(), Format = value.Format() });
            if (value != AITranslationProvider.Custom)
            {
                baseUrl.Text = value.BaseUrl();
                model.Text = value.DefaultModel();
                format.SelectedValue = value.Format();
            }

            ValidateEndpoint();
        };
        stack.Children.Add(SettingRow("服务商", RegisterTarget("AITranslationProvider", provider)));
        stack.Children.Add(SettingRow("接口格式", format));
        baseUrl.LostFocus += (_, _) => { Update(current => current with { BaseUrl = baseUrl.Text }); ValidateEndpoint(); };
        model.LostFocus += (_, _) => Update(current => current with { Model = model.Text });
        stack.Children.Add(SettingRow("接口地址", baseUrl));
        stack.Children.Add(endpointStatus);
        stack.Children.Add(SettingRow("模型", model));
        ValidateEndpoint();

        stack.Children.Add(SettingRow("API Key", RegisterTarget("AITranslationAPIKey", apiKey)));
        var keyButtons = new StackPanel { Orientation = Orientation.Horizontal };
        keyButtons.Children.Add(Button("加密保存 API Key", async () =>
        {
            var current = _preferences?.AITranslation ?? settings;
            var saveEndpoint = displayedEndpoint;
            var input = apiKey.Password;
            apiKey.Clear();
            var error = await AITranslationService.Shared.SaveApiKeyAsync(input, current);
            if (saveEndpoint == displayedEndpoint)
            {
                await RefreshKeyStatusAsync(_preferences?.AITranslation ?? settings);
            }
            if (error is not null)
            {
                MessageBox.Show(this, error, "AI 翻译", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }));
        keyButtons.Children.Add(Button("测试翻译", async () =>
        {
            if (_preferences is null) { return; }
            try
            {
                // Uses the saved settings as they are: nothing is sent while the switch is off.
                var output = await AITranslationService.Shared.TranslateAsync("你好，世界", _preferences.AITranslation);
                MessageBox.Show(this, $"你好，世界 → {output.Text}", "AI 翻译测试成功", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, exception.Message, "AI 翻译测试失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }));
        stack.Children.Add(keyButtons);
        keyStatus.TextWrapping = TextWrapping.Wrap;
        stack.Children.Add(keyStatus);

        stack.Children.Add(SubHeader("语言与使用"));
        IReadOnlyList<EnumOption> languages = Enum.GetValues<TranslationLanguage>()
            .Select(value => new EnumOption(value.Title(), value)).ToList();
        var primary = new ComboBox
        {
            ItemsSource = languages,
            DisplayMemberPath = nameof(EnumOption.Title),
            SelectedValuePath = nameof(EnumOption.Value),
            SelectedValue = settings.PrimaryLanguage
        };
        primary.SelectionChanged += (_, _) =>
        {
            if (primary.SelectedValue is TranslationLanguage value) { Update(current => current with { PrimaryLanguage = value }); }
        };
        var secondary = new ComboBox
        {
            ItemsSource = languages,
            DisplayMemberPath = nameof(EnumOption.Title),
            SelectedValuePath = nameof(EnumOption.Value),
            SelectedValue = settings.SecondaryLanguage
        };
        secondary.SelectionChanged += (_, _) =>
        {
            if (secondary.SelectedValue is TranslationLanguage value) { Update(current => current with { SecondaryLanguage = value }); }
        };
        stack.Children.Add(SettingRow("母语", RegisterTarget("AITranslationLanguages", primary)));
        stack.Children.Add(SettingRow("互译语言", secondary));
        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("HintText"),
            Text = "自动判断方向：母语文本译成互译语言，其他文本译成母语；翻译窗口中可随时切换方向。"
        });
        var keywords = new TextBox { Text = settings.Keywords, Margin = new Thickness(0, 2, 0, 4) };
        keywords.LostFocus += (_, _) => Update(current => current with { Keywords = keywords.Text });
        stack.Children.Add(SettingRow("启动器关键词", keywords));
        var delay = new Slider
        {
            Minimum = AITranslationSettings.MinimumLiveDelayMilliseconds,
            Maximum = AITranslationSettings.MaximumLiveDelayMilliseconds,
            TickFrequency = 100,
            IsSnapToTickEnabled = true,
            Value = settings.LiveDelayMilliseconds,
            VerticalAlignment = VerticalAlignment.Center
        };
        var delayText = new TextBlock { Style = (Style)FindResource("HintText"), Text = $"输入停顿 {settings.LiveDelayMilliseconds} ms 后发送请求" };
        delay.ValueChanged += (_, args) =>
        {
            var milliseconds = (int)args.NewValue;
            delayText.Text = $"输入停顿 {milliseconds} ms 后发送请求";
            Update(current => current with { LiveDelayMilliseconds = milliseconds });
        };
        stack.Children.Add(SettingRow("停顿后翻译", delay));
        stack.Children.Add(delayText);
        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("HintText"),
            Text = $"翻译窗口快捷键：{(_preferences?.TranslatorHotKey ?? HotKeyDefinition.TranslatorDefault).DisplayString}（可在“快捷键”中更改）。"
        });
        page.Content = Scroll(stack);
        return page;
    }

    private static Grid SettingRow(string label, FrameworkElement control)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var labelText = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 13
        };
        labelText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        grid.Children.Add(labelText);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        return grid;
    }

    private UserControl BuildSnippetsPage()
    {
        var page = new UserControl();
        var stack = new StackPanel();
        stack.Children.Add(Header("文本片段"));
        var status = new TextBlock { Style = (Style)FindResource("HintText") };
        status.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(SnippetManager.StorageStatus)) { Source = _snippets });
        System.Windows.Automation.AutomationProperties.SetLiveSetting(status, System.Windows.Automation.AutomationLiveSetting.Polite);
        stack.Children.Add(status);
        stack.Children.Add(new TextBlock { Text = "修改自动加密保存；空白草稿不会出现在启动器结果中。", Style = (Style)FindResource("HintText") });
        _snippetFilter = new TextBox { Tag = "搜索标题、关键词、分类或内容", Margin = new Thickness(0, 8, 0, 8), ToolTip = "搜索标题、关键词、分类或内容" };
        System.Windows.Automation.AutomationProperties.SetName(_snippetFilter, "筛选文本片段");
        _snippetFilter.TextChanged += (_, _) => { _editingSnippetId = null; RefreshSnippets(); };
        stack.Children.Add(_snippetFilter);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _snippetList = new ListBox { ItemsSource = _snippetItems, DisplayMemberPath = nameof(SnippetItem.Title), Height = 360 };
        System.Windows.Automation.AutomationProperties.SetName(_snippetList, "文本片段列表");
        grid.Children.Add(_snippetList);
        var editor = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
        Grid.SetColumn(editor, 1);
        var title = LabeledTextBox("标题", double.NaN);
        var keyword = LabeledTextBox("关键词", double.NaN);
        var collection = LabeledTextBox("分类", double.NaN);
        var content = new TextBox { Height = 170, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        System.Windows.Automation.AutomationProperties.SetName(content, "片段内容");
        foreach (var field in new[] { title, keyword, collection }) { editor.Children.Add(field.Label); editor.Children.Add(field.Box); }
        editor.Children.Add(new TextBlock { Text = "内容（支持 {date} {time} {clipboard} {cursor}）", Style = (Style)FindResource("HintText") });
        editor.Children.Add(content);
        grid.Children.Add(editor);
        stack.Children.Add(grid);
        _loadSnippetEditor = item =>
        {
            _loadingSnippetEditor = true;
            try
            {
                if (title.Box.Text != (item?.Title ?? "")) { title.Box.Text = item?.Title ?? ""; }
                if (keyword.Box.Text != (item?.Keyword ?? "")) { keyword.Box.Text = item?.Keyword ?? ""; }
                if (collection.Box.Text != (item?.Collection ?? "")) { collection.Box.Text = item?.Collection ?? ""; }
                if (content.Text != (item?.Content ?? "")) { content.Text = item?.Content ?? ""; }
                editor.IsEnabled = item is not null;
            }
            finally { _loadingSnippetEditor = false; }
        };
        void UpdateSelected()
        {
            if (_loadingSnippetEditor || _refreshingSnippets || _editingSnippetId is not { } id) { return; }
            _snippets?.Update(id, title: title.Box.Text, keyword: keyword.Box.Text, content: content.Text, collection: collection.Box.Text);
        }
        title.Box.TextChanged += (_, _) => UpdateSelected(); keyword.Box.TextChanged += (_, _) => UpdateSelected();
        collection.Box.TextChanged += (_, _) => UpdateSelected(); content.TextChanged += (_, _) => UpdateSelected();
        _snippetList.SelectionChanged += (_, _) =>
        {
            if (_refreshingSnippets) { return; }
            var item = _snippetList.SelectedItem as SnippetItem;
            _editingSnippetId = item?.Id;
            _loadSnippetEditor(item);
            if (_snippets is not null) { _ = _snippets.FlushPendingChangesAsync(); }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(Button("新建", () =>
        {
            if (_snippets is null || !_snippets.IsLoaded) { return; }
            _editingSnippetId = _snippets.CreateDraft();
            _snippetFilter.Text = "";
            RefreshSnippets();
        }));
        buttons.Children.Add(Button("删除", () =>
        {
            var item = _snippets?.Items.FirstOrDefault(item => item.Id == _editingSnippetId);
            if (item is null || MessageBox.Show(this, "删除此片段？此操作无法撤销。", "删除片段", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) { return; }
            _snippets?.Delete(item);
        }));
        buttons.Children.Add(Button("立即保存 / 重试", async () => { if (_snippets is not null) { await _snippets.FlushPendingChangesAsync(); } }));
        stack.Children.Insert(3, buttons);
        _snippetCount = new TextBlock { Style = (Style)FindResource("HintText") };
        stack.Children.Add(_snippetCount);
        page.Content = Scroll(stack);
        RefreshSnippets();
        return page;
    }


    private void RefreshSnippets()
    {
        if (_refreshingSnippets) { return; }
        _refreshingSnippets = true;
        try
        {
            var term = _snippetFilter?.Text.Trim() ?? "";
            var source = _snippets?.Items ?? [];
            var matches = source.Where(item => string.IsNullOrEmpty(term) || new[] { item.Title, item.Keyword, item.Collection, item.Content }
                .Any(value => value.Contains(term, StringComparison.OrdinalIgnoreCase))).ToList();
            var selected = source.FirstOrDefault(item => item.Id == _editingSnippetId) ?? matches.FirstOrDefault();
            if (selected is not null && matches.All(item => item.Id != selected.Id)) { matches.Insert(0, selected); }
            _editingSnippetId = selected?.Id;
            _snippetItems.Clear();
            foreach (var item in matches) { _snippetItems.Add(item); }
            if (_snippetList is not null) { _snippetList.SelectedItem = selected; }
            // Keep the text controls intact during edits to preserve caret and IME composition.
            _loadSnippetEditor?.Invoke(selected);
            if (_snippetCount is not null) { _snippetCount.Text = $"{matches.Count} / {source.Count} 条片段"; }
        }
        finally { _refreshingSnippets = false; }
    }

}
