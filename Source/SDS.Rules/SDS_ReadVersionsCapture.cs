using System;
using Verse;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// 读侧版本快照的唯一捕获 / 比较实现（P14 复核）。
    /// 入 / 出：无游戏状态写入；只读镜像版本、端点版本与账本三维版本。
    /// 区别：资源条 / UI / 公共 API 全部经本类，不再各自复制一份同字段结构体。
    /// </summary>
    internal static class SDS_ReadVersionsCapture
    {
        /// <summary>捕获当前读侧版本快照；异常时返回 default 而不上抛。</summary>
        internal static SDS_ReadVersions Capture()
        {
            SDS_ReadVersions versions = default(SDS_ReadVersions);
            try
            {
                versions.tick = GenTicks.TicksGame;
                ISDS_MirrorQuery mirrors = SDS_Host.MirrorQuery;
                versions.mirror = mirrors != null ? mirrors.Version : 0;
                versions.endpoint = SDS_RulesImpl.EndpointVersion;
                ISDS_LedgerRead ledger = SDS_Core.Ledger;
                if (ledger != null)
                {
                    versions.stock = ledger.StockVersion;
                    versions.reservation = ledger.ReservationVersion;
                    versions.filter = ledger.FilterVersion;
                }
            }
            catch (Exception e)
            {
                SDS_Diag.ErrorOnce("读版本快照异常", e);
                return default(SDS_ReadVersions);
            }
            return versions;
        }

        /// <summary>比较两个读侧版本快照；tick 不参与「是否需重建」判定。</summary>
        internal static bool Same(SDS_ReadVersions a, SDS_ReadVersions b)
        {
            return a.mirror == b.mirror && a.endpoint == b.endpoint && a.stock == b.stock
                && a.reservation == b.reservation && a.filter == b.filter;
        }
    }
}
