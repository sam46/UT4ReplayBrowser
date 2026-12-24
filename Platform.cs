using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

internal static class Platform {
    internal static readonly bool Windows=Path.DirectorySeparatorChar=='\\';
    internal static readonly string LocalData=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static readonly string Data=Windows ? AppDomain.CurrentDomain.BaseDirectory : Path.Combine(LocalData,"UT4ReplayBrowser");
    internal static bool LocalFolder(string path) {
        return !String.IsNullOrEmpty(path) && (Windows ? Regex.IsMatch(path,@"^[A-Za-z]:\\") : path.StartsWith("/"))
            && Path.GetFullPath(path)==path && path.IndexOfAny(new[]{'\r','\n'})<0;
    }
    internal static long Available(string path) {
        if(Windows) return new DriveInfo(Path.GetPathRoot(path)).AvailableFreeSpace;
        // Select the archive's own mount, which can be separate from the root filesystem.
        string full=Path.GetFullPath(path).TrimEnd('/')+"/";
        return DriveInfo.GetDrives().Where(d=>full.StartsWith(d.Name.TrimEnd('/')+"/",StringComparison.Ordinal))
            .OrderByDescending(d=>d.Name.Length).First().AvailableFreeSpace;
    }
}
