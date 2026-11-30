using MSL.controls;
using MSL.utils;
using MSL.utils.Config;
using Newtonsoft.Json.Linq;
using QRCoder;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;

namespace MSL.pages.frpProviders.MSLFrp
{
    /// <summary>
    /// MSLFrpProfile.xaml 的交互逻辑
    /// </summary>
    public partial class MSLFrpProfile : Page
    {
        public MSLFrpProfile()
        {
            InitializeComponent();
        }

        bool isInit = false;
        private long _accountUid;
        private int _accountScore;
        private List<MSLFrpApi.ShopGoodInfo> _goods = [];
        private Dictionary<int, MSLFrpApi.ShopProductQuote> _catalogQuotes = [];

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            if (isInit)
                return;
            isInit = true;
            LogHelper.Write.Info("MSLFrpProfile 页面加载，开始初始化...");

            // 获取Token并尝试登录
            var token = string.IsNullOrEmpty(MSLFrpApi.UserToken)
                ? Config.Read("MSLUserAccessToken")?.ToString()
                : MSLFrpApi.UserToken;

            if (string.IsNullOrEmpty(token))
            {
                LogHelper.Write.Warn("未找到本地或内存中的Token，显示登录页面。");
                ShowLoginControl();
                return;
            }
            else
            {
                LogHelper.Write.Info("找到Token，尝试使用Token自动登录。");
                if (await PerformLogin(token) == false)
                {
                    LogHelper.Write.Warn("Token自动登录失败，显示登录页面。");
                    ShowLoginControl();
                    return;
                }
            }
            MagicDialog magicDialog = new MagicDialog();
            magicDialog.ShowTextDialog(Window.GetWindow(this), "加载信息……");
            LogHelper.Write.Info("登录成功，开始加载用户资料和商品信息。");
            await GetUserInfo();
            await GetGoods();
            magicDialog.CloseTextDialog();
            LogHelper.Write.Info("用户资料及商品信息加载完成。");
        }

        private void ShowLoginControl()
        {
            // 显示登录页面
            MSLFrpLogin loginControl = new MSLFrpLogin();
            loginControl.LoginSuccess += async delegate
            {
                LogHelper.Write.Info("接收到登录成功委托，开始执行登录后操作。");
                if (await PerformLogin(MSLFrpApi.UserToken) == true)
                {
                    LoginControl.Visibility = Visibility.Collapsed;
                    MainGrid.Visibility = Visibility.Visible;
                    MagicDialog magicDialog = new MagicDialog();
                    magicDialog.ShowTextDialog(Window.GetWindow(this), "加载信息……");
                    LogHelper.Write.Info("登录成功，开始加载用户资料和商品信息。");
                    await GetUserInfo();
                    await GetGoods();
                    magicDialog.CloseTextDialog();
                    LogHelper.Write.Info("用户资料及商品信息加载完成。");
                }
            };
            LoginControl.Content = loginControl;
            LoginControl.Visibility = Visibility.Visible;
            MainGrid.Visibility = Visibility.Collapsed;
        }

        private async Task<bool> PerformLogin(string token)
        {
            MagicDialog magicDialog = new MagicDialog();
            magicDialog.ShowTextDialog(Window.GetWindow(this), "登录中……");
            LogHelper.Write.Info("正在请求MSLFrp用户登录接口...");
            (int Code, string Msg, _) = await MSLFrpApi.UserLogin(token);

            magicDialog.CloseTextDialog();

            if (Code != 200)
            {
                LogHelper.Write.Error($"MSLFrp用户登录失败, Code: {Code}, Msg: {Msg}");
                await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), "登陆失败！\n" + Msg, "错误");
                return false;
            }

            LogHelper.Write.Info("MSLFrp用户登录成功。");
            return true;
        }

        private async Task GetUserInfo()
        {
            LogHelper.Write.Info("开始获取用户信息...");
            var (Code, Data, Msg) = await MSLFrpApi.ApiGet("/user/info");
            if (Code != 200)
            {
                LogHelper.Write.Error($"获取用户信息失败, Code: {Code}, Msg: {Msg}");
                await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), Msg, "ERR");
                ShowLoginControl();
                return;
            }
            LogHelper.Write.Info("获取用户信息成功，正在更新UI。");
            JObject userData = JObject.Parse(Data.ToString());
            _accountUid = userData["uid"]?.Value<long>() ?? 0;
            _accountScore = userData["score"]?.Value<int>() ?? 0;
            Name_Label.Content = "用户名：" + userData["username"].ToString();
            Uid_Label.Content = "UID：" + _accountUid.ToString();
            Email_Label.Content = "电子邮箱：\n" + userData["email"].ToString();
            QQ_Label.Content = "QQ：" + userData["qq"].ToString();
            Score_Label.Content = "积分：" + _accountScore.ToString();
            RegTime_Label.Content = "注册时间：" + Functions.ConvertUnixTimeSeconds((long)userData["regTime"]);
            LastLogin_Label.Content = "最后登录：" + Functions.ConvertUnixTimeSeconds((long)userData["lastLoginTime"]);
            Perm_Label.Content = "权限组：" + (userData["permission"].ToString() == "1" ? "超级管理员" : "普通用户");
            RealnameVerify_Label.Content = "实名认证：" + ((bool)userData["realName"] == true ? "已通过" : "未通过");
            if ((bool)userData["realName"])
            {
                RealnameVerify_Button.Visibility = Visibility.Collapsed;
            }
            else
            {
                RealnameVerify_Button.Visibility = Visibility.Visible;
            }
            HeadImage.Source = BitmapFrame.Create(new Uri(userData["avatar"].ToString()), BitmapCreateOptions.None, BitmapCacheOption.Default);
        }

        private async void RealnameVerify_Button_Click(object sender, RoutedEventArgs e)
        {
            LogHelper.Write.Info("用户点击实名认证按钮。");
            if (await MagicShow.ShowMsgDialogAsync(Functions.GetWindow(this), 
                "请选择实名方式: \n#MSL用户中心网页实名: 支持微信、支付宝实名(其中支付宝支持港澳台居民实名);\n" +
                "#MSL内实名: 仅支持中国大陆居民身份证支付宝实名 (二维码较小，有扫不到的可能);\n" +
                "实名费用: 会员免费支付宝实名，支付宝实名150积分，微信实名200积分。\n" +
                "*特别提醒：由于用户自身填写错误的实名信息，积分一旦扣除将无法退还！", "提示", true,
                "MSL内实名(仅支持支付宝)", "MSL用户中心实名(支付宝/微信)"))
            {
                LogHelper.Write.Info("用户选择前往MSL用户中心网页进行实名。");
                Process.Start("https://user.mslmc.net/user/profile");
                return;
            }
            LogHelper.Write.Info("用户选择在MSL客户端内进行实名。");
            string certID = await MagicShow.ShowInput(Window.GetWindow(this), "请输入您的身份证号码", "");
            if (certID == null)
            {
                LogHelper.Write.Warn("用户取消输入身份证号。");
                return;
            }
            string certName = await MagicShow.ShowInput(Window.GetWindow(this), "请输入您的真实姓名", "");
            if (certName == null)
            {
                LogHelper.Write.Warn("用户取消输入真实姓名。");
                return;
            }

            var parameterData = new Dictionary<string, string> {
                { "cert_id", certID },
                { "cert_name", certName },
                { "cert_type", "IDENTITY_CARD" },
                { "verify_type", "alipay" }
            };
            if (!await MagicShow.ShowMsgDialogAsync(Functions.GetWindow(this), $"请确认如下实名信息是否正确:\n姓名:{certName}\n" +
                $"身份证号码:{certID}\n确认无误后，请点击确认按钮进入支付宝扫码人脸识别流程\n" +
                $"*注意:非会员一旦确认提交信息，将会立即扣除150积分(若因用户自身填写错误的信息导致认证失败，实名小号积分不予退换。)，" +
                $"若需要取消上一次的实名订单，请加群联系管理员。(Q群信息在软件首页)", 
                "实名信息确认", true, "取消", "我已确认信息无误"))
            {
                return;
            }
            LogHelper.Write.Info("开始提交实名认证信息...");
            RealnameVerify_Button.IsEnabled = false;
            var (Code, Data, Msg) = await MSLFrpApi.ApiPost("/user/submitRealNameVerify", HttpService.PostContentType.FormUrlEncoded, parameterData);
            if (Code == 200)
            {
                LogHelper.Write.Info($"实名认证请求成功，返回URL: {Data["url"]}");
                Image qrCodeImageBox = new()
                {
                    Width = 172,
                    Height = 172
                };
                QRCodeGenerator qrGenerator = new QRCodeGenerator();
                QRCodeData qrCodeData = qrGenerator.CreateQrCode(Data["url"].ToString(), QRCodeGenerator.ECCLevel.Q);
                QRCode qrCode = new QRCode(qrCodeData);
                using (System.Drawing.Bitmap qrCodeImage = qrCode.GetGraphic(10))
                {
                    qrCodeImageBox.Source = BitmapConverter.ConvertToImageSource(qrCodeImage);
                }
                if (await MagicShow.ShowMsgDialogAsync(Functions.GetWindow(this), Msg, "实名认证", true, "取消实名", "认证完成", qrCodeImageBox))
                {
                    LogHelper.Write.Info("用户已扫码并点击'认证完成'，开始查询认证结果。");
                    (Code, Data, Msg) = await MSLFrpApi.ApiGet("/user/getRealNameVerifyResult");
                    if (Code == 200)
                    {
                        LogHelper.Write.Info($"查询实名认证结果成功, Passed: {(bool)Data["passed"]}");
                        if ((bool)Data["passed"])
                            MagicShow.ShowMsgDialog(Functions.GetWindow(this), "实名认证成功！", "成功");
                        else
                            MagicShow.ShowMsgDialog(Functions.GetWindow(this), "实名认证未通过！", "失败");
                    }
                    else
                    {
                        LogHelper.Write.Error($"查询实名认证结果失败, Code: {Code}, Msg: {Msg}");
                        MagicShow.ShowMsgDialog(Functions.GetWindow(this), Msg, "错误");
                    }
                    await GetUserInfo();
                }
                else
                {
                    LogHelper.Write.Warn("用户在扫码界面点击了'取消实名'。");
                }
            }
            else
            {
                LogHelper.Write.Error($"提交实名认证信息失败, Code: {Code}, Msg: {Msg}");
                MagicShow.ShowMsgDialog(Functions.GetWindow(this), Msg, "错误");
            }
            RealnameVerify_Button.IsEnabled = true;
        }

        private async void AdReward_Button_Click(object sender, RoutedEventArgs e)
        {
            LogHelper.Write.Info("用户点击赚积分按钮。");
            AdReward_Button.IsEnabled = false;

            MagicDialog magicDialog = new MagicDialog();
            magicDialog.ShowTextDialog(Window.GetWindow(this), "正在加载广告任务...");

            // 获取任务状态
            var (statusCode, statusData, statusMsg) = await MSLFrpApi.ApiGet("/user/ad-reward/status");
            if (statusCode != 200 || statusData == null)
            {
                magicDialog.CloseTextDialog();
                LogHelper.Write.Error($"获取广告状态失败: {statusMsg}");
                MagicShow.ShowMsgDialog(Functions.GetWindow(this), statusMsg ?? "获取状态失败", "错误");
                AdReward_Button.IsEnabled = true;
                return;
            }

            int watchedCount = statusData["watchedCount"]?.Value<int>() ?? 0;
            int maxDaily = statusData["maxDaily"]?.Value<int>() ?? 0;

            if (watchedCount >= maxDaily)
            {
                magicDialog.CloseTextDialog();
                string nextAvailable = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd 00:00:00");
                MagicShow.ShowMsgDialog(Functions.GetWindow(this), $"您今日的广告观看次数已达上限 ({maxDaily}/{maxDaily})。\n\n下次可用时间: {nextAvailable}", "提示");
                AdReward_Button.IsEnabled = true;
                return;
            }

            // 获取广告二维码
            var (qrCode, qrData, qrMsg) = await MSLFrpApi.ApiGet("/user/ad-reward/qrcode?mode=qrcode");
            magicDialog.CloseTextDialog();

            if (qrCode == 200 && qrData != null)
            {
                string base64Image = qrData?.Value<string>();
                if (!string.IsNullOrEmpty(base64Image))
                {
                    if (base64Image.StartsWith("data:image"))
                    {
                        base64Image = base64Image.Substring(base64Image.IndexOf(",") + 1);
                    }

                    try
                    {
                        byte[] imageBytes = Convert.FromBase64String(base64Image);
                        BitmapImage bitmapImage = new BitmapImage();
                        using (MemoryStream stream = new MemoryStream(imageBytes))
                        {
                            bitmapImage.BeginInit();
                            bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
                            bitmapImage.StreamSource = stream;
                            bitmapImage.EndInit();
                        }

                        Image qrCodeImageBox = new()
                        {
                            Width = 172,
                            Height = 172,
                            Source = bitmapImage
                        };

                        string message = $"今日剩余次数: {maxDaily - watchedCount} 次\n\n请使用当前账号绑定的微信扫描下方小程序码观看广告。\n观看完成后点击“我已完成”刷新积分。";
                        
                        // 弹窗展示
                        await MagicShow.ShowMsgDialogAsync(
                            Functions.GetWindow(this),
                            message,
                            "看广告赚积分",
                            true,
                            "取消",
                            "我已完成",
                            qrCodeImageBox
                        );

                        // 无论用户点击取消还是完成，都重新获取一次信息刷新UI积分
                        await GetUserInfo();
                    }
                    catch (Exception ex)
                    {
                        LogHelper.Write.Error($"解析广告二维码图片失败: {ex.Message}");
                        MagicShow.ShowMsgDialog(Functions.GetWindow(this), "解析二维码图片失败", "错误");
                    }
                }
            }
            else
            {
                LogHelper.Write.Error($"获取广告二维码失败: {qrMsg}");
                MagicShow.ShowMsgDialog(Functions.GetWindow(this), qrMsg ?? "获取二维码失败", "错误");
            }

            AdReward_Button.IsEnabled = true;
        }

        private async Task RefreshCatalogQuotes()
        {
            var (code, quoteData, _) = await MSLFrpApi.GetShopQuotes();
            if (code == 200 && quoteData != null)
            {
                _accountUid = quoteData.Uid;
                _accountScore = quoteData.Score;
                Score_Label.Content = "积分：" + _accountScore.ToString();
                _catalogQuotes = new Dictionary<int, MSLFrpApi.ShopProductQuote>();
                if (quoteData.Quotes != null)
                {
                    foreach (var q in quoteData.Quotes)
                    {
                        _catalogQuotes[q.Good] = q;
                    }
                }
            }
        }

        private bool CanRedeemCard(MSLFrpApi.ShopGoodInfo item)
        {
            int needed = item.Price;
            if (_catalogQuotes.TryGetValue(item.ID, out var quote) && string.IsNullOrEmpty(quote.BlockedReason))
            {
                needed = quote.TotalScore - quote.RefundScore;
            }
            return needed <= _accountScore;
        }

        private static string YuanForPoints(int points)
        {
            return (points / (double)MSLFrpApi.PointsPerYuan).ToString("0.##");
        }

        private async Task GetGoods()
        {
            LogHelper.Write.Info("开始获取商品列表...");
            var goodsTask = MSLFrpApi.GetShopGoods();
            var quotesTask = RefreshCatalogQuotes();
            await Task.WhenAll(goodsTask, quotesTask);

            var (Code, Goods, Msg) = goodsTask.Result;
            if (Code != 200 || Goods == null)
            {
                LogHelper.Write.Error($"获取商品列表失败, Code: {Code}, Msg: {Msg}");
                await MagicShow.ShowMsgDialogAsync(Window.GetWindow(this), Msg, "ERR");
                return;
            }
            LogHelper.Write.Info("获取商品列表成功，正在渲染商品列表...");
            _goods = Goods;
            RenderGoods();
            LogHelper.Write.Info("商品列表渲染完成。");
        }

        private void RenderGoods()
        {
            GoodsList.Children.Clear();

            for (int i = 0; i < _goods.Count; i++)
            {
                var item = _goods[i];
                var id = item.ID;
                var name = item.Name;
                var description = item.Description;
                var price = item.Price;
                var originPrice = item.OriginPrice;

                Grid grid = new Grid { VerticalAlignment = VerticalAlignment.Center };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                // 存放所有文字信息的垂直面板
                var textPanel = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0) // 与购买按钮留出间距
                };

                // 商品名称
                var nameBlock = new TextBlock
                {
                    Text = $"{name}",
                    Foreground = (Brush)FindResource("PrimaryTextBrush"),
                    FontWeight = FontWeights.Bold,
                    FontSize = 14
                };
                textPanel.Children.Add(nameBlock);

                if (price == 0)
                {
                    // 免费商品
                    var freeBadge = new Border
                    {
                        Background = new SolidColorBrush(Colors.MediumSeaGreen),
                        CornerRadius = new CornerRadius(3),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(0, 2, 0, 0),
                        Padding = new Thickness(6, 2, 6, 2),
                        Child = new TextBlock
                        {
                            Text = "✨FREE 免费",
                            Foreground = new SolidColorBrush(Colors.White),
                            FontSize = 11,
                            FontWeight = FontWeights.Bold,
                        }
                    };
                    textPanel.Children.Add(freeBadge);
                }
                else
                {
                    // 折扣判断
                    bool hasDiscount = originPrice.HasValue && originPrice.Value > price;
                    var pricePanel = new StackPanel { Orientation = Orientation.Horizontal };

                    if (hasDiscount)
                    {
                        // 现价
                        var salePriceBlock = new TextBlock
                        {
                            Text = $"{price}积分 ",
                            Foreground = new SolidColorBrush(Colors.OrangeRed),
                            FontWeight = FontWeights.Bold,
                            VerticalAlignment = VerticalAlignment.Center,
                            FontSize = 13
                        };
                        pricePanel.Children.Add(salePriceBlock);

                        // 原价
                        var originPriceBlock = new TextBlock
                        {
                            Text = $"{originPrice.Value}积分",
                            Foreground = (Brush)FindResource("SecondaryTextBrush"),
                            TextDecorations = TextDecorations.Strikethrough,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(5, 0, 0, 0),
                            FontSize = 12
                        };
                        pricePanel.Children.Add(originPriceBlock);

                        // 折扣百分比标签
                        var discountPercentage = Math.Round(((double)(originPrice.Value - price) / originPrice.Value) * 100);
                        var discountBadge = new Border
                        {
                            Background = new SolidColorBrush(Colors.DeepPink),
                            CornerRadius = new CornerRadius(3),
                            Margin = new Thickness(8, 0, 0, 0),
                            Padding = new Thickness(4, 1, 4, 1),
                            VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock
                            {
                                Text = $"🌟{discountPercentage}% OFF",
                                Foreground = new SolidColorBrush(Colors.White),
                                FontSize = 10,
                                FontWeight = FontWeights.Bold,
                            }
                        };
                        pricePanel.Children.Add(discountBadge);
                    }
                    else
                    {
                        // 无折扣
                        var priceBlock = new TextBlock
                        {
                            Text = $"{price}积分",
                            Foreground = (Brush)FindResource("PrimaryTextBrush"),
                            VerticalAlignment = VerticalAlignment.Center,
                            FontSize = 13
                        };
                        pricePanel.Children.Add(priceBlock);
                    }

                    // 人民币折合价
                    var yuanBadge = new Border
                    {
                        Background = (Brush)FindResource("SecondaryRegionBrush"),
                        BorderBrush = (Brush)FindResource("BorderBrush"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(3),
                        Margin = new Thickness(6, 0, 0, 0),
                        Padding = new Thickness(5, 1, 5, 1),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = $"¥{YuanForPoints(price)}",
                            Foreground = (Brush)FindResource("PrimaryBrush"),
                            FontSize = 11,
                            FontWeight = FontWeights.SemiBold,
                        }
                    };
                    pricePanel.Children.Add(yuanBadge);

                    textPanel.Children.Add(pricePanel);
                }

                // 描述
                var descriptionBlock = new TextBlock
                {
                    Text = description,
                    Foreground = (Brush)FindResource("SecondaryTextBrush"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 5, 0, 0)
                };
                textPanel.Children.Add(descriptionBlock);

                // 文字面板添加到Grid第一列
                Grid.SetColumn(textPanel, 0);
                grid.Children.Add(textPanel);

                // 购买按钮
                bool canRedeem = price > 0 && CanRedeemCard(item);
                var buyButton = new Button
                {
                    Tag = item,
                    Content = price == 0 ? "无需兑换" : (canRedeem ? "立即兑换" : "立即购买"),
                    MinWidth = 86,
                    Padding = new Thickness(12, 0, 12, 0),
                    IsEnabled = price != 0
                };
                if (price != 0)
                {
                    if (canRedeem)
                    {
                        buyButton.Style = (Style)FindResource("ButtonPrimary");
                    }
                    buyButton.Click += async (sender, e) =>
                    {
                        var button = sender as Button;
                        button.IsEnabled = false;
                        await OpenPurchaseDialog((MSLFrpApi.ShopGoodInfo)button.Tag);
                        button.IsEnabled = true;
                    };
                }

                Grid.SetColumn(buyButton, 1);
                grid.Children.Add(buyButton);

                GoodsList.Children.Add(grid);

                // 分割线
                if (i < _goods.Count - 1)
                {
                    var separator = new Border
                    {
                        Height = 1,
                        Background = (Brush)FindResource("BorderBrush"),
                        Margin = new Thickness(0, 10, 0, 10),
                        SnapsToDevicePixels = true
                    };
                    GoodsList.Children.Add(separator);
                }
            }
        }

        private async Task OpenPurchaseDialog(MSLFrpApi.ShopGoodInfo item)
        {
            LogHelper.Write.Info($"用户打开商品购买确认弹窗, ID: {item.ID}, Name: {item.Name}");
            var dialog = new MSLFrpPurchaseDialog(item, _accountUid, _accountScore);
            var result = await dialog.ShowDialogAsync(Window.GetWindow(this));
            if (result.ShouldRefresh)
            {
                await GetUserInfo();
                await RefreshCatalogQuotes();
                RenderGoods();
            }
            if (!string.IsNullOrEmpty(result.Message))
            {
                MagicShow.ShowMsgDialog(Window.GetWindow(this), result.Message, "提示");
            }
        }

        private async void PayOrder_Click(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(AmountText.Text?.Trim(), out int amount) || amount <= 0)
            {
                MagicShow.ShowMsgDialog(Window.GetWindow(this), "请输入正整数充值金额", "错误");
                return;
            }

            PayOrder.IsEnabled = false;
            try
            {
                if (_accountUid <= 0)
                {
                    await GetUserInfo();
                }

                string payMethod = (PayMethod.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "alipay";
                LogHelper.Write.Info($"用户发起充值请求, 方式: {payMethod}, 金额: {amount}");
                var (code, order, msg) = await MSLFrpApi.CreateShopPayOrder(amount, payMethod, _accountUid);
                if (code == 200 && order != null)
                {
                    LogHelper.Write.Info($"创建支付订单成功, 订单号: {order.OrderId}, 支付URL: {order.PayUrl}");
                    var dialog = new MSLFrpPurchaseDialog(order);
                    var result = await dialog.ShowDialogAsync(Window.GetWindow(this));
                    if (result.ShouldRefresh)
                    {
                        await GetUserInfo();
                        await RefreshCatalogQuotes();
                        RenderGoods();
                    }
                    if (!string.IsNullOrEmpty(result.Message) && result.IsSuccess)
                    {
                        MagicShow.ShowMsgDialog(Window.GetWindow(this), result.Message, "成功");
                    }
                }
                else
                {
                    LogHelper.Write.Error($"创建支付订单失败, Code: {code}, Msg: {msg}");
                    MagicShow.ShowMsgDialog(Window.GetWindow(this), msg, "错误");
                }
            }
            finally
            {
                PayOrder.IsEnabled = true;
            }
        }

        private void AskBtn_Click(object sender, RoutedEventArgs e)
        {
            MagicShow.ShowMsgDialog(Functions.GetWindow(this), "若您遇到了付款的问题，请加Q群1023417539联系管理。\n请勿直接在订单发起投诉，这样只会加长处理周期和麻烦。\n感谢您的配合~", "付款问题");
        }
    }
}