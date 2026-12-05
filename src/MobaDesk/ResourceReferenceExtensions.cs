using Avalonia;
using Avalonia.Controls;

namespace MobaDesk;

/// <summary>
/// WinUI's <c>SetResourceReference</c> has no direct Avalonia counterpart. This binds the
/// property to the live resource instead, so the value keeps following theme/variant changes.
/// </summary>
public static class ResourceReferenceExtensions
{
    public static void SetResourceReference(this AvaloniaObject target, AvaloniaProperty property, object key)
    {
        if (target is not IResourceHost host)
        {
            return;
        }

        target.Bind(property, host.GetResourceObservable(key).ToBinding());
    }
}
