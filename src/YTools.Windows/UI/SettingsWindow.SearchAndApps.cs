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
    private UserControl BuildSearchPage()
    {
        var page = new UserControl();
        var stack = new StackPanel();
        stack.Children.Add(Header("搜索内容"));
        var panel = new WrapPanel();
        foreach (var type in Enum.GetValues<SearchContentType>())
        {
            var box = new CheckBox
            {
                Content = type.Title(),
                Margin = new Thickness(0, 4, 18, 4),
                IsChecked = _preferences?.IsSearchContentEnabled(type) ?? true
            };
            box.Checked += (_, _) => _preferences?.SetSearchContent(type, true);
            box.Unchecked += (_, _) => _preferences?.SetSearchContent(type, false);
            panel.Children.Add(box);
        }

        stack.Children.Add(RegisterTarget("EnabledSearchContentTypes", panel));
        stack.Children.Add(CheckBox("默认结果包含文件", "IncludeFilesInDefaultResults", "关闭后仅输入 open/打开 等前缀时返回文件"));
        stack.Children.Add(SubHeader("文件导航"));
        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("HintText"),
            Text = "以 /、~ 或盘符开头浏览目录时的显示与排序。"
        });
        stack.Children.Add(CheckBox("显示隐藏文件", "FileNavigationShowsHiddenFiles", "在文件导航结果中包含隐藏文件"));
        stack.Children.Add(ComboRow("排序方式", "FileNavigationSort", EnumMetadata.FileNavigationSortOptions()));
        stack.Children.Add(CheckBox("升序排列", "FileNavigationSortAscending", "按所选方式升序排列，关闭则降序"));
        stack.Children.Add(CheckBox("文件夹优先", "FileNavigationFoldersFirst", "文件夹始终排在文件前面"));
        stack.Children.Add(SliderRow("最大结果数", "MaximumSearchResults", 3, 20, 1));
        stack.Children.Add(SliderRow(
            "输入停止后搜索",
            "SearchInputDelay",
            0.05,
            0.4,
            0.025,
            valueMultiplier: 1_000,
            valueSuffix: " 毫秒",
            detail: "应用与计算每次按键即时搜索；文件搜索和剪贴板历史在停顿达到该时间后才开始，文件搜索至少 300 毫秒。"));
        stack.Children.Add(SubHeader("搜索范围"));
        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("HintText"),
            Text = "留空时默认搜索用户目录（Everything 可用时不受范围限制）。"
        });
        var scopeList = new ListBox
        {
            ItemsSource = _scopePaths,
            Height = 120
        };
        stack.Children.Add(RegisterTarget("SearchScopePaths", scopeList));
        var scopeButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        scopeButtons.Children.Add(Button("添加目录", () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Multiselect = true };
            if (dialog.ShowDialog(this) == true)
            {
                foreach (var folder in dialog.FolderNames)
                {
                    _preferences?.AddSearchScope(folder);
                    if (!_scopePaths.Contains(folder))
                    {
                        _scopePaths.Add(folder);
                    }
                }
            }
        }));
        scopeButtons.Children.Add(Button("移除", () =>
        {
            if (scopeList.SelectedItem is string path)
            {
                _preferences?.RemoveSearchScope(path);
                _scopePaths.Remove(path);
            }
        }));
        stack.Children.Add(scopeButtons);
        page.Content = Scroll(stack);
        return page;
    }

    private UserControl BuildAliasesPage()
    {
        var page = new UserControl();
        var stack = new StackPanel();
        stack.Children.Add(Header("应用别名"));
        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("HintText"),
            Text = "为应用添加中文名、简称或拼音别名；多个别名用逗号或分号分隔。"
        });
        var aliasList = new ListBox
        {
            ItemsSource = _aliasEntries,
            DisplayMemberPath = nameof(AliasEntry.Target),
            Height = 150
        };
        stack.Children.Add(aliasList);
        var aliasText = new TextBox
        {
            Margin = new Thickness(0, 8, 0, 0),
            ToolTip = "别名，如：微信,wechat"
        };
        stack.Children.Add(aliasText);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(Button("添加应用…", () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "应用 (*.exe;*.lnk;*.appref-ms)|*.exe;*.lnk;*.appref-ms",
                Multiselect = false
            };
            if (dialog.ShowDialog(this) == true)
            {
                _preferences?.AddApplicationAliasTarget(dialog.FileName);
                if (_aliasEntries.All(entry => entry.Target != dialog.FileName))
                {
                    _aliasEntries.Add(new AliasEntry(dialog.FileName, ""));
                }
            }
        }));
        buttons.Children.Add(Button("保存别名", () =>
        {
            if (aliasList.SelectedItem is AliasEntry entry)
            {
                _preferences?.SetApplicationAliases(entry.Target, aliasText.Text);
                entry.Aliases = aliasText.Text;
                aliasList.Items.Refresh();
            }
        }));
        buttons.Children.Add(Button("移除", () =>
        {
            if (aliasList.SelectedItem is AliasEntry entry)
            {
                _preferences?.RemoveApplicationAliasTarget(entry.Target);
                _aliasEntries.Remove(entry);
            }
        }));
        stack.Children.Add(buttons);
        aliasList.SelectionChanged += (_, _) =>
        {
            if (aliasList.SelectedItem is AliasEntry entry)
            {
                aliasText.Text = entry.Aliases;
            }
        };
        page.Content = Scroll(stack);
        return page;
    }

    private UserControl BuildCustomApplicationsPage()
    {
        var page = new UserControl();
        var stack = new StackPanel();
        stack.Children.Add(Header("自定义应用"));
        stack.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("HintText"),
            Text = "添加本机应用或快捷方式后，它们会作为应用搜索结果显示。可为选中的应用设置搜索别名。"
        });

        var applicationList = new ListBox
        {
            ItemsSource = _customApplications,
            Height = 160,
            Margin = new Thickness(0, 6, 0, 0)
        };
        applicationList.ItemTemplate = CreateCustomApplicationTemplate();
        stack.Children.Add(applicationList);

        var applicationButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 8, 0, 0)
        };
        applicationButtons.Children.Add(Button("添加应用…", () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "应用 (*.exe;*.lnk;*.appref-ms)|*.exe;*.lnk;*.appref-ms",
                Multiselect = false
            };
            if (dialog.ShowDialog(this) == true && _preferences is not null)
            {
                var normalizedPath = _preferences.AddCustomApplication(dialog.FileName);
                if (normalizedPath is not null)
                {
                    _preferences.AddApplicationAliasTarget(normalizedPath);
                }
                RefreshCustomApplications();
            }
        }));
        applicationButtons.Children.Add(Button("移除", () =>
        {
            if (applicationList.SelectedItem is CustomApplicationEntry entry)
            {
                _preferences?.RemoveCustomApplication(entry.Path);
                RefreshCustomApplications();
            }
        }));
        stack.Children.Add(applicationButtons);

        stack.Children.Add(SubHeader("搜索别名"));
        var aliasText = new TextBox
        {
            ToolTip = "别名，如：微信,wechat"
        };
        stack.Children.Add(aliasText);
        stack.Children.Add(Button("保存别名", () =>
        {
            if (applicationList.SelectedItem is CustomApplicationEntry entry)
            {
                _preferences?.AddApplicationAliasTarget(entry.Path);
                _preferences?.SetApplicationAliases(entry.Path, aliasText.Text);
                entry.Aliases = aliasText.Text;
                applicationList.Items.Refresh();
            }
        }));
        applicationList.SelectionChanged += (_, _) =>
        {
            aliasText.Text = applicationList.SelectedItem is CustomApplicationEntry entry
                ? entry.Aliases
                : "";
        };

        page.Content = Scroll(stack);
        return page;
    }

    private DataTemplate CreateCustomApplicationTemplate()
    {
        var template = new DataTemplate(typeof(CustomApplicationEntry));
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(CustomApplicationEntry.Name)));
        name.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        panel.AppendChild(name);

        var path = new FrameworkElementFactory(typeof(TextBlock));
        path.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(CustomApplicationEntry.Path)));
        path.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        path.SetValue(TextBlock.FontSizeProperty, 12d);
        path.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        panel.AppendChild(path);
        template.VisualTree = panel;
        return template;
    }


    private void RefreshCustomApplications()
    {
        _customApplications.Clear();
        if (_preferences is null)
        {
            return;
        }

        foreach (var path in _preferences.CustomApplicationPaths)
        {
            _customApplications.Add(new CustomApplicationEntry(
                path,
                _preferences.ApplicationAliases.TryGetValue(path, out var aliases) ? aliases : ""));
        }
    }

}
