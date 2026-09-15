namespace DeckBuilder.DataBuild.Tests;

public static class TestPaths
{
    public static string ConfigDir { get; } = FindUp("config", "tags.yaml");

    public static string FixturesDir { get; } = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    private static string FindUp(string folder, string marker)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, folder);
            if (File.Exists(Path.Combine(candidate, marker))) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException($"{folder} not found above {AppContext.BaseDirectory}");
    }
}
