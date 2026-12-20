using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BiliBili_Lib.Models.BiliBili.Video
{
    public class VideoSlim
    {
        public long aid { get; set; }
        public string bvid { get; set; }
        public long view { get; set; }
        public long danmaku { get; set; }
        public long reply { get; set; }
        public long favorite { get; set; }
        public long coin { get; set; }
        public long share { get; set; }
        public long like { get; set; }
        public long now_rank { get; set; }
        public long his_rank { get; set; }
        public int no_reprint { get; set; }
        public int copyright { get; set; }
        public string argue_msg { get; set; }
        public string evaluation { get; set; }
    }

}
