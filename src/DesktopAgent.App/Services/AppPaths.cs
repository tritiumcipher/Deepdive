namespace DesktopAgent.App.Services;

public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OfflineDesktopAgent");

    public static string Models => Path.Combine(Root, "models");
    public static string Settings => Path.Combine(Root, "settings");
    public static string Database => Path.Combine(Root, "database");
    public static string History => Path.Combine(Root, "task-history");
    public static string Logs => Path.Combine(Root, "logs");
    public static string Cache => Path.Combine(Root, "cache");
    public static string Screenshots => Path.Combine(Root, "temporary-screenshots");
    public static string SpeechModels => Path.Combine(Root, "speech-models");
    public static string DatabaseFile => Path.Combine(Database, "agent.db");

    public static void EnsureCreated()
    {
        foreach (var path in new[] { Root, Models, Settings, Database, History, Logs, Cache, Screenshots, SpeechModels })
        {
            Directory.CreateDirectory(path);
        }
    }

    public static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OfflineDesktopAgent.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return AppContext.BaseDirectory;
    }
}
