using MSL.utils;
using MSL.utils.Config;
using MSL.langs;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media.Imaging;

namespace MSL.pages
{
    /// <summary>
    /// Home.xaml 的交互逻辑
    /// </summary>
    public partial class Home : Page
    {
        public static event App.DeleControl CreateServerEvent;
        public static event App.DeleControl AutoOpenServer;

        public Home()
        {
            InitializeComponent();
        }

        private bool _loadingServers;
        private CancellationTokenSource _loadingCancellationTokenSource;
        private DateTime? _lastNoticeCheckTime;

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            GetServerConfig();
            if (!_lastNoticeCheckTime.HasValue || DateTime.Now - _lastNoticeCheckTime.Value >= TimeSpan.FromHours(24))
                await RefreshNoticeAsync();
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e) => _loadingCancellationTokenSource?.Cancel();

        private async void RefreshNotice_Click(object sender, RoutedEventArgs e) => await RefreshNoticeAsync(force: true);

        private async Task RefreshNoticeAsync(bool force = false)
        {
            _loadingCancellationTokenSource?.Cancel();
            using var source = new CancellationTokenSource();
            _loadingCancellationTokenSource = source;
            RefreshNotice.IsEnabled = false;
            try
            {
                if (!_lastNoticeCheckTime.HasValue)
                    RenderContentToPanel(noticeStackPanel, LanguageManager.Instance["Loading"]);

                if (!await WaitForServerConnection(10, source.Token))
                {
                    source.Token.ThrowIfCancellationRequested();
                    RenderContentToPanel(noticeStackPanel, Lang.Page_Home_NoticeFailed);
                    return;
                }

                await GetNotice(source.Token, force);
                source.Token.ThrowIfCancellationRequested();
                _lastNoticeCheckTime = DateTime.Now;
            }
            catch (OperationCanceledException) when (source.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (source.IsCancellationRequested) return;
                LogHelper.Write.Error($"获取公告失败: {ex}");
                if (!_lastNoticeCheckTime.HasValue)
                    RenderContentToPanel(noticeStackPanel, Lang.Page_Home_NoticeFailed);
                else
                    MagicFlowMsg.ShowMessage(Lang.Page_Home_NoticeFailed, 2);
            }
            finally
            {
                if (_loadingCancellationTokenSource == source)
                {
                    _loadingCancellationTokenSource = null;
                    RefreshNotice.IsEnabled = true;
                }
            }
        }

        private async Task<bool> WaitForServerConnection(int timeoutSeconds, CancellationToken cancellationToken)
        {
            for (int i = 0; i < timeoutSeconds && !cancellationToken.IsCancellationRequested; i++)
            {
                if (MainWindow.LoadingCompleted)
                {
                    return true;
                }
                await Task.Delay(1000, cancellationToken);
            }
            return false;
        }

        private async Task GetNotice(CancellationToken token, bool force)
        {
            string version = await GetCurrentNoticeVersion();
            token.ThrowIfCancellationRequested();

            bool hasNewNotice = version != GetSavedNoticeVersion();
            if (!force && _lastNoticeCheckTime.HasValue && !hasNewNotice) return;

            var noticeTask = HttpService.GetApiContentAsync("software/notice");
            var tipsTask = HttpService.GetApiContentAsync("software/notice?query=tips");
            await Task.WhenAll(noticeTask, tipsTask);
            token.ThrowIfCancellationRequested();

            string notice = (await noticeTask)["data"]?.ToString();
            RenderContentToPanel(noticeStackPanel, string.IsNullOrWhiteSpace(notice) ? Lang.Page_Home_NoticeFailed : notice);
            LoadRecommendations((await tipsTask)["data"] as JArray);

            if (!string.IsNullOrWhiteSpace(notice) && hasNewNotice)
            {
                SaveNoticeVersion(version);
                await ShowNoticeDialogWhenLoaded(notice);
            }
        }

        private async Task<string> GetCurrentNoticeVersion()
        {
            var response = await HttpService.GetApiContentAsync("software/notice?query=id");
            return response["data"]?.ToString() ?? "0";
        }

        private string GetSavedNoticeVersion()
        {
            try
            {
                AppConfig config = AppConfig.Current;

                return config.NoticeVer;
            }
            catch (Exception ex)
            {
                LogHelper.Write.Error($"读取公告版本失败: {ex}");
                return "0";
            }
        }

        private void SaveNoticeVersion(string version)
        {
            try
            {
                LogHelper.Write.Info($"准备保存新公告版本 '{version}' 到配置文件...");
                AppConfig config = AppConfig.Current;
                config.NoticeVer = version;
                config.Save();
                LogHelper.Write.Info("成功保存新公告版本。");
            }
            catch (Exception ex)
            {
                LogHelper.Write.Error($"保存新公告版本 '{version}' 到配置文件失败: {ex.ToString()}");
                MagicFlowMsg.ShowMessage($"保存公告版本时出错: {ex.Message}", 2);
            }
        }

        private async Task ShowNoticeDialogWhenLoaded(string noticeText)
        {
            var content = new StackPanel();
            RenderContentToPanel(content, noticeText);
            await MagicShow.ShowMsgDialogAsync(_window: Window.GetWindow(this), text: "",
                title: Lang.Page_Home_Notice, uIElement: content);
        }

        private void LoadRecommendations(JArray recommendations)
        {
            RecommendGrid.Children.Clear();
            if (recommendations != null)
            {
                foreach (var recommendation in recommendations)
                {
                    // 图片占用左栏，剩余宽度留给可换行的正文和链接。
                    var row = new DockPanel();
                    var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    string[] lines = recommendation.ToString().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (var line in lines)
                    {
                        var text = line.Trim();
                        if (text.StartsWith("<img") && text.EndsWith("/>"))
                        {
                            var image = CreateImageFromImgTag(text);
                            image.Margin = new Thickness(0, 0, 12, 0);
                            row.Children.Add(image);
                        }
                        else
                        {
                            body.Children.Add(CreateTextBlock(line));
                        }
                    }
                    row.Children.Add(body);
                    RecommendGrid.Children.Add(row);
                }
            }
            recommendBorder.Visibility = RecommendGrid.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private Image CreateImageFromImgTag(string imgTag)
        {
            Image image = new Image
            {
                Width = 48,
                Height = 48
            };

            var match = Regex.Match(imgTag, "url=\"(.*?)\"");
            if (match.Success && !string.IsNullOrEmpty(match.Groups[1].Value))
            {
                image.Source = new BitmapImage(new Uri(match.Groups[1].Value));
            }
            else
            {
                // 使用默认图标
                image.Source = new BitmapImage(new Uri("pack://application:,,,/icon.ico"));
            }

            return image;
        }

        /// <summary>
        /// 将包含文本和img标签的内容渲染到指定的StackPanel中
        /// </summary>
        private void RenderContentToPanel(StackPanel targetPanel, string content)
        {
            targetPanel.Children.Clear();

            if (string.IsNullOrEmpty(content)) return;

            // 保留空行
            string[] lines = content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

            foreach (string line in lines)
            {
                string trimmedLine = line.Trim();

                // 处理空行
                if (string.IsNullOrEmpty(trimmedLine))
                {
                    targetPanel.Children.Add(new TextBlock { Height = 20 });
                    continue;
                }

                // 处理图片
                if (trimmedLine.StartsWith("<img") && trimmedLine.EndsWith("/>"))
                {
                    Image image = CreateImageFromImgTag(trimmedLine);

                    // 获取参数
                    double? width = GetAttributeValue(trimmedLine, "width");
                    double? height = GetAttributeValue(trimmedLine, "height");
                    image.Width = width.HasValue ? width.Value : double.NaN;
                    image.Height = height.HasValue ? height.Value : double.NaN;

                    // 保持长宽比缩放
                    image.Stretch = System.Windows.Media.Stretch.Uniform;

                    // 左对齐
                    image.HorizontalAlignment = HorizontalAlignment.Left;

                    image.Margin = new Thickness(0, 10, 0, 10);

                    targetPanel.Children.Add(image);
                }
                // 处理文本
                else
                {
                    TextBlock textBlock = CreateTextBlock(line);
                    targetPanel.Children.Add(textBlock);
                }
            }
        }

        /// <summary>
        /// 从标签字符串中提取属性值
        /// </summary>
        private double? GetAttributeValue(string tag, string attributeName)
        {
            // 匹配 pattern:  attributeName="123"
            var match = Regex.Match(tag, $"{attributeName}=\"(\\d+)\"");
            if (match.Success && double.TryParse(match.Groups[1].Value, out double result))
            {
                return result;
            }
            return null;
        }

        private TextBlock CreateTextBlock(string line)
        {
            TextBlock textBlock = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = 13.5,
                LineHeight = 22,
                Margin = new Thickness(0, 1, 0, 1),
                VerticalAlignment = VerticalAlignment.Center
            };
            textBlock.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");

            ProcessLineContent(line, textBlock);
            return textBlock;
        }

        private void ProcessLineContent(string line, TextBlock textBlock)
        {
            var hyperlinkRegex = new Regex(@"<hyperlink url=""(.*?)"">(.*?)<\/hyperlink>");
            int lastIndex = 0;

            foreach (Match match in hyperlinkRegex.Matches(line))
            {
                // 添加前面的普通文本
                if (match.Index > lastIndex)
                {
                    textBlock.Inlines.Add(new Run
                    {
                        Text = line.Substring(lastIndex, match.Index - lastIndex)
                    });
                }

                // 添加超链接
                var hyperlink = new Hyperlink();
                hyperlink.Inlines.Add(new Run { Text = match.Groups[2].Value });
                hyperlink.Command = HandyControl.Interactivity.ControlCommands.OpenLink;
                hyperlink.CommandParameter = match.Groups[1].Value;
                textBlock.Inlines.Add(hyperlink);
                lastIndex = match.Index + match.Length;
            }

            // 添加剩余文本
            if (lastIndex < line.Length)
            {
                textBlock.Inlines.Add(new Run
                {
                    Text = line.Substring(lastIndex)
                });
            }
        }

        private void GetServerConfig()
        {
            _loadingServers = true;
            try
            {
                // 列表同时保存实例 ID 与名称，启动时直接使用用户选中的实例。
                var servers = ServerConfig.Current.All.ToList();
                startServerDropdown.ItemsSource = servers;
                int.TryParse(AppConfig.Current.SelectedServer, out int index);
                startServerDropdown.SelectedIndex = servers.Count == 0 ? -1
                    : index >= 0 && index < servers.Count ? index : 0;
            }
            catch (Exception ex)
            {
                startServerDropdown.ItemsSource = null;
                LogHelper.Write.Warn($"读取快速启动列表失败: {ex.Message}");
            }
            finally
            {
                _loadingServers = false;
            }
        }

        private void CreateServer_Click(object sender, RoutedEventArgs e) => CreateServerEvent?.Invoke();

        private void StartServer_Click(object sender, RoutedEventArgs e)
        {
            if (startServer.IsDropDownOpen ||
                startServerDropdown.SelectedItem is not KeyValuePair<string, ServerConfig.ServerInstance> item ||
                !int.TryParse(item.Key, out int id)) return;

            ServerList.ServerID = id;
            AutoOpenServer?.Invoke();
        }

        private void StartServerDropdown_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingServers || startServerDropdown.SelectedItem == null) return;
            startServer.IsDropDownOpen = false;
            try
            {
                var config = AppConfig.Current;
                config.SelectedServer = startServerDropdown.SelectedIndex.ToString();
                config.Save();
            }
            catch (Exception ex)
            {
                LogHelper.Write.Error($"保存快速启动选择失败: {ex.Message}");
            }
        }
    }
}
