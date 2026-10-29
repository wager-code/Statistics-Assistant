using System.Text.RegularExpressions;

namespace WeChatUiProbe;

internal static class GroupHeaderPolicy
{
    public static bool Matches(string label, string group)
    {
        if (string.IsNullOrWhiteSpace(group)) return false;
        if (string.Equals(label, group, StringComparison.Ordinal)) return true;
        // Only a separately delimited member count is allowed after the exact group name.
        return Regex.IsMatch(label, "\\A" + Regex.Escape(group) + @"[ \t]*(?:\([1-9][0-9]{0,5}\)|（[1-9][0-9]{0,5}）)\z",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    }
}
