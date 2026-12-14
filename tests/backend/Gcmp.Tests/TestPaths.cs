namespace Gcmp.Tests;

public static class TestPaths
{
    public static string RepositoryRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "configuration", "platform"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
        }
    }

    public static string ConfigurationRoot => Path.Combine(RepositoryRoot, "configuration");
    public static string TenantDirectory(string tenant) => Path.Combine(ConfigurationRoot, "tenants", tenant);
}
