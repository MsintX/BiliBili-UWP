using BiliBili_Lib.Models.BiliBili;
using BiliBili_Lib.Models.Others;
using BiliBili_Lib.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BiliBili_Lib.Service
{
    public class TopicService
    {
        /// <summary>
        /// 获取话题动态
        /// </summary>
        /// <param name="topicId">话题ID</param>
        /// <param name="topicName">话题名</param>
        /// <param name="offset">偏移值，初次不需要，每次请求会返回下一次请求的偏移值</param>
        /// <returns>Item1:下次偏移值;Item2:视频列表</returns>
        public async Task<Tuple<string, List<Topic>>> GetTopicAsync(int topicId, string topicName, string offset = "")
        {
            var param = new Dictionary<string, string>();
            param.Add("topic_id", topicId.ToString());
            param.Add("topic_name", Uri.EscapeDataString(topicName));
            //param.Add("video_meta", "qn:32,fnval:16,fnver:0,fourk:1");
            if (!string.IsNullOrEmpty(offset))
                param.Add("offset", offset);
            string url = BiliTool.UrlContact(Api.TOPIC_COMPLEX, param, true);
            var data = await BiliTool.GetTextFromWebAsync(url);
            if (!string.IsNullOrEmpty(data))
            {
                var jobj = JObject.Parse(data);
                string nextOffset = jobj["offset"].ToString();
                var topics = JsonConvert.DeserializeObject<List<Topic>>(jobj["cards"].ToString());
                topics.RemoveAll(p => p == null || p.card == null || p.card.Length < 10 || p.desc.status != 1);
                return new Tuple<string, List<Topic>>(nextOffset, topics);
            }
            return null;
        }
        /// <summary>
        /// 获取新动态
        /// </summary>
        /// <returns>动态响应</returns>
        private string _dynamicUpdateBaseline = "";

        public async Task<NewDynamicResponse> GetNewDynamicAsync(string lastSeemId = "0")
        {
            var parameters = new List<string> { "type=all", "platform=web", "timezone_offset=-480" };
            if (!string.IsNullOrWhiteSpace(lastSeemId) && lastSeemId != "0")
                parameters.Add("update_baseline=" + Uri.EscapeDataString(lastSeemId));

            string url = Api._apiBase + "/x/polymer/web-dynamic/v1/feed/all?" + string.Join("&", parameters);
            var response = await GetWebDynamicFeedAsync(url);
            if (response != null && !string.IsNullOrWhiteSpace(response.max_dynamic_id))
                AppTool.WriteLocalSetting(Enums.Settings.LastSeemDynamicId, response.max_dynamic_id);
            return response;
        }

        public async Task<int> GetUnreadDynamicCountAsync()
        {
            string url = Api._apiBase + "/x/polymer/web-dynamic/v1/feed/all?type=all&platform=web&timezone_offset=-480";
            var response = await GetWebDynamicFeedAsync(url);
            return response?.new_num ?? 0;
        }

        private async Task<NewDynamicResponse> GetWebDynamicFeedAsync(string url)
        {
            string requestError = null;
            string response = await BiliTool.GetTextFromWebAsync(
                url,
                total: true,
                needReferer: true,
                errorCallback: error => requestError = error,
                userAgent: "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");

            if (string.IsNullOrWhiteSpace(response))
                throw new InvalidOperationException("获取动态失败。" + (requestError ?? "服务器没有返回响应内容。"));

            JObject root;
            try
            {
                root = JObject.Parse(response);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("动态接口返回了无法识别的数据。" + Environment.NewLine + response, ex);
            }

            int code = root["code"] == null ? int.MinValue : root["code"].Value<int>();
            if (code != 0)
            {
                string message = root["message"]?.Value<string>() ?? "未知接口错误";
                throw new InvalidOperationException("获取动态失败（" + code.ToString() + "）：" + message
                    + Environment.NewLine + "服务器响应：" + response);
            }

            var data = root["data"];
            if (data == null)
                throw new InvalidOperationException("动态接口响应缺少 data 字段。" + Environment.NewLine + response);

            _dynamicUpdateBaseline = data["update_baseline"]?.Value<string>() ?? _dynamicUpdateBaseline;
            var cards = new List<Topic>();
            var items = data["items"] as JArray;
            if (items != null)
            {
                foreach (var item in items)
                {
                    var topic = ConvertWebDynamicToTopic(item);
                    if (topic != null)
                        cards.Add(topic);
                }
            }

            return new NewDynamicResponse
            {
                cards = cards,
                history_offset = data["offset"]?.Value<string>() ?? "",
                max_dynamic_id = _dynamicUpdateBaseline,
                new_num = data["update_num"]?.Value<int>() ?? 0
            };
        }

        private Topic ConvertWebDynamicToTopic(JToken item)
        {
            var itemObject = item as JObject;
            if (itemObject == null)
                return null;

            var modules = itemObject["modules"] as JObject;
            if (modules == null)
                return null;

            var author = modules["module_author"] as JObject;
            var dynamic = modules["module_dynamic"] as JObject;
            if (author == null || dynamic == null)
                return null;

            long uid = ReadInt64(author["mid"]);
            string name = author["name"]?.Value<string>() ?? "";
            string face = author["face"]?.Value<string>() ?? "";
            long timestampValue = ReadInt64(author["pub_ts"]);
            int timestamp = timestampValue > int.MaxValue ? int.MaxValue : (int)timestampValue;
            string dynamicId = item["id_str"]?.Value<string>() ?? item["id"]?.ToString() ?? "";
            JToken descriptionToken = GetChild(dynamic["desc"], "text") ?? dynamic["desc"];
            string description = descriptionToken == null ? "" : descriptionToken.ToString();
            string dynamicType = itemObject["type"]?.Value<string>() ?? "";
            var major = GetChild(dynamic, "major") as JObject;
            var stats = GetChild(modules, "module_stat") as JObject;
            int like = ReadInt32(GetChild(GetChild(stats, "like"), "count"));
            int reply = ReadInt32(GetChild(GetChild(stats, "comment"), "count"));
            int repost = ReadInt32(GetChild(GetChild(stats, "forward"), "count"));
            int view = ReadInt32(GetChild(GetChild(GetChild(major, "archive"), "stat"), "play"));
            int type = 4;
            string card;

            JObject owner = new JObject
            {
                ["mid"] = uid,
                ["name"] = name,
                ["face"] = face
            };

            if (dynamicType == "DYNAMIC_TYPE_AV" || GetChild(major, "archive") != null)
            {
                type = 8;
                var archive = GetChild(major, "archive");
                var video = new JObject
                {
                    ["aid"] = GetChild(archive, "aid")?.DeepClone() ?? new JValue(0),
                    ["bvid"] = GetChild(archive, "bvid")?.DeepClone() ?? new JValue(""),
                    ["cid"] = GetChild(archive, "cid")?.DeepClone() ?? new JValue(0),
                    ["title"] = GetChild(archive, "title")?.DeepClone() ?? new JValue(""),
                    ["pic"] = GetChild(archive, "cover")?.DeepClone() ?? new JValue(""),
                    ["desc"] = GetChild(archive, "desc")?.DeepClone() ?? new JValue(""),
                    ["dynamic"] = description,
                    ["duration"] = ParseDuration(GetChild(archive, "duration") ?? GetChild(archive, "duration_text")),
                    ["owner"] = owner,
                    ["stat"] = new JObject { ["reply"] = reply, ["view"] = view }
                };
                card = video.ToString(Formatting.None);
            }
            else if (dynamicType == "DYNAMIC_TYPE_DRAW" || GetChild(major, "draw") != null)
            {
                type = 2;
                var pictures = new JArray();
                foreach (var picture in GetChild(GetChild(major, "draw"), "items") as JArray ?? new JArray())
                {
                    pictures.Add(new JObject
                    {
                        ["img_src"] = GetChild(picture, "src")?.DeepClone() ?? new JValue(""),
                        ["img_width"] = GetChild(picture, "width")?.DeepClone() ?? new JValue(0),
                        ["img_height"] = GetChild(picture, "height")?.DeepClone() ?? new JValue(0)
                    });
                }

                card = new JObject
                {
                    ["item"] = new JObject
                    {
                        ["description"] = description,
                        ["pictures"] = pictures,
                        ["pictures_count"] = pictures.Count,
                        ["reply"] = reply
                    }
                }.ToString(Formatting.None);
            }
            else if (dynamicType == "DYNAMIC_TYPE_PGC" || GetChild(major, "pgc") != null)
            {
                type = 512;
                var pgc = GetChild(major, "pgc");
                long episodeId = ReadInt64(GetChild(pgc, "epid") ?? GetChild(pgc, "episode_id") ?? GetChild(pgc, "ep_id"));
                long seasonId = ReadInt64(GetChild(pgc, "season_id"));
                string pgcTitle = GetChild(pgc, "title")?.Value<string>() ?? "";
                string pgcCover = GetChild(pgc, "cover")?.Value<string>() ?? "";
                card = new JObject
                {
                    ["aid"] = GetChild(pgc, "aid")?.DeepClone() ?? new JValue(0),
                    ["cid"] = GetChild(pgc, "cid")?.DeepClone() ?? new JValue(0),
                    ["cover"] = pgcCover,
                    ["episode_id"] = episodeId,
                    ["index_title"] = GetChild(pgc, "index")?.Value<string>() ?? GetChild(pgc, "title")?.Value<string>() ?? "",
                    ["show_title"] = GetChild(pgc, "index")?.Value<string>() ?? pgcTitle,
                    ["url"] = episodeId > 0
                        ? "https://www.bilibili.com/bangumi/play/ep" + episodeId.ToString()
                        : "https://www.bilibili.com/bangumi/play/ss" + seasonId.ToString(),
                    ["season"] = new JObject
                    {
                        ["cover"] = pgcCover,
                        ["square_cover"] = pgcCover,
                        ["season_id"] = seasonId,
                        ["title"] = pgcTitle
                    },
                    ["stat"] = new JObject { ["reply"] = reply }
                }.ToString(Formatting.None);
            }
            else if (dynamicType == "DYNAMIC_TYPE_FORWARD" || itemObject["orig"] is JObject)
            {
                type = 1;
                var origin = itemObject["orig"] as JObject;
                var originTopic = origin == null ? null : ConvertWebDynamicToTopic(origin);
                int originType = originTopic?.desc?.type ?? 4;
                string originCard = originTopic?.card;
                var originAuthor = GetChild(GetChild(origin, "modules"), "module_author");

                if (string.IsNullOrWhiteSpace(originCard))
                {
                    var originDynamic = GetChild(GetChild(GetChild(origin, "modules"), "module_dynamic"), "desc");
                    string originText = (GetChild(originDynamic, "text") ?? originDynamic)?.ToString() ?? "";
                    originCard = new JObject
                    {
                        ["item"] = new JObject
                        {
                            ["uid"] = ReadInt32(GetChild(originAuthor, "mid")),
                            ["content"] = originText,
                            ["timestamp"] = ReadInt32(GetChild(originAuthor, "pub_ts")),
                            ["reply"] = 0
                        }
                    }.ToString(Formatting.None);
                }

                long originUid = ReadInt64(GetChild(originAuthor, "mid"));
                var originUser = new JObject
                {
                    ["info"] = new JObject
                    {
                        ["uid"] = originUid,
                        ["uname"] = GetChild(originAuthor, "name")?.Value<string>() ?? "",
                        ["face"] = GetChild(originAuthor, "face")?.Value<string>() ?? ""
                    }
                };

                card = new JObject
                {
                    ["user"] = owner,
                    ["item"] = new JObject
                    {
                        ["rp_id"] = 0,
                        ["uid"] = uid,
                        ["content"] = description,
                        ["timestamp"] = timestamp,
                        ["reply"] = reply,
                        ["orig_type"] = originType
                    },
                    ["origin"] = originCard ?? new JObject().ToString(Formatting.None),
                    ["origin_user"] = originUser
                }.ToString(Formatting.None);
            }
            else
            {
                card = new JObject
                {
                    ["item"] = new JObject
                    {
                        ["uid"] = uid,
                        ["content"] = description,
                        ["timestamp"] = timestamp,
                        ["reply"] = reply
                    }
                }.ToString(Formatting.None);
            }

            var topic = new Topic
            {
                desc = new TopicDescription
                {
                    uid = uid,
                    type = type,
                    rid = GetChild(GetChild(itemObject, "basic"), "rid_str")?.Value<string>() ?? GetChild(GetChild(itemObject, "basic"), "comment_id_str")?.Value<string>() ?? dynamicId,
                    view = view,
                    repost = repost,
                    like = like,
                    comment = reply,
                    dynamic_id = dynamicId,
                    timestamp = timestamp,
                    user_profile = new UserProfile
                    {
                        info = new SlimUserInfo { uid = uid, uname = name, face = face }
                    },
                    status = 1,
                    rid_str = GetChild(GetChild(itemObject, "basic"), "rid_str")?.Value<string>() ?? ""
                },
                card = card,
                display = new TopicDisplay
                {
                    usr_action_txt = GetChild(author, "pub_action")?.Value<string>() ?? "",
                    relation = new Relation()
                }
            };

            return topic;
        }
        private static JToken GetChild(JToken token, string propertyName)
        {
            var obj = token as JObject;
            return obj == null ? null : obj[propertyName];
        }

        private static long ReadInt64(JToken token)
        {
            if (token == null)
                return 0;
            long value;
            return long.TryParse(token.ToString(), out value) ? value : 0;
        }

        private static int ReadInt32(JToken token)
        {
            long value = ReadInt64(token);
            if (value > int.MaxValue)
                return int.MaxValue;
            if (value < int.MinValue)
                return int.MinValue;
            return (int)value;
        }

        private static int ParseDuration(JToken token)
        {
            if (token == null)
                return 0;

            int seconds;
            if (int.TryParse(token.ToString(), out seconds))
                return seconds;

            TimeSpan duration;
            return TimeSpan.TryParse(token.ToString(), out duration)
                ? (int)Math.Max(0, duration.TotalSeconds)
                : 0;
        }

        /// <summary>
        /// 获取历史动态
        /// </summary>
        /// <param name="offset">偏移值，初次不需要，每次请求会返回下一次请求的偏移值</param>
        /// <returns>Item1:下次偏移值;Item2:动态列表</returns>
        public async Task<Tuple<string, List<Topic>>> GetHistoryDynamicAsync(string offset)
        {
            var parameters = new List<string>
            {
                "type=all",
                "platform=web",
                "timezone_offset=-480",
                "offset=" + Uri.EscapeDataString(offset ?? "")
            };
            if (!string.IsNullOrWhiteSpace(_dynamicUpdateBaseline))
                parameters.Add("update_baseline=" + Uri.EscapeDataString(_dynamicUpdateBaseline));

            string url = Api._apiBase + "/x/polymer/web-dynamic/v1/feed/all?" + string.Join("&", parameters);
            var data = await GetWebDynamicFeedAsync(url);
            if (data == null)
                return null;
            return new Tuple<string, List<Topic>>(data.history_offset, data.cards ?? new List<Topic>());
        }
        /// <summary>
        /// 设置动态点赞状态
        /// </summary>
        /// <param name="isLike">是否点赞</param>
        /// <param name="dynamicId">动态ID</param>
        /// <param name="rid">动态里的参数</param>
        /// <param name="uid">用户ID</param>
        /// <returns></returns>
        public async Task<bool> SetDynamicLikeStatus(bool isLike, string dynamicId, string rid, string uid)
        {
            if (string.IsNullOrEmpty(uid) || string.IsNullOrEmpty(dynamicId) || string.IsNullOrEmpty(rid))
                return false;
            var param = new Dictionary<string, string>();
            param.Add("dynamic_id", dynamicId);
            param.Add("rid", rid);
            param.Add("uid", uid);
            param.Add("up", isLike ? "1" : "2");
            var data = BiliTool.UrlContact("", param, true);
            var response = await BiliTool.PostContentToWebAsync(Api.DYNAMIC_LIKE, data);
            if (!string.IsNullOrEmpty(response))
            {
                var jobj = JObject.Parse(response);
                if (jobj["code"].ToString() == "0")
                    return true;
            }
            return false;
        }
        /// <summary>
        /// 获取用户空间历史动态
        /// </summary>
        /// <param name="uid">要查看的用户ID</param>
        /// <param name="page">页码</param>
        /// <param name="offset_id">偏移值，初次不需要，每次请求会返回下一次请求的偏移值</param>
        /// <returns>Item1:下次偏移值;Item2:动态列表</returns>
        public async Task<Tuple<string, List<Topic>>> GetUserSpaceDynamicAsync(long uid, int page = 1, string offset_id = "0")
        {
            var param = new Dictionary<string, string>();
            param.Add("host_uid", uid.ToString());
            param.Add("qn", "32");
            if (!string.IsNullOrEmpty(BiliTool.mid))
                param.Add("visitor_uid", BiliTool.mid);
            param.Add("offset_dynamic_id", offset_id);
            param.Add("page", page.ToString());
            string url = BiliTool.UrlContact(Api.DYNAMIC_USER_HISTORY, param, true);
            var data = await BiliTool.GetTextFromWebAsync(url);
            if (!string.IsNullOrEmpty(data))
            {
                try
                {
                    var jobj = JObject.Parse(data);
                    string nextOffset = jobj["next_offset"].ToString();
                    var topics = JsonConvert.DeserializeObject<List<Topic>>(jobj["cards"].ToString());
                    topics.RemoveAll(p => p == null || p.card == null || p.card.Length < 10 || p.desc.status != 1);
                    return new Tuple<string, List<Topic>>(nextOffset, topics);
                }
                catch (Exception)
                {
                }
            }
            return null;
        }
        /// <summary>
        /// 转发动态
        /// </summary>
        /// <param name="content">附加内容</param>
        /// <param name="dynamicId">被转发动态ID</param>
        /// <param name="rid">被转发动态评论ID</param>
        /// <param name="type">被转发动态类型</param>
        /// <param name="atIds">at的人</param>
        /// <returns></returns>
        public async Task<bool> RepostDynamicAsync(string content, string dynamicId,string rid,int type,List<RepostLocation> atIds)
        {
            if (atIds == null)
                atIds = new List<RepostLocation>();
            var param = new Dictionary<string, string>();
            param.Add("content", Uri.EscapeDataString(content));
            param.Add("at_uids", string.Join(',', atIds.Select(p=>p.data)));
            param.Add("ctrl", Uri.EscapeDataString(JsonConvert.SerializeObject(atIds)));
            param.Add("dynamic_id", dynamicId);
            param.Add("rid", rid);
            param.Add("repost_code", "10000");
            param.Add("sync_comment", "0");
            param.Add("spec_type", "0");
            param.Add("type", type.ToString());
            param.Add("uid", BiliTool.mid.ToString());
            param.Add("extension", Uri.EscapeDataString("{\"emoji_type\":1}"));
            param.Add("statistics", Uri.EscapeDataString("{\"appId\":1,\"version\":\"5.56.1\",\"abtest\":\"\",\"platform\":1}"));
            var req = BiliTool.UrlContact("", param, true);
            var response = await BiliTool.PostContentToWebAsync(Api.DYNAMIC_REPOST, req);
            if (!string.IsNullOrEmpty(response))
            {
                var jobj = JObject.Parse(response);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }
        
    }
}
