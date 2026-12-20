using BiliBili_UWP.Models.UI.Interface;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Data;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Navigation;
using BiliBili_UWP.Models.UI;

//https://go.microsoft.com/fwlink/?LinkId=234236 上介绍了“用户控件”项模板

namespace BiliBili_UWP.Components.Widgets
{
    public sealed partial class WaitingPopup : UserControl,IAppPopup
    {
        public Popup _popup { get; set; }
        public Guid _popupId { get; set; }
        public WaitingPopup()
        {
            this.InitializeComponent();
            UIHelper.PopupInit(this);
        }
        public WaitingPopup(string content) : this()
        {
            HoldTipBlock.Text = content;
        }
        public void ShowPopup()
        {
            UIHelper.PopupShow(this);
            PopupIn.Begin();
        }
        public void HidePopup()
        {
            PopupOut.Begin();
            PopupOut.Completed += PopupOut_Completed;
        }

        private void PopupOut_Completed(object sender, object e)
        {
            App.AppViewModel.WindowsSizeChangedNotify.RemoveAll(p => p.Item1 == _popupId);
            _popup.IsOpen = false;
        }
    }

    public static class LoadErrorDialog
    {
        private static readonly SemaphoreSlim DialogLock = new SemaphoreSlim(1, 1);

        public static async Task<bool> ShowAsync(string pageName, Exception exception)
        {
            await DialogLock.WaitAsync();
            try
            {
                string error = exception == null
                    ? "未知错误"
                    : (exception.Message != null && exception.Message.Contains("-352")
                        ? "请求遭到风控，请稍后再试(error code -352)"
                        : exception.ToString());
                var dialog = new Windows.UI.Xaml.Controls.ContentDialog
                {
                    Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
                    Title = "加载失败",
                    Content = new Windows.UI.Xaml.Controls.ScrollViewer
                    {
                        MaxHeight = 320,
                        Content = new Windows.UI.Xaml.Controls.TextBlock
                        {
                            Text = error,
                            TextWrapping = Windows.UI.Xaml.TextWrapping.Wrap
                        }
                    },
                    PrimaryButtonText = "重试",
                    SecondaryButtonText = "复制错误信息",
                    CloseButtonText = "关闭",
                    DefaultButton = Windows.UI.Xaml.Controls.ContentDialogButton.Primary
                };

                dialog.SecondaryButtonClick += (sender, args) =>
                {
                    args.Cancel = true;
                    try
                    {
                        var package = new DataPackage();
                        package.SetText(error);
                        Clipboard.SetContent(package);
                    }
                    catch
                    {
                    }
                };

                return await dialog.ShowAsync() == Windows.UI.Xaml.Controls.ContentDialogResult.Primary;
            }
            finally
            {
                DialogLock.Release();
            }
        }
    }

}
