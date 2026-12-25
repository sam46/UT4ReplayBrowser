using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

internal static class Platform {
    internal static readonly bool Windows=Path.DirectorySeparatorChar=='\\';
    internal static readonly string LocalData=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static readonly string Data=Path.Combine(LocalData,"UT4ReplayBrowser");
    internal static void PrepareData() {
        if(String.IsNullOrEmpty(LocalData)) throw new IOException("Your local application data folder is unavailable.");
        if(Windows) ImportLegacy(Path.GetDirectoryName(typeof(Platform).Assembly.Location),Data);
        else Directory.CreateDirectory(Data);
    }
    // Publish the complete import once. Old executables may still be using the
    // originals. Never re-import a deleted bookmark or disabled retention rule.
    internal static void ImportLegacy(string source,string destination) {
        if(Directory.Exists(destination)) return;
        // Use a short sibling directory to keep retention paths below MAX_PATH.
        string stage=Path.Combine(Path.GetDirectoryName(destination),Path.GetRandomFileName());
        if(Directory.Exists(stage)) throw new IOException("Could not create a temporary import folder.");
        Directory.CreateDirectory(stage);
        try {
            if(File.Exists(Path.Combine(source,"replay-list.cache.archive-settings")) ||
               File.Exists(Path.Combine(source,"replay-list.cache.json")) ||
               Directory.Exists(Path.Combine(source,".replay-details"))) {
                foreach(string name in new[]{"replay-list.cache.archive-settings","replay-list.cache.json","favorites.json","local-player.path"})
                    ImportFile(source,stage,name);
                ImportRecords(Path.Combine(source,".replay-details"),Path.Combine(stage,".replay-details"),".json");
                string policies=Path.Combine(source,".replay-retention");
                if(Directory.Exists(policies)) {
                    PlaybackProfile.CheckPath(policies);
                    foreach(string path in Directory.EnumerateDirectories(policies)) {
                        string key=Path.GetFileName(path);
                        if(!Regex.IsMatch(key,@"\A[0-9A-Fa-f]{24}\z"))continue;
                        PlaybackProfile.CheckPath(path);
                        string folder=Path.Combine(stage,".replay-retention",key);
                        ImportFile(path,folder,"policy.json");
                        foreach(string revision in Directory.EnumerateDirectories(path)) {
                            string id=Path.GetFileName(revision);
                            if(Replay.ValidID(id)) ImportRecords(revision,Path.Combine(folder,id),".txt");
                        }
                    }
                }
            }
            try {Directory.Move(stage,destination);}
            catch(IOException) {if(!Directory.Exists(destination))throw;}
        } finally {
            if(Directory.Exists(stage)) Directory.Delete(stage,true);
        }
    }
    static void ImportFile(string source,string destination,string name) {
        string file=Path.Combine(source,name);
        if(!File.Exists(file)) return;
        PlaybackProfile.CheckPath(file);
        Directory.CreateDirectory(destination);
        File.Copy(file,Path.Combine(destination,name));
    }
    static void ImportRecords(string source,string destination,string extension) {
        if(!Directory.Exists(source)) return;
        PlaybackProfile.CheckPath(source);
        foreach(string path in Directory.EnumerateFiles(source,"*"+extension))
            if(Replay.ValidID(Path.GetFileNameWithoutExtension(path)) && Path.GetExtension(path)==extension)
                ImportFile(source,destination,Path.GetFileName(path));
    }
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
