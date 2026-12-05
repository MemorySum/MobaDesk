using Avalonia;
using FluentIcons.Common;
using MobaDesk.Models;

namespace MobaDesk.Views;

/// <summary>
/// One flattened line in the session sidebar: either a folder header or a session.
/// </summary>
public sealed class SidebarRow
{
    private SidebarRow()
    {
    }

    public bool IsFolder { get; private init; }
    public ConnectionProfile? Profile { get; private init; }
    public string Folder { get; private init; } = "";
    public bool IsExpanded { get; private init; }
    public int Count { get; private init; }
    public double Indent { get; private init; }

    public Symbol ChevronSymbol => IsExpanded ? Symbol.ChevronDown : Symbol.ChevronRight;

    public string CountText => Count.ToString();

    public Thickness RowMargin => new(Indent, 0, 0, 0);

    public bool FolderVisibility => IsFolder;

    public bool ProfileVisibility => !IsFolder;

    public bool CountVisibility => Count > 0;

    public static SidebarRow ForFolder(string name, int count, bool expanded) => new()
    {
        IsFolder = true,
        Folder = name,
        Count = count,
        IsExpanded = expanded
    };

    public static SidebarRow ForProfile(ConnectionProfile profile, double indent) => new()
    {
        Profile = profile,
        Folder = profile.Group ?? "",
        Indent = indent
    };
}
