namespace NotificationProbe.Core;

public sealed record LimitedTexts(string[] Texts, bool Truncated);

public static class VisibleTextLimit
{
    public const int MaxElements = 32;
    public const int MaxCharacters = 32768;
    public static LimitedTexts Apply(IEnumerable<string> source)
    {
        var result = new List<string>();
        int remaining = MaxCharacters;
        bool truncated = false;
        foreach (var text in source)
        {
            if (result.Count >= MaxElements) { truncated = true; break; }
            var safe = text ?? "";
            if (safe.Length > remaining)
            {
                // Avoid slicing between a UTF-16 surrogate pair.
                int take = remaining;
                if (take > 0 && char.IsHighSurrogate(safe[take - 1])) take--;
                result.Add(safe[..take]); truncated = true; break;
            }
            result.Add(safe); remaining -= safe.Length;
        }
        return new(result.ToArray(), truncated);
    }
}
