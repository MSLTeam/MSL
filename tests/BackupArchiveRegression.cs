// From a VS developer command prompt after building Debug x64:
// set "fx=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2"
// set "out=MSL\bin\x64\Debug"
// csc /platform:x64 /lib:"%fx%","%out%" /r:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll,System.IO.Compression.dll,Newtonsoft.Json.dll,MSL.exe /out:%out%\BackupArchiveRegression.exe tests\BackupArchiveRegression.cs
// %out%\BackupArchiveRegression.exe
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MSL.pages.serverrunner;
using Newtonsoft.Json;
using Config = MSL.utils.Config.ServerConfig.BackupConfig;
using Mode = MSL.utils.Config.ServerConfig.BackupFilterMode;

internal static class BackupArchiveRegression
{
    private static readonly Action<string, string, string, Config> Create =
        (Action<string, string, string, Config>)typeof(Config).Assembly.GetType("MSL.utils.BackupArchive")
            .GetMethod("Create").CreateDelegate(typeof(Action<string, string, string, Config>));

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    [STAThread]
    private static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "MSL-backup-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Run(root);
            CheckSettings();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static void Run(string root)
    {
        const string level = "地图/level.dat", player = "地图/playerdata/a.dat",
            other = "地图/playerdata_old/b.dat", nether = "地图_nether/region/x.mca",
            end = "地图_the_end/data/end.dat", props = "server.properties";
        foreach (string name in new[] { level, player, other, nether, end, props,
                     "地图/session.lock", "地图/playerdata/SESSION.LOCK", "msl-backups/old.zip" })
        {
            var path = Path.Combine(root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, name);
        }

        string destination = Directory.CreateDirectory(Path.Combine(root, "地图", "backups")).FullName;
        string old = Path.Combine(destination, "msl-backup_old.zip");
        File.WriteAllText(old, "keep");
        int index = 0;
        void Verify(Config config, params string[] expected)
        {
            string path = Path.Combine(destination, (++index) + ".zip");
            var saved = JsonConvert.DeserializeObject<Config>(JsonConvert.SerializeObject(config));
            Create(root + "\\", "地图", path, saved);
            using (var input = File.OpenRead(path))
            using (var zip = new ZipArchive(input))
            {
                Check(zip.Entries.Select(e => e.FullName).OrderBy(n => n).SequenceEqual(expected.OrderBy(n => n)),
                    "Unexpected ZIP entries: " + string.Join(", ", zip.Entries.Select(e => e.FullName)));
                foreach (var entry in zip.Entries)
                    using (var reader = new StreamReader(entry.Open()))
                        Check(reader.ReadToEnd() == entry.FullName, "Incorrect file content");
            }
        }

        Verify(JsonConvert.DeserializeObject<Config>("{\"BackupMaxLimit\":3}"), level, player, other, nether, end);
        Verify(new Config { FilterMode = Mode.Disabled, FilterPaths = { "../ignored" } }, level, player, other, nether, end);
        Verify(new Config { FilterMode = Mode.AllowList, FilterPaths = {
            @"地图\PLAYERDATA\", "地图/playerdata/a.dat", " ./地图//level.dat ", "msl-backups", props } },
            player, level, props);
        Verify(new Config { FilterMode = Mode.AllowList, FilterPaths = { end } }, end);
        Verify(new Config { FilterMode = Mode.BlockList, FilterPaths = { @"地图\PlayerData", nether } }, level, other, end);
        Verify(new Config { FilterMode = Mode.BlockList }, level, player, other, nether, end);
        Console.WriteLine("PASS config roundtrip, world defaults, both filters, ZIP contents and exclusions");

        void Reject<T>(Config config, string name = "failed.zip") where T : Exception
        {
            var before = Directory.GetFiles(destination).OrderBy(x => x).ToArray();
            try { Create(root, "地图", Path.Combine(destination, name), config); }
            catch (T)
            {
                Check(before.SequenceEqual(Directory.GetFiles(destination).OrderBy(x => x)), "Leaked archive");
                Check(File.ReadAllText(old) == "keep", "Overwrote existing backup");
                return;
            }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }
        foreach (string invalid in new[] { "", ".", "..", "../other", @"C:\secret", "/root", @"\\host\share", "*.dat" })
            Reject<ArgumentException>(new Config { FilterMode = Mode.AllowList, FilterPaths = { invalid } });
        Reject<ArgumentException>(new Config { FilterMode = (Mode)99 });
        Reject<InvalidOperationException>(new Config { FilterMode = Mode.AllowList, FilterPaths = { "missing" } });
        Reject<InvalidOperationException>(new Config { FilterMode = Mode.BlockList,
            FilterPaths = { "地图", "地图_nether", "地图_the_end" } });
        Reject<IOException>(new Config(), Path.GetFileName(old));
        using (File.Open(Path.Combine(root, level), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Reject<IOException>(new Config());
        Console.WriteLine("PASS invalid paths, empty matches, collisions, locked files and old backup preservation");
    }

    private static void CheckSettings()
    {
        // Load the real settings XAML without starting the launcher or querying Java versions.
        var app = new Application();
        foreach (string key in new[] { "AnimationControl", "TabControlCapsuleInLine", "BorderTitle",
                     "MagicLabel14", "ButtonPrimary", "ToggleButtonSwitch" })
            app.Resources[key] = new Style(typeof(FrameworkElement));
        app.Resources["DownloadGeometry"] = System.Windows.Media.Geometry.Empty;
        var page = new SRInstanceSettings(null, null);
        var mode = (ComboBox)page.FindName("BackupFilter");
        var rules = (TextBox)page.FindName("BackupRules");
        Check(mode.Items.Count == 3 && mode.SelectedIndex == 0 && rules.AcceptsReturn, "Settings defaults");
        foreach (int index in new[] { 0, 1, 2, 0 })
        {
            mode.SelectedIndex = index;
            page.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            Check(((FrameworkElement)rules.Parent).Visibility == (index == 0 ? Visibility.Collapsed : Visibility.Visible),
                "Rules editor visibility for mode " + index);
        }
        Console.WriteLine("PASS WPF settings defaults and filter switching");
    }
}
