using MSL.langs;
using MSL.utils;
using MSL.utils.Config;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;

namespace MSL.pages.frpProviders.MSLFrp
{
    /// <summary>
    /// MSLFrp.xaml 的交互逻辑
    /// </summary>
    public partial class MSLFrp : Page
    {
        private MSLFrpProfile FrpProfile = new MSLFrpProfile();
        public Action _onReturn;

        private List<MSLFrpApi.NodeInfo> _allNodes = [];
        private readonly ObservableCollection<string> _bindDomains = [];
        private string _createDnsTarget;
        private string _detailDnsTarget;

        public MSLFrp(Action onReturn)
        {
            InitializeComponent();
            LogHelper.Write.Info("MSLFrp 页面已初始化。");
            _onReturn = onReturn;
            Create_DomainChips.ItemsSource = _bindDomains;
        }

        private bool isInit = false;
        private async void Page_Loaded(object sender, EventArgs e)
        {
            if (isInit)
                return;

            LogHelper.Write.Info("MSLFrp 页面已加载，开始初始化流程。");
            isInit = true;

            // 获取Token并尝试登录
            var token = string.IsNullOrEmpty(MSLFrpApi.UserToken)
                ? Config.Read("MSLUserAccessToken")?.ToString()
                : MSLFrpApi.UserToken;

            if (!string.IsNullOrEmpty(token))
            {
                LogHelper.Write.Info("检测到用户 Token，尝试自动登录。");
                var loginSuccess = await AttemptLogin(token);
                if (!loginSuccess)
                {
                    LogHelper.Write.Warn("自动登录失败，显示手动登录界面。");
                    ShowLoginControl();
                    return;
                }

                await GetTunnelList();
                return;
            }

            LogHelper.Write.Info("未找到用户 Token，显示手动登录界面。");
            ShowLoginControl();
        }

        private void ShowLoginControl()
        {
            MSLFrpLogin loginControl = new MSLFrpLogin();
            loginControl.LoginSuccess += async delegate (JObject UserInfo)
            {
                LogHelper.Write.Info("用户手动登录成功。");
                LoginControl.Visibility = Visibility.Collapsed;
                MainWrapper.Visibility = Visibility.Visible;
                UpdateUserInfo(UserInfo);
                await GetTunnelList();
            };
            LoginControl.Content = loginControl;
            LoginControl.Visibility = Visibility.Visible;
            MainWrapper.Visibility = Visibility.Collapsed;
        }

        private async Task<bool> AttemptLogin(string token)
        {
            MagicDialog magicDialog = new MagicDialog();
            magicDialog.ShowTextDialog(Window.GetWindow(this), "登录中……");
            LogHelper.Write.Info("正在通过 Token 登录 MSLFrp...");
            var (Code, Msg, UserInfo) = await MSLFrpApi.UserLogin(token);

            magicDialog.CloseTextDialog();

            if (Code != 200)
            {
                LogHelper.Write.Error($"MSLFrp API 登录失败。返回码: {Code}, 消息: {Msg}");
                MagicShow.ShowMsgDialog(Window.GetWindow(this), "登陆失败！\n" + Msg, "错误");
                return false;
            }

            LogHelper.Write.Info($"MSLFrp API 登录成功。用户名: {UserInfo["data"]["name"]}");
            UpdateUserInfo(UserInfo);
            MagicFlowMsg.ShowMessage("登录成功！", 1);
            return true;
        }

        private void UpdateUserInfo(JObject JsonUserInfo)
        {
            int userLevel = Functions.GetCurrentUnixTimestamp() < (long)JsonUserInfo["data"]["outdated"]
                ? int.Parse((string)JsonUserInfo["data"]["user_group"])
                : 0;

            string userGroup = userLevel == 0 ? "普通用户" : (string)JsonUserInfo["data"]["user_group_name"];
            string outDate = userLevel == 0 ? string.Empty : "\n到期时间：{0}";

            UserInfo.Content = $"用户名：{JsonUserInfo["data"]["name"]}\n" +
                $"用户组：{userGroup} \n" +
                $"可创建隧道数：{JsonUserInfo["data"]["maxTunnelCount"]}" +
                string.Format(outDate, Functions.ConvertUnixTimeSeconds((long)JsonUserInfo["data"]["outdated"]));
        }

        private async Task GetTunnelList()
        {
            LogHelper.Write.Info("正在获取隧道列表...");
            var (Code, TunnelList, Msg) = await MSLFrpApi.GetTunnelList();
            if (Code != 200)
            {
                LogHelper.Write.Error($"获取隧道列表失败。返回码: {Code}, 消息: {Msg}");
                MagicShow.ShowMsgDialog(Window.GetWindow(this), "获取失败！\n" + Msg, "错误");
                return;
            }
            LogHelper.Write.Info($"隧道列表获取成功，共 {TunnelList?.Count ?? 0} 条隧道。");
            FrpList.ItemsSource = TunnelList;
            DetailWebPanel.Visibility = Visibility.Collapsed;
            TunnelInfo_Text.Content = LanguageManager.Instance["Frp_MSLFrp_SelectTunnel"];
        }

        private async Task GetNodeList()
        {
            LogHelper.Write.Info("正在获取节点列表...");
            var (Code, _NodeList, Msg) = await MSLFrpApi.GetNodeList();
            if (Code != 200)
            {
                LogHelper.Write.Error($"获取节点列表失败。返回码: {Code}, 消息: {Msg}");
                MagicShow.ShowMsgDialog(Window.GetWindow(this), "获取失败！\n" + Msg, "错误");
                return;
            }
            _allNodes = _NodeList ?? [];
            LogHelper.Write.Info($"节点列表获取成功，共 {_allNodes.Count} 个节点。");
            ApplyNodeFilter();
        }

        private void ApplyNodeFilter()
        {
            string keyword = NodeSearchBox?.Text?.Trim();
            int? selectedId = (NodeList.SelectedItem as MSLFrpApi.NodeInfo)?.ID;

            List<MSLFrpApi.NodeInfo> filtered = string.IsNullOrEmpty(keyword)
                ? _allNodes
                : _allNodes.Where(n => n.Name != null && n.Name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            var view = new ListCollectionView(filtered);
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(MSLFrpApi.NodeInfo.VipName)));
            NodeList.ItemsSource = view;
            if (selectedId.HasValue)
            {
                var match = filtered.FirstOrDefault(n => n.ID == selectedId.Value);
                if (match != null)
                {
                    NodeList.SelectedItem = match;
                }
            }
        }

        private void NodeSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded)
                return;
            ApplyNodeFilter();
        }

        private async void MainCtrl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!this.IsLoaded)
            {
                return;
            }
            if (!ReferenceEquals(e.OriginalSource, this.MainCtrl))
            {
                return;
            }
            switch (MainCtrl.SelectedIndex)
            {
                case 0:
                    LogHelper.Write.Info("切换到隧道列表标签页。");
                    await GetTunnelList();
                    break;
                case 1:
                    LogHelper.Write.Info("切换到创建隧道标签页。");
                    await GetNodeList();
                    ResetCreateFormState();
                    break;
                case 2:
                    LogHelper.Write.Info("切换到用户中心标签页。");
                    UserCenterFrame.Content = FrpProfile;
                    break;
            }
        }

        private void ResetCreateFormState()
        {
            Create_Name.Text = Functions.RandomString("MSL_", 6);
            _bindDomains.Clear();
            Create_DomainDraft.Text = string.Empty;
            SetDomainError(null);
            Create_AutoTls.IsChecked = false;
            Create_ExtraConfig.Text = string.Empty;

            Type_UDP.Visibility = Visibility.Collapsed;
            Type_HTTP.Visibility = Visibility.Collapsed;
            Type_HTTPS.Visibility = Visibility.Collapsed;
            Create_Protocol.SelectedIndex = 0;

            Accel_KCP.Visibility = Visibility.Collapsed;
            Accel_WSS.Visibility = Visibility.Collapsed;
            Create_AccelProtocol.SelectedIndex = 0;

            UpdateCreateTunnelTypeUi();
        }

        // 显示隧道信息
        private void FrpList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (sender is ListBox listBox && listBox.SelectedItem is MSLFrpApi.TunnelInfo selectedTunnel)
            {
                string accelProtocol = selectedTunnel.HasAccelProtocol
                    ? $"\n加速协议：{selectedTunnel.AccelUpper}"
                    : string.Empty;
                string banLine = selectedTunnel.IsBanned
                    ? $"\n封禁原因：{selectedTunnel.Ban}"
                    : string.Empty;

                if (selectedTunnel.IsWebTunnel)
                {
                    TunnelInfo_Text.Content = $"#{selectedTunnel.ID} {selectedTunnel.Name} [{selectedTunnel.TypeUpper}]\n" +
                        $"节点：{selectedTunnel.Node}\n" +
                        $"本地地址：{selectedTunnel.LIP}:{selectedTunnel.LPort}" +
                        accelProtocol +
                        $"\n隧道状态：{(selectedTunnel.Online ? "在线" : "未启动")}" +
                        banLine +
                        $"\n备注：{selectedTunnel.Remarks}";

                    string scheme = selectedTunnel.TypeUpper.ToLowerInvariant();
                    DetailAccessUrlsText.Text = selectedTunnel.BindDomains.Count > 0
                        ? string.Join("\n", selectedTunnel.BindDomains.Select(d => $"{scheme}://{d}"))
                        : "—";

                    UpdateDnsHintPanel(
                        selectedTunnel.BindDomains,
                        selectedTunnel.NodeDomain,
                        selectedTunnel.NodeIP,
                        selectedTunnel.AutoTls,
                        DetailDnsRecordPanel,
                        DetailDnsUnavailableText,
                        DetailDnsNamesText,
                        DetailDnsTypeText,
                        DetailDnsValueText,
                        DetailDnsAutoTlsText,
                        out _detailDnsTarget);

                    DetailAutoTlsNoticeText.Visibility = selectedTunnel.AutoTls ? Visibility.Visible : Visibility.Collapsed;
                    DetailWebPanel.Visibility = Visibility.Visible;
                }
                else
                {
                    TunnelInfo_Text.Content = $"#{selectedTunnel.ID} {selectedTunnel.Name} [{selectedTunnel.TypeUpper}]\n" +
                        $"节点：{selectedTunnel.Node}\n" +
                        $"本地IP：{selectedTunnel.LIP} 本地端口：{selectedTunnel.LPort}\n远程端口：{selectedTunnel.RPort}" +
                        accelProtocol +
                        $"\n隧道状态：{(selectedTunnel.Online ? "在线" : "未启动")}" +
                        banLine +
                        $"\n备注：{selectedTunnel.Remarks}";
                    DetailWebPanel.Visibility = Visibility.Collapsed;
                }
            }
        }

        // 确定 输出config
        private async void OKBtn_Click(object sender, RoutedEventArgs e)
        {
            if (FrpList.SelectedItem is MSLFrpApi.TunnelInfo selectedTunnel)
            {
                if (selectedTunnel.IsBanned)
                {
                    await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), $"该隧道已被封禁：{selectedTunnel.Ban}", "错误");
                    return;
                }

                string format = (Environment.OSVersion.Version.Major == 6 && Environment.OSVersion.Version.Minor == 1) ? "ini" : "toml";
                LogHelper.Write.Info($"用户请求为隧道 ID: {selectedTunnel.ID} 生成配置文件。格式: {format}");
                OKBtn.IsEnabled = false;
                var (Code, Content) = await Task.Run(() => MSLFrpApi.GetTunnelConfig(selectedTunnel.ID, format));
                OKBtn.IsEnabled = true;
                if (Code != 200)
                {
                    LogHelper.Write.Error($"获取隧道配置失败。ID: {selectedTunnel.ID}, 错误信息: {Content}");
                    MagicShow.ShowMsgDialog(Window.GetWindow(this), "出现错误！" + Content, "错误");
                    return;
                }
                if (Config.WriteFrpcConfig(0, $"MSLFrp - {selectedTunnel.Name} | {selectedTunnel.Node}", Content, $".{format}") == true)
                {
                    LogHelper.Write.Info($"隧道 ID: {selectedTunnel.ID} 的配置文件写入成功。");
                    await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), "映射配置成功，请您点击“启动内网映射”以启动映射！", "信息");
                    _onReturn.Invoke();
                }
                else
                {
                    LogHelper.Write.Error($"隧道 ID: {selectedTunnel.ID} 的配置文件写入失败。");
                    await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), "配置输出失败！", "错误");
                }
            }
            else
            {
                LogHelper.Write.Warn("用户未选择任何隧道就点击了“确定”按钮。");
                await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), "您似乎没有选择任何隧道！", "错误");
            }
        }

        private async void RefreshBtn_Click(object sender, RoutedEventArgs e)
        {
            await GetTunnelList();
        }

        private async void Del_Tunnel_Click(object sender, RoutedEventArgs e)
        {
            if (FrpList.SelectedItem is MSLFrpApi.TunnelInfo selectedTunnel)
            {
                if (selectedTunnel.IsBanned)
                {
                    await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), LanguageManager.Instance["Frp_MSLFrp_BannedCannotDelete"], "提示");
                    return;
                }

                bool confirm = await MagicShow.ShowMsgDialogAsync(
                    Window.GetWindow(this),
                    string.Format(LanguageManager.Instance["Frp_ConfirmDeleteTunnel"], selectedTunnel.Name, selectedTunnel.ID),
                    LanguageManager.Instance["Dialog_Warning"] ?? "警告",
                    showPrimaryBtn: true,
                    closeBtnContext: LanguageManager.Instance["Dialog_Cancel"] ?? "取消",
                    primaryBtnContext: LanguageManager.Instance["Frp_ConfirmDeleteBtn"] ?? "确定删除",
                    isDangerPrimaryBtn: true);
                if (!confirm)
                {
                    return;
                }

                LogHelper.Write.Info($"用户请求删除隧道。ID: {selectedTunnel.ID}, 名称: {selectedTunnel.Name}");
                Del_Tunnel.IsEnabled = false;
                var (Code, Msg) = await MSLFrpApi.DelTunnel(selectedTunnel.ID);
                Del_Tunnel.IsEnabled = true;
                await GetTunnelList();
                if (Code != 200)
                {
                    LogHelper.Write.Error($"删除隧道失败。ID: {selectedTunnel.ID}, 错误信息: {Msg}");
                    MagicShow.ShowMsgDialog(Window.GetWindow(this), Msg, "错误");
                    return;
                }
                LogHelper.Write.Info($"删除隧道成功。ID: {selectedTunnel.ID}, 消息: {Msg}");
                MagicShow.ShowMsgDialog(Window.GetWindow(this), Msg, "提示");
            }
            else
            {
                LogHelper.Write.Warn("用户未选择任何隧道就点击了“删除”按钮。");
                await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), "您似乎没有选择任何隧道！", "错误");
            }
        }

        private void NodeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (NodeList.SelectedItem is MSLFrpApi.NodeInfo selectedNode)
            {
                Create_RemotePort.Text = Functions.GenerateRandomNumber(selectedNode.MinPort, selectedNode.MaxPort).ToString();

                Type_UDP.Visibility = selectedNode.UDP == 1 ? Visibility.Visible : Visibility.Collapsed;
                Type_HTTP.Visibility = selectedNode.HTTP == 1 ? Visibility.Visible : Visibility.Collapsed;
                Type_HTTPS.Visibility = selectedNode.HTTP == 1 ? Visibility.Visible : Visibility.Collapsed;
                if (Create_Protocol.SelectedItem is ComboBoxItem selectedProtoItem && selectedProtoItem.Visibility == Visibility.Collapsed)
                {
                    Create_Protocol.SelectedIndex = 0;
                }

                Accel_KCP.Visibility = selectedNode.KCP == 1 ? Visibility.Visible : Visibility.Collapsed;
                Accel_WSS.Visibility = selectedNode.WSS == 1 ? Visibility.Visible : Visibility.Collapsed;
                if (Create_AccelProtocol.SelectedItem is ComboBoxItem selectedAccelItem && selectedAccelItem.Visibility == Visibility.Collapsed)
                {
                    Create_AccelProtocol.SelectedIndex = 0;
                }
            }
            else
            {
                Type_UDP.Visibility = Visibility.Collapsed;
                Type_HTTP.Visibility = Visibility.Collapsed;
                Type_HTTPS.Visibility = Visibility.Collapsed;
                Create_Protocol.SelectedIndex = 0;

                Accel_KCP.Visibility = Visibility.Collapsed;
                Accel_WSS.Visibility = Visibility.Collapsed;
                Create_AccelProtocol.SelectedIndex = 0;
            }

            UpdateCreateTunnelTypeUi();
        }

        private string GetSelectedTunnelType()
        {
            return (Create_Protocol.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "tcp";
        }

        private void Create_Protocol_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded)
                return;
            UpdateCreateTunnelTypeUi();
        }

        private void Create_AutoTls_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded)
                return;
            SetDomainError(null);
            UpdateCreateDnsHint();
        }

        private void UpdateCreateTunnelTypeUi()
        {
            if (RemotePortPanel == null || WebDomainPanel == null || AutoTlsPanel == null)
                return;

            string tunnelType = GetSelectedTunnelType();
            bool isWeb = tunnelType == "http" || tunnelType == "https";
            bool isHttps = tunnelType == "https";

            RemotePortPanel.Visibility = isWeb ? Visibility.Collapsed : Visibility.Visible;
            WebDomainPanel.Visibility = isWeb ? Visibility.Visible : Visibility.Collapsed;
            AutoTlsPanel.Visibility = isHttps ? Visibility.Visible : Visibility.Collapsed;

            if (isWeb)
            {
                if (NodeList.SelectedItem is MSLFrpApi.NodeInfo selectedNode && selectedNode.IsNonMainland == 1)
                {
                    CreateWhitelistTipText.Text = LanguageManager.Instance["Frp_MSLFrp_NonMainlandWhitelistTip"];
                    CreateWhitelistTipText.Foreground = (Brush)FindResource("SuccessBrush");
                    CreateOpenWhitelistBtn.Visibility = Visibility.Collapsed;
                }
                else
                {
                    CreateWhitelistTipText.Text = LanguageManager.Instance["Frp_MSLFrp_MainlandWhitelistTip"];
                    CreateWhitelistTipText.Foreground = (Brush)FindResource("SecondaryTextBrush");
                    CreateOpenWhitelistBtn.Visibility = Visibility.Visible;
                }
                UpdateCreateDnsHint();
            }
        }

        private void UpdateCreateDnsHint()
        {
            var selectedNode = NodeList.SelectedItem as MSLFrpApi.NodeInfo;
            string draft = MSLFrpTunnelHelper.NormalizeDomain(Create_DomainDraft.Text);
            List<string> domainsForHint = [.. _bindDomains];
            if (MSLFrpTunnelHelper.IsValidDomain(draft) && !domainsForHint.Contains(draft))
            {
                domainsForHint.Add(draft);
            }

            bool autoTlsEnabled = GetSelectedTunnelType() == "https" && Create_AutoTls.IsChecked == true;
            UpdateDnsHintPanel(
                domainsForHint,
                selectedNode?.Domain,
                selectedNode?.Host,
                autoTlsEnabled,
                CreateDnsRecordPanel,
                CreateDnsUnavailableText,
                CreateDnsNamesText,
                CreateDnsTypeText,
                CreateDnsValueText,
                CreateDnsAutoTlsText,
                out _createDnsTarget);
        }

        private static void UpdateDnsHintPanel(
            IReadOnlyList<string> domains,
            string nodeDomain,
            string nodeIp,
            bool autoTls,
            UIElement recordPanel,
            UIElement unavailableText,
            TextBlock namesText,
            TextBlock typeText,
            TextBlock valueText,
            UIElement autoTlsText,
            out string resolvedTarget)
        {
            var (recordType, target) = MSLFrpTunnelHelper.ResolveDnsRecord(nodeDomain, nodeIp);
            resolvedTarget = target;

            if (!string.IsNullOrEmpty(target))
            {
                recordPanel.Visibility = Visibility.Visible;
                unavailableText.Visibility = Visibility.Collapsed;
                namesText.Text = domains != null && domains.Count > 0
                    ? string.Join("\n", domains)
                    : LanguageManager.Instance["Frp_MSLFrp_DnsHintDefaultName"];
                typeText.Text = recordType;
                valueText.Text = target;
            }
            else
            {
                recordPanel.Visibility = Visibility.Collapsed;
                unavailableText.Visibility = Visibility.Visible;
            }

            autoTlsText.Visibility = autoTls ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SetDomainError(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                Create_DomainError.Text = string.Empty;
                Create_DomainError.Visibility = Visibility.Collapsed;
            }
            else
            {
                Create_DomainError.Text = message;
                Create_DomainError.Visibility = Visibility.Visible;
            }
        }

        private bool TryAddDraftDomain()
        {
            string domain = MSLFrpTunnelHelper.NormalizeDomain(Create_DomainDraft.Text);
            if (string.IsNullOrEmpty(domain))
            {
                return true;
            }
            if (!MSLFrpTunnelHelper.IsValidDomain(domain))
            {
                SetDomainError(LanguageManager.Instance["Frp_MSLFrp_DomainInvalid"]);
                return false;
            }
            if (_bindDomains.Contains(domain))
            {
                SetDomainError(LanguageManager.Instance["Frp_MSLFrp_DomainDuplicate"]);
                return false;
            }
            if (_bindDomains.Count >= MSLFrpTunnelHelper.MaxBindDomains)
            {
                SetDomainError(LanguageManager.Instance["Frp_MSLFrp_DomainMaxLimit"]);
                return false;
            }

            _bindDomains.Add(domain);
            Create_DomainDraft.Text = string.Empty;
            SetDomainError(null);
            UpdateCreateDnsHint();
            return true;
        }

        private void AddDomainBtn_Click(object sender, RoutedEventArgs e)
        {
            TryAddDraftDomain();
        }

        private void Create_DomainDraft_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                TryAddDraftDomain();
            }
        }

        private void Create_DomainDraft_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded)
                return;
            SetDomainError(null);
            UpdateCreateDnsHint();
        }

        private void RemoveDomainChip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string domain)
            {
                _bindDomains.Remove(domain);
                SetDomainError(null);
                UpdateCreateDnsHint();
            }
        }

        private void CreateCopyDnsBtn_Click(object sender, RoutedEventArgs e)
        {
            CopyDnsTarget(_createDnsTarget);
        }

        private void DetailCopyDnsBtn_Click(object sender, RoutedEventArgs e)
        {
            CopyDnsTarget(_detailDnsTarget);
        }

        private static void CopyDnsTarget(string target)
        {
            if (string.IsNullOrWhiteSpace(target))
                return;
            try
            {
                Clipboard.SetText(target);
                MagicFlowMsg.ShowMessage(LanguageManager.Instance["Frp_MSLFrp_DnsHintCopied"], 1);
            }
            catch
            {
                MagicFlowMsg.ShowMessage(LanguageManager.Instance["Frp_MSLFrp_DnsHintCopyFailed"], 2);
            }
        }

        private async void Create_OKBtn_Click(object sender, RoutedEventArgs e)
        {
            if (NodeList.SelectedItem is not MSLFrpApi.NodeInfo selectedNode)
            {
                LogHelper.Write.Warn("用户未选择任何节点就点击了“创建”按钮。");
                await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), "您似乎没有选择任何节点！", "错误");
                return;
            }

            string tunnelType = GetSelectedTunnelType();
            bool isWeb = tunnelType == "http" || tunnelType == "https";
            bool autoTlsEnabled = tunnelType == "https" && Create_AutoTls.IsChecked == true;

            if (isWeb)
            {
                if (!TryAddDraftDomain())
                    return;
                if (_bindDomains.Count == 0)
                {
                    SetDomainError(LanguageManager.Instance["Frp_MSLFrp_DomainRequired"]);
                    return;
                }
                if (autoTlsEnabled && _bindDomains.Any(d => d.StartsWith("*.", StringComparison.Ordinal)))
                {
                    SetDomainError(LanguageManager.Instance["Frp_MSLFrp_AutoTlsWildcardUnsupported"]);
                    return;
                }
            }

            if (!int.TryParse(Create_LocalPort.Text?.Trim(), out int localPort) || localPort <= 0 || localPort > 65535)
            {
                await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), "请输入有效的本地端口 (1-65535)！", "错误");
                return;
            }

            int? remotePort = null;
            if (!isWeb)
            {
                if (!int.TryParse(Create_RemotePort.Text?.Trim(), out int parsedRemote) || parsedRemote <= 0 || parsedRemote > 65535)
                {
                    await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), "请输入有效的远程端口 (1-65535)！", "错误");
                    return;
                }
                remotePort = parsedRemote;
            }

            Create_OKBtn.IsEnabled = false;
            Create_OKBtnText.Text = LanguageManager.Instance["Frp_MSLFrp_Creating"];
            try
            {
                string protocol = (Create_AccelProtocol.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "tcp";
                string tunnelName = Create_Name.Text?.Trim();
                string localIp = Create_LocalIP.Text?.Trim();
                string remarks = Create_Remarks.Text;
                string extraConfig = Create_ExtraConfig.Text;

                LogHelper.Write.Info($"用户请求创建新隧道。节点ID: {selectedNode.ID}, 类型: {tunnelType}, 隧道名称: {tunnelName}, 加速协议: {protocol}, AutoTLS: {autoTlsEnabled}");
                var (Code, Msg) = await MSLFrpApi.CreateTunnel(
                    selectedNode.ID,
                    tunnelName,
                    tunnelType,
                    remarks,
                    localIp,
                    localPort,
                    remotePort,
                    protocol,
                    isWeb ? _bindDomains.ToList() : null,
                    autoTlsEnabled,
                    extraConfig);

                if (Code == 200)
                {
                    LogHelper.Write.Info($"创建隧道成功。名称: {tunnelName}, 节点ID: {selectedNode.ID}, 消息: {Msg}");
                    string successDetail = autoTlsEnabled
                        ? LanguageManager.Instance["Frp_MSLFrp_CreateSuccessAutoTls"]
                        : isWeb
                            ? $"{Msg}\n隧道名称：{tunnelName}\n绑定域名：{string.Join("、", _bindDomains)}"
                            : $"{Msg}\n隧道名称：{tunnelName}\n远程端口： {remotePort}";

                    await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), successDetail, "成功");
                    MainCtrl.SelectedIndex = 0;
                }
                else
                {
                    LogHelper.Write.Error($"创建隧道失败。返回码: {Code}, 消息: {Msg}");
                    await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), "创建失败！\n" + Msg, "错误");
                }
            }
            catch (Exception ex)
            {
                LogHelper.Write.Error($"创建隧道时发生未知异常: {ex.Message}");
                await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), "创建失败！请检查输入是否正确！", "错误");
            }
            finally
            {
                Create_OKBtn.IsEnabled = true;
                Create_OKBtnText.Text = LanguageManager.Instance["Frp_MSLFrp_ConfirmCreate"];
            }
        }

        private void GenerateRandomPort_Click(object sender, RoutedEventArgs e)
        {
            if (NodeList.SelectedItem is MSLFrpApi.NodeInfo selectedNode)
            {
                Create_RemotePort.Text = Functions.GenerateRandomNumber(selectedNode.MinPort, selectedNode.MaxPort).ToString();
            }
            else
            {
                MagicShow.ShowMsgDialog(Window.GetWindow(this), "您似乎没有选择任何节点！", "错误");
            }
        }

        private void ExitBtn_Click(object sender, RoutedEventArgs e)
        {
            LogHelper.Write.Info("用户点击“退出登录”。");
            ShowLoginControl();
            MSLFrpApi.UserToken = string.Empty;
            Config.Remove("MSLUserAccessToken");
            FrpProfile = new MSLFrpProfile();
        }

        private async void WhitelistBtn_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new MSLFrpWhiteListDialog();
            await dialog.ShowDialogAsync(Window.GetWindow(this));
        }

        private async void ProhibitedDetailsBtn_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new MSLFrpProhibitedDialog();
            await dialog.ShowDialogAsync(Window.GetWindow(this));
        }

        private void DismissProhibitedStrip_Click(object sender, RoutedEventArgs e)
        {
            ProhibitedStripTunnels.Visibility = Visibility.Collapsed;
            ProhibitedStripCreate.Visibility = Visibility.Collapsed;
        }

        private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
                e.Handled = true;
            }
            catch (Exception ex)
            {
                LogHelper.Write.Error($"打开链接失败: {ex.Message}");
            }
        }
    }

    internal class MSLStatusConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return (int)value switch
            {
                1 => "在线",
                _ => "离线"
            };
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    internal class MSLUDPConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return (int)value switch
            {
                1 => "UDP：支持",
                _ => "UDP：不支持"
            };
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
