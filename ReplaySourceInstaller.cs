using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class ReplaySourceInstaller {
    internal const string Descriptor="ReplaySource.uplugin";
    internal const string Library="UE4-ReplaySource-Win64-Shipping.dll";
    sealed class Manifest {
        public int Changelist {get;set;}
        public int CompatibleChangelist {get;set;}
    }
    internal static string Destination(string exe) {
        if(!Platform.Windows || !Platform.LocalFolder(exe) || !File.Exists(exe) ||
           !String.Equals(Path.GetFileName(exe),PlaybackProfile.GameFile,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose the UT4 shipping executable in Engine\\Binaries\\Win64.");
        var bin=new FileInfo(exe).Directory;
        if(!bin.FullName.EndsWith(@"\Engine\Binaries\Win64",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose the executable in UT4’s Engine\\Binaries\\Win64 folder.");
        string game=Path.Combine(bin.Parent.Parent.Parent.FullName,"UnrealTournament");
        string plugins=Path.Combine(game,"Plugins");
        if(!Directory.Exists(plugins) || !File.Exists(Path.Combine(game,@"Binaries\Win64\UE4-UnrealTournament-Win64-Shipping.dll")))
            throw new IOException("This folder does not contain a UT4 client installation.");
        string manifest=Path.Combine(bin.FullName,"UE4-Win64-Shipping.modules");
        var metadata=new JavaScriptSerializer().Deserialize<Manifest>(File.ReadAllText(manifest));
        if(metadata==null || metadata.Changelist!=3525360 || metadata.CompatibleChangelist!=3525109)
            throw new IOException("ReplaySource requires UT4 Win64 build 3525360.");
        string target=Path.Combine(plugins,"ReplaySource");
        foreach(var path in new[]{game,plugins,target})PlaybackProfile.CheckPath(path);
        return target;
    }
    static string Binary(string folder) {
        return Path.Combine(folder,"Binaries","Win64",Library);
    }
    static bool Present(string folder) {
        return File.Exists(Path.Combine(folder,Descriptor)) && File.Exists(Binary(folder));
    }
    internal static bool Installed(string exe) {
        if(!Platform.Windows || String.IsNullOrEmpty(exe))return false;
        try {return Present(Destination(exe));}
        catch(Exception) {return false;}
    }
    static void Extract(string resource,string path) {
        using(var input=typeof(ReplaySourceInstaller).Assembly.GetManifestResourceStream(resource)) {
            if(input==null || input.Length==0)throw new InvalidDataException("The browser is missing its bundled plugin.");
            using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))input.CopyTo(output);
            using(var saved=File.OpenRead(path))
            using(var sha=System.Security.Cryptography.SHA256.Create()) {
                input.Position=0;
                if(!sha.ComputeHash(input).SequenceEqual(sha.ComputeHash(saved)))throw new IOException("Plugin verification failed.");
            }
        }
    }
    internal static bool Install(string exe) {
        string target=Destination(exe);
        if(Present(target))return false;
        if(Directory.Exists(target) || File.Exists(target))
            throw new IOException("An incomplete ReplaySource installation exists. Move it out of Plugins and try again.");
        // Stage both files on the same volume. Never merge with an existing plugin.
        string stage=Path.Combine(Path.GetDirectoryName(target),Path.GetRandomFileName());
        if(Directory.Exists(stage))throw new IOException("Could not stage the plugin. Try again.");
        Directory.CreateDirectory(stage);
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(Binary(stage)));
            Extract("ReplaySource.dll",Binary(stage));
            Extract(Descriptor,Path.Combine(stage,Descriptor));
            Directory.Move(stage,target);
            return true;
        } catch {
            try {
                File.Delete(Path.Combine(stage,Descriptor));
                File.Delete(Binary(stage));
                Directory.Delete(Path.GetDirectoryName(Binary(stage)));
                Directory.Delete(Path.Combine(stage,"Binaries"));
                Directory.Delete(stage);
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
            throw;
        }
    }
}

public sealed partial class Browser {
    readonly ActionButton installPlugin=new ActionButton {Kind=ActionButton.Style.Secondary};
    readonly ActionButton headerPlugin=new ActionButton();
    readonly Label pluginInfo=new Label {UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
    string pluginPlayer;

    void BuildPluginControls(Font bold) {
        var panel=new Panel {BackColor=LauncherTheme.Card};
        panel.SetBounds(26,339,updatesPage.ClientSize.Width-52,115);
        panel.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
        updatesPage.Controls.Add(panel);
        var title=new Label {Text="ReplaySource for UT4",Font=bold};
        var locate=new LinkLabel {Text="Locate UT4…",LinkColor=LauncherTheme.Link,TextAlign=ContentAlignment.MiddleRight};
        title.SetBounds(22,16,300,28);
        locate.SetBounds(panel.Width-214,11,190,30);
        installPlugin.SetBounds(panel.Width-224,52,202,42);
        pluginInfo.SetBounds(22,46,panel.Width-266,56);
        panel.Controls.AddRange(new Control[]{title,locate,installPlugin,pluginInfo});
        locate.Anchor=installPlugin.Anchor=AnchorStyles.Right|AnchorStyles.Top;
        pluginInfo.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        locate.LinkClicked+=delegate {ConfigurePlugin(true);};
        installPlugin.Click+=delegate {ConfigurePlugin(false);};
        headerPlugin.Click+=delegate {
            if(sourcePlugin) {tabs.SelectedTab=updatesPage;locate.Focus();}
            else ConfigurePlugin(false);
        };
        ShowPluginState(null);
    }
    void ShowPluginState(string message) {
        headerPlugin.Text=sourcePlugin?"✓  ReplaySource installed":"↓  Install ReplaySource";
        headerPlugin.AccessibleName=sourcePlugin?"ReplaySource installed. Open plugin settings":"Install ReplaySource";
        headerPlugin.ForeColor=sourcePlugin?LauncherTheme.Green:LauncherTheme.Ink;
        tips.SetToolTip(headerPlugin,message ?? (sourcePlugin?"Open ReplaySource settings and locate UT4.":
            "Play saved matches in your current UT4 session. Click to install the bundled plugin."));
        LayoutHeaderActions();
        installPlugin.Text=sourcePlugin?"Installed":"Install ReplaySource";
        installPlugin.Enabled=!sourcePlugin;
        pluginInfo.ForeColor=sourcePlugin?LauncherTheme.Green:LauncherTheme.Muted;
        pluginInfo.Text=message ?? (sourcePlugin?"Installed. Copy play commands from Saved matches.":
            "Play saved matches in your current UT4 session. The plugin is bundled with this app.");
        if(!String.IsNullOrEmpty(pluginPlayer))pluginInfo.Text+="\r\n"+pluginPlayer;
        tips.SetToolTip(pluginInfo,pluginInfo.Text);
    }
    void ConfigurePlugin(bool locateOnly) {
        if(!Platform.Windows || restarting || offlineTest)return;
        try {
            string exe=PlayerPath(locateOnly,true);
            if(exe==null)return;
            pluginPlayer=exe;
            bool installed=!locateOnly && ReplaySourceInstaller.Install(exe);
            sourcePlugin=ReplaySourceInstaller.Installed(exe);
            string note=installed?(PlaybackProfile.Running()?
                "Installed. Restart UT4 to enable local play commands.":
                "Installed. Start UT4 and copy a command from Saved matches."):null;
            ShowPluginState(note);
            if(note!=null)status.Text=note;
            UpdateBackupAction();
            AvailabilityActions();
        } catch(Exception ex) {
            string message=ex is UnauthorizedAccessException?
                "Windows denied access to the game folder. You can extract ReplaySource-Win64.zip from the release into UT4’s Plugins folder.":
                ex.Message;
            MessageBox.Show(this,message,"Install ReplaySource",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
}
