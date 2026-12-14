using Verse;
using Verse.AI;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// W62：超维空间的存入 / 取取决议，执行者自身即端点时把交付点 / 取物点折叠为执行者自身。
    /// 存入：可接收该实物则折叠，物品到手后由调用方经唯一入口 TryDeposit 入账。
    /// 取出：可供给该键则不寻路、不判端点失效、不预留端点，直接物化到手上。
    /// 判据一律按当下判定；执行者不是端点时不折叠，按常规端点决议走位存取。
    /// 显式指定端点、非 Pawn 执行者与内部回充不经过本判定。
    /// </summary>
    internal static class SDS_SelfDepositFold
    {
        // RULE:W62
        /// <summary>
        /// 自动 / 强制搬运的自身折叠：接收口径沿用调用方已定的在途标记事实。
        /// checkAccess = true；手动入口请走 TryResolveManual，cell-only 自存请走 TryResolveAuto。
        /// </summary>
        internal static bool TryResolve(Pawn pawn, Thing thing, bool allowProducedMarked,
            out ISDS_Port port)
        {
            if (!TryResolvePort(pawn, thing, checkAccess: true, out port))
            {
                return false;
            }
            if (SDS_EndpointUtility.Accepts(port, thing, allowProducedMarked))
            {
                return true;
            }
            port = null;
            return false;
        }

        /// <summary>
        /// W57 手动入口的自身折叠：只经 AcceptsForManual，不在调用点传字面量；跳过自动路径的 S18 门。
        /// hasPort 表示“可用自身端口是否存在”，供手动失败分类复用，避免二次解析。
        /// </summary>
        internal static bool TryResolveManual(Pawn pawn, Thing thing, out ISDS_Port port,
            out bool hasPort)
        {
            hasPort = TryGetSelfPort(pawn, out port);
            if (!hasPort)
            {
                return false;
            }
            if (SDS_EndpointUtility.AcceptsForManual(port, thing))
            {
                return true;
            }
            port = null;
            return false;
        }

        /// <summary>W63 cell-only 自存的自身折叠：自动口径，经 AcceptsForAuto，不通过在途物化标记闸。</summary>
        internal static bool TryResolveAuto(Pawn pawn, Thing thing, out ISDS_Port port)
        {
            if (!TryResolvePort(pawn, thing, checkAccess: true, out port))
            {
                return false;
            }
            if (SDS_EndpointUtility.AcceptsForAuto(port, thing))
            {
                return true;
            }
            port = null;
            return false;
        }

        /// <summary>
        /// W62 取出方向：取物点折叠为执行者自身（判据按当下判定，不读 Job 上的旧目标）。
        /// 当下是可用端口 → 取物点就是本人（不寻路 / 不判端点失效 / 不预留端点）。
        /// 当下不是端口 → 不折叠：沿用 Job 上已定的端点；若 Job 上记的是折叠后的本人，
        /// 按常规端点决议重取一个（走去别的端点），本图没有可用端点才返回 false。
        /// </summary>
        internal static bool TryResolveTakePoint(Pawn pawn, ref Thing point)
        {
            if (TryGetSelfPort(pawn, out _))
            {
                point = pawn;
                return true;
            }
            if (point != null && !ReferenceEquals(point, pawn) && !point.Destroyed)
            {
                return true;
            }
            if (!SDS_AccessPointResolver.TryGetNearestReachable(pawn, out SDS_AccessPoint access)
                || access == null)
            {
                point = null;
                return false;
            }
            point = access.thing;
            return point != null;
        }

        /// <summary>
        /// W62 取出方向的唯一调用面：判定 + 写回取物点槽位，返回该点是否执行者自身。
        /// 取货 JobDriver 只消费本方法，不各自再判一次「取物点是不是本人」。
        /// </summary>
        internal static bool TryFoldTakePoint(Pawn pawn, Job job, TargetIndex ind, out bool self)
        {
            self = false;
            if (pawn == null || job == null)
            {
                return false;
            }
            Thing point = job.GetTarget(ind).Thing;
            if (!TryResolveTakePoint(pawn, ref point) || point == null)
            {
                return false;
            }
            if (!ReferenceEquals(point, job.GetTarget(ind).Thing))
            {
                job.SetTarget(ind, new LocalTargetInfo(point));
            }
            self = ReferenceEquals(point, pawn);
            return true;
        }

        /// <summary>
        /// 自身端口可用性的唯一解析：Provider 现读句柄，再接货前复核 Operational。
        /// 手动 / 自动 / cell-only 共用这里，不各自另写一套。
        /// </summary>
        internal static bool TryGetSelfPort(Pawn pawn, out ISDS_Port port)
        {
            port = null;
            if (pawn == null || SDS_Host.Ports == null)
            {
                return false;
            }
            if (!SDS_Host.Ports.TryGetSelfPort(pawn, out port) || port == null || !port.Operational)
            {
                port = null;
                return false;
            }
            return true;
        }

        private static bool TryResolvePort(Pawn pawn, Thing thing, bool checkAccess,
            out ISDS_Port port)
        {
            port = null;
            if (pawn == null || thing == null || thing.Destroyed || !pawn.Spawned || pawn.Map == null)
            {
                return false;
            }
            // S18 是“设置门”；自动派活的玩家阵营门在 SDS_Destinations.CommonGates，
            // 二者不同层，不互相替代。手动入口不走本方法。
            if (checkAccess && SDS_AccessRules.BlocksNonPlayer(pawn))
            {
                return false;
            }
            return TryGetSelfPort(pawn, out port);
        }
    }
}
