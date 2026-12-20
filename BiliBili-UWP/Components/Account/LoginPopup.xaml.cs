using BiliBili_Lib.Tools;
using BiliBili_UWP.Models.UI;
using BiliBili_UWP.Models.UI.Interface;
using QRCoder;
using System;
using System.Threading.Tasks;
using Windows.Storage.Streams;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media.Imaging;

namespace BiliBili_UWP.Components.Account
{
    public sealed partial class LoginPopup : UserControl, IAppPopup
    {
        public Popup _popup { get; set; }
        public Guid _popupId { get; set; }

        private DispatcherTimer _qrPollTimer;
        private string _qrAuthCode;
        private bool _isPolling;

        public LoginPopup()
        {
            InitializeComponent();
            UIHelper.PopupInit(this);
        }

        public void ShowPopup()
        {
            HideMessageBanner();
            QrImage.Source = null;
            StatusBlock.Text = "正在获取登录二维码…";
            UIHelper.PopupShow(this);
            PopupIn.Begin();
            _ = StartQRCodeLoginAsync();
        }

        public void HidePopup()
        {
            StopQRCodePolling();
            PopupOut.Begin();
            PopupOut.Completed -= PopupOut_Completed;
            PopupOut.Completed += PopupOut_Completed;
        }

        private void PopupOut_Completed(object sender, object e)
        {
            App.AppViewModel.WindowsSizeChangedNotify.RemoveAll(p => p.Item1 == _popupId);
            _popup.IsOpen = false;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            HidePopup();
        }

        private async void RefreshQRCodeButton_Click(object sender, RoutedEventArgs e)
        {
            await StartQRCodeLoginAsync();
        }

        private async Task StartQRCodeLoginAsync()
        {
            StopQRCodePolling();
            _qrAuthCode = null;
            QrImage.Source = null;
            RefreshQRCodeButton.IsEnabled = false;
            HideMessageBanner();
            StatusBlock.Text = "正在获取登录二维码…";

            try
            {
                var qrInfo = await App.BiliViewModel._client.Account.CreateTVQRCodeAsync();
                if (string.IsNullOrEmpty(qrInfo?.Url) || string.IsNullOrEmpty(qrInfo.AuthCode))
                    throw new Exception("服务器返回的二维码信息不完整");

                _qrAuthCode = qrInfo.AuthCode;

                byte[] imageBytes;
                using (var generator = new QRCodeGenerator())
                using (var qrData = generator.CreateQrCode(qrInfo.Url, QRCodeGenerator.ECCLevel.Q))
                using (var qrCode = new PngByteQRCode(qrData))
                {
                    imageBytes = qrCode.GetGraphic(8);
                }

                using (var stream = new InMemoryRandomAccessStream())
                {
                    using (var writer = new DataWriter(stream))
                    {
                        writer.WriteBytes(imageBytes);
                        await writer.StoreAsync();
                        writer.DetachStream();
                    }
                    stream.Seek(0);
                    var bitmap = new BitmapImage();
                    await bitmap.SetSourceAsync(stream);
                    QrImage.Source = bitmap;
                }

                StatusBlock.Text = "请使用哔哩哔哩手机客户端扫描二维码";
                _qrPollTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(2)
                };
                _qrPollTimer.Tick += QrPollTimer_Tick;
                _qrPollTimer.Start();
            }
            catch (Exception ex)
            {
                StatusBlock.Text = "二维码获取失败，请重试";
                ShowMessageBanner(ex.Message);
            }
            finally
            {
                RefreshQRCodeButton.IsEnabled = true;
            }
        }

        private async void QrPollTimer_Tick(object sender, object e)
        {
            if (_isPolling || string.IsNullOrEmpty(_qrAuthCode))
                return;

            _isPolling = true;
            try
            {
                var result = await App.BiliViewModel._client.Account.PollTVQRCodeAsync(_qrAuthCode);
                if (result.Code == 0 && !string.IsNullOrEmpty(result.AccessToken))
                {
                    StopQRCodePolling();
                    StatusBlock.Text = "登录成功，正在加载账户信息…";
                    bool loggedIn = await App.BiliViewModel._client.Account.SetLoginStatusAsync(
                        result.AccessToken, result.RefreshToken, result.ExpiresIn);
                    if (loggedIn)
                    {
                        await App.BiliViewModel.GetMeAsync();
                        HidePopup();
                    }
                    else
                    {
                        ShowMessageBanner("令牌验证失败，请重新扫码");
                        StatusBlock.Text = "登录未完成";
                    }
                }
                else if (result.Code == 86090)
                {
                    StatusBlock.Text = "已扫描，请在手机上确认登录";
                    HideMessageBanner();
                }
                else if (result.Code == 86039)
                {
                    StatusBlock.Text = "等待使用哔哩哔哩手机客户端扫描…";
                }
                else if (result.Code == 86038)
                {
                    StopQRCodePolling();
                    StatusBlock.Text = "二维码已过期，请刷新二维码";
                    ShowMessageBanner("二维码已过期");
                }
                else
                {
                    StopQRCodePolling();
                    StatusBlock.Text = "登录状态查询失败";
                    ShowMessageBanner($"登录失败：{result.Message}（{result.Code}）");
                }
            }
            catch (Exception ex)
            {
                ShowMessageBanner("网络异常，正在重试：" + ex.Message);
            }
            finally
            {
                _isPolling = false;
            }
        }

        private void StopQRCodePolling()
        {
            if (_qrPollTimer != null)
            {
                _qrPollTimer.Stop();
                _qrPollTimer.Tick -= QrPollTimer_Tick;
                _qrPollTimer = null;
            }
        }

        private void ShowMessageBanner(string text)
        {
            MessageBanner.Text = text;
            MessageBanner.Visibility = Visibility.Visible;
        }

        private void HideMessageBanner()
        {
            MessageBanner.Visibility = Visibility.Collapsed;
        }
    }
}
