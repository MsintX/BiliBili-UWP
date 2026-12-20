using BiliBili_Lib.Models.BiliBili.Anime;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BiliBili_Lib.Models.BiliBili.Video
{
    public class VideoDetail
    {
        public string bvid { get; set; }
        public long aid { get; set; }
        public int videos { get; set; }
        public long tid { get; set; }
        public string tname { get; set; }
        public int copyright { get; set; }
        public string pic { get; set; }
        public string title { get; set; }
        public int pubdate { get; set; }
        public long ctime { get; set; }
        public long mission_id { get; set; }
        public VideoRights rights { get; set; }
        public VideoDimensionInfo dimension { get; set; }
        public string desc { get; set; }
        public int state { get; set; }
        public int attribute { get; set; }
        public ReqestUser req_user { get; set; }
        public int duration { get; set; }
        public VideoOwner owner { get; set; }
        public VideoStat stat { get; set; }
        public string dynamic { get; set; }
        public long cid { get; set; }
        public bool no_cache { get; set; }
        public List<VideoPart> pages { get; set; }
        public VideoSubtitle subtitle { get; set; }
        public List<VideoTag> tag { get; set; }
        public List<Staff> staff { get; set; }
        public List<VideoRelated> relates { get; set; }
        public int id { get; set; }
        public InteractionPart interaction { get; set; }
        public BangumiSlim bangumi { get; set; }
        public string redirect_url { get; set; }
        public History history { get; set; }

        public override bool Equals(object obj)
        {
            return obj is VideoDetail detail &&
                   aid == detail.aid;
        }

        public override int GetHashCode()
        {
            return 1525766729 + aid.GetHashCode();
        }

        public class History
        {
            public long cid { get; set; }
            public int progress { get; set; }
        }

    }
    public class VideoDimensionInfo
    {
        public int width { get; set; }
        public int height { get; set; }
        public int rotate { get; set; }
    }

    public class VideoRights
    {
        public int bp { get; set; }
        public int elec { get; set; }
        public int download { get; set; }
        public int movie { get; set; }
        public int pay { get; set; }
        public int hd5 { get; set; }
        public int no_reprint { get; set; }
        public int autoplay { get; set; }
        public int ugc_pay { get; set; }
        public int is_cooperation { get; set; }
        public int ugc_pay_preview { get; set; }
        public int no_background { get; set; }
    }

    public class ReqestUser
    {
        public int attention { get; set; }
        public int favorite { get; set; }
        public int like { get; set; }
        public int dislike { get; set; }
        public int coin { get; set; }
    }
    public class Staff : Author
    {
        public string title { get; set; }
    }
    public class VideoOwner
    {
        public long mid { get; set; }
        public string name { get; set; }
        public string face { get; set; }
    }

    public class VideoStat
    {
        public long aid { get; set; }
        public long view { get; set; }
        public long danmaku { get; set; }
        public long reply { get; set; }
        public long favorite { get; set; }
        public long coin { get; set; }
        public long share { get; set; }
        public long now_rank { get; set; }
        public long his_rank { get; set; }
        public long like { get; set; }
        public long dislike { get; set; }
        public string evaluation { get; set; }
    }
    
    public class VideoTag
    {
        public int tag_id { get; set; }
        public string tag_name { get; set; }
        public string cover { get; set; }
        public int likes { get; set; }
        public int hates { get; set; }
        public int liked { get; set; }
        public int hated { get; set; }
        public int attribute { get; set; }
        public int is_activity { get; set; }
        public string uri { get; set; }
        public string tag_type { get; set; }
        public string music_id { get; set; }
        public string jump_url { get; set; }
    }

    public class VideoRelated
    {
        public long aid { get; set; }
        public string pic { get; set; }
        public string title { get; set; }
        public long cid { get; set; }
        public int duration { get; set; }
        public VideoOwner owner { get; set; }
        public VideoStat stat { get; set; }
        public string @goto { get; set; }
        public string param { get; set; }
        public string trackid { get; set; }
    }

    public class InteractionPart
    {
        public HistoryNode history_node { get; set; }
        public int graph_version { get; set; }
        public string evaluation { get; set; }
        public int mark { get; set; }
    }

    public class HistoryNode
    {
        public int node_id { get; set; }
        public string title { get; set; }
        public long cid { get; set; }
    }


}
