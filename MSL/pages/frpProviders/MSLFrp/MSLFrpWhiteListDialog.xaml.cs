using HandyControl.Controls;
using MahApps.Metro.IconPacks;
using MSL.langs;
using MSL.utils;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Window = System.Windows.Window;

namespace MSL.pages.frpProviders.MSLFrp
{
    /// <summary>
    /// MSLFrp 域名白名单管理弹窗
    /// </summary>
    public partial class MSLFrpWhiteListDialog : UserControl
    {
        private string _dialogToken;
        private TaskCompletionSource<bool> _tcs;
        private List<MSLFrpApi.WhiteListDomainInfo> _domains = [];
        private int? _pendingDeleteId;
        private bool _isBusy;

        public MSLFrpWhiteListDialog()
        {
            InitializeComponent();
        }

        internal async Task ShowDialogAsync(Window owner)
        {
            _tcs = new TaskCompletionSource<bool>();
            _dialogToken = Guid.NewGuid().ToString();
            Dialog.SetToken(owner, _dialogToken);
            Dialog.Show(this, _dialogToken);
            await _tcs.Task;
        }

        private async void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            await LoadDomainsAsync();
        }

        private async Task LoadDomainsAsync()
        {
            SetLoading(true);
            var (code, list, msg) = await MSLFrpApi.GetWhiteListDomains();
            SetLoading(false);
            if (code == 200)
            {
                _domains = list ?? [];
                _pendingDeleteId = null;
                RenderDomains();
            }
            else
            {
                ShowStatus(msg, isError: true);
                RenderDomains();
            }
        }

        private void SetLoading(bool loading)
        {
            LoadingText.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            if (loading)
            {
                EmptyStateText.Visibility = Visibility.Collapsed;
                DomainListPanel.Visibility = Visibility.Collapsed;
            }
            else
            {
                DomainListPanel.Visibility = Visibility.Visible;
            }
        }

        private void ShowStatus(string message, bool isError)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                StatusBanner.Visibility = Visibility.Collapsed;
                return;
            }

            StatusText.Text = message;
            StatusText.Foreground = (Brush)FindResource(isError ? "DangerBrush" : "SuccessBrush");
            StatusBanner.BorderBrush = (Brush)FindResource(isError ? "DangerBrush" : "SuccessBrush");
            StatusBanner.Background = (Brush)FindResource("SecondaryRegionBrush");
            StatusBanner.Visibility = Visibility.Visible;
        }

        private void RenderDomains()
        {
            DomainListPanel.Children.Clear();
            EmptyStateText.Visibility = _domains.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            foreach (var item in _domains)
            {
                var rowGrid = new Grid();
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var domainText = new TextBlock
                {
                    Text = item.Domain,
                    FontSize = 13,
                    FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("PrimaryTextBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = item.Domain
                };
                Grid.SetColumn(domainText, 0);
                rowGrid.Children.Add(domainText);

                if (_pendingDeleteId == item.ID)
                {
                    var confirmPanel = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        VerticalAlignment = VerticalAlignment.Center
                    };

                    var confirmBtn = new Button
                    {
                        Content = LanguageManager.Instance["Dialog_Done"] ?? "确定",
                        Height = 24,
                        Padding = new Thickness(8, 0, 8, 0),
                        FontSize = 11.5,
                        Margin = new Thickness(0, 0, 4, 0),
                        Style = (Style)FindResource("ButtonDanger"),
                        Tag = item.ID,
                        IsEnabled = !_isBusy
                    };
                    confirmBtn.Click += ConfirmDeleteBtn_Click;

                    var cancelBtn = new Button
                    {
                        Content = LanguageManager.Instance["Dialog_Cancel"] ?? "取消",
                        Height = 24,
                        Padding = new Thickness(8, 0, 8, 0),
                        FontSize = 11.5,
                        IsEnabled = !_isBusy
                    };
                    cancelBtn.Click += (s, e) =>
                    {
                        _pendingDeleteId = null;
                        RenderDomains();
                    };

                    confirmPanel.Children.Add(confirmBtn);
                    confirmPanel.Children.Add(cancelBtn);
                    Grid.SetColumn(confirmPanel, 1);
                    rowGrid.Children.Add(confirmPanel);
                }
                else
                {
                    var delBtn = new Button
                    {
                        Width = 26,
                        Height = 26,
                        Padding = new Thickness(0),
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        Cursor = Cursors.Hand,
                        Tag = item.ID,
                        IsEnabled = !_isBusy,
                        ToolTip = LanguageManager.Instance["Frp_MSLFrp_WhitelistConfirmDelete"] ?? "删除"
                    };
                    delBtn.Content = new PackIconMaterial
                    {
                        Kind = PackIconMaterialKind.DeleteOutline,
                        Width = 14,
                        Height = 14,
                        Foreground = (Brush)FindResource("DangerBrush")
                    };
                    delBtn.Click += (s, e) =>
                    {
                        if (s is Button btn && btn.Tag is int id)
                        {
                            _pendingDeleteId = id;
                            ShowStatus(LanguageManager.Instance["Frp_MSLFrp_WhitelistConfirmDelete"], isError: false);
                            RenderDomains();
                        }
                    };
                    Grid.SetColumn(delBtn, 1);
                    rowGrid.Children.Add(delBtn);
                }

                var rowBorder = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Background = (Brush)FindResource("RegionBrush"),
                    BorderBrush = (Brush)FindResource("BorderBrush"),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(11, 7, 9, 7),
                    Margin = new Thickness(0, 0, 0, 6),
                    Child = rowGrid
                };

                DomainListPanel.Children.Add(rowBorder);
            }
        }

        private async void ConfirmDeleteBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy || sender is not Button btn || btn.Tag is not int id)
            {
                return;
            }

            _isBusy = true;
            AddDomainBtn.IsEnabled = false;
            RenderDomains();

            var (code, msg) = await MSLFrpApi.DeleteWhiteListDomain(id);
            _isBusy = false;
            AddDomainBtn.IsEnabled = true;

            if (code == 200)
            {
                _domains.RemoveAll(d => d.ID == id);
                _pendingDeleteId = null;
                ShowStatus(string.IsNullOrWhiteSpace(msg) ? "删除成功" : msg, isError: false);
                RenderDomains();
            }
            else
            {
                ShowStatus(msg, isError: true);
                RenderDomains();
            }
        }

        private async void AddDomainBtn_Click(object sender, RoutedEventArgs e)
        {
            await SubmitAddDomainAsync();
        }

        private async void DomainInputBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await SubmitAddDomainAsync();
            }
        }

        private async Task SubmitAddDomainAsync()
        {
            if (_isBusy)
            {
                return;
            }

            string domain = DomainInputBox.Text?.Trim();
            if (string.IsNullOrEmpty(domain))
            {
                ShowStatus(LanguageManager.Instance["Frp_MSLFrp_WhitelistEmptyInput"], isError: true);
                return;
            }

            _isBusy = true;
            AddDomainBtn.IsEnabled = false;
            AddDomainBtn.Content = LanguageManager.Instance["Frp_MSLFrp_WhitelistAdding"];
            ShowStatus(null, isError: false);

            var (code, _, msg) = await MSLFrpApi.AddWhiteListDomain(domain);

            _isBusy = false;
            AddDomainBtn.IsEnabled = true;
            AddDomainBtn.Content = LanguageManager.Instance["Frp_MSLFrp_WhitelistAdd"];

            if (code == 200)
            {
                DomainInputBox.Text = string.Empty;
                ShowStatus(string.IsNullOrWhiteSpace(msg) ? "添加成功" : msg, isError: false);
                await LoadDomainsAsync();
            }
            else
            {
                ShowStatus(msg, isError: true);
            }
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(_dialogToken))
            {
                Dialog.Close(_dialogToken);
            }
            _tcs?.TrySetResult(true);
        }
    }
}
