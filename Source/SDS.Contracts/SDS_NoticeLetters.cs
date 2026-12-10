using Verse;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// 进档通知信 Def（Defs/SDS_NoticeLetters.xml）：标题、正文、重弹键全部写在 XML 里，C# 只读。
    /// 正文中文写在 Defs，英文放 Languages/English/DefInjected/SDS_NoticeLetterDef。
    /// </summary>
    public class SDS_NoticeLetterDef : Def
    {
        /// <summary>信件标题。</summary>
        public string letterTitle;

        /// <summary>信件正文。</summary>
        public string letterText;

        /// <summary>
        /// 重弹键：留空 = 不弹（仅首次进档信例外，按存档布尔值只弹一次）；
        /// 改成一个新值 = 已弹过的存档会再弹一次，并把新值记入存档。
        /// </summary>
        public string repeatKey;
    }
}
