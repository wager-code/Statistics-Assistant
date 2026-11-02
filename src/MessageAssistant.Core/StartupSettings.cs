namespace MessageAssistant.Core;
public sealed record StartupState(bool Enabled,string Detail);
public interface IStartupControl{Task<StartupState> ReadAsync();Task<StartupState> SetAsync(bool enabled);}
public static class StartupCommand
{
    public static string Build(string executable,bool portable){if(!Path.IsPathFullyQualified(executable)||!executable.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||executable.Any(c=>char.IsControl(c)||c=='"'))throw new ArgumentException("启动路径无效。");return "\""+Path.GetFullPath(executable)+"\""+(portable?" --portable":"");}
}
