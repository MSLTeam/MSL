using MSL.langs;
using MSL.utils;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MSL.controls.dialogs
{
    public partial class DownloadManagerControl : UserControl
    {
        private readonly DownloadManager _downloadManager;
        private readonly ObservableCollection<DownloadItemViewModel> _downloadItems;
        private readonly DispatcherTimer _uiUpdateTimer;
        private bool _disposed;
        public bool AutoRemoveCompletedItems { get; set; } = false;

        // 记录当前"独占显示"的组ID，null表示不限制
        private string _exclusiveGroupId = null;

        public DownloadManagerControl()
        {
            InitializeComponent();

            _downloadManager = DownloadManager.Instance;
            _downloadItems = new ObservableCollection<DownloadItemViewModel>();
            DownloadItemsListView.ItemsSource = _downloadItems;

            _downloadManager.DownloadItemCompleted += DownloadManager_DownloadItemCompleted;
            _downloadManager.DownloadGroupCompleted += DownloadManager_DownloadGroupCompleted;

            _uiUpdateTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _uiUpdateTimer.Tick += UiUpdateTimer_Tick;
        }

        public void Dispose() => Dispatcher.Invoke(() =>
        {
            if (_disposed) return;
            _disposed = true;
            ClearAllItemsCore();
            _downloadManager.DownloadItemCompleted -= DownloadManager_DownloadItemCompleted;
            _downloadManager.DownloadGroupCompleted -= DownloadManager_DownloadGroupCompleted;
            _uiUpdateTimer.Stop();
            _uiUpdateTimer.Tick -= UiUpdateTimer_Tick;
        });

        public void AddDownloadGroup(string groupId, bool updateExisting = false, bool autoRemove = false, bool onlyShowMe = false)
            => Dispatcher.Invoke(() =>
        {
            if (_disposed) return;
            var items = _downloadManager.GetGroupItems(groupId);

            // 如果开启 onlyShowMe，先将所有非本组的项隐藏
            if (onlyShowMe)
            {
                _exclusiveGroupId = groupId;
                foreach (var existingVm in _downloadItems)
                {
                    if (existingVm.GroupId != groupId)
                        existingVm.IsVisible = false;
                }
            }

            foreach (var item in items)
            {
                var existingItem = _downloadItems.FirstOrDefault(vm => vm.ItemId == item.ItemId);

                if (existingItem != null)
                {
                    if (updateExisting)
                        existingItem.UpdateFromModel(item);

                    // 确保本组项可见
                    if (onlyShowMe)
                        existingItem.IsVisible = true;
                }
                else
                {
                    var model = new DownloadItemViewModel(item)
                    {
                        AutoRemove = autoRemove,
                        // 若当前有其他独占组在显示，且新加的不是那个组，则隐藏；否则可见
                        IsVisible = (_exclusiveGroupId == null || _exclusiveGroupId == groupId)
                    };
                    _downloadItems.Add(model);
                }
            }

            if (_downloadItems.Count != 0)
                _uiUpdateTimer.Start();

            UpdateSummaryInfo();
        });

        /// <summary>
        /// 恢复所有项的可见性，取消独占显示模式
        /// </summary>
        public void ShowAllItems() => Dispatcher.Invoke(ShowAllItemsCore);

        private void ShowAllItemsCore()
        {
            if (_disposed) return;
            _exclusiveGroupId = null;
            foreach (var vm in _downloadItems)
                vm.IsVisible = true;

            UpdateSummaryInfo();
        }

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
            if (!_disposed)
                ClearAllItemsCore();
        });

        private void ClearAllItemsCore()
        {
            _exclusiveGroupId = null;
            _downloadItems.Clear();
            UpdateSummaryInfo();
        }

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
            await Task.Delay(1000).ConfigureAwait(false);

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
            if (_exclusiveGroupId == groupId)
                ShowAllItemsCore();
            else
                UpdateSummaryInfo();
        });

        private void UiUpdateTimer_Tick(object sender, EventArgs e)
        {
            foreach (var viewModel in _downloadItems)
            {
                var item = _downloadManager.GetDownloadItem(viewModel.ItemId);
                if (item != null)
                    viewModel.UpdateFromModel(item);
            }
            UpdateSummaryInfo();
        }

        #endregion

        #region UI操作处理

        private void PauseResumeButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string itemId)
            {
                var item = _downloadManager.GetDownloadItem(itemId);
                if (item != null)
                {
                    if (item.Status == DownloadStatus.InProgress)
                        _downloadManager.PauseDownloadItem(itemId);
                    else if (item.Status == DownloadStatus.Paused)
                        _downloadManager.ResumeDownloadItem(itemId);

                    UpdateDownloadItemUI(item);
                }
            }
        }

        private void CancelRemoveButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string itemId)
            {
                var item = _downloadManager.GetDownloadItem(itemId);
                if (item != null)
                {
                    if (item.Status == DownloadStatus.InProgress || item.Status == DownloadStatus.Paused)
                    {
                        _downloadManager.CancelDownloadItem(itemId);
                        UpdateDownloadItemUI(item);
                    }
                    else if (IsTerminal(item.Status))
                    {
                        RemoveDownloadItem(itemId);
                    }
                }
            }
        }

        private void PauseAllButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var viewModel in _downloadItems)
            {
                if (viewModel.Status == DownloadStatus.InProgress)
                    _downloadManager.PauseDownloadItem(viewModel.ItemId);
            }
        }

        private void ResumeAllButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var viewModel in _downloadItems)
            {
                if (viewModel.Status == DownloadStatus.Paused)
                    _downloadManager.ResumeDownloadItem(viewModel.ItemId);
            }
        }

        private void CancelAllButton_Click(object sender, RoutedEventArgs e)
        {
            var groups = _downloadManager.GetAllGroups()
                .Where(g => g.Status == DownloadGroupStatus.InProgress)
                .Select(g => g.GroupId)
                .ToList();

            foreach (var groupId in groups)
                _downloadManager.CancelDownloadGroup(groupId);
        }

        private void RemoveCompletedButton_Click(object sender, RoutedEventArgs e)
        {
            var items = _downloadManager.GetAllItems()
                .Where(i => i.Status == DownloadStatus.Cancelled || i.Status == DownloadStatus.Completed)
                .Select(i => i.ItemId)
                .ToList();

            foreach (var itemId in items)
            {
                var item = _downloadItems.FirstOrDefault(i => i.ItemId == itemId);
                if (item != null)
                    _downloadItems.Remove(item);
            }
            UpdateSummaryInfo();
        }

        #endregion

        #region 辅助方法

        internal static bool IsTerminal(DownloadStatus status) =>
            status == DownloadStatus.Completed || status == DownloadStatus.Cancelled || status == DownloadStatus.Failed;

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

            // 只统计当前可见项中的活跃下载
            int activeDownloads = _downloadItems.Count(item =>
                item.IsVisible &&
                (item.Status == DownloadStatus.InProgress || item.Status == DownloadStatus.Pending));

            ActiveDownloadsTextBlock.Text = activeDownloads.ToString();
        }

        #endregion

        public class DownloadItemViewModel : INotifyPropertyChanged
        {
            private string _itemId;
            private string _groupId;
            private string _url;
            private string _filename;
            private DownloadStatus _status;
            private string _errorMessage;
            private DownloadProgressInfo _progress;
            private string _speedText;
            private string _remainingText;
            private string _statusText;
            private string _pauseResumeButtonText;
            private string _cancelRemoveButtonText;
            private bool _autoRemove;
            private bool _isVisible = true;

            public bool IsVisible
            {
                get => _isVisible;
                set
                {
                    if (_isVisible == value) return;
                    _isVisible = value;
                    OnPropertyChanged(nameof(IsVisible));
                    OnPropertyChanged(nameof(ItemVisibility));  // 同时通知Visibility转换属性
                }
            }

            // 供XAML直接绑定的Visibility属性（省去Converter）
            public Visibility ItemVisibility => _isVisible ? Visibility.Visible : Visibility.Collapsed;

            public string ItemId
            {
                get => _itemId;
                set { _itemId = value; OnPropertyChanged(nameof(ItemId)); }
            }

            public string GroupId
            {
                get => _groupId;
                set { _groupId = value; OnPropertyChanged(nameof(GroupId)); }
            }

            public string Url
            {
                get => _url;
                set { _url = value; OnPropertyChanged(nameof(Url)); }
            }

            public string Filename
            {
                get => _filename;
                set { _filename = value; OnPropertyChanged(nameof(Filename)); }
            }

            public DownloadStatus Status
            {
                get => _status;
                set
                {
                    _status = value;
                    OnPropertyChanged(nameof(Status));
                    StatusText = GetStatusText(_status);
                    PauseResumeButtonText = (_status == DownloadStatus.InProgress) ? Lang.SR_Pause :
                                           (_status == DownloadStatus.Paused) ? Lang.SR_Resume : "---";
                    CancelRemoveButtonText = (_status == DownloadStatus.Cancelled || _status == DownloadStatus.Completed || _status == DownloadStatus.Failed) ? Lang.SR_RemoveItem :
                                           (_status == DownloadStatus.InProgress || _status == DownloadStatus.Paused) ? Lang.SR_CancelItem : "---";
                }
            }

            public bool AutoRemove
            {
                get => _autoRemove;
                set { _autoRemove = value; OnPropertyChanged(nameof(AutoRemove)); }
            }

            public string ErrorMessage
            {
                get => _errorMessage;
                set { _errorMessage = value; OnPropertyChanged(nameof(ErrorMessage)); }
            }

            public DownloadProgressInfo Progress
            {
                get => _progress;
                set
                {
                    _progress = value;
                    OnPropertyChanged(nameof(Progress));
                    UpdateDerivedProperties();
                }
            }

            public string SpeedText
            {
                get => _speedText;
                set { _speedText = value; OnPropertyChanged(nameof(SpeedText)); }
            }

            public string RemainingText
            {
                get => _remainingText;
                set { _remainingText = value; OnPropertyChanged(nameof(RemainingText)); }
            }

            public string StatusText
            {
                get => _statusText;
                set { _statusText = value; OnPropertyChanged(nameof(StatusText)); }
            }

            public string PauseResumeButtonText
            {
                get => _pauseResumeButtonText;
                set { _pauseResumeButtonText = value; OnPropertyChanged(nameof(PauseResumeButtonText)); }
            }

            public string CancelRemoveButtonText
            {
                get => _cancelRemoveButtonText;
                set { _cancelRemoveButtonText = value; OnPropertyChanged(nameof(CancelRemoveButtonText)); }
            }

            public DownloadItemViewModel(DownloadItem item)
            {
                UpdateFromModel(item);
            }

            public void UpdateFromModel(DownloadItem item)
            {
                ItemId = item.ItemId;
                GroupId = item.GroupId;
                Url = item.Url;
                Filename = item.Filename;
                Status = item.Status;
                ErrorMessage = item.ErrorMessage;
                if (Status == DownloadStatus.Completed)
                    item.Progress.ProgressPercentage = 100;
                Progress = item.Progress;
            }

            private void UpdateDerivedProperties()
            {
                if (Progress == null) return;
                SpeedText = FormatBytesPerSecond(Progress.BytesPerSecond);
                RemainingText = FormatTimeRemaining(Progress.EstimatedTimeRemaining);
            }

            private string GetStatusText(DownloadStatus status)
            {
                switch (status)
                {
                    case DownloadStatus.Pending: return Lang.SR_StatusPending;
                    case DownloadStatus.InProgress: return Lang.SR_StatusInProgress;
                    case DownloadStatus.Paused: return Lang.SR_StatusPaused;
                    case DownloadStatus.Cancelling: return Lang.SR_StatusCancelling;
                    case DownloadStatus.Cancelled: return Lang.SR_StatusCancelled;
                    case DownloadStatus.Completed: return Lang.SR_StatusCompleted;
                    case DownloadStatus.Failed: return string.Format(Lang.SR_StatusFailed, ErrorMessage);
                    case DownloadStatus.Retrying: return string.Format(Lang.SR_StatusRetrying, ErrorMessage);
                    default: return status.ToString();
                }
            }

            private string FormatBytesPerSecond(double bytesPerSecond)
            {
                if (bytesPerSecond <= 0) return "---";
                string[] sizes = { "B/s", "KB/s", "MB/s", "GB/s" };
                double speed = bytesPerSecond;
                int order = 0;
                while (speed >= 1024 && order < sizes.Length - 1)
                {
                    order++;
                    speed /= 1024;
                }
                return $"{speed:0.##} {sizes[order]}";
            }

            private string FormatTimeRemaining(TimeSpan timeSpan)
            {
                if (timeSpan.TotalSeconds < 1) return "---";
                if (timeSpan.TotalHours >= 1) return string.Format(Lang.SR_TimeHours, (int)timeSpan.TotalHours, timeSpan.Minutes);
                if (timeSpan.TotalMinutes >= 1) return string.Format(Lang.SR_TimeMinutes, timeSpan.Minutes, timeSpan.Seconds);
                return string.Format(Lang.SR_TimeSeconds, timeSpan.Seconds);
            }

            public event PropertyChangedEventHandler PropertyChanged;
            protected virtual void OnPropertyChanged(string propertyName)
                => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
