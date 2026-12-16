namespace CloudInstall.Agent;

public static class CacheLocation
{
    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CloudInstall", "cache");
}
