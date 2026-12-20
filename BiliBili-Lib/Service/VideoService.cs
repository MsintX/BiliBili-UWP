using BiliBili_Lib.Models.BiliBili;
using BiliBili_Lib.Models.BiliBili.Video;
using BiliBili_Lib.Models.Others;
using BiliBili_Lib.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Streaming.Adaptive;
using Windows.Web.Http;

namespace BiliBili_Lib.Service
{
    public sealed class VideoDetailLoadException : Exception
    {
        public string FriendlyMessage { get; private set; }
        public string DetailedError { get; private set; }

        public VideoDetailLoadException(string friendlyMessage, string detailedError, Exception innerException = null)
            : base(friendlyMessage, innerException)
        {
            FriendlyMessage = friendlyMessage;
            DetailedError = detailedError;
        }
    }

    public class VideoService
    {
        private const string WebUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
        private string _wbiMixinKey = "";
        private DateTime _wbiKeyUpdatedAt = DateTime.MinValue;

        private async Task<string> GetWbiMixinKeyAsync()
        {
            if (!string.IsNullOrWhiteSpace(_wbiMixinKey)
                && DateTime.UtcNow - _wbiKeyUpdatedAt < TimeSpan.FromHours(6))
                return _wbiMixinKey;

            string response = await BiliTool.GetTextFromWebAsync(
                Api._apiBase + "/x/web-interface/nav",
                total: true,
                needReferer: true,
                userAgent: WebUserAgent);

            if (string.IsNullOrWhiteSpace(response))
                throw new InvalidOperationException("获取排行榜 WBI 密钥失败：nav 接口没有返回数据。");

            var root = JObject.Parse(response);
            if (root["code"]?.Value<int>() != 0)
                throw new InvalidOperationException("获取排行榜 WBI 密钥失败：" + (root["message"]?.Value<string>() ?? "未知接口错误"));

            string imgUrl = root["data"]?["wbi_img"]?["img_url"]?.Value<string>() ?? "";
            string subUrl = root["data"]?["wbi_img"]?["sub_url"]?.Value<string>() ?? "";
            string imgKey = GetWbiFileKey(imgUrl);
            string subKey = GetWbiFileKey(subUrl);
            string rawKey = imgKey + subKey;

            int[] mixinKeyEncTab =
            {
                46, 47, 18, 2, 53, 8, 23, 32, 15, 50, 10, 31, 58, 3, 45, 35,
                27, 43, 5, 49, 33, 9, 42, 19, 29, 28, 14, 39, 12, 38, 41, 13,
                37, 48, 7, 16, 24, 55, 40, 61, 26, 17, 0, 1, 60, 51, 30, 4,
                22, 25, 54, 21, 56, 59, 6, 63, 57, 62, 11, 36, 20, 34, 44, 52
            };

            if (rawKey.Length < 64)
                throw new InvalidOperationException("获取排行榜 WBI 密钥失败：密钥长度无效。");

            var mixinKey = new StringBuilder(32);
            foreach (int index in mixinKeyEncTab)
                mixinKey.Append(rawKey[index]);

            _wbiMixinKey = mixinKey.ToString(0, 32);
            _wbiKeyUpdatedAt = DateTime.UtcNow;
            return _wbiMixinKey;
        }

        private static string GetWbiFileKey(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return "";

            int slashIndex = url.LastIndexOf('/');
            string fileName = slashIndex >= 0 ? url.Substring(slashIndex + 1) : url;
            int dotIndex = fileName.LastIndexOf('.');
            return dotIndex > 0 ? fileName.Substring(0, dotIndex) : fileName;
        }

        private async Task<string> BuildWbiQueryAsync(Dictionary<string, string> parameters)
        {
            string mixinKey = await GetWbiMixinKeyAsync();
            parameters["wts"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();

            string query = string.Join("&", parameters
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p =>
                {
                    string value = Regex.Replace(p.Value ?? "", @"[!'()*]", "");
                    return Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(value);
                }));

            return query + "&w_rid=" + MD5Tool.GetMd5String(query + mixinKey);
        }

        public VideoService()
        {

        }
        /// <summary>
        /// 加载默认的子分区视频内容
        /// </summary>
        /// <param name="rid">分区ID</param>
        /// <param name="ctime">偏移值</param>
        /// <returns></returns>
        public async Task<Tuple<int, List<RegionVideo>>> GetSubRegionDefaultAsync(int rid, int ctime = 0)
        {
            var param = new Dictionary<string, string>();
            param.Add("rid", rid.ToString());
            param.Add("pull", "0");
            string api = "";
            if (ctime == 0)
                api = Api.REGION_DYNAMIC_CHILD_INIT;
            else
            {
                api = Api.REGION_DYNAMIC_CHILD_REFRESH;
                param.Add("ctime", ctime.ToString());
            }
            string url = BiliTool.UrlContact(api, param, true);
            string content = await BiliTool.GetTextFromWebAsync(url);
            if (!string.IsNullOrEmpty(content))
            {
                var jobj = JObject.Parse(content);
                var list = new List<RegionVideo>();
                if (jobj.ContainsKey("recommend"))
                {
                    var rec = JsonConvert.DeserializeObject<List<RegionVideo>>(jobj["recommend"].ToString());
                    rec.ForEach(p => list.Add(p));
                }
                if (jobj.ContainsKey("new"))
                {
                    var news = JsonConvert.DeserializeObject<List<RegionVideo>>(jobj["new"].ToString());
                    news.ForEach(p => list.Add(p));
                }
                var result = new Tuple<int, List<RegionVideo>>(Convert.ToInt32(jobj["cbottom"]), list);
                return result;
            }
            return null;
        }
        /// <summary>
        /// 加载排序后的分区子内容
        /// </summary>
        /// <param name="rid">分区ID</param>
        /// <param name="order">排序方式</param>
        /// <param name="pn">页码</param>
        /// <returns></returns>
        public async Task<List<RegionVideo>> GetSubRegionSortVideoAsync(int rid, string order, int pn = 1)
        {
            var param = new Dictionary<string, string>();
            param.Add("rid", rid.ToString());
            param.Add("pn", pn.ToString());
            param.Add("ps", "30");
            param.Add("order", order);
            string url = BiliTool.UrlContact(Api.REGION_DYNAMIC_CHILD_SORT, param, true);
            var data = await BiliTool.ConvertEntityFromWebAsync<List<RegionVideo>>(url);
            return data;
        }
        /// <summary>
        /// 获取分区排行榜数据
        /// </summary>
        /// <param name="rid">分区ID</param>
        /// <returns></returns>
        public async Task<List<WebVideo>> GetRegionRankAsync(int rid)
        {
            var parameters = new Dictionary<string, string>
            {
                ["rid"] = rid.ToString(),
                ["type"] = "all",
                ["web_location"] = "333.934"
            };
            string query = await BuildWbiQueryAsync(parameters);
            string url = Api._apiBase + "/x/web-interface/ranking/v2?" + query;
            string response = await BiliTool.GetTextFromWebAsync(
                url,
                total: true,
                needReferer: true,
                userAgent: WebUserAgent);

            if (string.IsNullOrWhiteSpace(response))
                throw new InvalidOperationException("排行榜接口没有返回数据。");

            var root = JObject.Parse(response);
            int code = root["code"] == null ? int.MinValue : root["code"].Value<int>();
            if (code != 0)
            {
                if (code == -352)
                    throw new InvalidOperationException("请求遭到风控，请稍后再试");

                string message = root["message"]?.Value<string>() ?? "未知接口错误";
                throw new InvalidOperationException($"排行榜接口错误（{code}）：{message}");
            }

            var videos = new List<WebVideo>();
            var items = root["data"]?["list"] as JArray;
            if (items == null)
                return videos;

            foreach (var item in items)
            {
                var stat = item["stat"];
                var owner = item["owner"];
                int duration = item["duration"]?.Value<int>() ?? 0;
                string durationText = duration > 0
                    ? (duration >= 3600 ? TimeSpan.FromSeconds(duration).ToString(@"h\:mm\:ss") : TimeSpan.FromSeconds(duration).ToString(@"m\:ss"))
                    : "";

                videos.Add(new WebVideo
                {
                    aid = item["aid"]?.ToString() ?? "",
                    bvid = item["bvid"]?.Value<string>() ?? "",
                    typename = item["tname"]?.Value<string>() ?? "",
                    title = item["title"]?.Value<string>() ?? "",
                    subtitle = "",
                    play = ReadRankingCount(stat?["view"]),
                    review = ReadRankingCount(stat?["reply"]),
                    video_review = ReadRankingCount(stat?["danmaku"]),
                    favorites = ReadRankingCount(stat?["favorite"]),
                    mid = owner?["mid"]?.Value<long>() ?? 0,
                    author = owner?["name"]?.Value<string>() ?? "",
                    description = item["desc"]?.Value<string>() ?? "",
                    create = item["pubdate"]?.ToString() ?? "",
                    pic = item["pic"]?.Value<string>() ?? "",
                    coins = ReadRankingCount(stat?["coin"]),
                    duration = durationText,
                    badgepay = false,
                    pts = ReadRankingCount(item["score"])
                });
            }

            return videos;
        }
        private static int ReadRankingCount(JToken token)
        {
            if (token == null)
                return 0;

            long value;
            if (!long.TryParse(token.ToString(), out value))
                return 0;

            return value > int.MaxValue ? int.MaxValue : value < 0 ? 0 : (int)value;
        }

        /// <summary>
        /// 加载默认的分区内容
        /// </summary>
        /// <param name="rid">分区ID</param>
        /// <param name="ctime">偏移值</param>
        /// <returns></returns>
        public async Task<Tuple<List<RegionBanner>, int, List<RegionVideo>>> GetRegionSquareAsync(int rid, int ctime = 0)
        {
            var param = new Dictionary<string, string>();
            param.Add("rid", rid.ToString());
            param.Add("pull", "0");
            string api = "";
            if (ctime == 0)
                api = Api.REGION_DYNAMIC_INIT;
            else
            {
                api = Api.REGION_DYNAMIC_REFRESH;
                param.Add("ctime", ctime.ToString());
            }
            string url = BiliTool.UrlContact(api, param, true);
            string content = await BiliTool.GetTextFromWebAsync(url);
            if (!string.IsNullOrEmpty(content))
            {
                var jobj = JObject.Parse(content);
                var list = new List<RegionVideo>();
                List<RegionBanner> banner = new List<RegionBanner>();
                if (jobj.ContainsKey("banner"))
                {
                    var ban = JsonConvert.DeserializeObject<List<RegionBanner>>(jobj["banner"]["top"].ToString());
                    ban.ForEach(p => banner.Add(p));
                }
                if (jobj.ContainsKey("recommend"))
                {
                    var rec = JsonConvert.DeserializeObject<List<RegionVideo>>(jobj["recommend"].ToString());
                    rec.ForEach(p => list.Add(p));
                }
                if (jobj.ContainsKey("new"))
                {
                    var news = JsonConvert.DeserializeObject<List<RegionVideo>>(jobj["new"].ToString());
                    news.ForEach(p => list.Add(p));
                }
                var result = new Tuple<List<RegionBanner>, int, List<RegionVideo>>(banner, Convert.ToInt32(jobj["cbottom"]), list);
                return result;
            }
            return null;
        }

        /// <summary>
        /// 获取视频分P
        /// </summary>
        /// <param name="aid">视频avid</param>
        /// <returns></returns>
        public async Task<List<VideoPart>> GetVideoPartsAsync(long aid)
        {
            string url = Api.VIDEO_PART + "?aid=" + aid.ToString();
            string requestError = null;
            string response = await BiliTool.GetTextFromWebAsync(
                url,
                total: true,
                needReferer: true,
                errorCallback: error => requestError = error,
                userAgent: WebUserAgent);

            if (string.IsNullOrWhiteSpace(response))
            {
                string details = string.IsNullOrWhiteSpace(requestError)
                    ? $"请求地址：{url}{Environment.NewLine}服务器没有返回响应内容。"
                    : requestError;
                throw new VideoDetailLoadException("没有获取到视频分P信息。", details);
            }

            try
            {
                var root = JObject.Parse(response);
                int code = root["code"] == null ? int.MinValue : root["code"].Value<int>();
                if (code != 0)
                {
                    string message = root["message"]?.Value<string>() ?? root["msg"]?.Value<string>() ?? "未知接口错误";
                    throw new VideoDetailLoadException(
                        "视频分P信息获取失败。",
                        $"请求地址：{url}{Environment.NewLine}Bilibili API 错误码：{code}{Environment.NewLine}接口消息：{message}{Environment.NewLine}服务器完整响应：{response}");
                }

                return root["data"]?.ToObject<List<VideoPart>>() ?? new List<VideoPart>();
            }
            catch (VideoDetailLoadException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new VideoDetailLoadException(
                    "视频分P信息解析失败。",
                    $"请求地址：{url}{Environment.NewLine}反序列化异常：{ex}{Environment.NewLine}服务器完整响应：{response}",
                    ex);
            }
        }
        /// <summary>
        /// 获取视频详细信息（包括分P）
        /// </summary>
        /// <param name="aid">视频avid</param>
        /// <returns></returns>
        public async Task<VideoDetail> GetVideoDetailAsync(long aid, string fromSign = "", string bvId = "")
        {
            if (aid <= 0 && string.IsNullOrWhiteSpace(bvId))
                throw new VideoDetailLoadException("视频编号无效，无法获取视频信息。", "获取视频详情失败：aid 和 bvid 均为空。");

            string query = aid > 0
                ? "aid=" + aid.ToString()
                : "bvid=" + Uri.EscapeDataString(bvId);
            if (!string.IsNullOrWhiteSpace(fromSign))
                query += "&from_spmid=" + Uri.EscapeDataString(fromSign);

            // x/web-interface/view 是网页端接口，不应附带旧移动端 appkey/sign 参数。
            string url = Api.VIDEO_DETAIL_INFO + "?" + query;
            string requestError = null;
            string response = await BiliTool.GetTextFromWebAsync(
                url,
                total: true,
                needReferer: true,
                errorCallback: error => requestError = error,
                userAgent: WebUserAgent);

            if (string.IsNullOrWhiteSpace(response))
            {
                string details = string.IsNullOrWhiteSpace(requestError)
                    ? $"请求地址：{url}{Environment.NewLine}服务器没有返回响应内容。"
                    : requestError;
                throw new VideoDetailLoadException("连接 Bilibili 失败，请检查网络连接后重试。", details);
            }

            JObject root;
            try
            {
                root = JObject.Parse(response);
            }
            catch (Exception ex)
            {
                throw new VideoDetailLoadException(
                    "服务器返回的数据无法识别，请稍后重试。",
                    $"请求地址：{url}{Environment.NewLine}JSON 解析失败：{ex}{Environment.NewLine}服务器响应：{response}",
                    ex);
            }

            int code = root["code"] == null ? int.MinValue : root["code"].Value<int>();
            string apiMessage = root["message"]?.Value<string>() ?? root["msg"]?.Value<string>() ?? "未知接口错误";
            if (code != 0)
            {
                string friendlyMessage;
                switch (code)
                {
                    case -101:
                        friendlyMessage = "登录状态可能已失效，请重新登录后重试。";
                        break;
                    case -400:
                        friendlyMessage = "视频请求参数无效。";
                        break;
                    case -403:
                        friendlyMessage = "当前账号没有权限查看这个视频。";
                        break;
                    case -404:
                    case 62002:
                        friendlyMessage = "视频不存在、已删除或暂时不可见。";
                        break;
                    default:
                        friendlyMessage = "Bilibili 暂时无法提供该视频的信息。";
                        break;
                }

                throw new VideoDetailLoadException(
                    friendlyMessage,
                    $"请求地址：{url}{Environment.NewLine}Bilibili API 错误码：{code}{Environment.NewLine}接口消息：{apiMessage}{Environment.NewLine}服务器完整响应：{response}");
            }

            VideoDetail detail;
            try
            {
                if (root["data"] == null || root["data"].Type == JTokenType.Null)
                    throw new JsonSerializationException("响应中缺少 data 对象。");
                detail = root["data"].ToObject<VideoDetail>();
            }
            catch (Exception ex)
            {
                throw new VideoDetailLoadException(
                    "视频信息解析失败，可能是 Bilibili 接口数据结构发生了变化。",
                    $"请求地址：{url}{Environment.NewLine}反序列化异常：{ex}{Environment.NewLine}服务器完整响应：{response}",
                    ex);
            }

            if (detail == null || detail.aid <= 0)
            {
                throw new VideoDetailLoadException(
                    "没有获取到有效的视频信息，视频可能已失效。",
                    $"请求地址：{url}{Environment.NewLine}解析结果为空或 aid 无效。{Environment.NewLine}服务器完整响应：{response}");
            }

            if (!string.IsNullOrWhiteSpace(detail.redirect_url))
                return detail;

            if (detail.owner == null)
            {
                throw new VideoDetailLoadException(
                    "视频作者信息不完整，暂时无法打开视频详情。",
                    $"请求地址：{url}{Environment.NewLine}响应 data 缺少 owner。{Environment.NewLine}服务器完整响应：{response}");
            }

            if (detail.stat == null)
                detail.stat = new VideoStat();
            if (detail.req_user == null)
                detail.req_user = new ReqestUser();

            if (detail.pages != null)
                detail.pages = detail.pages.Where(p => p != null && p.cid > 0).ToList();

            if (detail.cid <= 0 && detail.pages != null && detail.pages.Count > 0)
                detail.cid = detail.pages[0].cid;

            string partsLoadError = null;
            if (string.IsNullOrWhiteSpace(detail.redirect_url) && (detail.pages == null || detail.pages.Count == 0))
            {
                try
                {
                    detail.pages = await GetVideoPartsAsync(detail.aid);
                }
                catch (Exception ex)
                {
                    partsLoadError = ex is VideoDetailLoadException partException
                        ? partException.DetailedError
                        : ex.ToString();
                    BiliTool._logger.Error("补充获取视频分P信息失败", ex);
                }
            }

            if (string.IsNullOrWhiteSpace(detail.redirect_url) && (detail.pages == null || detail.pages.Count == 0))
            {
                throw new VideoDetailLoadException(
                    "没有获取到视频分P信息，请稍后重试。",
                    $"视频详情请求地址：{url}{Environment.NewLine}分P接口详细错误：{partsLoadError ?? "未返回分P数据"}{Environment.NewLine}视频详情接口完整响应：{response}");
            }

            // 新版 view 接口不再保证把标签、相关视频和用户操作状态一并返回，按需补齐。
            var supplementalTasks = new List<Task>();

            if (detail.tag == null || detail.tag.Count == 0)
            {
                supplementalTasks.Add(TryLoadSupplementalAsync(
                    $"补充获取视频标签失败：{detail.aid}",
                    async () =>
                    {
                        var tags = await GetVideoTagsAsync(detail.aid, detail.bvid, detail.cid);
                        if (tags != null)
                            detail.tag = tags;
                    }));
            }

            if (detail.relates == null || detail.relates.Count == 0)
            {
                supplementalTasks.Add(TryLoadSupplementalAsync(
                    $"补充获取相关视频失败：{detail.aid}",
                    async () =>
                    {
                        var related = await GetVideoRelatedAsync(detail.aid);
                        if (related != null)
                            detail.relates = related;
                    }));
            }

            if (!string.IsNullOrWhiteSpace(BiliTool.mid) && BiliTool.mid != "0")
            {
                supplementalTasks.Add(TryLoadSupplementalAsync(
                    $"获取视频点赞状态失败：{detail.aid}",
                    async () => detail.req_user.like = await CheckVideoStatusAsync(detail.aid, "like") ? 1 : 0));

                supplementalTasks.Add(TryLoadSupplementalAsync(
                    $"获取视频投币状态失败：{detail.aid}",
                    async () => detail.req_user.coin = await CheckVideoStatusAsync(detail.aid, "coin") ? 1 : 0));

                supplementalTasks.Add(TryLoadSupplementalAsync(
                    $"获取视频收藏状态失败：{detail.aid}",
                    async () => detail.req_user.favorite = await CheckVideoStatusAsync(detail.aid, "favorite") ? 1 : 0));

                supplementalTasks.Add(TryLoadSupplementalAsync(
                    $"获取视频作者关注状态失败：{detail.owner.mid}",
                    async () =>
                    {
                        int attribute = await GetUserRelationAttributeAsync(detail.owner.mid);
                        detail.req_user.attention = (attribute & 2) == 2 ? 1 : 0;
                    }));
            }

            if (supplementalTasks.Count > 0)
                await Task.WhenAll(supplementalTasks);

            return detail;
        }

        private static async Task TryLoadSupplementalAsync(string operation, Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                BiliTool._logger.Error(operation, ex);
            }
        }

        /// <summary>
        /// 获取视频标签（新 view 接口不一定包含标签列表）
        /// </summary>
        public async Task<List<VideoTag>> GetVideoTagsAsync(long aid, string bvId = "", long cid = 0)
        {
            string query;
            if (aid > 0)
                query = "aid=" + aid.ToString();
            else if (!string.IsNullOrWhiteSpace(bvId))
                query = "bvid=" + Uri.EscapeDataString(bvId);
            else
                return new List<VideoTag>();

            if (cid > 0)
                query += "&cid=" + cid.ToString();

            // 标签接口需要 aid/bvid，可选 cid；避免拼入旧移动端签名参数。
            string url = Api.VIDEO_TAG + "?" + query;
            string response = await BiliTool.GetTextFromWebAsync(url, total: true, needReferer: true, userAgent: WebUserAgent);
            if (string.IsNullOrWhiteSpace(response))
                return new List<VideoTag>();

            var root = JObject.Parse(response);
            if (root["code"] == null || root["code"].Value<int>() != 0)
                return new List<VideoTag>();

            // BGM tags may not have tag_id; keep their music_id and jump_url metadata as well.
            var tags = root["data"]?.ToObject<List<VideoTag>>() ?? new List<VideoTag>();
            return tags.Where(p => p != null && !string.IsNullOrWhiteSpace(p.tag_name)).ToList();
        }

        private async Task<int> GetUserRelationAttributeAsync(long userId)
        {
            if (userId <= 0)
                return 0;

            string url = Api.ACCOUNT_USER_RELATION + "?fid=" + userId.ToString();
            string response = await BiliTool.GetTextFromWebAsync(url, total: true, needReferer: true, userAgent: WebUserAgent);
            if (string.IsNullOrWhiteSpace(response))
                return 0;

            var root = JObject.Parse(response);
            if (root["code"] == null || root["code"].Value<int>() != 0)
                return 0;

            return root["data"]?["attribute"]?.Value<int>() ?? 0;
        }
        /// <summary>
        /// 获取视频简易信息
        /// </summary>
        /// <param name="aid">视频avid</param>
        /// <returns></returns>
        public async Task<VideoSlim> GetVideoSlimAsync(long aid)
        {
            var param = new Dictionary<string, string>();
            param.Add("aid", aid.ToString());
            string url = BiliTool.UrlContact(Api.VIDEO_SLIM_INFO, param, true);
            var data = await BiliTool.ConvertEntityFromWebAsync<VideoSlim>(url);
            return data;
        }
        /// <summary>
        /// 获取视频相关
        /// </summary>
        /// <param name="aid">视频avid</param>
        /// <returns></returns>
        public async Task<List<VideoRelated>> GetVideoRelatedAsync(long aid)
        {
            string url = Api.VIDEO_RELATED + "?aid=" + aid.ToString();
            var data = await BiliTool.ConvertEntityFromWebAsync<List<VideoRelated>>(
                url,
                needReferer: true,
                userAgent: WebUserAgent);
            return data;
        }

        /// <summary>
        /// 获取视频播放信息
        /// </summary>
        /// <param name="aid">视频avid</param>
        /// <param name="cid">视频分Pid</param>
        /// <param name="qn">分辨率ID</param>
        /// <returns></returns>
        public async Task<VideoPlayBase> GetVideoPlayAsync(long aid, long cid, int qn = 64)
        {
            var param = new Dictionary<string, string>();
            param.Add("avid", aid.ToString());
            param.Add("cid", cid.ToString());
            param.Add("qn", qn.ToString());
            param.Add("mid", BiliTool.mid);
            param.Add("fnver", "0");
            param.Add("fnval", "16");
            param.Add("fourk", "1");
            string url = BiliTool.UrlContact(Api.VIDEO_PLAY, param, true,true);
            var data = await BiliTool.GetTextFromWebAsync(url);
            if (!string.IsNullOrEmpty(data))
            {
                var jobj = JObject.Parse(data);
                if (jobj.ContainsKey("dash"))
                {
                    return JsonConvert.DeserializeObject<VideoPlayDash>(data);
                }
                else if (jobj.ContainsKey("durl"))
                {
                    return JsonConvert.DeserializeObject<VideoPlayFlv>(data);
                }
            }
            return null;
        }

        /// <summary>
        /// 根据分片条目创建媒体来源
        /// </summary>
        /// <param name="video">视频</param>
        /// <param name="audio">音频</param>
        /// <returns></returns>
        public async Task<MediaSource> CreateMediaSourceAsync(VideoDashItem video, VideoDashItem audio)
        {
            try
            {
                HttpClient httpClient = new HttpClient();
                httpClient.DefaultRequestHeaders.Referer = new Uri("https://www.bilibili.com");
                httpClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; WOW64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/69.0.3497.100 Safari/537.36");
                var mpdStr = $@"<MPD xmlns=""urn:mpeg:DASH:schema:MPD:2011""  profiles=""urn:mpeg:dash:profile:isoff-on-demand:2011"" type=""static"">
                                  <Period  start=""PT0S"">
                                    <AdaptationSet>
                                      <ContentComponent contentType=""video"" id=""1"" />
                                      <Representation bandwidth=""{video.bandwidth}"" codecs=""{video.codecs}"" height=""{video.height}"" id=""{video.id}"" mimeType=""{video.mimeType}"" width=""{video.width}"">
                                        <BaseURL></BaseURL>
                                        <SegmentBase indexRange=""{video.segment_base.index_range}"">
                                          <Initialization range=""{video.segment_base.initialization}"" />
                                        </SegmentBase>
                                      </Representation>
                                    </AdaptationSet>
                                    {{audio}}
                                  </Period>
                                </MPD>
                                ";
                if (audio == null)
                    mpdStr = mpdStr.Replace("{audio}", "");
                else
                    mpdStr = mpdStr.Replace("{audio}", $@"<AdaptationSet>
                                      <ContentComponent contentType=""audio"" id=""2"" />
                                      <Representation bandwidth=""{audio.bandwidth}"" codecs=""{audio.codecs}"" id=""{audio.id}"" mimeType=""{audio.mimeType}"" >
                                        <BaseURL></BaseURL>
                                        <SegmentBase indexRange=""{audio.segment_base.index_range}"">
                                          <Initialization range=""{audio.segment_base.initialization}"" />
                                        </SegmentBase>
                                      </Representation>
                                    </AdaptationSet>");
                var stream = new MemoryStream(Encoding.UTF8.GetBytes(mpdStr)).AsInputStream();
                var soure = await AdaptiveMediaSource.CreateFromStreamAsync(stream, new Uri(video.baseUrl), "application/dash+xml", httpClient);
                var s = soure.Status;
                soure.MediaSource.DownloadRequested += (sender, args) =>
                {
                    if (args.ResourceContentType == "audio/mp4" && audio != null)
                    {
                        args.Result.ResourceUri = new Uri(audio.baseUrl);
                    }
                };
                return MediaSource.CreateFromAdaptiveMediaSource(soure.MediaSource);
            }
            catch (Exception)
            {
                return null;
            }

        }

        /// <summary>
        /// 检查视频状态（是否投币，点赞，收藏等）
        /// </summary>
        /// <param name="aid">视频ID</param>
        /// <param name="type">检查类型</param>
        /// <returns></returns>
        public async Task<bool> CheckVideoStatusAsync(long aid, string type = "like")
        {
            var param = new Dictionary<string, string>();
            param.Add("aid", aid.ToString());
            string url = "";
            switch (type)
            {
                case "like":
                    url = Api.VIDEO_IS_LIKE;
                    break;
                case "coin":
                    url = Api.VIDEO_IS_COIN;
                    break;
                case "favorite":
                    url = Api.VIDEO_IS_FAVORITE;
                    break;
            }
            url = BiliTool.UrlContact(url, param, true);
            var content = await BiliTool.GetTextFromWebAsync(url);
            if (type == "like")
                return content == "1";
            else
            {
                var jobj = JObject.Parse(content);
                if (type == "coin")
                    return jobj["multiply"].ToString() == "1";
                else if (type == "favorite")
                    return Convert.ToBoolean(jobj["favoured"]);
            }
            return false;
        }

        /// <summary>
        /// 视频点赞/取消点赞
        /// </summary>
        /// <param name="aid">视频ID</param>
        /// <param name="isLike">是否点赞</param>
        /// <returns></returns>
        public async Task<bool> LikeVideoAsync(long aid, bool isLike)
        {
            string is_like = isLike ? "0" : "1";
            var param = new Dictionary<string, string>();
            param.Add("aid", aid.ToString());
            param.Add("like", is_like);
            var result = await BiliTool.PostContentToWebAsync(Api.VIDEO_LIKE, BiliTool.UrlContact("", param, true));
            if (!string.IsNullOrEmpty(result))
            {
                var jobj = JObject.Parse(result);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }

        /// <summary>
        /// 视频投币
        /// </summary>
        /// <param name="aid">视频ID</param>
        /// <param name="coin">投币数量</param>
        /// <param name="isLike">是否同时点赞</param>
        /// <returns></returns>
        public async Task<bool> GiveCoinToVideoAsync(long aid, int coin, bool isLike)
        {
            string is_like = isLike ? "1" : "0";
            var param = new Dictionary<string, string>();
            param.Add("aid", aid.ToString());
            param.Add("select_like", is_like);
            param.Add("multiply", coin.ToString());
            var result = await BiliTool.PostContentToWebAsync(Api.VIDEO_COIN, BiliTool.UrlContact("", param, true));
            if (!string.IsNullOrEmpty(result))
            {
                var jobj = JObject.Parse(result);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }
        /// <summary>
        /// 获取收藏夹
        /// </summary>
        /// <param name="aid">视频ID</param>
        /// <param name="uid">用户ID</param>
        /// <returns></returns>
        public async Task<List<FavoriteItem>> GetFavoritesAsync(long aid, int uid)
        {
            var param = new Dictionary<string, string>();
            param.Add("up_mid", uid.ToString());
            param.Add("rid", aid.ToString());
            param.Add("ps", "100");
            param.Add("pn", "1");
            param.Add("type", "2");
            string url = BiliTool.UrlContact(Api.VIDEO_FAVORITE_LIST, param, true);
            return await BiliTool.ConvertEntityFromWebAsync<List<FavoriteItem>>(url, "data.list");
        }
        /// <summary>
        /// 操作收藏夹
        /// </summary>
        /// <param name="aid">视频ID</param>
        /// <param name="addIds">添加的收藏夹ID列表</param>
        /// <param name="delIds">移出的收藏夹ID列表</param>
        /// <returns></returns>
        public async Task<bool> AddVideoToFavoriteAsync(long aid, List<string> addIds, List<string> delIds)
        {
            if (addIds.Count == 0 && delIds.Count == 0)
                return false;
            var param = new Dictionary<string, string>();
            param.Add("rid", aid.ToString());
            param.Add("type", "2");
            if (addIds.Count > 0)
                param.Add("add_media_ids", string.Join(',', addIds));
            else if (delIds.Count > 0)
                param.Add("del_media_ids", string.Join(',', delIds));
            var result = await BiliTool.PostContentToWebAsync(Api.VIDEO_FAVORITE, BiliTool.UrlContact("", param, true));
            if (!string.IsNullOrEmpty(result))
            {
                var jobj = JObject.Parse(result);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }
        /// <summary>
        /// 一键三连
        /// </summary>
        /// <param name="aid">视频ID</param>
        /// <returns></returns>
        public async Task<bool> TripleVideoAsync(long aid)
        {
            var param = new Dictionary<string, string>();
            param.Add("aid", aid.ToString());
            var result = await BiliTool.PostContentToWebAsync(Api.VIDEO_TRIPLE, BiliTool.UrlContact("", param, true));
            if (!string.IsNullOrEmpty(result))
            {
                var jobj = JObject.Parse(result);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }
        /// <summary>
        /// 添加观看视频的历史记录
        /// </summary>
        /// <param name="aid">视频ID</param>
        /// <returns></returns>
        public async Task AddVideoHistoryAsync(long aid, long cid, int seconds = 0)
        {
            var param = new Dictionary<string, string>();
            param.Add("aid", aid.ToString());
            param.Add("cid", cid.ToString());
            param.Add("progress", seconds.ToString());
            param.Add("type", "3");
            var data = BiliTool.UrlContact("", param, true);
            await BiliTool.PostContentToWebAsync(Api.VIDEO_ADD_WATCH, data);
        }

        /// <summary>
        /// 获取互动视频的节点信息
        /// </summary>
        /// <param name="aid">视频ID</param>
        /// <param name="graphVersion">标识值</param>
        /// <param name="edgeId">选项ID</param>
        /// <returns></returns>
        public async Task<InteractionVideo> GetInteractionVideoAsync(long aid, int graphVersion, int edgeId = 0)
        {
            var param = new Dictionary<string, string>();
            param.Add("aid", aid.ToString());
            param.Add("graph_version", graphVersion.ToString());
            param.Add("edge_id", edgeId.ToString());
            string url = BiliTool.UrlContact(Api.VIDEO_INTERACTION_EDGE, param, true);
            var data = await BiliTool.ConvertEntityFromWebAsync<InteractionVideo>(url);
            return data;
        }

        /// <summary>
        /// 发送弹幕
        /// </summary>
        /// <param name="message">弹幕信息</param>
        /// <param name="aid">视频ID</param>
        /// <param name="cid">弹幕块ID</param>
        /// <param name="progress">进度</param>
        /// <param name="color">颜色（已处理）</param>
        /// <param name="fontSize">文本大小</param>
        /// <param name="mode">模式</param>
        /// <returns></returns>
        public async Task<bool> SendDanmakuAsync(string message,long aid, long cid, double progress,string color,string fontSize,string mode)
        {
            var param = new Dictionary<string, string>();
            param.Add("aid", aid.ToString());
            param.Add("msg", Uri.EscapeDataString(message));
            param.Add("oid", cid.ToString());
            param.Add("color", color);
            param.Add("fontSize", fontSize);
            param.Add("mode", mode);
            param.Add("pool", "0");
            param.Add("plat", "3");
            param.Add("type", "1");
            param.Add("progress", Math.Round(progress).ToString());
            var data = BiliTool.UrlContact("", param, true);
            var response = await BiliTool.PostContentToWebAsync(Api.VIDEO_SEND_DANMAKU, data);
            if (!string.IsNullOrEmpty(response))
            {
                var jobj = JObject.Parse(response);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }

        /// <summary>
        /// 不喜欢某视频
        /// </summary>
        /// <param name="arg">参数</param>
        /// <param name="reason_id">原因ID</param>
        /// <param name="go">类型</param>
        /// <param name="isFeedback">标识是反馈还是不感兴趣</param>
        /// <returns></returns>
        public async Task<bool> DislikeRecommendVideoAsync(Args arg,int reason_id,string go,bool isFeedback=false)
        {
            var param = new Dictionary<string, string>();
            param.Add("id", arg.aid.ToString());
            param.Add("rid", arg.rid.ToString());
            if(isFeedback)
                param.Add("feedback_id", reason_id.ToString());
            else
                param.Add("reason_id", reason_id.ToString());
            param.Add("goto", go);
            param.Add("mid", arg.up_id.ToString());
            param.Add("tag_id", arg.tid.ToString());
            var url = BiliTool.UrlContact(Api.VIDEO_RECOMMEND_DISLIKE, param, true);
            var response = await BiliTool.GetTextFromWebAsync(url, true);
            if (!string.IsNullOrEmpty(response))
            {
                var jobj = JObject.Parse(response);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }

        /// <summary>
        /// 获取字幕文件索引
        /// </summary>
        /// <param name="aid">视频ID</param>
        /// <param name="cid">分PID</param>
        /// <returns></returns>
        public async Task<List<SubtitleIndexItem>> GetVideoSubtitleIndexAsync(long aid,long cid)
        {
            var param = new Dictionary<string, string>();
            param.Add("id", $"cid:{cid}");
            param.Add("aid", aid.ToString());
            string url = BiliTool.UrlContact(Api.VIDEO_SUBTITLE, param, true);
            string result = await BiliTool.GetTextFromWebAsync(url, true,needReferer:true);
            if(!string.IsNullOrEmpty(result) && result.Contains("subtitle"))
            {
                var json = Regex.Match(result, @"<subtitle>(.*?)</subtitle>").Groups[1].Value;
                var index = JsonConvert.DeserializeObject<VideoSubtitleIndex>(json);
                return index.subtitles;
            }
            return null;
        }

        /// <summary>
        /// 获取字幕数据
        /// </summary>
        /// <param name="url">网址</param>
        /// <returns></returns>
        public async Task<VideoSubtitle> GetSubtitlesAsync(string url)
        {
            if (!url.StartsWith("http"))
                url = "https:" + url;
            var response = await BiliTool.ConvertEntityFromWebAsync<VideoSubtitle>(url, "");
            return response;
        }
        /// <summary>
        /// 转发视频
        /// </summary>
        /// <param name="content">转发内容</param>
        /// <param name="videoId">视频ID</param>
        /// <param name="atIds">At的人</param>
        /// <returns></returns>
        public async Task<bool> RepostVideoAsync(string content, long videoId, List<RepostLocation> atIds)
        {
            var param = new Dictionary<string, string>();
            param.Add("content", Uri.EscapeDataString(content));
            param.Add("at_uids", string.Join(',', atIds.Select(p=>p.data)));
            param.Add("ctrl", Uri.EscapeDataString(JsonConvert.SerializeObject(atIds)));
            param.Add("share_uid", BiliTool.mid.ToString());
            param.Add("rid", videoId.ToString());
            param.Add("type", "8");
            param.Add("repost_code", "20000");
            param.Add("sync_comment", "0");
            param.Add("sketch", "");
            param.Add("uid", "0");
            param.Add("share_info", "");
            param.Add("extension", Uri.EscapeDataString("{\"emoji_type\":1}"));
            param.Add("statistics", Uri.EscapeDataString("{\"appId\":1,\"version\":\"5.56.1\",\"abtest\":\"\",\"platform\":1}"));
            var req = BiliTool.UrlContact("", param, true);
            var response = await BiliTool.PostContentToWebAsync(Api.VIDEO_REPOST, req);
            if (!string.IsNullOrEmpty(response))
            {
                var jobj = JObject.Parse(response);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }
    }
}
