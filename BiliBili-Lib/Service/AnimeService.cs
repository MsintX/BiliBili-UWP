using BiliBili_Lib.Models.BiliBili;
using BiliBili_Lib.Models.BiliBili.Anime;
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
    public class AnimeService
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
                throw new InvalidOperationException("获取 WBI 签名密钥失败：nav 接口没有返回数据。");

            var root = JObject.Parse(response);
            if (root["code"]?.Value<int>() != 0)
                throw new InvalidOperationException("获取 WBI 签名密钥失败：" + (root["message"]?.Value<string>() ?? "未知接口错误"));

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
                throw new InvalidOperationException("获取 WBI 签名密钥失败：密钥长度无效。");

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
        /// <summary>
        /// 获取动漫区块综合信息
        /// </summary>
        /// <param name="isJp"><c>true</c>代表番剧，<c>false</c>代表国创</param>
        /// <returns></returns>
        private async Task<List<AnimeModuleItem>> GetAnimeRankingItemsAsync(bool isJp)
        {
            string endpoint = isJp ? "/pgc/web/rank/list" : "/pgc/season/rank/web/list";
            int seasonType = isJp ? 1 : 4;
            var parameters = new Dictionary<string, string>
            {
                ["season_type"] = seasonType.ToString(),
                ["day"] = "3",
                ["web_location"] = "333.934"
            };
            string query = await BuildWbiQueryAsync(parameters);
            string url = Api._apiBase + endpoint + "?" + query;
            string response = await BiliTool.GetTextFromWebAsync(
                url,
                total: true,
                needReferer: true,
                userAgent: WebUserAgent);

            if (string.IsNullOrWhiteSpace(response))
                throw new InvalidOperationException("番剧推荐接口没有返回数据。");

            var root = JObject.Parse(response);
            int code = root["code"] == null ? int.MinValue : root["code"].Value<int>();
            if (code != 0)
            {
                string message = root["message"]?.Value<string>() ?? "未知接口错误";
                throw new InvalidOperationException($"番剧推荐接口错误（{code}）：{message}");
            }

            JToken listToken = root["result"]?["list"] ?? root["data"]?["list"];
            var list = new List<AnimeModuleItem>();
            foreach (var item in listToken ?? new JArray())
            {
                int seasonId = item["season_id"]?.Value<int>() ?? 0;
                string title = item["title"]?.Value<string>() ?? "";
                string cover = item["cover"]?.Value<string>() ?? "";
                string score = item["score"]?.ToString() ?? "";
                string indexShow = item["pub_index"]?.Value<string>()
                    ?? item["new_ep"]?["index_show"]?.Value<string>()
                    ?? item["index_show"]?.Value<string>() ?? "";
                string followView = item["order"]?["follow"]?.ToString()
                    ?? item["order"]?["view"]?.ToString()
                    ?? item["stat"]?["follow"]?.ToString()
                    ?? item["stat"]?["view"]?.ToString() ?? "";

                if (seasonId <= 0 || string.IsNullOrWhiteSpace(title))
                    continue;

                list.Add(new AnimeModuleItem
                {
                    item_id = seasonId,
                    oid = seasonId,
                    season_id = seasonId,
                    season_type = seasonType,
                    type = "season",
                    title = title,
                    cover = cover,
                    desc = indexShow,
                    badge = string.IsNullOrWhiteSpace(score) ? indexShow : score + "分",
                    link = "https://www.bilibili.com/bangumi/play/ss" + seasonId.ToString(),
                    stat = new Stat { follow_view = followView }
                });
            }

            return list;
        }

        public async Task<List<AnimeModule>> GetAnimeSquareAsync(bool isJp = true)
        {
            var items = await GetAnimeRankingItemsAsync(isJp);
            int hotId = isJp ? 119 : 124;
            var cards = items.Take(10).Select(p => new Card
            {
                title = p.title,
                cover = p.cover,
                badge = p.badge,
                pts = p.stat?.follow_view ?? "",
                oid = p.season_id,
                season_type = p.season_type,
                type = "season",
                link = p.link
            }).ToList();

            return new List<AnimeModule>
            {
                new AnimeModule
                {
                    module_id = hotId,
                    title = "推荐",
                    style = "items",
                    items = items
                },
                new AnimeModule
                {
                    module_id = hotId + 1,
                    title = "排行榜",
                    style = "rank",
                    items = new List<AnimeModuleItem>
                    {
                        new AnimeModuleItem { title = isJp ? "番剧热度榜" : "国创热度榜", cards = cards }
                    }
                }
            };
        }
        /// <summary>
        /// 获取区块刷新信息
        /// </summary>
        /// <param name="type">类型</param>
        /// <param name="moduleId">模块ID</param>
        /// <returns></returns>
        public async Task<List<AnimeModuleItem>> GetAnimeSectionExchange(int type, int moduleId)
        {
            return await GetAnimeRankingItemsAsync(moduleId != 124);
        }
        /// <summary>
        /// 获取番剧、电影详情
        /// </summary>
        /// <param name="epid">标识ID</param>
        /// <returns></returns>
        public async Task<BangumiDetail> GetBangumiDetailAsync(int epid, bool isEp = false)
        {
            string key = isEp ? "ep_id" : "season_id";
            string url = Api._apiBase + "/pgc/view/web/season?" + key + "=" + epid.ToString();
            string response = await BiliTool.GetTextFromWebAsync(
                url,
                total: true,
                needReferer: true,
                userAgent: WebUserAgent);

            if (string.IsNullOrWhiteSpace(response))
                throw new InvalidOperationException("番剧详情接口没有返回数据。");

            var root = JObject.Parse(response);
            int code = root["code"] == null ? int.MinValue : root["code"].Value<int>();
            if (code != 0 || root["result"] == null)
            {
                string message = root["message"]?.Value<string>() ?? "未知接口错误";
                throw new InvalidOperationException($"番剧详情获取失败（{code}）：{message}");
            }

            return root["result"].ToObject<BangumiDetail>();
        }
        /// <summary>
        /// 检查用户是否投币
        /// </summary>
        /// <param name="epid">标识ID</param>
        /// <returns></returns>
        public async Task<bool> CheckUserCoinAsync(int epid)
        {
            var param = new Dictionary<string, string>();
            param.Add("ep_id", epid.ToString());
            string url = BiliTool.UrlContact(Api.ANIME_CHECK_COIN, param, true);
            try
            {
                var num = await BiliTool.GetTextFromWebAsync(url, false, "result.number");
                return Convert.ToInt32(num) > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }
        /// <summary>
        /// 追番/追剧
        /// </summary>
        /// <param name="epid">标识ID</param>
        /// <returns></returns>
        public async Task<bool> FollowBangumiAsync(int epid)
        {
            var param = new Dictionary<string, string>();
            param.Add("season_id", epid.ToString());
            string data = BiliTool.UrlContact("", param, true);
            string content = await BiliTool.PostContentToWebAsync(Api.ANIME_FOLLOW, data);
            if (!string.IsNullOrEmpty(content))
            {
                var jobj = JObject.Parse(content);
                return jobj["message"].ToString() == "success";
            }
            return false;
        }
        /// <summary>
        /// 取消追番/追剧
        /// </summary>
        /// <param name="epid">标识ID</param>
        /// <returns></returns>
        public async Task<bool> UnfollowBangumiAsync(int epid)
        {
            var param = new Dictionary<string, string>();
            param.Add("season_id", epid.ToString());
            string data = BiliTool.UrlContact("", param, true);
            string content = await BiliTool.PostContentToWebAsync(Api.ANIME_UNFOLLOW, data);
            if (!string.IsNullOrEmpty(content))
            {
                var jobj = JObject.Parse(content);
                return jobj["message"].ToString() == "success";
            }
            return false;
        }

        /// <summary>
        /// 获取番剧播放信息
        /// </summary>
        /// <param name="aid">番剧类型标识</param>
        /// <param name="cid">视频分Pid</param>
        /// <param name="qn">分辨率ID</param>
        /// <returns></returns>
        public async Task<VideoPlayBase> GetBangumiPlayAsync(int type, long cid, int episodeId, int qn = 64)
        {
            var parameters = new List<string>
            {
                "qn=" + qn.ToString(),
                "fnver=0",
                "fnval=12240",
                "fourk=1"
            };

            if (episodeId > 0)
                parameters.Add("ep_id=" + episodeId.ToString());
            else if (cid > 0)
                parameters.Add("cid=" + cid.ToString());
            else
                throw new InvalidOperationException("番剧分集 ep_id/cid 无效。");

            string url = Api._apiBase + "/pgc/player/web/v2/playurl?" + string.Join("&", parameters);
            string response = await BiliTool.GetTextFromWebAsync(
                url,
                total: true,
                needReferer: true,
                userAgent: WebUserAgent);

            if (string.IsNullOrWhiteSpace(response))
                throw new InvalidOperationException("番剧播放接口没有返回数据。");

            var root = JObject.Parse(response);
            int code = root["code"] == null ? int.MinValue : root["code"].Value<int>();
            JToken result = root["result"] ?? root["data"];
            if (code != 0 || result == null)
            {
                string message = root["message"]?.Value<string>() ?? "未知接口错误";
                throw new InvalidOperationException($"番剧播放地址获取失败（{code}）：{message}");
            }

            if (result["dash"] != null)
                return result.ToObject<VideoPlayDash>();
            if (result["durl"] != null)
                return result.ToObject<VideoPlayFlv>();

            throw new InvalidOperationException("番剧播放接口未返回 DASH 或 FLV 播放源。");
        }

        public Task<VideoPlayBase> GetBangumiPlayAsync(int type, int cid, int qn = 64)
        {
            return GetBangumiPlayAsync(type, (long)cid, 0, qn);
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
                                        <SegmentBase indexRange=""{video.SegmentBase.indexRange}"">
                                          <Initialization range=""{video.SegmentBase.Initialization}"" />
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
                                        <SegmentBase indexRange=""{audio.SegmentBase.indexRange}"">
                                          <Initialization range=""{audio.SegmentBase.Initialization}"" />
                                        </SegmentBase>
                                      </Representation>
                                    </AdaptationSet>");
                var stream = new MemoryStream(Encoding.UTF8.GetBytes(mpdStr)).AsInputStream();
                var soure = await AdaptiveMediaSource.CreateFromStreamAsync(stream, new Uri(video.baseUrl), "application/dash+xml", httpClient);
                var s = soure.Status;
                soure.MediaSource.DownloadRequested += (sender, args) =>
                {
                    if (args.ResourceContentType == "audio/mp4" && audio!=null)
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
        /// 添加观看视频的历史记录
        /// </summary>
        /// <param name="aid">视频ID</param>
        /// <returns></returns>
        public async Task AddVideoHistoryAsync(long aid, long cid, int epid, int seconds = 0, int sid = 0)
        {
            var param = new Dictionary<string, string>();
            param.Add("aid", aid.ToString());
            param.Add("cid", cid.ToString());
            param.Add("sid", sid.ToString());
            param.Add("epid", epid.ToString());
            param.Add("progress", seconds.ToString());
            param.Add("realtime", seconds.ToString());
            param.Add("type", "4");
            var data = BiliTool.UrlContact("", param, true);
            await BiliTool.PostContentToWebAsync(Api.VIDEO_ADD_WATCH, data);
        }
        /// <summary>
        /// 获取动漫索引限制条件
        /// </summary>
        /// <param name="type">分区类型</param>
        /// <returns></returns>
        public async Task<IndexCondition> GetBangumiIndexConditionAsync(int type)
        {
            var param = new Dictionary<string, string>();
            param.Add("season_type", type.ToString());
            param.Add("type", "0");
            string url = BiliTool.UrlContact(Api.ANIME_INDEX_CONDITION, param, true);
            var result = await BiliTool.ConvertEntityFromWebAsync<IndexCondition>(url);
            return result;
        }
        /// <summary>
        /// 获取动漫索引筛查结果
        /// </summary>
        /// <param name="page">页码</param>
        /// <param name="type">分区类型</param>
        /// <param name="conditions">限制条件</param>
        /// <returns></returns>
        public async Task<Tuple<bool,List<AnimeIndexResult>>> GetBangumiIndexResultsAsync(int page,int type,List<KeyValueModel> conditions)
        {
            var param = new Dictionary<string, string>();
            foreach (var item in conditions)
            {
                param.Add(item.Key, item.Value);
            }
            param.Add("type", "0");
            param.Add("page", page.ToString());
            param.Add("season_type", type.ToString());
            param.Add("pagesize", "21");
            string url = BiliTool.UrlContact(Api.ANIME_INDEX_RESULT, param, true);
            var response = await BiliTool.GetTextFromWebAsync(url);
            try
            {
                if (!string.IsNullOrEmpty(response))
                {
                    var jobj = JObject.Parse(response);
                    bool hasNext = jobj["has_next"].ToString() == "1";
                    var data = JsonConvert.DeserializeObject<List<AnimeIndexResult>>(jobj["list"].ToString());
                    return new Tuple<bool, List<AnimeIndexResult>>(hasNext, data);
                }
            }
            catch (Exception)
            {
            }
           
            return null;
        }

        /// <summary>
        /// 获取动漫时间线
        /// </summary>
        /// <param name="type">区块类型，番剧：2，国创：3</param>
        /// <returns></returns>
        public async Task<List<Timeline>> GetTimelineAsync(int type)
        {
            var param = new Dictionary<string, string>();
            param.Add("type", type.ToString());
            param.Add("filter_type", "0");
            string url = BiliTool.UrlContact(Api.ANIME_TIMELINE, param, true);
            var data = await BiliTool.ConvertEntityFromWebAsync<List<Timeline>>(url, "result.data");
            return data;
        }
        /// <summary>
        /// 不喜欢某番剧
        /// </summary>
        /// <param name="arg">参数</param>
        /// <returns></returns>
        public async Task<bool> DislikeRecommendVideoAsync(string bangumiId)
        {
            var param = new Dictionary<string, string>();
            param.Add("id", bangumiId);
            param.Add("goto", "bangumi");
            param.Add("reason_id", "1");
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
        /// 转发动漫/电影/电视剧等
        /// </summary>
        /// <param name="content">转发内容</param>
        /// <param name="videoId">视频ID</param>
        /// <param name="atIds">At的人</param>
        /// <param name="typeName">番剧：4097,影视:4098,电视剧:4099,国创:4100</param>
        /// <returns></returns>
        public async Task<bool> RepostBangumiAsync(string content, int epId, string typeName, List<RepostLocation> atIds)
        {
            var param = new Dictionary<string, string>();
            string type = "";
            switch (typeName)
            {
                case "番剧":
                    type = "4097";
                    break;
                case "影视":
                    type = "4098";
                    break;
                case "电视剧":
                case "综艺":
                    type = "4099";
                    break;
                case "国创":
                    type = "4100";
                    break;
                case "纪录片":
                    type = "4101";
                    break;
                default:
                    type = "4097";
                    break;
            }
            param.Add("content", Uri.EscapeDataString(content));
            param.Add("at_uids", string.Join(',', atIds.Select(p => p.data)));
            param.Add("ctrl", Uri.EscapeDataString(JsonConvert.SerializeObject(atIds)));
            param.Add("share_uid", BiliTool.mid.ToString());
            param.Add("rid", epId.ToString());
            param.Add("type", type);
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
