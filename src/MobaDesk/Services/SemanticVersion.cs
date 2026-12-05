namespace MobaDesk.Services;

/// <summary>
/// Small semantic-version comparer for update feeds. Supports 2-4 numeric components plus
/// SemVer pre-release identifiers (<c>1.2.0-beta.2</c>); build metadata is ignored.
/// </summary>
internal sealed class SemanticVersion : IComparable<SemanticVersion>
{
    private SemanticVersion(int major, int minor, int patch, int revision, string[] preRelease)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Revision = revision;
        PreRelease = preRelease;
    }

    public int Major { get; }

    public int Minor { get; }

    public int Patch { get; }

    public int Revision { get; }

    public string[] PreRelease { get; }

    public static SemanticVersion Parse(string value)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0)
        {
            throw new FormatException("版本号为空。");
        }

        if (text[0] is 'v' or 'V')
        {
            text = text[1..];
        }

        var plus = text.IndexOf('+');
        if (plus >= 0)
        {
            text = text[..plus];
        }

        string[] preRelease = Array.Empty<string>();
        var dash = text.IndexOf('-');
        if (dash >= 0)
        {
            var pre = text[(dash + 1)..];
            text = text[..dash];
            if (pre.Length == 0)
            {
                throw new FormatException($"无法识别的版本号：{value}");
            }

            preRelease = pre.Split('.');
        }

        var parts = text.Split('.');
        if (parts.Length is < 1 or > 4)
        {
            throw new FormatException($"无法识别的版本号：{value}");
        }

        var numbers = new int[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out var number) || number < 0)
            {
                throw new FormatException($"无法识别的版本号：{value}");
            }

            numbers[i] = number;
        }

        return new SemanticVersion(numbers[0], numbers[1], numbers[2], numbers[3], preRelease);
    }

    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var core = Major.CompareTo(other.Major);
        if (core != 0) return core;
        core = Minor.CompareTo(other.Minor);
        if (core != 0) return core;
        core = Patch.CompareTo(other.Patch);
        if (core != 0) return core;
        core = Revision.CompareTo(other.Revision);
        if (core != 0) return core;

        // A release is newer than any of its pre-releases.
        if (PreRelease.Length == 0 && other.PreRelease.Length == 0) return 0;
        if (PreRelease.Length == 0) return 1;
        if (other.PreRelease.Length == 0) return -1;

        var count = Math.Min(PreRelease.Length, other.PreRelease.Length);
        for (var i = 0; i < count; i++)
        {
            var comparison = CompareIdentifier(PreRelease[i], other.PreRelease[i]);
            if (comparison != 0) return comparison;
        }

        return PreRelease.Length.CompareTo(other.PreRelease.Length);
    }

    private static int CompareIdentifier(string left, string right)
    {
        var leftNumeric = int.TryParse(left, out var leftValue);
        var rightNumeric = int.TryParse(right, out var rightValue);
        if (leftNumeric && rightNumeric)
        {
            return leftValue.CompareTo(rightValue);
        }

        // Numeric identifiers always have lower precedence than alphanumeric ones.
        if (leftNumeric) return -1;
        if (rightNumeric) return 1;
        return string.CompareOrdinal(left, right);
    }
}
