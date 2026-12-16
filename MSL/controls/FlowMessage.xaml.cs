using MahApps.Metro.IconPacks;
using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MSL.controls
{
    public partial class FlowMessage : UserControl
    {
        private readonly DispatcherTimer _timer = new DispatcherTimer();
        private readonly Stopwatch _elapsed = new Stopwatch();
        private TimeSpan _duration;
        private Action<bool> _callback;
        private int _count = 1;
        private bool _closed;

        internal bool IsQuestion => Actions.Visibility == Visibility.Visible;
        internal int MessageType { get; }
        internal string Message => Body.Text;

        public FlowMessage() : this(string.Empty, 0) { }

        internal FlowMessage(string message, int type)
        {
            InitializeComponent();
            Body.Text = message;
            // 根元素的 AutomationProperties.Name 绑定到子元素时，NameScope 尚未建立会持续报错，改为代码设置。
            System.Windows.Automation.AutomationProperties.SetName(this, message);
            MessageType = type;
            var (icon, brush) = type switch
            {
                1 => (PackIconMaterialKind.CheckCircle, "SuccessBrush"),
                2 => (PackIconMaterialKind.CloseCircle, "DangerBrush"),
                3 => (PackIconMaterialKind.Alert, "WarningBrush"),
                4 => (PackIconMaterialKind.Information, "InfoBrush"),
                _ => (PackIconMaterialKind.BellOutline, "PrimaryBrush")
            };
            StatusIcon.Kind = icon;
            StatusIcon.SetResourceReference(ForegroundProperty, brush);
            _timer.Tick += Timer_Tick;
            MouseEnter += (_, _) => UpdatePause();
            MouseLeave += (_, _) => UpdatePause();
            IsKeyboardFocusWithinChanged += (_, _) => UpdatePause();
            Unloaded += (_, _) => Remove();
        }

        internal void SetQuestion(string title, string confirm, string cancel, Action<bool> callback)
        {
            Heading.Text = title;
            Heading.Visibility = Visibility.Visible;
            Actions.Visibility = Visibility.Visible;
            ConfirmButton.Content = confirm;
            CancelButton.Content = cancel;
            DismissButton.ToolTip = cancel;
            System.Windows.Automation.AutomationProperties.SetName(DismissButton, cancel);
            _callback = callback;
        }

        internal void Show(Panel host, int index, int seconds)
        {
            host.Children.Insert(index, this);
            if (SystemParameters.ClientAreaAnimation)
            {
                var duration = TimeSpan.FromMilliseconds(150);
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration));
                var offset = new TranslateTransform();
                RenderTransform = offset;
                offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-6, 0, duration));
            }
            StartTimer(seconds);
        }

        internal void Repeat(int seconds)
        {
            RepeatBadge.Visibility = Visibility.Visible;
            RepeatCount.Text = $"×{++_count}";
            StartTimer(seconds);
        }

        private void StartTimer(int seconds)
        {
            _timer.Stop();
            _elapsed.Reset();
            _duration = TimeSpan.FromSeconds(Math.Max(0, seconds));
            ProgressLine.Visibility = seconds > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (seconds <= 0) return;

            if (IsQuestion) Countdown.Text = $"{seconds}s";
            UpdatePause();
        }

        // 普通提示允许悬停或键盘聚焦时暂停。服务器重启倒计时只由确认或取消结束。
        private void UpdatePause()
        {
            if (_closed || _duration == TimeSpan.Zero) return;
            bool pause = !IsQuestion && (IsMouseOver || IsKeyboardFocusWithin);
            if (pause)
            {
                _timer.Stop();
                _elapsed.Stop();
            }
            else if (_elapsed.IsRunning) return;

            var remaining = _duration - _elapsed.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                Dismiss(IsQuestion);
                return;
            }

            ProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            ProgressScale.ScaleX = remaining.TotalSeconds / _duration.TotalSeconds;
            if (pause) return;

            ProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, remaining));
            _timer.Interval = IsQuestion ? TimeSpan.FromSeconds(1) : remaining;
            _elapsed.Start();
            _timer.Start();
        }

        private void Timer_Tick(object sender, EventArgs e)
        {
            var remaining = _duration - _elapsed.Elapsed;
            if (IsQuestion && remaining > TimeSpan.Zero)
            {
                Countdown.Text = $"{Math.Ceiling(remaining.TotalSeconds)}s";
                _timer.Interval = remaining < TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1);
                return;
            }
            Dismiss(IsQuestion);
        }

        private void Dismiss_Click(object sender, RoutedEventArgs e) => Dismiss(false);
        private void Confirm_Click(object sender, RoutedEventArgs e) => Dismiss(true);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Dismiss(false);
        }

        private void Dismiss(bool confirmed)
        {
            if (_closed) return;
            var callback = _callback;
            Remove();
            callback?.Invoke(confirmed);
        }

        // 窗口卸载或询问被替换时只清理旧定时器，不再触发它的回调。
        internal void Remove()
        {
            if (_closed) return;
            _closed = true;
            _timer.Stop();
            _elapsed.Stop();
            _callback = null;
            (Parent as Panel)?.Children.Remove(this);
        }
    }
}
