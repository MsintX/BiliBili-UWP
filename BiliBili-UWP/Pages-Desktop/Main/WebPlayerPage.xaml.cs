using BiliBili_Lib.Models.BiliBili.Video;
using BiliBili_Lib.Tools;
using BiliBili_UWP.Models.UI.Others;
using System;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace BiliBili_UWP.Pages.Main
{
    public sealed partial class WebPlayerPage : Page
    {
        public WebPlayerPage()
        {
            InitializeComponent();
            NavigationCacheMode = NavigationCacheMode.Disabled;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            string url = GetPlaybackUrl(e.Parameter);
            if (!string.IsNullOrEmpty(url))
                Browser.Source = new Uri(url);
        }

        private string GetPlaybackUrl(object parameter)
        {
            if (parameter is Tuple<long, string> video)
                return $"https://www.bilibili.com/video/av{video.Item1}";

            if (parameter is Tuple<long, System.Collections.Generic.List<VideoDetail>> playlist)
                return $"https://www.bilibili.com/video/av{playlist.Item1}";

            if (parameter is Tuple<int, System.Collections.Generic.List<VideoDetail>> legacyPlaylist)
                return $"https://www.bilibili.com/video/av{legacyPlaylist.Item1}";

            if (parameter is VideoActiveArgs args)
            {
                if (!string.IsNullOrEmpty(args.bvid))
                    return $"https://www.bilibili.com/video/{Uri.EscapeDataString(args.bvid)}";
                if (args.aid > 0)
                    return $"https://www.bilibili.com/video/av{args.aid}";
            }

            if (parameter is Tuple<int, bool> bangumi)
                return bangumi.Item2
                    ? $"https://www.bilibili.com/bangumi/play/ep{bangumi.Item1}"
                    : $"https://www.bilibili.com/bangumi/play/ss{bangumi.Item1}";

            if (parameter is int seasonId)
                return $"https://www.bilibili.com/bangumi/play/ss{seasonId}";

            if (parameter is long aid)
                return $"https://www.bilibili.com/video/av{aid}";

            return null;
        }
    }
}
