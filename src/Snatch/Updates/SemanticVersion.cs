using System;
using System.Linq;

namespace Snatch.Updates;

// Compare decimal strings by length, then digits. SemVer does not limit numeric
// identifiers to the range of Int32 or the four fields of System.Version.
internal sealed class SemanticVersion : IComparable<SemanticVersion>
{
    private readonly string[] core;
    private readonly string[] pre;
    internal string Value { get; }
    internal bool Stable => pre.Length == 0;

    private SemanticVersion(string value, string[] numbers, string[] prerelease)
    {
        Value = value;
        core = numbers;
        pre = prerelease;
    }

    internal static SemanticVersion Parse(string? tag)
    {
        if (tag is not { Length: > 0 and <= 160 }) throw new FormatException();
        string value = tag.StartsWith('v') ? tag[1..] : tag;
        var parts = value.Split('+', 2);
        var fields = parts[0].Split('-', 2);
        var core = fields[0].Split('.');
        string[] pre = fields.Length == 2 ? fields[1].Split('.') : [];
        if (core.Length != 3 || core.Any(id => !Numeric(id) || LeadingZero(id)) ||
            pre.Any(id => !Valid(id) || Numeric(id) && LeadingZero(id)) ||
            parts.Length == 2 && parts[1].Split('.').Any(id => !Valid(id)))
            throw new FormatException();
        return new(value, core, pre);
    }

    private static bool Numeric(string id) => id.Length > 0 && id.All(char.IsAsciiDigit);
    private static bool LeadingZero(string id) => id.Length > 1 && id[0] == '0';
    private static bool Valid(string id) => id.Length > 0 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private static int Compare(string a, string b)
    {
        bool left = Numeric(a), right = Numeric(b);
        if (left != right) return left ? -1 : 1;
        if (left && a.Length != b.Length) return a.Length.CompareTo(b.Length);
        return string.CompareOrdinal(a, b);
    }

    public int CompareTo(SemanticVersion? other)
    {
        if (other is null) return 1;
        for (int i = 0; i < 3; i++)
        {
            int result = Compare(core[i], other.core[i]);
            if (result != 0) return result;
        }
        if (Stable != other.Stable) return Stable ? 1 : -1;
        for (int i = 0; i < Math.Min(pre.Length, other.pre.Length); i++)
        {
            int result = Compare(pre[i], other.pre[i]);
            if (result != 0) return result;
        }
        return pre.Length.CompareTo(other.pre.Length);
    }
}
