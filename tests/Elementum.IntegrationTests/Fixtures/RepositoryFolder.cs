namespace Elementum.IntegrationTests.Fixtures;

/// <summary>The root folder of the repository, for tests that use its files.</summary>
internal static class RepositoryFolder
{
    public static string GetPath(params string[] path)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Elementum.slnx")))
            folder = folder.Parent ?? throw new DirectoryNotFoundException("Elementum.slnx was not found.");

        return Path.Combine([folder.FullName, .. path]);
    }
}
