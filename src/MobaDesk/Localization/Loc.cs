using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using MobaDesk.Services;

namespace MobaDesk.Ui;

/// <summary>
/// Attached properties that keep XAML text in sync with <see cref="Localization"/>.
/// Register visual roots so a language switch updates already-realized elements instantly.
/// </summary>
public class Loc
{
    private static readonly List<WeakReference<Visual>> Roots = new();

    public static readonly AttachedProperty<string?> KeyProperty =
        AvaloniaProperty.RegisterAttached<Loc, Control, string?>("Key", null);

    public static readonly AttachedProperty<string?> PlaceholderProperty =
        AvaloniaProperty.RegisterAttached<Loc, Control, string?>("Placeholder", null);

    public static readonly AttachedProperty<string?> ToolTipProperty =
        AvaloniaProperty.RegisterAttached<Loc, Control, string?>("ToolTip", null);

    static Loc()
    {
        KeyProperty.Changed.AddClassHandler<Control>((element, _) => Apply(element));
        PlaceholderProperty.Changed.AddClassHandler<Control>((element, _) => Apply(element));
        ToolTipProperty.Changed.AddClassHandler<Control>((element, _) => Apply(element));
    }

    public static string? GetKey(Control element) => element.GetValue(KeyProperty);
    public static void SetKey(Control element, string? value) => element.SetValue(KeyProperty, value);

    public static string? GetPlaceholder(Control element) => element.GetValue(PlaceholderProperty);
    public static void SetPlaceholder(Control element, string? value) => element.SetValue(PlaceholderProperty, value);

    public static string? GetToolTip(Control element) => element.GetValue(ToolTipProperty);
    public static void SetToolTip(Control element, string? value) => element.SetValue(ToolTipProperty, value);

    public static void Register(Visual root)
    {
        lock (Roots)
        {
            for (var i = Roots.Count - 1; i >= 0; i--)
            {
                if (!Roots[i].TryGetTarget(out _))
                {
                    Roots.RemoveAt(i);
                }
            }

            if (!Roots.Any(r => r.TryGetTarget(out var target) && ReferenceEquals(target, root)))
            {
                Roots.Add(new WeakReference<Visual>(root));
            }
        }

        ApplyTree(root);
    }

    public static void ApplyTree(Visual? root)
    {
        if (root == null)
        {
            return;
        }

        if (root is Control control)
        {
            Apply(control);
        }

        foreach (var child in root.GetVisualChildren())
        {
            ApplyTree(child);
        }
    }

    public static void ApplyAll()
    {
        List<Visual> roots = new();
        lock (Roots)
        {
            for (var i = Roots.Count - 1; i >= 0; i--)
            {
                if (Roots[i].TryGetTarget(out var target))
                {
                    roots.Add(target);
                }
                else
                {
                    Roots.RemoveAt(i);
                }
            }
        }

        foreach (var root in roots)
        {
            ApplyTree(root);
        }
    }

    private static void Apply(Control element)
    {
        var key = GetKey(element);
        if (!string.IsNullOrEmpty(key))
        {
            var text = Localization.T(key);
            switch (element)
            {
                case TextBlock textBlock:
                    textBlock.Text = text;
                    break;
                case Avalonia.Controls.MenuItem menuItem:
                    menuItem.Header = text;
                    break;
                case ContentControl contentControl:
                    contentControl.Content = text;
                    break;
            }
        }

        var placeholder = GetPlaceholder(element);
        if (!string.IsNullOrEmpty(placeholder))
        {
            var text = Localization.T(placeholder);
            switch (element)
            {
                case TextBox textBox:
                    textBox.PlaceholderText = text;
                    break;
                case ComboBox comboBox:
                    comboBox.PlaceholderText = text;
                    break;
            }
        }

        var toolTip = GetToolTip(element);
        if (!string.IsNullOrEmpty(toolTip))
        {
            ToolTip.SetTip(element, Localization.T(toolTip));
        }
    }
}
