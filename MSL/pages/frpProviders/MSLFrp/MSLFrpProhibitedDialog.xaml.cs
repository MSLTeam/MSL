using HandyControl.Controls;
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Window = System.Windows.Window;

namespace MSL.pages.frpProviders.MSLFrp
{
    /// <summary>
    /// 违规服务合规须知弹窗
    /// </summary>
    public partial class MSLFrpProhibitedDialog : UserControl
    {
        private string _dialogToken;
        private TaskCompletionSource<bool> _tcs;

        public MSLFrpProhibitedDialog()
        {
            InitializeComponent();
            ItemsList.ItemsSource = MSLFrpTunnelHelper.ProhibitedItems;
        }

        internal async Task ShowDialogAsync(Window owner)
        {
            _tcs = new TaskCompletionSource<bool>();
            _dialogToken = Guid.NewGuid().ToString();
            Dialog.SetToken(owner, _dialogToken);
            Dialog.Show(this, _dialogToken);
            await _tcs.Task;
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
