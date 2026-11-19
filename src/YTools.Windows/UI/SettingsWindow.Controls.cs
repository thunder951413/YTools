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
    private UIElement Header(string text)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 2) };
        panel.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("SectionHeader") });
        var separator = new Border
        {
            Height = 1,
            Margin = new Thickness(0, 0, 0, 10)
        };
        separator.SetResourceReference(Border.BackgroundProperty, "BorderBrush");
        panel.Children.Add(separator);
        return panel;
    }

    private UIElement SubHeader(string text)
    {
        return new TextBlock { Text = text, Style = (Style)FindResource("SubHeader") };
    }

    private CheckBox CheckBox(string label, string binding, string tooltip)
    {
        var box = new CheckBox
        {
            Content = label,
            Margin = new Thickness(0, 6, 0, 6),
            ToolTip = tooltip
        };
        box.SetBinding(
            System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
            new System.Windows.Data.Binding(binding)
            {
                Mode = System.Windows.Data.BindingMode.TwoWay,
                UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged
            });
        return RegisterTarget(binding, box);
    }

    private UIElement SliderRow(
        string label,
        string binding,
        double min,
        double max,
        double tick,
        double valueMultiplier = 1,
        string valueSuffix = "",
        string? detail = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        var labelText = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 13
        };
        labelText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        grid.Children.Add(labelText);
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            TickFrequency = tick,
            IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        slider.SetBinding(
            RangeBase.ValueProperty,
            new System.Windows.Data.Binding(binding)
            {
                Mode = System.Windows.Data.BindingMode.TwoWay,
                UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged
            });
        RegisterTarget(binding, slider);
        Grid.SetColumn(slider, 1);
        grid.Children.Add(slider);
        var valueText = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            FontSize = 12
        };
        valueText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        valueText.SetBinding(
            TextBlock.TextProperty,
            new System.Windows.Data.Binding(binding)
            {
                Converter = new ScaledValueTextConverter(valueMultiplier, valueSuffix)
            });
        Grid.SetColumn(valueText, 2);
        grid.Children.Add(valueText);
        if (string.IsNullOrWhiteSpace(detail))
        {
            return grid;
        }

        return new StackPanel
        {
            Children =
            {
                grid,
                new TextBlock
                {
                    Text = detail,
                    Style = (Style)FindResource("HintText"),
                    Margin = new Thickness(170, -4, 0, 6),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        };
    }

    private UIElement ComboRow(string label, string binding, IReadOnlyList<EnumOption> options)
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
        var combo = new ComboBox
        {
            ItemsSource = options,
            DisplayMemberPath = nameof(EnumOption.Title),
            SelectedValuePath = nameof(EnumOption.Value),
            VerticalAlignment = VerticalAlignment.Center
        };
        combo.SetBinding(
            Selector.SelectedValueProperty,
            new System.Windows.Data.Binding(binding)
            {
                Mode = System.Windows.Data.BindingMode.TwoWay,
                UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged
            });
        RegisterTarget(binding, combo);
        Grid.SetColumn(combo, 1);
        grid.Children.Add(combo);
        return grid;
    }

    private (TextBlock Label, TextBox Box) LabeledTextBox(string label, double width)
    {
        var labelText = new TextBlock
        {
            Text = label,
            Style = (Style)FindResource("RowLabel")
        };
        var box = new TextBox
        {
            Width = width,
            HorizontalAlignment = double.IsNaN(width) ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
            Margin = new Thickness(0, 2, 0, 4)
        };
        return (labelText, box);
    }

    private static Button Button(string content, Action click, Thickness? margin = null)
    {
        var button = new Button
        {
            Content = content,
            Margin = margin ?? new Thickness(0, 8, 8, 0),
            Padding = new Thickness(12, 5, 12, 5)
        };
        button.Click += (_, _) => click();
        return button;
    }

    private static ScrollViewer Scroll(UIElement content)
    {
        return new ScrollViewer
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }


    private void ApplyDarkTitleBar()
    {
        var dark = _preferences is { } preferences
            ? ThemeService.IsDarkEffective(preferences)
            : ThemeService.IsSystemDark();
        var handle = new WindowInteropHelper(this).Handle;
        var value = dark ? 1 : 0;
        if (handle != IntPtr.Zero)
        {
            _ = DwmSetWindowAttribute(handle, 20, ref value, sizeof(int));
        }
    }

    private sealed class AliasEntry
    {
        public AliasEntry(string target, string aliases)
        {
            Target = target;
            Aliases = aliases;
        }

        public string Target { get; }

        public string Aliases { get; set; }
    }

    private sealed class CustomApplicationEntry
    {
        public CustomApplicationEntry(string path, string aliases)
        {
            Path = path;
            Name = System.IO.Path.GetFileName(path);
            Aliases = aliases;
        }

        public string Name { get; }

        public string Path { get; }

        public string Aliases { get; set; }
    }

    private sealed class ScaledValueTextConverter : System.Windows.Data.IValueConverter
    {
        private readonly double _multiplier;
        private readonly string _suffix;

        public ScaledValueTextConverter(double multiplier, string suffix)
        {
            _multiplier = multiplier;
            _suffix = suffix;
        }

        public object Convert(
            object? value,
            Type targetType,
            object? parameter,
            System.Globalization.CultureInfo culture)
        {
            if (value is not IConvertible convertible)
            {
                return "";
            }

            var scaled = convertible.ToDouble(culture) * _multiplier;
            var format = _multiplier == 1 ? "0.##" : "0";
            return scaled.ToString(format, culture) + _suffix;
        }

        public object ConvertBack(
            object? value,
            Type targetType,
            object? parameter,
            System.Globalization.CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class HotKeyRecorder : Border
    {
        private readonly TextBlock _display = new()
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            FontWeight = FontWeights.SemiBold
        };

        public HotKeyRecorder(string title)
        {
            var titleText = new TextBlock
            {
                Text = title,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            _display.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            Child = new StackPanel
            {
                Children =
                {
                    titleText,
                    _display
                }
            };
            SetResourceReference(BackgroundProperty, "InputBackgroundBrush");
            SetResourceReference(BorderBrushProperty, "BorderBrush");
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(8);
            Padding = new Thickness(12, 8, 12, 8);
            Margin = new Thickness(0, 6, 0, 6);
            MinHeight = 54;
            Focusable = true;
            Cursor = Cursors.Hand;
            MouseLeftButtonDown += OnMouseLeftButtonDown;
            PreviewKeyDown += OnPreviewKeyDown;
            GotKeyboardFocus += (_, _) =>
            {
                SetResourceReference(BackgroundProperty, "SelectionBrush");
                SetResourceReference(BorderBrushProperty, "AccentBrush");
            };
            LostKeyboardFocus += (_, _) =>
            {
                SetResourceReference(BackgroundProperty, "InputBackgroundBrush");
                SetResourceReference(BorderBrushProperty, "BorderBrush");
            };
        }

        public event Action<HotKeyDefinition>? Changed;

        public void Bind(HotKeyDefinition definition)
        {
            _display.Text = definition.DisplayString;
        }

        private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Border does not take keyboard focus on mouse clicks by default.
            // Explicitly focusing it makes the recorder reliably usable even
            // when a child TextBlock is the original hit-test target.
            Focus();
            Keyboard.Focus(this);
            e.Handled = true;
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            var modifiers = Keyboard.Modifiers;
            var hasModifier = modifiers != ModifierKeys.None;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var isModifierKey = key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;
            if (!hasModifier || isModifierKey)
            {
                return;
            }

            var hotKeyModifiers = HotKeyModifiers.None;
            if (modifiers.HasFlag(ModifierKeys.Control))
            {
                hotKeyModifiers |= HotKeyModifiers.Control;
            }

            if (modifiers.HasFlag(ModifierKeys.Alt))
            {
                hotKeyModifiers |= HotKeyModifiers.Alt;
            }

            if (modifiers.HasFlag(ModifierKeys.Shift))
            {
                hotKeyModifiers |= HotKeyModifiers.Shift;
            }

            if (modifiers.HasFlag(ModifierKeys.Windows))
            {
                hotKeyModifiers |= HotKeyModifiers.Windows;
            }

            var definition = new HotKeyDefinition(
                KeyInterop.VirtualKeyFromKey(key),
                hotKeyModifiers);
            _display.Text = definition.DisplayString;
            Changed?.Invoke(definition);
            e.Handled = true;
        }
    }

    internal sealed record EnumOption(string Title, object Value);

    private sealed record NavItem(string Title, string Glyph, string SectionId);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

internal static class EnumMetadata
{
    public static IReadOnlyList<SettingsWindow.EnumOption> ThemeOptions()
    {
        return Enum.GetValues<AppTheme>()
            .Select(value => new SettingsWindow.EnumOption(value.Title(), value))
            .ToList();
    }

    public static IReadOnlyList<SettingsWindow.EnumOption> AccentOptions()
    {
        return Enum.GetValues<AppAccentColor>()
            .Select(value => new SettingsWindow.EnumOption(value.Title(), value))
            .ToList();
    }

    public static IReadOnlyList<SettingsWindow.EnumOption> StyleOptions()
    {
        return Enum.GetValues<LauncherAppearanceStyle>()
            .Select(value => new SettingsWindow.EnumOption(value.Title(), value))
            .ToList();
    }

    public static IReadOnlyList<SettingsWindow.EnumOption> PositionOptions()
    {
        return Enum.GetValues<PanelPosition>()
            .Select(value => new SettingsWindow.EnumOption(value.Title(), value))
            .ToList();
    }

    public static IReadOnlyList<SettingsWindow.EnumOption> ScreenOptions()
    {
        return Enum.GetValues<ScreenPreference>()
            .Select(value => new SettingsWindow.EnumOption(value.Title(), value))
            .ToList();
    }

    public static IReadOnlyList<SettingsWindow.EnumOption> FileNavigationSortOptions()
    {
        return Enum.GetValues<FileNavigationSort>()
            .Select(value => new SettingsWindow.EnumOption(value.Title(), value))
            .ToList();
    }

    public static IReadOnlyList<SettingsWindow.EnumOption> RetentionOptions()
    {
        return new[] { 1, 7, 30, 90 }
            .Select(days => new SettingsWindow.EnumOption($"{days} 天", days))
            .ToList();
    }
}
