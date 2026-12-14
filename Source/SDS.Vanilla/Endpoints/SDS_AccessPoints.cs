using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// 访问点：镜像物理上在金库，玩家 / 小人真正去取的位置。
    /// 建筑端点 = 交互格（不可站退回建筑格）；Pawn 端点 = 所在格。
    /// </summary>
    internal sealed class SDS_AccessPoint
    {
        internal Thing thing;
        internal IntVec3 cell;
        internal PathEndMode endMode;
    }

    /// <summary>访问点解析失败原因（W54 拒绝诊断）：None 表示成功。</summary>
    internal enum SDS_AccessDenyReason
    {
        None = 0,
        /// <summary>本图没有任何可用端点候选（G 关闭 / 端口离线 / 无端点）。</summary>
        NoPort,
        /// <summary>S18 阵营门拒绝。</summary>
        FactionGate,
        /// <summary>有端点，但全部被原版判为禁取（不在该 Pawn 的活动区 / 禁取格）。</summary>
        AreaForbidden,
        /// <summary>有端点，但全部不可达（物理寻路）。</summary>
        Unreachable,
        /// <summary>解析过程异常（已由 ErrorOnce 记录堆栈）。</summary>
        Error,
    }

    /// <summary>
    /// 访问点解析器：镜像的「有效距离 / 可用性」唯一口径（W70）。
    /// 可用 = 访问格对该 Pawn 未被原版判为禁取（含活动区）∧ 物理可达（W54）；
    /// 只按距离比较，无迟滞系数；端点版本或 60 tick 失效。
    /// </summary>
    internal static class SDS_AccessPointResolver
    {
        private const int CacheTicks = 60;
        private const int ReachCacheTicks = 60;
        private const int ReachCacheMaxEntries = 128;

        /// <summary>
        /// 解析重入守卫（W70）：端点解析内部不得再进「格级禁取投影」，
        /// 否则金库格会递归回到自身；解析内部一律按原版活动区口径判格。
        /// </summary>
        [ThreadStatic] private static bool resolving;

        private sealed class MapEntry
        {
            internal readonly List<SDS_AccessPoint> points = new List<SDS_AccessPoint>();
            internal int builtTick = -1;
            internal int builtVersion = -1;
        }

        private struct ReachKey : IEquatable<ReachKey>
        {
            public Map map;
            public IntVec3 root;
            public TraverseParms parms;

            public bool Equals(ReachKey other)
            {
                return map == other.map && root == other.root && parms.Equals(other.parms);
            }

            public override bool Equals(object obj)
            {
                return obj is ReachKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                int h = map != null ? map.GetHashCode() : 0;
                h = h * 397 ^ root.GetHashCode();
                h = h * 397 ^ parms.GetHashCode();
                return h;
            }
        }

        private sealed class ReachEntry
        {
            internal int tick;
            internal int version;
            internal SDS_AccessPoint point;
            internal SDS_AccessDenyReason reason;
        }

        private static readonly Dictionary<Map, MapEntry> cache = new Dictionary<Map, MapEntry>();
        private static readonly Dictionary<ReachKey, ReachEntry> reachCache =
            new Dictionary<ReachKey, ReachEntry>();
        private static readonly List<ReachKey> staleKeys = new List<ReachKey>();

        internal static void Invalidate()
        {
            cache.Clear();
            reachCache.Clear();
            staleKeys.Clear();
        }

        /// <summary>该图当前的访问点列表（缓存，勿修改返回的 List）。</summary>
        internal static List<SDS_AccessPoint> GetPoints(Map map)
        {
            if (map == null || map.Disposed)
            {
                return null;
            }
            if (!cache.TryGetValue(map, out MapEntry entry) || entry == null)
            {
                entry = new MapEntry();
                cache[map] = entry;
            }
            int now = GenTicks.TicksGame;
            int version = SDS_Rules.EndpointVersion;
            if (entry.builtTick < 0 || entry.builtVersion != version || now - entry.builtTick >= CacheTicks)
            {
                BuildPoints(map, entry.points);
                entry.builtTick = now;
                entry.builtVersion = version;
            }
            return entry.points;
        }

        /// <summary>
        /// 该格是否为本图某个可用端点的访问格。金库落点与 W52 流出的物理不变量：
        /// 镜像所在格必须是访问格，否则站在镜像旁的小人仍可能不满足 W54 的端口距离。
        /// </summary>
        internal static bool IsAccessCell(Map map, IntVec3 cell)
        {
            if (map == null || !cell.IsValid)
            {
                return false;
            }
            List<SDS_AccessPoint> points = GetPoints(map);
            if (points == null)
            {
                return false;
            }
            for (int i = 0; i < points.Count; i++)
            {
                SDS_AccessPoint point = points[i];
                if (point != null && point.cell == cell)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>该访问点是否来自建筑端点（非 Pawn）。W52 流出与金库 C2 落点共用此判据。</summary>
        internal static bool IsBuildingEndpoint(SDS_AccessPoint point)
        {
            return point != null && point.thing != null && !(point.thing is Pawn);
        }

        /// <summary>
        /// 本图是否存在可用的建筑端点（非 Pawn）。
        /// W52 流出与金库 C2 自愈共用此判据：Pawn 端点的访问格随人移动，
        /// 不能作为稳定落点或稳定流出的前提。
        /// </summary>
        internal static bool HasBuildingAccessPoint(Map map)
        {
            List<SDS_AccessPoint> points = GetPoints(map);
            if (points == null)
            {
                return false;
            }
            for (int i = 0; i < points.Count; i++)
            {
                if (IsBuildingEndpoint(points[i]))
                {
                    return true;
                }
            }
            return false;
        }

        private static void BuildPoints(Map map, List<SDS_AccessPoint> points)
        {
            points.Clear();
            ISDS_PortProvider provider = SDS_Host.Ports;
            if (provider == null || !SDS_Rules.Available)
            {
                return;
            }
            SDS_EndpointQuery query = default;
            query.op = SDS_EndpointOp.Withdraw;
            query.map = map;
            query.requireReach = false;
            query.allowSelf = false;
            query.requireStock = false;
            List<ISDS_Port> ports = new List<ISDS_Port>();
            provider.AppendCandidates(query, ports);
            for (int i = 0; i < ports.Count; i++)
            {
                ISDS_Port port = ports[i];
                if (port == null || port.Thing == null || !port.Operational)
                {
                    continue;
                }
                IntVec3 cell = port.AccessCell;
                if (!cell.IsValid || !cell.InBounds(map))
                {
                    continue;
                }
                points.Add(new SDS_AccessPoint
                {
                    thing = port.Thing,
                    cell = cell,
                    endMode = port.AccessMode
                });
            }
        }

        /// <summary>镜像的有效距离平方：到最近访问点；非镜像 / 无访问点时退回自身位置。</summary>
        internal static float EffectiveDistanceSquared(IntVec3 from, Thing thing)
        {
            if (thing == null)
            {
                return float.MaxValue;
            }
            if (!SDS_MirrorRegistry.IsMirror(thing))
            {
                return (from - thing.PositionHeld).LengthHorizontalSquared;
            }
            if (!TryGetNearestAccess(from, thing.Map, out SDS_AccessPoint nearest))
            {
                return (from - thing.PositionHeld).LengthHorizontalSquared;
            }
            return (from - nearest.cell).LengthHorizontalSquared;
        }

        /// <summary>纯几何的最近访问点：只取点，不判可达（排序 / 距离用）。</summary>
        internal static bool TryGetNearestAccess(IntVec3 from, Map map, out SDS_AccessPoint point)
        {
            point = FindNearestAccess(from, map, false, default);
            return point != null;
        }

        /// <summary>最近点的唯一循环：距离公式与"严格更近"平局规则只在这里出现一次。</summary>
        private static SDS_AccessPoint FindNearestAccess(IntVec3 from, Map map, bool requireReach,
            TraverseParms traverseParams)
        {
            List<SDS_AccessPoint> points = GetPoints(map);
            if (points == null || points.Count == 0)
            {
                return null;
            }
            SDS_AccessPoint best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < points.Count; i++)
            {
                SDS_AccessPoint candidate = points[i];
                if (candidate == null)
                {
                    continue;
                }
                float dist = (from - candidate.cell).LengthHorizontalSquared;
                if (dist >= bestDist)
                {
                    continue;
                }
                if (requireReach && !IsUsable(from, map, candidate, traverseParams))
                {
                    continue;
                }
                best = candidate;
                bestDist = dist;
            }
            return best;
        }

        // RULE:W70
        /// <summary>
        /// 端点可用性的唯一判据：访问格对该 Pawn 未被原版判为禁取（含活动区 / 小队距离），
        /// 且从 <paramref name="from"/> 物理可达（W54）。
        /// 镜像 / 金库的一切原版位置类判定（`ForbidUtility.IsForbidden`）、端点选择
        /// （`ISDS_Port.CanReach`）、取货点与账单可达门全部只经这里，不得按真身格另写一份。
        /// 位置判定直接复用原版 `IntVec3.IsForbidden(Pawn)`，不自行复刻活动区规则（推论二）。
        /// </summary>
        internal static bool IsUsable(IntVec3 from, Map map, SDS_AccessPoint point,
            TraverseParms traverseParams)
        {
            if (point == null || point.thing == null || map == null)
            {
                return false;
            }
            // 位置合法性先判：位图查询比寻路便宜，且能提前挡掉活动区外的端点。
            if (!IsCellLegal(point.cell, traverseParams.pawn))
            {
                return false;
            }
            return map.reachability != null
                && map.reachability.CanReach(from, new LocalTargetInfo(point.thing),
                    point.endMode, traverseParams);
        }

        /// <summary>
        /// 位置合法性（W70 的判据内核，唯一一份）：该访问格对这一 Pawn 未被原版判为禁取。
        /// 无 Pawn（原版内部的无主寻路问句）时只按可达判，不做位置过滤。
        /// **判据内部一律按原版活动区口径**：这里临时打开 <see cref="resolving"/>，
        /// 使格级投影（`Patch_SDS_VaultCellForbidByEndpoint`）在判据执行期间一律让位——
        /// 否则「问核心端点自己的格是否禁取」会被改写成「有没有别的端点可用」而自我满足。
        /// </summary>
        private static bool IsCellLegal(IntVec3 cell, Pawn pawn)
        {
            if (pawn == null)
            {
                return true;
            }
            bool previous = resolving;
            resolving = true;
            try
            {
                bool legal = !cell.IsForbidden(pawn);
#if DEBUG
                // E2：投影泄漏断言——原版口径下「在乎禁取 + 不在活动区」必判禁取；
                // 若此处仍为合法，说明格级投影改写了判据内核（2026-12-12 审查发现的那类回归）。
                if (legal && ForbidUtility.CaresAboutForbidden(pawn, cellTarget: true)
                    && !cell.InAllowedArea(pawn))
                {
                    SDS_Diag.ErrorOnce("W70 判据内核被格级投影改写（IsCellLegal 与活动区不一致）", null);
                }
#endif
                return legal;
            }
            finally
            {
                resolving = previous;
            }
        }

        /// <summary>
        /// 唯一取货点规则（准则一 / 推论三）：自身端口可用且 from 就是本人所在格时，
        /// 它即距离 0 的访问点（含可达，不参与 W70 的位置合法性——它就在本人身上）；
        /// 否则取最近可用（位置合法 ∧ 可达）的建筑访问点（60 tick 缓存）。
        /// 保真桥、镜像走位、Job 物化与可达性判定全部只经这里，不各自另写一套。
        /// </summary>
        internal static bool TryGetNearestReachableAccess(IntVec3 from, Map map,
            TraverseParms traverseParams, out SDS_AccessPoint point)
        {
            return TryGetNearestReachableAccess(from, map, traverseParams, out point, out _);
        }

        /// <summary>
        /// 带失败原因的版本（W54 拒绝诊断）：成功时 reason = None；
        /// 失败时区分「无端点候选 / 阵营门 / 全部被禁取 / 全部不可达 / 解析异常」。
        /// </summary>
        internal static bool TryGetNearestReachableAccess(IntVec3 from, Map map,
            TraverseParms traverseParams, out SDS_AccessPoint point, out SDS_AccessDenyReason reason)
        {
            point = null;
            reason = SDS_AccessDenyReason.NoPort;
            if (map == null)
            {
                return false;
            }
            // S18：非玩家派系不解析隐藏库存的访问点；先于缓存判断，保证设置热切换立即生效。
            if (SDS_AccessRules.BlocksNonPlayer(traverseParams.pawn))
            {
                reason = SDS_AccessDenyReason.FactionGate;
                return false;
            }
            // 自身端口不做缓存：访问格随本人移动，缓存一个旧格会让“原地取货”失效。
            if (traverseParams.pawn != null && from == traverseParams.pawn.Position
                && SDS_ImplantUtility.IsPortOperational(traverseParams.pawn))
            {
                SDS_EndpointHandle self = SDS_EndpointHandle.ForPawn(traverseParams.pawn, true);
                point = new SDS_AccessPoint
                {
                    thing = traverseParams.pawn,
                    cell = self.AccessCell,
                    endMode = self.AccessMode
                };
                reason = SDS_AccessDenyReason.None;
                return true;
            }
            ReachEntry entry = null;
            try
            {
                int now = GenTicks.TicksGame;
                int version = SDS_Rules.EndpointVersion;
                ReachKey key = new ReachKey { map = map, root = from, parms = traverseParams };
                if (reachCache.TryGetValue(key, out entry) && entry != null
                    && entry.version == version && entry.tick <= now
                    && now - entry.tick <= ReachCacheTicks)
                {
                    point = entry.point;
                    reason = entry.reason;
                    return point != null;
                }
                if (entry == null)
                {
                    if (reachCache.Count >= ReachCacheMaxEntries)
                    {
                        PruneReachCache(now, version);
                    }
                    entry = new ReachEntry();
                    reachCache[key] = entry;
                }
                entry.tick = now;
                entry.version = version;
                entry.point = FindNearestAccess(from, map, true, traverseParams);
                entry.reason = entry.point != null
                    ? SDS_AccessDenyReason.None
                    : ResolveDenyReason(map, traverseParams.pawn);
                point = entry.point;
                reason = entry.reason;
                if (reachCache.Count > ReachCacheMaxEntries)
                {
                    PruneReachCache(now, version);
                }
                return point != null;
            }
            catch (Exception e)
            {
                SDS_Diag.ErrorOnce("最近可达访问点查询失败（本次按不可达处理）", e);
                // 负结果缓存也要带上原因，保证「point == null ⇔ reason != None」。
                if (entry != null && entry.point == null)
                {
                    entry.reason = SDS_AccessDenyReason.Error;
                }
                point = null;
                reason = SDS_AccessDenyReason.Error;
                return false;
            }
        }

        /// <summary>
        /// 失败归因：没有候选端点 → NoPort；有候选且全部被原版判为禁取 → AreaForbidden；
        /// 其余（至少有一个位置合法的候选）→ Unreachable。
        /// </summary>
        private static SDS_AccessDenyReason ResolveDenyReason(Map map, Pawn pawn)
        {
            List<SDS_AccessPoint> points = GetPoints(map);
            if (points == null || points.Count == 0)
            {
                return SDS_AccessDenyReason.NoPort;
            }
            if (pawn == null)
            {
                return SDS_AccessDenyReason.Unreachable;
            }
            for (int i = 0; i < points.Count; i++)
            {
                SDS_AccessPoint point = points[i];
                if (point != null && IsCellLegal(point.cell, pawn))
                {
                    return SDS_AccessDenyReason.Unreachable;
                }
            }
            return SDS_AccessDenyReason.AreaForbidden;
        }

        private static void PruneReachCache(int now, int version)
        {
            staleKeys.Clear();
            foreach (KeyValuePair<ReachKey, ReachEntry> pair in reachCache)
            {
                ReachEntry entry = pair.Value;
                if (entry == null || entry.version != version || now - entry.tick > ReachCacheTicks * 4)
                {
                    staleKeys.Add(pair.Key);
                }
            }
            for (int i = 0; i < staleKeys.Count; i++)
            {
                reachCache.Remove(staleKeys[i]);
            }
            staleKeys.Clear();
        }

        /// <summary>镜像是否可经任一访问点到达（不依赖金库格是否可达）。</summary>
        internal static bool CanReachViaAccess(IntVec3 from, Map map, TraverseParms traverseParams)
        {
            return TryGetNearestReachableAccess(from, map, traverseParams, out _);
        }

        /// <summary>给 Job 适配器 / 保真桥用：该小人此刻的取货点（唯一规则见 TryGetNearestReachableAccess）。</summary>
        internal static bool TryGetNearestReachable(Pawn pawn, out SDS_AccessPoint point)
        {
            return TryGetNearestReachable(pawn, out point, out _);
        }

        /// <summary>带失败原因的版本（W54 拒绝诊断），规则与无 reason 版本完全一致。</summary>
        internal static bool TryGetNearestReachable(Pawn pawn, out SDS_AccessPoint point,
            out SDS_AccessDenyReason reason)
        {
            point = null;
            reason = SDS_AccessDenyReason.NoPort;
            if (pawn == null || !pawn.Spawned || pawn.Map == null)
            {
                return false;
            }
            return TryGetNearestReachableAccess(pawn.Position, pawn.Map, TraverseParms.For(pawn),
                out point, out reason);
        }

        /// <summary>
        /// `ISDS_Port.CanReach` 的唯一实现（W70）：起点为 actor 所在格，判据与访问点解析完全一致。
        /// 存入方向（`SDS_EndpointResolver` 的端点选择）与取用方向共用这一条，不各自另判；
        /// `TraverseParms` 也只按 W54 / W68 的同一构造（`For(pawn)`），不按入口各造一份。
        /// </summary>
        internal static bool CanUse(Pawn actor, Thing thing, IntVec3 cell, PathEndMode mode)
        {
            if (actor == null || thing == null || !actor.Spawned || actor.Map == null)
            {
                return false;
            }
            SDS_AccessPoint point = new SDS_AccessPoint
            {
                thing = thing,
                cell = cell,
                endMode = mode
            };
            return IsUsable(actor.Position, actor.Map, point, TraverseParms.For(actor));
        }

        /// <summary>
        /// 镜像 / 金库的「位置类禁取」唯一回答（W70）：存在可用端点 = 不禁取；全部不可用 = 按原版禁取。
        /// 返回 false 表示本规则不适用，调用方回落原版判定。适用前提必须与原版 `IsForbidden(Thing,Pawn)`
        /// 的其余分支逐项对齐，否则端口会比同点普通容器更受限（违反推论一）：
        /// 不在乎禁取的 Pawn（征兆 / 精神状态 / 囚犯等）、本人持有物、玩家 / 宿主手动禁止标记一律交回原版。
        /// 原版问句与 Mod 内部判定共用这里，不各自再写一次「镜像是否可取」。
        /// </summary>
        internal static bool TryForbidByEndpoint(Thing thing, Pawn pawn, out bool forbidden)
        {
            forbidden = false;
            // 与格级入口对称：判据执行期间不进入投影（否则解析内部问实物会多跑一轮嵌套解析）。
            if (resolving || thing == null || pawn == null)
            {
                return false;
            }
            if (!SDS_MirrorRegistry.IsMirror(thing) && !Building_SDS_Vault.IsVault(thing))
            {
                return false;
            }
            // 原版口径：持有在本人身上的实物不按所在格判禁取。
            if (ReferenceEquals(thing.SpawnedParentOrMe, pawn))
            {
                return false;
            }
            // 玩家 / 宿主的手动禁止标记优先于位置判定，交回原版回答 true。
            if (thing.IsForbidden(pawn.Faction) || thing.IsForbidden(pawn.HostFaction))
            {
                return false;
            }
            return TryForbidCore(pawn, out forbidden);
        }

        /// <summary>
        /// 格级「位置类禁取」的唯一回答（W70）：原版 `ToilFailConditions.FailOnForbidden` 会**直接拿
        /// `Target.Cell` 调 `IntVec3.IsForbidden`**（不经过实物重载），镜像的 `Target.Cell` 是金库格，
        /// 于是「人站在访问点、格判在真身格」会立刻 `Incompletable` 并同 tick 重派（10 次/1 tick 红字）。
        /// 只在「该 Pawn 当前 Job 的目标就是这一格上的镜像」时接管：真实物品 / 其它格一律交回原版。
        /// 解析内部不重入投影：端点自己的访问格必须按原版活动区判，否则会自我满足。
        /// </summary>
        internal static bool TryForbidVaultCell(IntVec3 cell, Pawn pawn, out bool forbidden)
        {
            forbidden = false;
            // 重入守卫最先判：它既是正确性前提（解析内部按原版活动区口径），也是本入口最便宜的一道门。
            if (resolving || pawn == null || !cell.IsValid)
            {
                return false;
            }
            // 「本图有无镜像」的唯一网关在 SDS_MirrorJobTargets.Scan 内，这里不重复判。
            if (!SDS_MirrorJobTargets.AnyMirrorAt(pawn.CurJob, cell))
            {
                return false;
            }
            return TryForbidCore(pawn, out forbidden);
        }

        /// <summary>
        /// 「按可用端点判禁取」的唯一组合（W70 两个入口共用）：原版前置 + 判据。
        /// 判据本身只经 <see cref="TryGetNearestReachable"/>；两个入口只负责各自的身份前置，不各写一份组合。
        /// 重入守卫不在这里：它由 <see cref="IsCellLegal"/> 在判据内核处开关（单一开关，见该方法注释）。
        /// </summary>
        private static bool TryForbidCore(Pawn pawn, out bool forbidden)
        {
            forbidden = false;
            // 原版 IsForbidden 的第一道门：这类 Pawn 根本不按禁取判（征兆 / 精神状态 / 囚犯等）。
            if (!ForbidUtility.CaresAboutForbidden(pawn, cellTarget: false))
            {
                return false;
            }
            forbidden = !TryGetNearestReachable(pawn, out _);
            return true;
        }

        /// <summary>E1：格级投影的重入守卫（瞬时，try/finally 必复原；登记只为口径统一）。</summary>
        internal static void ResetProjectionGate()
        {
            resolving = false;
        }
    }
}
