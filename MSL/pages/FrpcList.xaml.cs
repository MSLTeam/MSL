using MSL.langs;
using MSL.pages.frpProviders.MSLFrp;
using MSL.utils;
using MSL.utils.Config;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MSL.pages
{
    /// <summary>
    /// FrpcList.xaml 的交互逻辑
    /// </summary>
    public partial class FrpcList : Page
    {
        public static event App.DeleControl OpenFrpcPage;
        public static int FrpcID;
        public static Dictionary<int, Page> FrpcPageList = new Dictionary<int, Page>();
        public static List<int> RunningFrpc = new List<int>();

        internal class FrpcInfo
        {
            public string ID { get; set; }
            public string Name { get; set; }
            public string DisplayName { get; set; }
            public string ProviderName { get; set; }
            public string ProtocolTag { get; set; }
            public string MappingSummary { get; set; }
            public bool IsRunning { get; set; }
            public string StatusText { get; set; }
            public bool IsSelected { get; set; }
        }

        public FrpcList()
        {
            InitializeComponent();
            FrpcPage.FrpcStateChanged += () => Dispatcher.InvokeAsync(GetFrpcConfig);
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            GetFrpcConfig();
        }

        private static string ResolveProviderName(int frpcServer)
        {
            switch (frpcServer)
            {
                case 0: return "MSLFrp";
                case 1: return "OpenFrp";
                case 2: return "ChmlFrp";
                case 3: return "SakuraFrp";
                case 4: return "ME Frp";
                default: return LanguageManager.Instance["Page_FrpcPage_Status_CustomFrp"] ?? "自定义节点";
            }
        }

        private static (string ProtocolTag, string Summary) ParseTunnelSummary(string id, int frpcServer, string providerName)
        {
            string tunnelDir = ConfigPaths.Frp(id);
            string[] candidateFiles =
            {
                Path.Combine(tunnelDir, "frpc.toml"),
                Path.Combine(tunnelDir, "frpc.ini"),
                Path.Combine(tunnelDir, "frpc")
            };

            string configPath = candidateFiles.FirstOrDefault(File.Exists);
            if (configPath == null)
            {
                return ("FRP", providerName);
            }

            try
            {
                string content = File.ReadAllText(configPath);
                if (frpcServer == 1 || frpcServer == 3 || frpcServer == 4)
                {
                    return ("API", $"{providerName} 托管节点");
                }

                string protocol = null;
                string localPort = null;
                string remotePort = null;
                string domain = null;

                foreach (string rawLine in content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = rawLine.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith("#") || line.StartsWith(";") || line.StartsWith("["))
                    {
                        continue;
                    }

                    int eqIdx = line.IndexOf('=');
                    if (eqIdx <= 0) continue;

                    string key = line.Substring(0, eqIdx).Trim().ToLowerInvariant();
                    string val = line.Substring(eqIdx + 1).Trim().Trim('"', '\'', '[', ']');
                    if (string.IsNullOrEmpty(val)) continue;

                    if (protocol == null && key == "type")
                    {
                        protocol = val.ToUpperInvariant();
                    }
                    else if (localPort == null && (key == "localport" || key == "local_port"))
                    {
                        localPort = val;
                    }
                    else if (remotePort == null && (key == "remoteport" || key == "remote_port"))
                    {
                        remotePort = val;
                    }
                    else if (domain == null && (key == "customdomains" || key == "custom_domains" || key == "subdomain"))
                    {
                        var first = Regex.Match(val, @"[^,\s]+");
                        if (first.Success) domain = first.Value;
                    }
                }

                string tag = string.IsNullOrEmpty(protocol) ? "FRP" : protocol;
                if (!string.IsNullOrEmpty(localPort) && !string.IsNullOrEmpty(remotePort))
                {
                    return (tag, $":{localPort} → :{remotePort}");
                }
                if (!string.IsNullOrEmpty(domain))
                {
                    return (tag, !string.IsNullOrEmpty(localPort) ? $":{localPort} → {domain}" : domain);
                }
                if (!string.IsNullOrEmpty(localPort))
                {
                    return (tag, $"本地 :{localPort}");
                }
                if (!string.IsNullOrEmpty(remotePort))
                {
                    return (tag, $"远程 :{remotePort}");
                }
                return (tag, providerName);
            }
            catch
            {
                return ("FRP", providerName);
            }
        }

        private void GetFrpcConfig()
        {
            ObservableCollection<FrpcInfo> frplist = new ObservableCollection<FrpcInfo>();
            Dispatcher.Invoke(() =>
            {
                FrpcListBox.ItemsSource = frplist;
            });

            if (!File.Exists(ConfigPaths.FrpConfig))
            {
                return;
            }
            JObject keyValuePairs = JObject.Parse(File.ReadAllText(ConfigPaths.FrpConfig));
            bool modified = false;
            if (keyValuePairs.ContainsKey("MSLFrpAccount"))
            {
                keyValuePairs.Remove("MSLFrpAccount");
                modified = true;
            }
            if (keyValuePairs.ContainsKey("MSLFrpPasswd"))
            {
                keyValuePairs.Remove("MSLFrpPasswd");
                modified = true;
            }
            if (modified)
            {
                File.WriteAllText(ConfigPaths.FrpConfig, Convert.ToString(keyValuePairs));
            }

            foreach (var keyValue in keyValuePairs)
            {
                string key = keyValue.Key;
                string rawName = keyValuePairs[key]?["name"]?.ToString();
                if (string.IsNullOrWhiteSpace(rawName))
                {
                    rawName = Lang.Page_FrpcList_UnnamedTunnel;
                }

                int frpcServer = (int?)keyValuePairs[key]?["frpcServer"] ?? 0;
                string providerName = ResolveProviderName(frpcServer);
                var (protocolTag, mappingSummary) = ParseTunnelSummary(key, frpcServer, providerName);
                bool isRunning = int.TryParse(key, out int parsedId) && RunningFrpc.Contains(parsedId);

                frplist.Add(new FrpcInfo
                {
                    ID = key,
                    Name = $"[{key}] {rawName}",
                    DisplayName = rawName,
                    ProviderName = providerName,
                    ProtocolTag = protocolTag,
                    MappingSummary = mappingSummary,
                    IsRunning = isRunning,
                    StatusText = isRunning ? Lang.Page_ServerList_StatusRunning : Lang.Page_ServerList_StatusNotRunning
                });
            }
        }

        private void OpenTunnelDetail(FrpcInfo tunnel, bool autoStart = false)
        {
            if (tunnel == null || !int.TryParse(tunnel.ID, out int id)) return;
            FrpcID = id;
            if (autoStart)
            {
                if (FrpcPageList.TryGetValue(id, out Page existingPage) && existingPage is FrpcPage existingFrpc)
                {
                    OpenFrpcPage();
                    existingFrpc.AutoStartFrpc();
                    return;
                }
                FrpcPageList[id] = new FrpcPage(id, autoStart: true);
            }
            OpenFrpcPage();
        }

        private void SelectParentListBoxItem(object sender)
        {
            if (sender is DependencyObject dep)
            {
                ListBoxItem item = Functions.FindAncestor<ListBoxItem>(dep);
                if (item != null)
                {
                    item.IsSelected = true;
                }
            }
        }

        private void FrpcListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if ((sender as ListBox)?.SelectedItem is FrpcInfo selectedTunnel)
            {
                OpenTunnelDetail(selectedTunnel);
            }
        }

        private void FrpcListBox_KeyUp(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space && (sender as ListBox)?.SelectedItem is FrpcInfo selectedTunnel)
            {
                OpenTunnelDetail(selectedTunnel);
            }
        }

        private void launchTunnelBtn_Click(object sender, RoutedEventArgs e)
        {
            SelectParentListBoxItem(sender);
            if ((sender as FrameworkElement)?.DataContext is FrpcInfo tunnel)
            {
                OpenTunnelDetail(tunnel, autoStart: !tunnel.IsRunning);
            }
        }

        private void detailTunnelBtn_Click(object sender, RoutedEventArgs e)
        {
            SelectParentListBoxItem(sender);
            if ((sender as FrameworkElement)?.DataContext is FrpcInfo tunnel)
            {
                OpenTunnelDetail(tunnel);
            }
        }

        private void stopTunnelBtn_Click(object sender, RoutedEventArgs e)
        {
            SelectParentListBoxItem(sender);
            if ((sender as FrameworkElement)?.DataContext is FrpcInfo tunnel && int.TryParse(tunnel.ID, out int id))
            {
                if (FrpcPageList.TryGetValue(id, out Page page) && page is FrpcPage frpcPage)
                {
                    frpcPage.StopFrpc();
                }
                else
                {
                    OpenTunnelDetail(tunnel);
                }
            }
        }

        private async void delTunnelBtn_Click(object sender, RoutedEventArgs e)
        {
            SelectParentListBoxItem(sender);
            if ((sender as FrameworkElement)?.DataContext is FrpcInfo tunnel)
            {
                await DeleteTunnelAsync(tunnel);
            }
        }

        private void refreshList_Click(object sender, RoutedEventArgs e)
        {
            GetFrpcConfig();
            HandyControl.Controls.Growl.Success(Lang.Page_ServerList_RefreshSuccess);
        }

        private void openDetailMenu_Click(object sender, RoutedEventArgs e)
        {
            if (FrpcListBox.SelectedItem is FrpcInfo selectedTunnel)
            {
                OpenTunnelDetail(selectedTunnel);
            }
        }

        private void MyInfo_Click(object sender, RoutedEventArgs e)
        {
            HandyControl.Controls.Window window = new HandyControl.Controls.Window
            {
                Title = Lang.Page_FrpcList_MslUserCenter,
                MinHeight = 450,
                MinWidth = 750,
                Height = 540,
                Width = 900,
                ResizeMode = ResizeMode.CanResize,
                ShowMinButton = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            window.SetResourceReference(HandyControl.Controls.Window.NonClientAreaBackgroundProperty, "BackgroundBrush");
            window.SetResourceReference(Control.BackgroundProperty, "BackgroundBrush");
            MSLFrpProfile frpProfile = new MSLFrpProfile();
            frpProfile.Margin = new Thickness(10);
            window.Owner = Window.GetWindow(this);
            window.Content = frpProfile;
            window.ShowDialog();
        }

        private void AddFrpc_Click(object sender, RoutedEventArgs e)
        {
            var tempContent = this.Content;
            FrpProvider frpProvider = null;
            frpProvider = new FrpProvider(() =>
            {
                this.Content = tempContent;
                frpProvider.Dispose();
                frpProvider = null;
                GetFrpcConfig();
            });
            this.Content = frpProvider;
        }

        private async void DelFrpc_Click(object sender, RoutedEventArgs e)
        {
            if (FrpcListBox.SelectedItem is FrpcInfo selectedTunnel)
            {
                await DeleteTunnelAsync(selectedTunnel);
            }
        }

        private async Task DeleteTunnelAsync(FrpcInfo selectedTunnel)
        {
            if (selectedTunnel == null || !int.TryParse(selectedTunnel.ID, out int tunnelId)) return;

            if (RunningFrpc.Contains(tunnelId))
            {
                MagicShow.ShowMsgDialog(Window.GetWindow(this), Lang.Page_FrpcList_MappingRunning, Lang.Tip);
                return;
            }

            bool confirm = await MagicShow.ShowMsgDialogAsync(
                Window.GetWindow(this),
                string.Format(LanguageManager.Instance["Frp_ConfirmDeleteLocalTunnel"], selectedTunnel.Name),
                LanguageManager.Instance["Dialog_Warning"] ?? "警告",
                showPrimaryBtn: true,
                closeBtnContext: LanguageManager.Instance["Dialog_Cancel"] ?? "取消",
                primaryBtnContext: LanguageManager.Instance["Frp_ConfirmDeleteBtn"] ?? "确定删除",
                isDangerPrimaryBtn: true);
            if (!confirm)
            {
                return;
            }

            JObject keyValuePairs = JObject.Parse(File.ReadAllText(ConfigPaths.FrpConfig));
            keyValuePairs.Remove(selectedTunnel.ID);
            File.WriteAllText(ConfigPaths.FrpConfig, Convert.ToString(keyValuePairs));
            if (Directory.Exists(ConfigPaths.Frp(selectedTunnel.ID)))
            {
                Directory.Delete(ConfigPaths.Frp(selectedTunnel.ID), true);
            }

            FrpcPageList.Remove(tunnelId);

            // 同步清理自启动配置中的已删除隧道
            if (AppConfig.Current.AutoOpenFrpc != "False" && !string.IsNullOrWhiteSpace(AppConfig.Current.AutoOpenFrpc))
            {
                var autoIds = AppConfig.Current.AutoOpenFrpc.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Where(id => id != selectedTunnel.ID)
                    .ToList();
                AppConfig.Current.AutoOpenFrpc = autoIds.Count > 0 ? string.Join(",", autoIds) + "," : "False";
                AppConfig.Current.Save();
            }

            GetFrpcConfig();
        }
    }
}
