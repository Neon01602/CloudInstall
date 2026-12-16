namespace CloudInstall.Agent;

public static class CacheLocation
{
    // CloudInstall's byte-range cache is intentionally kept on the D: drive.
    // If D: is unavailable, the agent reports the filesystem error rather than
    // silently consuming space on the Windows system drive.
    public static string Root => @"D:\CloudInstall\Cache";
}
