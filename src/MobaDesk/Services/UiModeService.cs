using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using System.Runtime.CompilerServices;

namespace MobaDesk.Services;

/// <summary>
/// "Elegant" adds soft entrance/transition animations and translucent surfaces;
/// "Simple" keeps everything instant and flat. Both keep the chosen window material.
/// </summary>
public static class UiModeService
{
    public const string Elegant = "Elegant";
    public const string Simple = "Simple";

    /// <summary>Generation counter per element so rapid toggles don't apply stale completions.</summary>
    private static readonly ConditionalWeakTable<Animatable, Generation> Running = new();

    private sealed class Generation
    {
        public int Value;
    }

    public static bool IsElegant(string? mode) =>
        !string.Equals(mode, Simple, StringComparison.OrdinalIgnoreCase);

    public static void ConfigureList(ItemsControl list, string mode)
    {
        // Avalonia has no item container transitions; the reposition animation is a no-op here.
    }

    /// <summary>Fades and lifts an element into view. Instant in simple mode.</summary>
    public static void PlayEntrance(Control element, string mode, double offset = 10, int durationMs = 260)
    {
        if (!IsElegant(mode) || !element.IsAttachedToVisualTree())
        {
            element.Opacity = 1;
            ResetTranslate(element);
            return;
        }

        var transform = EnsureTransform(element);
        transform.Y = offset;
        element.Opacity = 0;

        var ease = new CubicEaseOut();
        var duration = TimeSpan.FromMilliseconds(durationMs);

        RunTracked(element, Fade(element, 0, 1, duration, ease));
        // TransformAnimator needs the Visual as the animation subject; it finds the transform on it.
        RunTracked(element, Move(transform, TranslateTransform.YProperty, offset, 0, duration, ease));
    }

    /// <summary>Shows or hides the sidebar with a short fade/slide in elegant mode.</summary>
    public static void SetSidebarVisible(Control sidebar, ColumnDefinition column,
        bool visible, string mode, double width = 296)
    {
        if (!IsElegant(mode))
        {
            sidebar.IsVisible = visible;
            column.Width = visible ? new GridLength(width) : new GridLength(0);
            sidebar.Opacity = 1;
            ResetTranslate(sidebar);
            return;
        }

        var transform = EnsureTransform(sidebar);
        var ease = new CubicEaseOut();

        if (visible)
        {
            sidebar.IsVisible = true;
            column.Width = new GridLength(width);
            sidebar.Opacity = 0;
            transform.X = -28;
            RunTracked(sidebar, Fade(sidebar, 0, 1, TimeSpan.FromMilliseconds(220), ease));
            RunTracked(sidebar, Move(transform, TranslateTransform.XProperty, -28, 0, TimeSpan.FromMilliseconds(220), ease));
        }
        else
        {
            var fade = Fade(sidebar, sidebar.Opacity, 0, TimeSpan.FromMilliseconds(180), ease);
            var slide = Move(transform, TranslateTransform.XProperty, transform.X, -28, TimeSpan.FromMilliseconds(180), ease);
            var generation = NextGeneration(sidebar);

            _ = HideWhenDone(sidebar, column, transform, generation, fade, slide, width);
        }
    }

    private static async Task HideWhenDone(Control sidebar, ColumnDefinition column,
        TranslateTransform transform, int generation, Animation fade, Animation slide, double width)
    {
        await Task.WhenAll(fade.RunAsync(sidebar), slide.RunAsync(sidebar));
        if (GenerationOf(sidebar) != generation)
        {
            return;
        }

        sidebar.IsVisible = false;
        column.Width = new GridLength(0);
        sidebar.Opacity = 1;
        transform.X = 0;
    }

    private static Animation Fade(Visual target, double from, double to, TimeSpan duration, Easing ease) =>
        new()
        {
            Duration = duration,
            Easing = ease,
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0d),
                    Setters = { new Setter(Visual.OpacityProperty, from) }
                },
                new KeyFrame
                {
                    Cue = new Cue(1d),
                    Setters = { new Setter(Visual.OpacityProperty, to) }
                }
            }
        };

    private static Animation Move(TranslateTransform target, StyledProperty<double> property,
        double from, double to, TimeSpan duration, Easing ease) =>
        new()
        {
            Duration = duration,
            Easing = ease,
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0d),
                    Setters = { new Setter(property, from) }
                },
                new KeyFrame
                {
                    Cue = new Cue(1d),
                    Setters = { new Setter(property, to) }
                }
            }
        };

    private static async void RunTracked(Animatable owner, Animation animation)
    {
        var generation = NextGeneration(owner);
        try
        {
            await animation.RunAsync(owner);
        }
        catch (Exception ex)
        {
            Log.Warn($"Animation failed: {ex.Message}");
        }

        // Nothing to do on completion: the animation already left the final value in place.
        _ = generation;
    }

    private static int NextGeneration(Animatable owner)
    {
        var generation = Running.GetOrCreateValue(owner);
        return ++generation.Value;
    }

    private static int GenerationOf(Animatable owner) =>
        Running.TryGetValue(owner, out var generation) ? generation.Value : 0;

    private static TranslateTransform EnsureTransform(Control element)
    {
        if (element.RenderTransform is TranslateTransform translate)
        {
            return translate;
        }

        if (element.RenderTransform is not TransformGroup group)
        {
            group = new TransformGroup();
            element.RenderTransform = group;
        }

        foreach (var child in group.Children)
        {
            if (child is TranslateTransform existing)
            {
                return existing;
            }
        }

        translate = new TranslateTransform();
        group.Children.Add(translate);
        return translate;
    }

    private static void ResetTranslate(Control element)
    {
        if (element.RenderTransform is TranslateTransform translate)
        {
            translate.X = 0;
            translate.Y = 0;
        }
        else if (element.RenderTransform is TransformGroup group)
        {
            foreach (var child in group.Children)
            {
                if (child is TranslateTransform t)
                {
                    t.X = 0;
                    t.Y = 0;
                }
            }
        }
    }
}
