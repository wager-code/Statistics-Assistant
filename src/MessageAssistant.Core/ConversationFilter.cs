namespace MessageAssistant.Core;
public static class ConversationFilter
{
    // Names remain searchable snapshots. A selected native conversation also
    // matches by its exact stable ID, independently of later names or aliases.
    public static string ExactName(string name)=>"group-name:"+name;
    public static string Session(string id,string? legacyGroup=null)=>"session:"+id+":"+(legacyGroup??"");
    public static string Display(string query)=>query.StartsWith("session:",StringComparison.Ordinal)&&query.Length>=41?"会话 "+query.Substring(8,8):query.StartsWith("group-name:",StringComparison.Ordinal)?query[11..]:query;
    public static bool Matches(string name,string? id,string query,string? sessionId=null)=>query.StartsWith("session:",StringComparison.Ordinal)?query.Length>=41&&(sessionId==query.Substring(8,32)||(sessionId is null&&query.Length>41&&name==query[41..])):query.StartsWith("group-name:",StringComparison.Ordinal)?string.Equals(name,query[11..],StringComparison.Ordinal):query.Length==0||name.Contains(query,StringComparison.OrdinalIgnoreCase)||string.Equals(id,query,StringComparison.Ordinal);
}
