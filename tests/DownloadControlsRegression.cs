// Run after a Debug x64 build, from a VS developer command prompt at the repo root:
// set "fx=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2"
// csc /platform:x64 /lib:"%fx%" /r:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll,MSL\bin\x64\Debug\MSL.exe /out:MSL\bin\x64\Debug\DownloadControlsRegression.exe tests\DownloadControlsRegression.cs
// MSL\bin\x64\Debug\DownloadControlsRegression.exe
using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using MSL.controls.dialogs;
using MSL.utils;
using Row = MSL.controls.dialogs.DownloadManagerControl.DownloadItemViewModel;

internal static class DownloadControlsRegression
{
    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(owner);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    [STAThread]
    private static int Main()
    {
        // Host real controls without starting MSL, showing a window or creating downloads.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        timeout.Tick += (_, __) => throw new TimeoutException("Dispatcher test timed out");
        timeout.Start();
        app.Dispatcher.BeginInvoke(new Action(async () =>
        {
            try
            {
                await Run();
                app.Shutdown(0);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                app.Shutdown(1);
            }
        }));
        return app.Run();
    }

    private static async Task Run()
    {
        var manager = DownloadManager.Instance;
        var global = new DownloadManagerControl();
        var forge = new DownloadDisplayControl();
        var left = Field<ObservableCollection<Row>>(global, "_downloadItems");
        var right = Field<ObservableCollection<Row>>(forge, "_downloadItems");
        var dispatcher = global.Dispatcher;
        int changes = 0, properties = 0;
        foreach (var rows in new[] { left, right })
        {
            rows.CollectionChanged += (_, e) =>
            {
                dispatcher.VerifyAccess();
                changes++;
                if (e.NewItems == null) return;
                foreach (Row row in e.NewItems)
                    row.PropertyChanged += (sender, args) => { dispatcher.VerifyAccess(); properties++; };
            };
        }

        // Seed the actual manager in memory. AddDownloadItem would create directories.
        var items = Field<ConcurrentDictionary<string, DownloadItem>>(manager, "_downloadItems");
        var groups = Field<ConcurrentDictionary<string, DownloadGroup>>(manager, "_downloadGroups");
        var completed = Field<DownloadManager.DownloadItemCompletedEventHandler>(manager, "DownloadItemCompleted");
        var groupDone = Field<DownloadManager.DownloadGroupCompletedEventHandler>(manager, "DownloadGroupCompleted");
        void Seed(string group, string id)
        {
            groups.GetOrAdd(group, key => new DownloadGroup { GroupId = key }).Items.Add(id);
            items[id] = new DownloadItem { GroupId = group, ItemId = id,
                Filename = id, Status = DownloadStatus.Pending, Progress = new DownloadProgressInfo() };
        }

        const int count = 240;
        for (int i = 0; i < count; i++) Seed("libs", i.ToString());
        Seed("other", "other");
        forge.AutoRemoveCompletedItems = false;
        await Task.Run(() =>
        {
            global.AddDownloadGroup("other");
            global.AddDownloadGroup("libs", onlyShowMe: true);
            forge.AddDownloadGroup("libs");
        });
        Check(!left.Single(r => r.ItemId == "other").IsVisible, "exclusive group not applied");
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = 8 };
        await Task.Run(() => Parallel.For(0, count, parallel, i =>
        {
            string id = i.ToString();
            items[id].Status = DownloadStatus.Completed;
            completed("libs", id);
            if (i % 2 == 0)
            {
                global.RemoveDownloadItem(id);
                forge.RemoveDownloadItem(id);
            }
        }));
        await Task.Run(() => groupDone("libs", true));
        Check(left.All(r => r.IsVisible), "exclusive group not restored");
        foreach (var rows in new[] { left, right })
        {
            var remaining = rows.Where(r => r.GroupId == "libs").ToArray();
            Check(remaining.Length == count / 2 && remaining.All(r =>
                int.Parse(r.ItemId) % 2 == 1 && r.Status == DownloadStatus.Completed), "wrong remaining rows");
        }
        Check(properties > 0 && changes > 0, "no UI notifications observed");
        Console.WriteLine($"PASS concurrent completion/removal: {changes} collection, {properties} property events");

        await Task.Run(() => { global.ClearAllItems(); forge.ClearAllItems(); });
        Check(left.Count == 0 && right.Count == 0, "clear failed");

        // A hidden global list can receive the same completions as the Forge control.
        // Start empty so other workers insert rows while each callback looks up its ID.
        await Task.Run(() => Parallel.For(0, count, parallel, i =>
        {
            string id = i.ToString();
            completed("libs", id);
            completed("libs", id);
            if (i % 3 == 0)
            {
                global.RemoveDownloadItem(id);
                forge.RemoveDownloadItem(id);
            }
        }));
        foreach (var rows in new[] { left, right })
            Check(rows.Count == 160 && rows.Select(r => r.ItemId).Distinct().Count() == 160 &&
                rows.All(r => int.Parse(r.ItemId) % 3 != 0), "duplicate or missing fallback rows");
        Console.WriteLine("PASS concurrent insertion, repeated completion and removal from empty lists");
        global.ClearAllItems();
        forge.ClearAllItems();

        forge.AutoRemoveCompletedItems = true;
        Seed("auto", "done");
        Seed("auto", "retry");
        Seed("auto", "cancel");
        Seed("replace", "same");
        global.AddDownloadGroup("auto", autoRemove: true);
        global.AddDownloadGroup("replace", autoRemove: true);
        // Forge has no registered rows here. Completion must still add missing items.
        await Task.Run(() =>
        {
            foreach (var id in new[] { "done", "retry", "same", "cancel" })
            {
                items[id].Status = id == "retry" ? DownloadStatus.Failed :
                    id == "cancel" ? DownloadStatus.Cancelled : DownloadStatus.Completed;
                completed(items[id].GroupId, id);
            }
        });
        Check(right.Count == 4 && left.Count == 4, "missing completion rows");
        items["retry"].Status = DownloadStatus.Retrying;
        global.RemoveDownloadItem("same");
        forge.RemoveDownloadItem("same");
        global.AddDownloadGroup("replace");
        forge.AddDownloadGroup("replace");
        await Task.Delay(1600);
        Check(left.Count == 2 && right.Count == 4 && left.All(r => r.ItemId != "done" && r.ItemId != "cancel"),
            "1s removal policy");
        await Task.Delay(2000);
        foreach (var rows in new[] { left, right })
            Check(rows.Select(r => r.ItemId).OrderBy(id => id).SequenceEqual(new[] { "retry", "same" }),
                "3s removal, retry or replacement policy");
        Console.WriteLine("PASS delayed removal, retry, replacement and fallback insertion");

        await Task.Run(() => { global.Dispose(); forge.Dispose(); });
        int before = changes;
        // Simulate an event invocation already captured when the controls unsubscribed.
        await Task.Run(() => { completed("auto", "done"); groupDone("auto", true); });
        Check(changes == before, "late callback changed disposed controls");
        Console.WriteLine("PASS disposal and late callbacks");
    }
}
