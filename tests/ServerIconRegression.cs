// Run after a Debug x64 build from a VS developer command prompt at the repo root:
// set "fx=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2"
// csc /platform:x64 /lib:"%fx%" /r:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll,MSL\bin\x64\Debug\MSL.exe,MSL\bin\x64\Debug\HandyControl.dll /out:MSL\bin\x64\Debug\ServerIconRegression.exe tests\ServerIconRegression.cs
// MSL\bin\x64\Debug\ServerIconRegression.exe
using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MSL;
using MSL.controls;
using MSL.pages;
using MSL.utils;
using MSL.utils.Config;

internal static class ServerIconRegression
{
    private static void WriteIcon(string path, byte gray)
    {
        var pixels = new byte[64 * 64];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = gray;
        var source = BitmapSource.Create(64, 64, 96, 96, PixelFormats.Gray8, null, pixels, 64);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using (var stream = File.Create(path)) encoder.Save(stream);
    }

    private static void CheckPixel(ImageSource image, byte expected)
    {
        var pixel = new byte[4];
        ((BitmapSource)image).CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
        if (pixel[0] != expected)
            throw new InvalidOperationException($"Expected {expected}, got {pixel[0]}");
    }

    [STAThread]
    private static int Main()
    {
        try
        {
            Run();
            Console.WriteLine("PASS: server icon load, delete, replacement and list refresh");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void Run()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        string path = Path.Combine(dir.FullName, "server-icon.png");
        string log = Path.Combine(dir.FullName, "test.log");
        try
        {
            // Use the actual WPF resources and controls without running app startup or opening a server.
            var config = new ServerConfig();
            config.Add(new ServerConfig.ServerInstance { Name = "Test", Base = dir.FullName, Java = "java", Core = "forge.jar" });
            const BindingFlags fields = BindingFlags.Static | BindingFlags.NonPublic;
            typeof(ServerConfig).GetField("_current", fields).SetValue(null, config);
            typeof(AppConfig).GetField("_current", fields).SetValue(null, new AppConfig());
            typeof(LogHelper).GetField("_currentLogFilePath", fields).SetValue(null, log);
            new App().InitializeComponent();
            var list = new ServerList();
            var cards = (ListBox)list.FindName("serverList");
            var converter = (ImagePathConverter)list.Resources["ImagePathConverter"];
            string CardPath() => (string)cards.Items[0].GetType().GetProperty("ServerIcon").GetValue(cards.Items[0]);
            ImageSource CardIcon() => (ImageSource)converter.Convert(CardPath(), null, null, null);
            var runner = new ServerRunner(0, 3);
            var defaultIcon = runner.Icon;

            WriteIcon(path, 10);
            var load = typeof(ServerRunner).GetMethod("LoadingInfoEvent", BindingFlags.Instance | BindingFlags.NonPublic);
            ((Task)load.Invoke(runner, null)).GetAwaiter().GetResult();
            CheckPixel(runner.Icon, 10);
            runner.NotifySaveConfig();
            var original = CardIcon();
            CheckPixel(original, 10);

            File.Delete(path);
            runner.NotifySaveConfig();
            if (runner.Icon != defaultIcon || !CardPath().EndsWith("/150px-Anvil.png"))
                throw new InvalidOperationException("Deleting the icon should restore both defaults");

            WriteIcon(path, 200);
            runner.NotifySaveConfig();
            CheckPixel(runner.Icon, 200);
            CheckPixel(CardIcon(), 200);
            // A manual list refresh must also bypass the cache while the old bitmap is still alive.
            var previous = CardIcon();
            WriteIcon(path, 80);
            typeof(ServerList).GetMethod("GetServerConfig", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(list, null);
            CheckPixel(CardIcon(), 80);
            GC.KeepAlive(original);
            GC.KeepAlive(previous);
        }
        finally
        {
            File.Delete(path);
            File.Delete(log);
            dir.Delete();
        }
    }
}
