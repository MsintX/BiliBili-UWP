using BiliBili_Lib.Enums;
using BiliBili_Lib.Models;
using BiliBili_Lib.Models.BiliBili;
using BiliBili_Lib.Models.BiliBili.Account;
using BiliBili_Lib.Models.BiliBili.Favorites;
using BiliBili_Lib.Models.BiliBili.Feedback;
using BiliBili_Lib.Models.BiliBili.Video;
using BiliBili_Lib.Models.BiliBili.Anime;
using BiliBili_Lib.Models.Others;
using BiliBili_Lib.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Security.Cryptography.Core;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Media.Imaging;

namespace BiliBili_Lib.Service
{
    public class AccountService
    {
        public string _accessToken;
        private string _refreshToken;
        private string _userId;
        public int _expiry;
        private const string WebUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
        private long _historyMax = 0;
        private long _historyViewAt = 0;
        private string _historyBusiness = "archive";

        public Me Me;
        public AccountService(TokenPackage p)
        {
            InitToken(p);
        }
        public event EventHandler<TokenPackage> TokenChanged;
        private async Task<JObject> GetWebApiObjectAsync(string url, string operation)
        {
            string responseError = null;
            string response = await BiliTool.GetTextFromWebAsync(
                url,
                total: true,
                needReferer: true,
                errorCallback: error => responseError = error,
                userAgent: WebUserAgent);

            if (string.IsNullOrWhiteSpace(response))
            {
                string details = string.IsNullOrWhiteSpace(responseError) ? "服务器没有返回响应内容。" : responseError;
                throw new InvalidOperationException(operation + "失败。" + Environment.NewLine + details);
            }

            JObject root;
            try
            {
                root = JObject.Parse(response);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(operation + "失败：服务器响应不是有效 JSON。" + Environment.NewLine + response, ex);
            }

            int code = root["code"] == null ? int.MinValue : root["code"].Value<int>();
            if (code != 0)
            {
                string message = root["message"]?.Value<string>()
                    ?? root["msg"]?.Value<string>()
                    ?? "未知接口错误";
                throw new InvalidOperationException(operation + "失败（" + code.ToString() + "）：" + message
                    + Environment.NewLine + "请求地址：" + url
                    + Environment.NewLine + "服务器响应：" + response);
            }

            return root;
        }

        private void InitToken(TokenPackage p)
        {
            BiliTool._accessToken = _accessToken = p.AccessToken;
            _refreshToken = p.RefreshToken;
            _expiry = Convert.ToInt32(p.Expiry);
        }
        /// <summary>
        /// 申请 TV 端扫码登录二维码
        /// </summary>
        public async Task<TVQRCodeInfo> CreateTVQRCodeAsync()
        {
            string param = $"appkey={BiliTool.AndroidKey.Appkey}&local_id=0&ts={AppTool.GetNowSeconds()}";
            param += "&sign=" + BiliTool.GetSign(param);
            string response = await BiliTool.PostContentToWebAsync(Api.PASSPORT_TV_QRCODE_AUTH_CODE, param);
            if (string.IsNullOrEmpty(response))
                throw new Exception("申请登录二维码失败：服务器没有返回数据");

            var obj = JObject.Parse(response);
            if (Convert.ToInt32(obj["code"]) != 0)
                throw new Exception("申请登录二维码失败：" + (string)obj["message"]);

            return new TVQRCodeInfo
            {
                Url = (string)obj["data"]?["url"],
                AuthCode = (string)obj["data"]?["auth_code"]
            };
        }

        /// <summary>
        /// 轮询 TV 端扫码登录状态
        /// </summary>
        public async Task<TVQRCodePollResult> PollTVQRCodeAsync(string authCode)
        {
            string param = $"appkey={BiliTool.AndroidKey.Appkey}&auth_code={Uri.EscapeDataString(authCode)}&local_id=0&ts={AppTool.GetNowSeconds()}";
            param += "&sign=" + BiliTool.GetSign(param);
            string response = await BiliTool.PostContentToWebAsync(Api.PASSPORT_TV_QRCODE_POLL, param);
            if (string.IsNullOrEmpty(response))
                throw new Exception("查询扫码状态失败：服务器没有返回数据");

            var obj = JObject.Parse(response);
            var result = new TVQRCodePollResult
            {
                Code = Convert.ToInt32(obj["code"]),
                Message = (string)obj["message"]
            };

            if (result.Code == 0 && obj["data"] != null)
            {
                result.AccessToken = (string)obj["data"]["access_token"];
                result.RefreshToken = (string)obj["data"]["refresh_token"];
                result.ExpiresIn = Convert.ToInt32(obj["data"]["expires_in"]);
            }
            return result;
        }

        /// <summary>
        /// 获取验证码
        /// </summary>
        /// <returns></returns>
        public async Task<BitmapImage> GetCaptchaAsync()
        {
            var stream = await BiliTool.GetStreamFromWebAsync($"{Api.PASSPORT_CAPTCHA}?ts=${AppTool.GetNowSeconds()}");
            if (stream != null)
            {
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
                return bitmap;
            }
            return new BitmapImage(new Uri("ms-appx:///Assets/captcha_refresh.png"));
        }
        /// <summary>
        /// 登录
        /// </summary>
        /// <param name="userName">用户名</param>
        /// <param name="password">密码</param>
        /// <param name="captcha">验证码</param>
        /// <returns></returns>
        public async Task<LoginCallback> LoginAsync(string userName, string password, string captcha = "")
        {
            string param = $"appkey={BiliTool.AndroidKey.Appkey}&build={BiliTool.BuildNumber}&mobi_app=android&password={Uri.EscapeDataString(await EncryptedPasswordAsync(password))}&platform=android&ts={AppTool.GetNowSeconds()}&username={Uri.EscapeDataString(userName)}";
            if (!string.IsNullOrEmpty(captcha))
            {
                param += "&captcha=" + captcha;
            }
            param += "&sign=" + BiliTool.GetSign(param);
            string response = await BiliTool.PostContentToWebAsync(Api.PASSPORT_LOGIN, param);
            var result = new LoginCallback();
            result.Status = LoginResultType.Error;
            if (!string.IsNullOrEmpty(response))
            {
                try
                {
                    var jobj = JObject.Parse(response);
                    int code = Convert.ToInt32(jobj["code"]);
                    if (code == 0)
                    {
                        var data = JsonConvert.DeserializeObject<LoginResult>(jobj["data"].ToString());
                        var package = new TokenPackage(data.token_info.access_token, data.token_info.refresh_token, AppTool.DateToTimeStamp(DateTime.Now.AddSeconds(data.token_info.expires_in)));
                        InitToken(package);
                        TokenChanged?.Invoke(this, package);
                        result.Status = LoginResultType.Success;
                        await SSO();
                    }
                    else if (code == -2100)
                    {
                        result.Status = LoginResultType.NeedValidate;
                        result.Url = jobj["url"].ToString();
                    }
                    else if (code == -105)
                        result.Status = LoginResultType.NeedCaptcha;
                    else if (code == -449)
                        result.Status = LoginResultType.Busy;
                    else
                        result.Status = LoginResultType.Fail;
                }
                catch (Exception)
                {
                    return new LoginCallback { Status = LoginResultType.Fail, Url = "" };
                }
            }
            return result;
        }
        /// <summary>
        /// 加密密码
        /// </summary>
        /// <param name="password">密码</param>
        /// <returns></returns>
        private async Task<string> EncryptedPasswordAsync(string password)
        {
            string base64String;
            try
            {
                string param = BiliTool.UrlContact("").TrimStart('?');
                string content = await BiliTool.PostContentToWebAsync(Api.PASSPORT_KEY_ENCRYPT, param);
                JObject jobj = JObject.Parse(content);
                string str = jobj["data"]["hash"].ToString();
                string str1 = jobj["data"]["key"].ToString();
                string str2 = string.Concat(str, password);
                string str3 = Regex.Match(str1, "BEGIN PUBLIC KEY-----(?<key>[\\s\\S]+)-----END PUBLIC KEY").Groups["key"].Value.Trim();
                byte[] numArray = Convert.FromBase64String(str3);
                AsymmetricKeyAlgorithmProvider asymmetricKeyAlgorithmProvider = AsymmetricKeyAlgorithmProvider.OpenAlgorithm(AsymmetricAlgorithmNames.RsaPkcs1);
                CryptographicKey cryptographicKey = asymmetricKeyAlgorithmProvider.ImportPublicKey(WindowsRuntimeBufferExtensions.AsBuffer(numArray), 0);
                IBuffer buffer = CryptographicEngine.Encrypt(cryptographicKey, WindowsRuntimeBufferExtensions.AsBuffer(Encoding.UTF8.GetBytes(str2)), null);
                base64String = Convert.ToBase64String(WindowsRuntimeBufferExtensions.ToArray(buffer));
            }
            catch (Exception)
            {
                base64String = password;
            }
            return base64String;
        }
        /// <summary>
        /// 登陆成功后设置令牌状态
        /// </summary>
        /// <param name="accessToken">令牌</param>
        /// <param name="mid">用户ID</param>
        /// <returns></returns>
        public async Task<bool> SetLoginStatusAsync(string accessToken, string refreshToken = "", int expiry = 0)
        {
            try
            {
                string refe = string.IsNullOrEmpty(refreshToken) ? accessToken : refreshToken;
                var package = new TokenPackage(accessToken, refe, AppTool.DateToTimeStamp(DateTime.Now.AddSeconds(expiry == 0 ? 7200 : expiry)));
                InitToken(package);
                TokenChanged?.Invoke(this, package);
                await SSO();
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
        /// <summary>
        /// 刷新令牌
        /// </summary>
        /// <returns></returns>
        public async Task<bool> RefreshTokenAsync()
        {
            try
            {
                var param = $"access_token={_accessToken}&refresh_token={_refreshToken}&appkey={BiliTool.AndroidKey.Appkey}&ts={AppTool.GetNowSeconds()}";
                param += "&sign=" + BiliTool.GetSign(param);
                var content = await BiliTool.PostContentToWebAsync(Api.PASSPORT_REFRESH_TOKEN, param);
                var obj = JObject.Parse(content);
                if (Convert.ToInt32(obj["code"]) == 0)
                {
                    var data = JsonConvert.DeserializeObject<TokenInfo>(obj["data"].ToString());
                    var package = new TokenPackage(data.access_token, data.refresh_token, AppTool.DateToTimeStamp(DateTime.Now.AddSeconds(data.expires_in)));
                    InitToken(package);
                    TokenChanged?.Invoke(this, package);
                    await SSO();
                    return true;
                }
                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }
        /// <summary>
        /// 检查令牌状态
        /// </summary>
        /// <returns></returns>
        public async Task<bool> CheckTokenStatusAsync()
        {
            try
            {
                var param = new Dictionary<string, string>();
                param.Add("access_token", _accessToken);
                var url = BiliTool.UrlContact(Api.PASSPORT_CHECK_TOKEN, param);
                var content = await BiliTool.GetTextFromWebAsync(url, true);
                var obj = JObject.Parse(content);
                if (Convert.ToInt32(obj["code"]) == 0)
                {
                    return true;
                }
            }
            catch (Exception)
            {
            }
            return false;
        }
        /// <summary>
        /// Cookie转化处理
        /// </summary>
        /// <returns></returns>
        public async Task SSO()
        {
            try
            {
                var url = BiliTool.UrlContact(Api.PASSPORT_SSO, hasAccessKey: true);
                await BiliTool.GetTextFromWebAsync(url, true);
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        /// 获取我的个人信息
        /// </summary>
        /// <returns></returns>
        public async Task<Me> GetMeAsync()
        {
            var url = BiliTool.UrlContact(Api.ACCOUNT_MINE, hasAccessKey: true);
            var data = await BiliTool.ConvertEntityFromWebAsync<Me>(url);
            Me = data;
            BiliTool.mid = _userId = data.mid.ToString();
            return data;
        }
        /// <summary>
        /// 关注用户
        /// </summary>
        /// <param name="uid">用户ID</param>
        /// <returns></returns>
        public async Task<bool> FollowUser(long uid)
        {
            var param = new Dictionary<string, string>();
            param.Add("uid", Me.mid.ToString());
            param.Add("follow", uid.ToString());
            var data = BiliTool.UrlContact("", param, true);
            string response = await BiliTool.PostContentToWebAsync(Api.ACCOUNT_FOLLOW_USER, data);
            if (!string.IsNullOrEmpty(response))
            {
                var jobj = JObject.Parse(response);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }
        /// <summary>
        /// 取消关注用户
        /// </summary>
        /// <param name="uid">用户ID</param>
        /// <returns></returns>
        public async Task<bool> UnfollowUser(long uid)
        {
            var param = new Dictionary<string, string>();
            param.Add("uid", Me.mid.ToString());
            param.Add("follow", uid.ToString());
            var data = BiliTool.UrlContact("", param, true);
            string response = await BiliTool.PostContentToWebAsync(Api.ACCOUNT_UNFOLLOW_USER, data);
            if (!string.IsNullOrEmpty(response))
            {
                var jobj = JObject.Parse(response);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }

        /// <summary>
        /// 获取观看的历史记录
        /// </summary>
        /// <param name="page">页码</param>
        /// <returns></returns>
        public async Task<List<VideoDetail>> GetVideoHistoryAsync(int page = 1)
        {
            if (page <= 1)
            {
                _historyMax = 0;
                _historyViewAt = 0;
                _historyBusiness = "";
            }

            string url = Api._apiBase + "/x/web-interface/history/cursor"
                + "?ps=30&type=all"
                + "&max=" + _historyMax.ToString()
                + "&view_at=" + _historyViewAt.ToString();
            if (!string.IsNullOrWhiteSpace(_historyBusiness))
                url += "&business=" + Uri.EscapeDataString(_historyBusiness);

            JObject root = await GetWebApiObjectAsync(url, "观看历史");
            var data = root["data"];
            var cursor = data?["cursor"];
            if (cursor != null)
            {
                _historyMax = cursor["max"]?.Value<long>() ?? _historyMax;
                _historyViewAt = cursor["view_at"]?.Value<long>() ?? _historyViewAt;
                _historyBusiness = cursor["business"]?.Value<string>() ?? "";
            }

            var result = new List<VideoDetail>();
            var list = data?["list"] as JArray;
            if (list == null)
                return result;

            foreach (var entry in list)
            {
                var history = entry?["history"];
                string business = history?["business"]?.Value<string>() ?? "";
                if (history == null || (business != "archive" && business != "pgc"))
                    continue;

                long aid = history["oid"]?.Value<long>() ?? 0;
                long cid = history["cid"]?.Value<long>() ?? 0;
                long episodeId = history["epid"]?.Value<long>() ?? 0;
                if (cid <= 0 || (business == "archive" && aid <= 0) || (business == "pgc" && episodeId <= 0))
                    continue;

                var owner = new VideoOwner
                {
                    mid = entry["author_mid"]?.Value<long>() ?? 0,
                    name = entry["author_name"]?.Value<string>() ?? "",
                    face = entry["author_face"]?.Value<string>() ?? ""
                };

                var detail = new VideoDetail
                {
                    aid = aid,
                    bvid = history["bvid"]?.Value<string>() ?? "",
                    cid = cid,
                    title = entry["title"]?.Value<string>() ?? "",
                    pic = entry["cover"]?.Value<string>() ?? "",
                    duration = entry["duration"]?.Value<int>() ?? 0,
                    owner = owner,
                    stat = new VideoStat(),
                    req_user = new ReqestUser(),
                    pages = new List<VideoPart>
                    {
                        new VideoPart
                        {
                            cid = cid,
                            page = history["page"]?.Value<int>() ?? 1,
                            part = history["part"]?.Value<string>() ?? entry["show_title"]?.Value<string>() ?? ""
                        }
                    },
                    history = new VideoDetail.History
                    {
                        cid = cid,
                        progress = entry["progress"]?.Value<int>() ?? 0
                    }
                };

                if (business == "pgc" && episodeId > 0)
                {
                    string uri = entry["uri"]?.Value<string>() ?? "";
                    var seasonMatch = Regex.Match(uri, @"(?:ss)(\d+)");
                    int seasonId = 0;
                    if (seasonMatch.Success)
                        int.TryParse(seasonMatch.Groups[1].Value, out seasonId);

                    detail.bangumi = new BangumiSlim
                    {
                        ep_id = episodeId > int.MaxValue ? int.MaxValue : (int)episodeId,
                        title = entry["show_title"]?.Value<string>() ?? "",
                        long_title = entry["long_title"]?.Value<string>() ?? "",
                        cover = entry["cover"]?.Value<string>() ?? "",
                        season = new BangumiSlim.Season
                        {
                            season_id = seasonId,
                            title = entry["title"]?.Value<string>() ?? ""
                        }
                    };
                }

                result.Add(detail);
            }

            return result;
        }

        /// <summary>
        /// 清空观看历史记录
        /// </summary>
        /// <returns></returns>
        public async Task<bool> ClearHistoryAsync()
        {
            string url = BiliTool.UrlContact(Api.ACCOUNT_HISTORY_CLEAR, null, true);
            string content = await BiliTool.PostContentToWebAsync(url, "");
            return content != null;
        }
        /// <summary>
        /// 移出稍后再看
        /// </summary>
        /// <param name="aids">视频ID组</param>
        /// <returns></returns>
        public async Task<bool> DeleteHistoryAsync(params long[] aids)
        {
            var param = new Dictionary<string, string>();
            param.Add("aid", string.Join(',', aids));
            var data = BiliTool.UrlContact("", param, true);
            string content = await BiliTool.PostContentToWebAsync(Api.ACCOUNT_HISTORY_DEL, data);
            if (!string.IsNullOrEmpty(content))
            {
                var jobj = JObject.Parse(content);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }

        /// <summary>
        /// 获取我收藏的播单(最多20个)
        /// </summary>
        /// <returns>Item1: 我创建的；Item2: 我收藏的</returns>
        public async Task<Tuple<List<FavoriteItem>, List<FavoriteItem>>> GetMyMainlyFavoritesAsync()
        {
            string uid = string.IsNullOrWhiteSpace(_userId) ? BiliTool.mid : _userId;
            if (string.IsNullOrWhiteSpace(uid) || uid == "0")
                throw new InvalidOperationException("当前账户没有有效的用户 ID。");

            string createdUrl = Api._apiBase + "/x/v3/fav/folder/created/list-all?up_mid="
                + Uri.EscapeDataString(uid) + "&type=2";
            string collectedUrl = Api._apiBase + "/x/v3/fav/folder/collected/list?up_mid="
                + Uri.EscapeDataString(uid) + "&ps=20&pn=1";

            JObject createdRoot = await GetWebApiObjectAsync(createdUrl, "获取我创建的收藏夹");
            JObject collectedRoot = await GetWebApiObjectAsync(collectedUrl, "获取我收藏的收藏夹");

            var created = createdRoot["data"]?["list"]?.ToObject<List<FavoriteItem>>()
                ?? new List<FavoriteItem>();
            var collected = collectedRoot["data"]?["list"]?.ToObject<List<FavoriteItem>>()
                ?? new List<FavoriteItem>();

            return new Tuple<List<FavoriteItem>, List<FavoriteItem>>(created, collected);
        }

        /// <summary>
        /// 获取收藏夹
        /// </summary>
        /// <param name="uid">用户ID</param>
        /// <param name="pn">页码</param>
        /// <returns></returns>
        public async Task<List<FavoriteItem>> GetFavoritesAsync(long uid, int pn = 1)
        {
            string url = Api._apiBase + "/x/v3/fav/folder/created/list-all?up_mid="
                + uid.ToString() + "&type=2";
            JObject root = await GetWebApiObjectAsync(url, "获取收藏夹");
            var list = root["data"]?["list"]?.ToObject<List<FavoriteItem>>() ?? new List<FavoriteItem>();
            return list.Skip(Math.Max(0, pn - 1) * 20).Take(20).ToList();
        }
        /// <summary>
        /// 获取收集列表
        /// </summary>
        /// <param name="uid">用户ID</param>
        /// <param name="pn">页码</param>
        /// <returns></returns>
        public async Task<List<FavoriteItem>> GetCollectListAsync(long uid, int pn = 1)
        {
            string url = Api._apiBase + "/x/v3/fav/folder/collected/list?up_mid="
                + uid.ToString() + "&ps=20&pn=" + pn.ToString();
            JObject root = await GetWebApiObjectAsync(url, "获取收藏的收藏夹");
            return root["data"]?["list"]?.ToObject<List<FavoriteItem>>() ?? new List<FavoriteItem>();
        }

        /// <summary>
        /// 获取我正在追的动漫
        /// </summary>
        /// <returns></returns>
        public async Task<Tuple<int, List<FavoriteAnime>>> GetMyFavoriteAnimeAsync(int page = 1)
        {
            string uid = string.IsNullOrWhiteSpace(_userId) ? BiliTool.mid : _userId;
            string url = Api._apiBase + "/x/space/bangumi/follow/list?vmid="
                + Uri.EscapeDataString(uid) + "&pn=" + page.ToString() + "&ps=20&type=1&follow_status=0";
            JObject root = await GetWebApiObjectAsync(url, "获取我的追番");
            var data = root["data"];
            var list = data?["list"]?.ToObject<List<FavoriteAnime>>() ?? new List<FavoriteAnime>();
            int total = data?["total"]?.Value<int>() ?? list.Count;
            return new Tuple<int, List<FavoriteAnime>>(total, list);
        }

        /// <summary>
        /// 获取我正在追的影视剧
        /// </summary>
        /// <returns></returns>
        public async Task<Tuple<int, List<FavoriteAnime>>> GetMyFavoriteCinemaAsync(int page = 1)
        {
            string uid = string.IsNullOrWhiteSpace(_userId) ? BiliTool.mid : _userId;
            string url = Api._apiBase + "/x/space/bangumi/follow/list?vmid="
                + Uri.EscapeDataString(uid) + "&pn=" + page.ToString() + "&ps=20&type=2&follow_status=0";
            JObject root = await GetWebApiObjectAsync(url, "获取我的追剧");
            var data = root["data"];
            var list = data?["list"]?.ToObject<List<FavoriteAnime>>() ?? new List<FavoriteAnime>();
            int total = data?["total"]?.Value<int>() ?? list.Count;
            return new Tuple<int, List<FavoriteAnime>>(total, list);
        }

        /// <summary>
        /// 获取收藏夹的视频索引
        /// </summary>
        /// <param name="id">收藏夹Id</param>
        /// <returns></returns>
        public async Task<List<FavoriteId>> GetFavoriteIdsAsync(long id)
        {
            string url = Api._apiBase + "/x/v3/fav/resource/ids?media_id=" + id.ToString() + "&platform=web";
            JObject root = await GetWebApiObjectAsync(url, "获取收藏夹内容索引");
            return root["data"]?.ToObject<List<FavoriteId>>() ?? new List<FavoriteId>();
        }

        /// <summary>
        /// 根据传入的id列表获取视频信息
        /// </summary>
        /// <param name="ids">Id列表</param>
        /// <returns></returns>
        public async Task<List<FavoriteVideo>> GetFavoriteVideosAsync(IEnumerable<FavoriteId> ids)
        {
            var items = ids.Select(p => p.id.ToString() + ":" + p.type.ToString());
            string resources = string.Join(",", items);
            if (string.IsNullOrWhiteSpace(resources))
                return new List<FavoriteVideo>();

            string url = Api._apiBase + "/x/v3/fav/resource/infos?resources="
                + Uri.EscapeDataString(resources) + "&platform=web";
            JObject root = await GetWebApiObjectAsync(url, "获取收藏夹视频详情");
            return root["data"]?.ToObject<List<FavoriteVideo>>() ?? new List<FavoriteVideo>();
        }

        /// <summary>
        /// 获取稍后观看列表
        /// </summary>
        /// <param name="page">页码</param>
        /// <returns></returns>
        public async Task<List<VideoDetail>> GetViewLaterAsync(int page = 1)
        {
            if (page > 1)
                return new List<VideoDetail>();

            string url = Api._apiBase + "/x/v2/history/toview";
            JObject root = await GetWebApiObjectAsync(url, "获取稍后再看");
            return root["data"]?["list"]?.ToObject<List<VideoDetail>>() ?? new List<VideoDetail>();
        }

        /// <summary>
        /// 清空稍后观看列表
        /// </summary>
        /// <returns></returns>
        public async Task<bool> ClearViewLaterAsync()
        {
            string url = BiliTool.UrlContact(Api.ACCOUNT_VIEWLATER_CLEAR, null, true);
            string content = await BiliTool.PostContentToWebAsync(url, "");
            return content != null;
        }

        /// <summary>
        /// 添加稍后再看
        /// </summary>
        /// <param name="aid">视频ID</param>
        /// <returns></returns>
        public async Task<bool> AddViewLaterAsync(long aid)
        {
            var param = new Dictionary<string, string>();
            param.Add("aid", aid.ToString());
            var data = BiliTool.UrlContact("", param, true);
            string content = await BiliTool.PostContentToWebAsync(Api.ACCOUNT_VIEWLATER_ADD, data);
            if (!string.IsNullOrEmpty(content))
            {
                var jobj = JObject.Parse(content);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }
        /// <summary>
        /// 移出稍后再看
        /// </summary>
        /// <param name="aids">视频ID组</param>
        /// <returns></returns>
        public async Task<bool> DeleteViewLaterAsync(params long[] aids)
        {
            var param = new Dictionary<string, string>();
            param.Add("aid", string.Join(',', aids));
            var data = BiliTool.UrlContact("", param, true);
            string content = await BiliTool.PostContentToWebAsync(Api.ACCOUNT_VIEWLATER_DEL, data);
            if (!string.IsNullOrEmpty(content))
            {
                var jobj = JObject.Parse(content);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }

        /// <summary>
        /// 获取用户空间信息（经过删减）
        /// </summary>
        /// <param name="uid">用户ID</param>
        /// <returns></returns>
        public async Task<UserResponse> GetUserSpaceAsync(long uid)
        {
            var param = new Dictionary<string, string>();
            param.Add("vmid", uid.ToString());
            string url = BiliTool.UrlContact(Api.ACCOUNT_USER_SPACE, param, true);
            var data = await BiliTool.ConvertEntityFromWebAsync<UserResponse>(url);
            return data;
        }

        /// <summary>
        /// 获取用户的投稿
        /// </summary>
        /// <param name="uid">用户ID</param>
        /// <param name="page">页码</param>
        /// <returns></returns>
        public async Task<ArchiveResponse> GetUserArchiveAsync(long uid, int page)
        {
            var param = new Dictionary<string, string>();
            param.Add("vmid", uid.ToString());
            param.Add("pn", page.ToString());
            string url = BiliTool.UrlContact(Api.ACCOUNT_USER_ARCHIVE, param, true);
            var data = await BiliTool.ConvertEntityFromWebAsync<ArchiveResponse>(url);
            return data;
        }

        /// <summary>
        /// 获取表情包
        /// </summary>
        /// <returns></returns>
        public async Task<List<EmojiReplyContainer>> GetUserEmojiAsync()
        {
            var param = new Dictionary<string, string>();
            param.Add("business", "reply");
            string url = BiliTool.UrlContact(Api.ACCOUNT_EMOJI_PANEL, param, true);
            var items = await BiliTool.ConvertEntityFromWebAsync<List<EmojiReplyContainer>>(url, "data.packages");
            return items;
        }
        /// <summary>
        /// 获取账户的未读消息
        /// </summary>
        /// <returns></returns>
        public async Task<MyMessage> GetMyUnreadMessageAsync()
        {
            string url = Api._apiBase + "/x/msgfeed/unread?mobi_app=web&build=0";
            JObject root = await GetWebApiObjectAsync(url, "获取未读消息");
            return root["data"]?.ToObject<MyMessage>();
        }
        /// <summary>
        /// 获取我的粉丝
        /// </summary>
        /// <param name="page">页码</param>
        /// <param name="reversion">刷新标识</param>
        /// <returns></returns>
        public async Task<FanResponse> GetMyFansAsync(int page, long reversion = 0)
        {
            var param = new Dictionary<string, string>();
            param.Add("pn", page.ToString());
            param.Add("vmid", BiliTool.mid);
            string url = BiliTool.UrlContact(Api.ACCOUNT_RELATION_FANS, param, true);
            var response = await BiliTool.ConvertEntityFromWebAsync<FanResponse>(url);
            return response;
        }
        /// <summary>
        /// 获取我的关注的分组
        /// </summary>
        /// <returns></returns>
        public async Task<List<FollowTag>> GetMyFollowTagsAsync()
        {
            var param = new Dictionary<string, string>();
            param.Add("vmid", BiliTool.mid);
            string url = BiliTool.UrlContact(Api.ACCOUNT_RELATION_FOLLOW_TAGS, param, true);
            var data = await BiliTool.ConvertEntityFromWebAsync<List<FollowTag>>(url);
            return data;
        }
        /// <summary>
        /// 获取我关注的用户（按分组）
        /// </summary>
        /// <param name="tagId">分组ID</param>
        /// <param name="pn">页码</param>
        /// <returns></returns>
        public async Task<List<RelationUser>> GetMyFollowUserAsync(int tagId, int pn)
        {
            var param = new Dictionary<string, string>();
            param.Add("mid", BiliTool.mid);
            param.Add("ps", "50");
            param.Add("pn", pn.ToString());
            param.Add("tagid", tagId.ToString());
            string url = BiliTool.UrlContact(Api.ACCOUNT_RELATION_FOLLOW_DETAIL, param, true);
            var data = await BiliTool.ConvertEntityFromWebAsync<List<RelationUser>>(url);
            return data;
        }
        /// <summary>
        /// 删除收藏夹内视频
        /// </summary>
        /// <param name="aid">视频ID</param>
        /// <param name="videoType">视频类型</param>
        /// <param name="listId">收藏夹ID</param>
        /// <returns></returns>
        public async Task<bool> RemoveFavoriteVideoAsync(long aid, int videoType, long listId)
        {
            var param = new Dictionary<string, string>();
            param.Add("media_id", listId.ToString());
            param.Add("resources", $"{aid}:{videoType}");
            var req = BiliTool.UrlContact("", param, true);
            var data = await BiliTool.PostContentToWebAsync(Api.ACCOUNT_FAVORITE_VIDEO_DELETE, req);
            if (!string.IsNullOrEmpty(data))
            {
                var jobj = JObject.Parse(data);
                return jobj["code"].ToString() == "0";
            }
            return false;
        }
        /// <summary>
        /// 获取回复我的列表
        /// </summary>
        /// <param name="replyTime">偏移值（上次请求的底部时间戳）</param>
        /// <returns></returns>
        public async Task<FeedReplyResponse> GetReplyMeListAsync(long id = 0, int replyTime = 0)
        {
            string url = Api._apiBase + "/x/msgfeed/reply?id=" + id.ToString()
                + "&reply_time=" + replyTime.ToString()
                + "&platform=web&build=0&mobi_app=web";
            JObject root = await GetWebApiObjectAsync(url, "获取回复我的消息");
            return root["data"]?.ToObject<FeedReplyResponse>();
        }
        /// <summary>
        /// 获取At我的列表
        /// </summary>
        /// <param name="id">上次请求的Id</param>
        /// <param name="atTime">上次请求的底部时间戳</param>
        /// <returns></returns>
        public async Task<FeedAtResponse> GetAtMeListAsync(long id, int atTime = 0)
        {
            string url = Api._apiBase + "/x/msgfeed/at?id=" + id.ToString()
                + "&like_time=" + atTime.ToString() + "&platform=web&build=0&mobi_app=web";
            JObject root = await GetWebApiObjectAsync(url, "获取 @ 我的消息");
            return root["data"]?.ToObject<FeedAtResponse>();
        }
        /// <summary>
        /// 获取点赞的列表
        /// </summary>
        /// <param name="id">上次请求的Id</param>
        /// <param name="likeTime">上次请求的底部时间戳</param>
        /// <returns></returns>
        public async Task<FeedLikeResponse> GetLikeMeListAsync(long id, int likeTime = 0)
        {
            string url = Api._apiBase + "/x/msgfeed/like?id=" + id.ToString()
                + "&like_time=" + likeTime.ToString() + "&platform=web&build=0&mobi_app=web";
            JObject root = await GetWebApiObjectAsync(url, "获取收到的点赞消息");
            return root["data"]?.ToObject<FeedLikeResponse>();
        }
    }

    public class TVQRCodeInfo
    {
        public string Url { get; set; }
        public string AuthCode { get; set; }
    }

    public class TVQRCodePollResult
    {
        public int Code { get; set; }
        public string Message { get; set; }
        public string AccessToken { get; set; }
        public string RefreshToken { get; set; }
        public int ExpiresIn { get; set; }
    }
}
