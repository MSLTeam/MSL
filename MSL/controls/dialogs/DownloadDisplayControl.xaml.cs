using MSL.utils;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Threading;
using static MSL.controls.dialogs.DownloadManagerControl;

namespace MSL.controls.dialogs
{
    /// <summary>
    /// DownloadDisplayControl.xaml 的交互逻辑
    /// </summary>
    public partial class DownloadDisplayControl : UserControl
    {
        private readonly DownloadManager _downloadManager;
        private readonly ObservableCollection<DownloadItemViewModel> _downloadItems;
        private readonly DispatcherTimer _uiUpdateTimer;
        private bool _disposed;
        public bool AutoRemoveCompletedItems { get; set; } = true; // 是否自动移除已完成的下载项

        public DownloadDisplayControl()
        {
            InitializeComponent();

            // 获取下载管理器实例
            _downloadManager = DownloadManager.Instance;

            // 初始化可观察集合
            _downloadItems = new ObservableCollection<DownloadItemViewModel>();
            DownloadItemsListView.ItemsSource = _downloadItems;

            // 注册事件处理
            //_downloadManager.DownloadItemProgressChanged += DownloadManager_DownloadItemProgressChanged;
            _downloadManager.DownloadItemCompleted += DownloadManager_DownloadItemCompleted;
            _downloadManager.DownloadGroupCompleted += DownloadManager_DownloadGroupCompleted;

            // 创建UI更新定时器（每秒更新一次UI）
            _uiUpdateTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _uiUpdateTimer.Tick += UiUpdateTimer_Tick;
            // _uiUpdateTimer.Start();
        }

        public void Dispose() => Dispatcher.Invoke(() =>
        {
            if (_disposed) return;
            _disposed = true;
            // 注销事件处理
            //_downloadManager.DownloadItemProgressChanged -= DownloadManager_DownloadItemProgressChanged;
            _downloadManager.DownloadItemCompleted -= DownloadManager_DownloadItemCompleted;
            _downloadManager.DownloadGroupCompleted -= DownloadManager_DownloadGroupCompleted;
            // 停止并清理定时器
            _uiUpdateTimer.Stop();
            _uiUpdateTimer.Tick -= UiUpdateTimer_Tick;
        });

        // 添加新的下载组和项到UI
        public void AddDownloadGroup(string groupId, bool updateExisting = false)
            => Dispatcher.Invoke(() =>
        {
            if (_disposed) return;
            var items = _downloadManager.GetGroupItems(groupId);

            foreach (var item in items)
            {
                // 检查是否已存在
                var existingItem = _downloadItems.FirstOrDefault(vm => vm.ItemId == item.ItemId);

                if (existingItem != null)
                {
                    if (updateExisting)
                        existingItem.UpdateFromModel(item);
                }
                else
                {
                    _downloadItems.Add(new DownloadItemViewModel(item));
                }
            }
            if (_downloadItems.Count != 0)
                _uiUpdateTimer.Start(); // 启动定时器
            UpdateSummaryInfo();
        });

        // 移除下载项
        public void RemoveDownloadItem(string itemId) => Dispatcher.Invoke(() =>
        {
            if (_disposed) return;
            var item = _downloadItems.FirstOrDefault(i => i.ItemId == itemId);
            if (item != null)
                _downloadItems.Remove(item);
            UpdateSummaryInfo();
        });

        public void ClearAllItems() => Dispatcher.Invoke(() =>
        {
            if (_disposed) return;
            _downloadItems.Clear();
            UpdateSummaryInfo();
        });

        #region 事件处理方法

        private async void DownloadManager_DownloadItemCompleted(string groupId, string itemId, Exception error = null)
        {
            // 工作线程触发完成事件，查找、更新和移除判断要在同一次 UI 调度中完成。
            var pendingRemoval = Dispatcher.Invoke(() =>
            {
                if (_disposed) return null;
                var item = UpdateDownloadItemUI(_downloadManager.GetDownloadItem(itemId));
                return item != null && IsTerminal(item.Status) && (AutoRemoveCompletedItems || item.AutoRemove)
                    ? item : null;
            });

            if (pendingRemoval == null) return;
            await Task.Delay(3000).ConfigureAwait(false);

            // 延迟期间可能已重试或重新添加同 ID 的项，只移除原来的视图模型。
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_disposed) return;
                var current = _downloadManager.GetDownloadItem(itemId);
                if (current != null && !IsTerminal(current.Status)) return;
                if (_downloadItems.Remove(pendingRemoval))
                    UpdateSummaryInfo();
            }));
        }

        private void DownloadManager_DownloadGroupCompleted(string groupId, bool allSuccess)
            => Dispatcher.Invoke(() =>
        {
            if (_disposed) return;
            UpdateSummaryInfo();
        });

        private void UiUpdateTimer_Tick(object sender, EventArgs e)
        {
            // 更新所有下载项的UI显示（主要是剩余时间计算）
            foreach (var viewModel in _downloadItems)
            {
                var item = _downloadManager.GetDownloadItem(viewModel.ItemId);
                if (item != null)
                {
                    viewModel.UpdateFromModel(item);
                }
            }

            UpdateSummaryInfo();
        }

        #endregion

        #region 辅助方法

        private DownloadItemViewModel UpdateDownloadItemUI(DownloadItem item)
        {
            Dispatcher.VerifyAccess();
            if (item == null) return null;

            var viewModel = _downloadItems.FirstOrDefault(vm => vm.ItemId == item.ItemId);
            if (viewModel == null)
            {
                viewModel = new DownloadItemViewModel(item);
                _downloadItems.Add(viewModel);
            }
            else
                viewModel.UpdateFromModel(item);

            return viewModel;
        }

        private void UpdateSummaryInfo()
        {
            Dispatcher.VerifyAccess();
            if (_downloadItems.Count == 0)
                _uiUpdateTimer.Stop();

            int activeDownloads = _downloadItems.Count(item =>
                item.Status == DownloadStatus.InProgress || item.Status == DownloadStatus.Pending);

            ActiveDownloadsTextBlock.Text = activeDownloads.ToString();
        }

        #endregion
    }
}
