using HandyControl.Controls;
using MSL.controls;
using MSL.utils;
using QRCoder;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Window = System.Windows.Window;

namespace MSL.pages.frpProviders.MSLFrp
{
    /// <summary>
    /// 积分商城购买确认、补差收银台与自动兑换结算弹窗
    /// </summary>
    public partial class MSLFrpPurchaseDialog : UserControl
    {
        private class PurchaseOption
        {
            public string Label { get; set; }
            public int Value { get; set; }
            public string DisplayInfo { get; set; }
            public string Description { get; set; }
        }

        internal class PurchaseDialogResult
        {
            public bool ShouldRefresh { get; set; }
            public bool IsSuccess { get; set; }
            public string Message { get; set; }
        }

        private enum DialogStep
        {
            Confirm,
            Checkout,
            Settlement
        }

        private readonly MSLFrpApi.ShopGoodInfo _targetGood;
        private long _initialUid;
        private readonly bool _isPurchaseMode;

        private int _selectedCount = 1;
        private long _accountUid;
        private int _accountScore;
        private MSLFrpApi.ShopProductQuote _currentQuote;
        private MSLFrpApi.ShopProductQuote _pendingProduct;
        private MSLFrpApi.RechargeOrderInfo _currentOrder;

        private int _quoteRequestId;
        private bool _isSubmitting;
        private bool _isCheckingPayment;
        private bool _isCredited;
        private bool _isSettling;
        private bool _isClosing;
        private bool _shouldRefresh;
        private bool _isSuccess;
        private string _resultMessage;

        private CancellationTokenSource _pollCts;
        private Window _ownerWindow;
        private TaskCompletionSource<bool> _tcs;
        private string _dialogToken;

        internal MSLFrpPurchaseDialog(MSLFrpApi.ShopGoodInfo good, long accountUid, int accountScore)
        {
            InitializeComponent();
            _isPurchaseMode = true;
            _targetGood = good;
            _initialUid = accountUid;
            _accountUid = accountUid;
            _accountScore = accountScore;
        }

        internal MSLFrpPurchaseDialog(MSLFrpApi.RechargeOrderInfo order)
        {
            InitializeComponent();
            _isPurchaseMode = false;
            _currentOrder = order;
        }

        internal async Task<PurchaseDialogResult> ShowDialogAsync(Window owner)
        {
            _ownerWindow = owner;
            _tcs = new TaskCompletionSource<bool>();
            _dialogToken = Guid.NewGuid().ToString();
            Dialog.SetToken(owner, _dialogToken);
            Dialog.Show(this, _dialogToken);
            await _tcs.Task;
            return new PurchaseDialogResult
            {
                ShouldRefresh = _shouldRefresh,
                IsSuccess = _isSuccess,
                Message = _resultMessage
            };
        }

        private async void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            Window hostWindow = _ownerWindow ?? Window.GetWindow(this);
            if (hostWindow != null && hostWindow.ActualHeight > 0)
            {
                ContentScrollViewer.MaxHeight = Math.Max(180, hostWindow.ActualHeight - 190);
            }

            if (_isPurchaseMode)
            {
                SwitchStep(DialogStep.Confirm);
                InitConfirmHeaderAndOptions();
                await LoadQuoteAsync();
            }
            else
            {
                EnterCheckout(_currentOrder);
            }
        }

        private void SwitchStep(DialogStep step)
        {
            ConfirmPanel.Visibility = step == DialogStep.Confirm ? Visibility.Visible : Visibility.Collapsed;
            ConfirmFooter.Visibility = step == DialogStep.Confirm ? Visibility.Visible : Visibility.Collapsed;

            CheckoutPanel.Visibility = step == DialogStep.Checkout ? Visibility.Visible : Visibility.Collapsed;
            CheckoutFooter.Visibility = step == DialogStep.Checkout ? Visibility.Visible : Visibility.Collapsed;

            SettlementPanel.Visibility = step == DialogStep.Settlement ? Visibility.Visible : Visibility.Collapsed;
            SettlementFooter.Visibility = step == DialogStep.Settlement ? Visibility.Visible : Visibility.Collapsed;

            DialogTitleText.Text = step switch
            {
                DialogStep.Confirm => "确认购买",
                DialogStep.Checkout => _isPurchaseMode ? "补差支付" : "收银台",
                _ => "兑换结果"
            };
        }

        internal static bool HasOptions(MSLFrpApi.ShopGoodInfo item)
        {
            if (item == null) return false;
            return (item.Type == "frp" && item.MemberDay == 30)
                || item.Type == "ai_tokens"
                || (item.Type == "frp_extra_tunnels" && item.MemberDay == 1);
        }

        private static string FormatNum(int num)
        {
            if (num >= 10000)
            {
                return (num / 10000.0).ToString("0.##") + "w";
            }
            return num.ToString();
        }

        private List<PurchaseOption> BuildOptions(MSLFrpApi.ShopGoodInfo item)
        {
            if (!HasOptions(item)) return [];

            if (item.Type == "frp")
            {
                return
                [
                    new PurchaseOption { Label = "1个月", Value = 1, DisplayInfo = "30 天" },
                    new PurchaseOption { Label = "1季度", Value = 3, DisplayInfo = "90 天" },
                    new PurchaseOption { Label = "半年", Value = 6, DisplayInfo = "180 天" },
                    new PurchaseOption { Label = "1年", Value = 12, DisplayInfo = "360 天" }
                ];
            }

            if (item.Type == "ai_tokens")
            {
                int singleAmount = item.MemberDay ?? 0;
                return
                [
                    new PurchaseOption { Label = "1份", Value = 1, DisplayInfo = $"{FormatNum(singleAmount)} Tokens", Description = "正常可用200-500次" },
                    new PurchaseOption { Label = "2份", Value = 2, DisplayInfo = $"{FormatNum(singleAmount * 2)} Tokens", Description = "正常可用500-1000次" },
                    new PurchaseOption { Label = "3份", Value = 3, DisplayInfo = $"{FormatNum(singleAmount * 3)} Tokens", Description = "用的完吗？" }
                ];
            }

            return
            [
                new PurchaseOption { Label = "1个", Value = 1, DisplayInfo = "+1 隧道" },
                new PurchaseOption { Label = "2个", Value = 2, DisplayInfo = "+2 隧道" },
                new PurchaseOption { Label = "3个", Value = 3, DisplayInfo = "+3 隧道" }
            ];
        }

        private void InitConfirmHeaderAndOptions()
        {
            ProductNameText.Text = _targetGood.Name;
            UnitPriceText.Text = $"{_targetGood.Price} 积分 / 份";

            var options = BuildOptions(_targetGood);
            OptionsGrid.Children.Clear();
            if (options.Count == 0)
            {
                OptionsSection.Visibility = Visibility.Collapsed;
                return;
            }

            OptionsSection.Visibility = Visibility.Visible;
            OptionsGrid.Columns = options.Count == 3 ? 3 : 2;
            var cardStyle = (Style)FindResource("CardRadioButtonStyle");
            foreach (var opt in options)
            {
                var panel = new StackPanel();
                panel.Children.Add(new TextBlock
                {
                    Text = opt.Label,
                    FontWeight = FontWeights.Bold,
                    FontSize = 13,
                    Foreground = (System.Windows.Media.Brush)FindResource("PrimaryTextBrush")
                });
                panel.Children.Add(new TextBlock
                {
                    Text = opt.DisplayInfo,
                    FontSize = 11,
                    Margin = new Thickness(0, 2, 0, 0),
                    Foreground = (System.Windows.Media.Brush)FindResource("SecondaryTextBrush")
                });
                if (!string.IsNullOrEmpty(opt.Description))
                {
                    panel.Children.Add(new TextBlock
                    {
                        Text = opt.Description,
                        FontSize = 10,
                        Margin = new Thickness(0, 2, 0, 0),
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = (System.Windows.Media.Brush)FindResource("SecondaryTextBrush")
                    });
                }

                var radio = new RadioButton
                {
                    Style = cardStyle,
                    GroupName = "ProductCountOption",
                    Tag = opt.Value,
                    IsChecked = opt.Value == _selectedCount,
                    Margin = new Thickness(4),
                    Content = panel
                };
                radio.Checked += async (_, _) =>
                {
                    if (_isSubmitting) return;
                    _selectedCount = (int)radio.Tag;
                    await LoadQuoteAsync();
                };
                OptionsGrid.Children.Add(radio);
            }
        }

        private async Task LoadQuoteAsync()
        {
            int requestId = ++_quoteRequestId;
            _currentQuote = null;
            ActionErrorText.Visibility = Visibility.Collapsed;
            QuoteLoadingText.Visibility = Visibility.Visible;
            QuoteErrorPanel.Visibility = Visibility.Collapsed;
            QuoteDetailsGrid.Visibility = Visibility.Collapsed;
            BlockedWarningBorder.Visibility = Visibility.Collapsed;
            ExtraPointsTipText.Visibility = Visibility.Collapsed;
            PaymentMethodSection.Visibility = Visibility.Collapsed;
            UpdateConfirmButtonState();

            var (code, data, msg) = await MSLFrpApi.GetShopQuotes(_targetGood.ID, _selectedCount);
            if (_isClosing || requestId != _quoteRequestId) return;

            QuoteLoadingText.Visibility = Visibility.Collapsed;

            if (code != 200 || data == null)
            {
                QuoteErrorText.Text = string.IsNullOrWhiteSpace(msg) ? "获取商品报价失败" : msg;
                QuoteErrorPanel.Visibility = Visibility.Visible;
                UpdateConfirmButtonState();
                return;
            }

            _accountUid = data.Uid;
            if (_initialUid <= 0)
            {
                _initialUid = data.Uid;
            }
            _accountScore = data.Score;
            _currentQuote = data.Quotes != null && data.Quotes.Count > 0 ? data.Quotes[0] : null;
            if (_currentQuote == null)
            {
                QuoteErrorText.Text = "商品当前不可兑换";
                QuoteErrorPanel.Visibility = Visibility.Visible;
                UpdateConfirmButtonState();
                return;
            }

            RenderQuote(_currentQuote);
        }

        private void RenderQuote(MSLFrpApi.ShopProductQuote quote)
        {
            ProductNameText.Text = string.IsNullOrEmpty(quote.Name) ? _targetGood.Name : quote.Name;
            int unitScore = quote.Count > 0 ? quote.TotalScore / quote.Count : _targetGood.Price;
            UnitPriceText.Text = $"{unitScore} 积分 / 份";

            TotalScoreText.Text = quote.TotalScore.ToString();
            AccountScoreText.Text = _accountScore.ToString();

            bool showRefund = quote.RefundScore > 0;
            RefundLabelText.Visibility = showRefund ? Visibility.Visible : Visibility.Collapsed;
            RefundScoreText.Visibility = showRefund ? Visibility.Visible : Visibility.Collapsed;
            RefundScoreText.Text = quote.RefundScore.ToString();

            bool hasBlocked = !string.IsNullOrEmpty(quote.BlockedReason);
            bool needPay = quote.MissingScore > 0 && !hasBlocked;
            int rechargeYuan = needPay ? (int)Math.Ceiling(quote.MissingScore / (double)MSLFrpApi.PointsPerYuan) : 0;
            int extraPoints = rechargeYuan * MSLFrpApi.PointsPerYuan - quote.MissingScore;

            MissingLabelText.Visibility = needPay ? Visibility.Visible : Visibility.Collapsed;
            MissingScoreText.Visibility = needPay ? Visibility.Visible : Visibility.Collapsed;
            MissingScoreText.Text = quote.MissingScore.ToString();

            PayAmountLabelText.Visibility = needPay ? Visibility.Visible : Visibility.Collapsed;
            PayAmountText.Visibility = needPay ? Visibility.Visible : Visibility.Collapsed;
            PayAmountText.Text = $"¥{rechargeYuan}";

            QuoteDetailsGrid.Visibility = Visibility.Visible;

            BlockedWarningBorder.Visibility = hasBlocked ? Visibility.Visible : Visibility.Collapsed;
            BlockedReasonText.Text = quote.BlockedReason ?? string.Empty;

            bool showExtraTip = needPay && extraPoints > 0;
            ExtraPointsTipText.Visibility = showExtraTip ? Visibility.Visible : Visibility.Collapsed;
            if (showExtraTip)
            {
                ExtraPointsTipText.Text = $"充值金额按整元向上取整，超出本次兑换所需的 {extraPoints} 积分将计入账户余额。";
            }

            PaymentMethodSection.Visibility = needPay ? Visibility.Visible : Visibility.Collapsed;
            UpdateConfirmButtonState();
        }

        private void UpdateConfirmButtonState()
        {
            bool hasValidQuote = _currentQuote != null && string.IsNullOrEmpty(_currentQuote.BlockedReason);
            bool loading = QuoteLoadingText.Visibility == Visibility.Visible;
            SubmitConfirmBtn.IsEnabled = !_isSubmitting && !loading && hasValidQuote;
            CancelConfirmBtn.IsEnabled = !_isSubmitting;

            foreach (UIElement child in OptionsGrid.Children)
            {
                child.IsEnabled = !_isSubmitting;
            }

            if (hasValidQuote && _currentQuote.MissingScore > 0)
            {
                int yuan = (int)Math.Ceiling(_currentQuote.MissingScore / (double)MSLFrpApi.PointsPerYuan);
                SubmitConfirmBtn.Content = _isSubmitting ? "处理中…" : $"支付 ¥{yuan} 并兑换";
            }
            else
            {
                SubmitConfirmBtn.Content = _isSubmitting ? "兑换中…" : "确认兑换";
            }
        }

        private string SelectedPayMethod
        {
            get
            {
                if (PayWxpayRadio.IsChecked == true) return "wxpay";
                if (PayDouyinRadio.IsChecked == true) return "douyinpay";
                return "alipay";
            }
        }

        private async void RetryQuoteBtn_Click(object sender, RoutedEventArgs e)
        {
            await LoadQuoteAsync();
        }

        private void CancelConfirmBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isSubmitting) return;
            CloseSelf();
        }

        private async void SubmitConfirmBtn_Click(object sender, RoutedEventArgs e)
        {
            var displayed = _currentQuote;
            if (_isSubmitting || displayed == null || !string.IsNullOrEmpty(displayed.BlockedReason))
            {
                return;
            }

            _isSubmitting = true;
            ActionErrorText.Visibility = Visibility.Collapsed;
            UpdateConfirmButtonState();

            try
            {
                var (quoteCode, latestData, quoteMsg) = await MSLFrpApi.GetShopQuotes(displayed.Good, displayed.Count);
                if (_isClosing) return;
                if (quoteCode != 200 || latestData == null)
                {
                    ShowActionError(string.IsNullOrWhiteSpace(quoteMsg) ? "获取最新报价失败，请重试。" : quoteMsg);
                    return;
                }

                if (_initialUid > 0 && latestData.Uid != _initialUid)
                {
                    ShowActionError("账户状态已变化，请重新打开购买弹窗。");
                    return;
                }

                _accountUid = latestData.Uid;
                _accountScore = latestData.Score;
                var current = latestData.Quotes != null && latestData.Quotes.Count > 0 ? latestData.Quotes[0] : null;
                _currentQuote = current;

                if (current == null)
                {
                    QuoteDetailsGrid.Visibility = Visibility.Collapsed;
                    ShowActionError("商品当前不可兑换。");
                    return;
                }

                RenderQuote(current);
                if (!string.IsNullOrEmpty(current.BlockedReason))
                {
                    return;
                }

                if (!displayed.SameProduct(current)
                    || displayed.TotalScore != current.TotalScore
                    || displayed.RefundScore != current.RefundScore
                    || displayed.MissingScore != current.MissingScore)
                {
                    ShowActionError("报价已更新，请确认新的兑换条件。");
                    return;
                }

                if (current.MissingScore == 0)
                {
                    var (buyCode, buyMsg, _) = await MSLFrpApi.BuyShopGood(current.Good, current.Count);
                    if (_isClosing) return;
                    if (buyCode == 200)
                    {
                        _shouldRefresh = true;
                        _isSuccess = true;
                        _resultMessage = string.IsNullOrWhiteSpace(buyMsg) ? "兑换成功！" : buyMsg;
                        CloseSelf();
                    }
                    else
                    {
                        ShowActionError(buyMsg);
                    }
                    return;
                }

                int rechargeYuan = (int)Math.Ceiling(current.MissingScore / (double)MSLFrpApi.PointsPerYuan);
                var (payCode, order, payMsg) = await MSLFrpApi.CreateShopPayOrder(rechargeYuan, SelectedPayMethod, latestData.Uid);
                if (_isClosing) return;
                if (payCode != 200 || order == null)
                {
                    ShowActionError(payMsg);
                    return;
                }

                _pendingProduct = current;
                EnterCheckout(order);
            }
            catch (Exception ex)
            {
                LogHelper.Write.Error($"提交购买订单异常: {ex.Message}");
                ShowActionError("提交订单失败：" + ex.Message);
            }
            finally
            {
                _isSubmitting = false;
                if (!_isClosing && ConfirmPanel.Visibility == Visibility.Visible)
                {
                    UpdateConfirmButtonState();
                }
            }
        }

        private void ShowActionError(string message)
        {
            ActionErrorText.Text = message;
            ActionErrorText.Visibility = Visibility.Visible;
        }

        private void EnterCheckout(MSLFrpApi.RechargeOrderInfo order)
        {
            _currentOrder = order;
            _isCredited = false;
            _isCheckingPayment = false;
            SwitchStep(DialogStep.Checkout);

            CheckoutAmountText.Text = $"¥{order.Amount}";
            CheckoutPointsText.Text = $"充值 {order.Amount * MSLFrpApi.PointsPerYuan} 积分";
            OrderIdText.Text = $"订单编号 {order.OrderId}";
            PurchaseContinueHintText.Visibility = _isPurchaseMode ? Visibility.Visible : Visibility.Collapsed;
            CancelCheckoutBtn.Content = _isPurchaseMode ? "取消兑换" : "关闭收银台";
            CheckoutStatusText.Visibility = Visibility.Collapsed;
            QrCodeBorder.Visibility = Visibility.Visible;

            string appName = order.PayMethod switch
            {
                "wxpay" => "微信",
                "douyinpay" => "抖音",
                _ => "支付宝"
            };
            PayAppHintText.Text = $"使用 {appName} 扫码支付";

            try
            {
                using QRCodeGenerator qrGenerator = new QRCodeGenerator();
                using QRCodeData qrCodeData = qrGenerator.CreateQrCode(order.PayUrl, QRCodeGenerator.ECCLevel.Q);
                using QRCode qrCode = new QRCode(qrCodeData);
                using System.Drawing.Bitmap qrBitmap = qrCode.GetGraphic(10);
                CheckoutQrImage.Source = BitmapConverter.ConvertToImageSource(qrBitmap);
            }
            catch (Exception ex)
            {
                LogHelper.Write.Error($"生成支付二维码失败: {ex.Message}");
                QrCodeBorder.Visibility = Visibility.Collapsed;
                CheckoutStatusText.Text = "暂时无法生成支付二维码";
                CheckoutStatusText.Visibility = Visibility.Visible;
            }

            StartPolling();
        }

        private void StartPolling()
        {
            CancelPolling();
            _pollCts = new CancellationTokenSource();
            _ = PollOrderLoopAsync(_pollCts.Token);
        }

        private void CancelPolling()
        {
            if (_pollCts != null)
            {
                _pollCts.Cancel();
                _pollCts.Dispose();
                _pollCts = null;
            }
        }

        private async Task PollOrderLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested && !_isCredited && !_isClosing)
                {
                    await CheckPaymentStatusAsync(manual: false, token: token);
                    if (token.IsCancellationRequested || _isCredited || _isClosing) break;
                    await Task.Delay(3000, token);
                }
            }
            catch (TaskCanceledException)
            {
                // 正常取消轮询
            }
        }

        private async Task CheckPaymentStatusAsync(bool manual, CancellationToken token = default)
        {
            if (_isClosing || _isCredited || _isCheckingPayment || _currentOrder == null) return;
            _isCheckingPayment = true;
            CheckPaymentBtn.IsEnabled = false;
            if (manual)
            {
                CheckoutStatusText.Text = "正在查询支付状态…";
                CheckoutStatusText.Visibility = Visibility.Visible;
            }

            try
            {
                var (status, msg) = await MSLFrpApi.CheckRechargeOrder(_currentOrder);
                if (token.IsCancellationRequested || _isClosing || _isCredited) return;

                switch (status)
                {
                    case MSLFrpApi.RechargeCheckStatus.Credited:
                        _isCredited = true;
                        _shouldRefresh = true;
                        CancelPolling();
                        if (_isPurchaseMode)
                        {
                            EnterSettlement();
                        }
                        else
                        {
                            _isSuccess = true;
                            _resultMessage = "支付成功，积分已到账！";
                            CloseSelf();
                        }
                        break;
                    case MSLFrpApi.RechargeCheckStatus.Crediting:
                        QrCodeBorder.Visibility = Visibility.Collapsed;
                        PayAppHintText.Visibility = Visibility.Collapsed;
                        CheckoutStatusText.Text = "已支付，正在确认积分到账…";
                        CheckoutStatusText.Visibility = Visibility.Visible;
                        break;
                    case MSLFrpApi.RechargeCheckStatus.Unpaid:
                        if (manual)
                        {
                            CheckoutStatusText.Text = "订单暂未支付，请完成支付后再查询。";
                            CheckoutStatusText.Visibility = Visibility.Visible;
                        }
                        break;
                    case MSLFrpApi.RechargeCheckStatus.Error:
                        CheckoutStatusText.Text = string.IsNullOrWhiteSpace(msg) ? "暂时无法查询订单，请稍后重试。" : msg;
                        CheckoutStatusText.Visibility = Visibility.Visible;
                        break;
                }
            }
            finally
            {
                _isCheckingPayment = false;
                if (!_isClosing && !_isCredited)
                {
                    CheckPaymentBtn.IsEnabled = true;
                }
            }
        }

        private async void CheckPaymentBtn_Click(object sender, RoutedEventArgs e)
        {
            await CheckPaymentStatusAsync(manual: true);
        }

        private void CancelCheckoutBtn_Click(object sender, RoutedEventArgs e)
        {
            string confirmMsg = _isPurchaseMode
                ? "确定取消本次兑换吗？如果订单已支付，充值积分仍将计入账户余额。"
                : "确定关闭收银台吗？如果订单已支付，积分仍会充值到你的账户。";
            string primaryText = _isPurchaseMode ? "取消兑换" : "关闭收银台";

            Window hostWindow = _ownerWindow ?? Window.GetWindow(this);
            if (hostWindow != null && MagicShow.ShowMsg(hostWindow, confirmMsg, "关闭收银台", true, "继续等待", primaryText) != 1)
            {
                return;
            }

            _shouldRefresh = true;
            _isSuccess = false;
            _resultMessage = _isPurchaseMode ? "已取消兑换。若订单已支付，充值积分仍将计入账户余额。" : null;
            CloseSelf();
        }

        private void EnterSettlement()
        {
            SwitchStep(DialogStep.Settlement);
            SettlementProductText.Text = _pendingProduct?.Name ?? _targetGood.Name;
            _ = SettlePurchaseAsync();
        }

        private async Task SettlePurchaseAsync()
        {
            if (_isSettling || _pendingProduct == null || _currentOrder == null) return;
            _isSettling = true;

            SettlementStatusText.Text = "积分已到账，正在兑换…";
            SettlementHintText.Visibility = Visibility.Collapsed;
            CancelSettlementBtn.Visibility = Visibility.Collapsed;
            RetrySettlementBtn.Visibility = Visibility.Collapsed;
            CloseSettlementBtn.Visibility = Visibility.Collapsed;

            try
            {
                var (quoteCode, latestData, quoteMsg) = await MSLFrpApi.GetShopQuotes(_pendingProduct.Good, _pendingProduct.Count);
                if (_isClosing) return;

                if (quoteCode == 404)
                {
                    ShowSettlementResult(isFailed: true, message: "商品已下架，充值积分已到账。", isPending: false);
                    return;
                }
                if (quoteCode != 200 || latestData == null)
                {
                    ShowSettlementResult(isFailed: false, message: string.IsNullOrWhiteSpace(quoteMsg) ? "暂时无法查询商品报价，请重试。" : quoteMsg, isPending: true);
                    return;
                }
                if (latestData.Uid != _currentOrder.Uid)
                {
                    ShowSettlementResult(isFailed: false, message: "请使用支付时的账户继续兑换。", isPending: true);
                    return;
                }

                var product = latestData.Quotes != null && latestData.Quotes.Count > 0 ? latestData.Quotes[0] : null;
                if (product != null && !string.IsNullOrEmpty(product.BlockedReason))
                {
                    ShowSettlementResult(isFailed: true, message: product.BlockedReason, isPending: false);
                    return;
                }
                if (product == null
                    || !_pendingProduct.SameProduct(product)
                    || product.TotalScore > _pendingProduct.TotalScore
                    || product.TotalScore - product.RefundScore > _pendingProduct.TotalScore - _pendingProduct.RefundScore)
                {
                    ShowSettlementResult(isFailed: true, message: "商品、规格或所需积分已变化，请重新确认兑换。", isPending: false);
                    return;
                }
                if (product.MissingScore > 0)
                {
                    ShowSettlementResult(isFailed: true, message: $"账户还缺 {product.MissingScore} 积分，请重新确认兑换。", isPending: false);
                    return;
                }

                var (buyCode, buyMsg, rawBuyMsg) = await MSLFrpApi.BuyShopGood(product.Good, product.Count);
                if (_isClosing) return;

                if (buyCode == 429 && !string.IsNullOrEmpty(rawBuyMsg) && rawBuyMsg.Contains("10 秒"))
                {
                    await Task.Delay(10250);
                    if (_isClosing) return;
                    (buyCode, buyMsg, rawBuyMsg) = await MSLFrpApi.BuyShopGood(product.Good, product.Count);
                    if (_isClosing) return;
                }

                if (buyCode == 200)
                {
                    _isSuccess = true;
                    _shouldRefresh = true;
                    ShowSettlementResult(isFailed: false, message: string.IsNullOrWhiteSpace(buyMsg) ? "兑换成功！" : buyMsg, isPending: false);
                }
                else if (buyCode == 0 || buyCode >= 500)
                {
                    _shouldRefresh = true;
                    ShowSettlementResult(isFailed: false, message: "兑换请求已提交，暂时无法确认结果。请先核对积分账单和商品权益。", isPending: false);
                }
                else
                {
                    _shouldRefresh = true;
                    ShowSettlementResult(isFailed: true, message: string.IsNullOrWhiteSpace(buyMsg) ? "兑换失败" : buyMsg, isPending: false);
                }
            }
            catch (Exception ex)
            {
                LogHelper.Write.Error($"自动兑换结算异常: {ex.Message}");
                ShowSettlementResult(isFailed: false, message: "暂时无法确认兑换状态，请重试查询。", isPending: true);
            }
            finally
            {
                _isSettling = false;
            }
        }

        private void ShowSettlementResult(bool isFailed, string message, bool isPending)
        {
            SettlementStatusText.Text = message;
            SettlementHintText.Visibility = isFailed ? Visibility.Visible : Visibility.Collapsed;
            CancelSettlementBtn.Visibility = isPending ? Visibility.Visible : Visibility.Collapsed;
            RetrySettlementBtn.Visibility = isPending ? Visibility.Visible : Visibility.Collapsed;
            CloseSettlementBtn.Visibility = isPending ? Visibility.Collapsed : Visibility.Visible;
        }

        private void CancelSettlementBtn_Click(object sender, RoutedEventArgs e)
        {
            _shouldRefresh = true;
            _resultMessage = "已取消兑换。若订单已支付，充值积分仍将计入账户余额。";
            CloseSelf();
        }

        private void RetrySettlementBtn_Click(object sender, RoutedEventArgs e)
        {
            _ = SettlePurchaseAsync();
        }

        private void CloseSettlementBtn_Click(object sender, RoutedEventArgs e)
        {
            CloseSelf();
        }

        private void CloseSelf()
        {
            if (_isClosing) return;
            _isClosing = true;
            CancelPolling();
            _quoteRequestId++;
            if (_dialogToken != null)
            {
                Dialog.Close(_dialogToken);
                _dialogToken = null;
            }
            _tcs?.TrySetResult(true);
        }
    }
}
