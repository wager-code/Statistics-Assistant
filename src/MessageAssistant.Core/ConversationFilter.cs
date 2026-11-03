namespace MessageAssistant.Core;
public static class ConversationFilter
{
    // Names remain searchable snapshots. A selected native conversation also
    // matches by its exact stable ID, independently of later names or aliases.
    public static string ExactName(string name)=>"group-name:"+name;
    public static string Display(string query)=>query.StartsWith("group-name:",StringComparison.Ordinal)?query[11..]:query;
    public static bool Matches(string name,string? id,string query)=>query.StartsWith("group-name:",StringComparison.Ordinal)?string.Equals(name,query[11..],StringComparison.Ordinal):query.Length==0||name.Contains(query,StringComparison.OrdinalIgnoreCase)||string.Equals(id,query,StringComparison.Ordinal);
}
