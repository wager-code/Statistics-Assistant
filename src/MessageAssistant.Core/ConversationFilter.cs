namespace MessageAssistant.Core;
public static class ConversationFilter
{
    // Names remain searchable snapshots. A selected native conversation also
    // matches by its exact stable ID, independently of later names or aliases.
    public static bool Matches(string name,string? id,string query)=>query.Length==0||name.Contains(query,StringComparison.OrdinalIgnoreCase)||string.Equals(id,query,StringComparison.Ordinal);
}
