using HarmonyLib;
using RimWorld;
using System;
using System.Collections.Generic;
using Verse;

namespace SuperDimensionalStorage
{
    // ════════════════════════════════════════════════════════════════════════════════════════
    // W68：镜像账单取料的可达门（唯一实现）
    //
    // 原版 WorkGiver_DoBill 从 IHaulSource 递归里取得金库镜像时只查物性
    // （IsForbidden / CanReserve / IsUsableIngredient），不判可达；而镜像的"可取"判据
    // 在 W54 才于执行期出现一次。结果是「派活成功、取货才失败」，原版 ErroredPather →
    // Wait 250 → 无限重派，或一次性订单被直接销毁后不再恢复。
    //
    // 本门把 W54 的取货判定前置到派活期，口径完全复用
    // SDS_AccessPointResolver.TryGetNearestReachable（含自身端口特例 / S18 / W70 位置合法 / 60 tick 缓存）：
    //   · 该 Pawn 无任何可达访问点 → 镜像不进入账单取料候选；
    //   · 拒绝按原版「缺料 / 不可达」处理：不产生 Job、不写日志；
    //   · 非镜像、带芯片 Pawn（自身端口距离 0）、超维空间不可用（W61 已拒）行为不变。
    //
    // 判据是「按 Pawn」的布尔量，与具体镜像无关，因此按 (pawn, tick, EndpointVersion)
    // 做一次性记忆化，账单扫描里逐件调用不会重复解析访问点。
    // ════════════════════════════════════════════════════════════════════════════════════════

    internal static class SDS_MirrorReachGate
    {
        private const int CachePruneThreshold = 128;

        private struct GateEntry
        {
            internal int tick;
            internal int version;
            internal bool blocked;
        }

        private static readonly Dictionary<Pawn, GateEntry> cache =
            new Dictionary<Pawn, GateEntry>();
        private static readonly List<Pawn> staleScratch = new List<Pawn>();

        /// <summary>
        /// 当前正在为哪个 Pawn 做账单配料搜索。原版 IsUsableIngredient 不带 Pawn 参数，
        /// 由 TryFindBestBillIngredients 的作用域补丁设置 / 还原（E1 清理项）。
        /// </summary>
        [ThreadStatic] private static Pawn scanningPawn;

        internal static Pawn ScanningPawn
        {
            get { return scanningPawn; }
            set { scanningPawn = value; }
        }

        /// <summary>E1：新档 / 退出时释放进程级静态状态。</summary>
        internal static void Reset()
        {
            cache.Clear();
            staleScratch.Clear();
            scanningPawn = null;
        }

        /// <summary>
        /// 该 Pawn 此刻是否取不到任何镜像：无可用端口、端点全部被原版判为禁取（W70）或全部不可达。
        /// 只读、不写账、不预留；与原版「目标不可达 / 禁取」同口径。
        /// </summary>
        // RULE:W68
        internal static bool Blocks(Pawn pawn)
        {
            if (pawn == null || !pawn.Spawned || pawn.Map == null || pawn.Dead)
            {
                // 原版不会为无效 Pawn 扫描配料；保持原行为，不额外拦截。
                return false;
            }
            int now = GenTicks.TicksGame;
            int version = SDS_Rules.EndpointVersion;
            if (cache.TryGetValue(pawn, out GateEntry entry)
                && entry.tick == now && entry.version == version)
            {
                return entry.blocked;
            }
            bool blocked = !SDS_AccessPointResolver.TryGetNearestReachable(pawn, out _);
            if (cache.Count >= CachePruneThreshold)
            {
                Prune(now);
            }
            entry.tick = now;
            entry.version = version;
            entry.blocked = blocked;
            cache[pawn] = entry;
            return blocked;
        }

        private static void Prune(int now)
        {
            staleScratch.Clear();
            foreach (KeyValuePair<Pawn, GateEntry> pair in cache)
            {
                Pawn pawn = pair.Key;
                if (pawn == null || pawn.Destroyed || !pawn.Spawned || pair.Value.tick != now)
                {
                    staleScratch.Add(pawn);
                }
            }
            for (int i = 0; i < staleScratch.Count; i++)
            {
                if (staleScratch[i] != null)
                {
                    cache.Remove(staleScratch[i]);
                }
            }
            staleScratch.Clear();
        }

        /// <summary>chosen 里是否真的含镜像（保真真身与地图实物不算）。</summary>
        internal static bool ContainsMirror(List<ThingCount> chosen)
        {
            if (chosen == null || chosen.Count == 0)
            {
                return false;
            }
            for (int i = 0; i < chosen.Count; i++)
            {
                Thing thing = chosen[i].Thing;
                if (thing != null && SDS_MirrorRegistry.IsMirror(thing))
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// W68 作用域：原版账单配料搜索期间登记「当前 Pawn」，供 IsUsableIngredient 判据使用。
    /// 只登记 / 还原，不改任何搜索参数；嵌套调用（W51 物化后反射重跑）按 __state 逐层还原。
    /// </summary>
    [HarmonyPatch(typeof(WorkGiver_DoBill), "TryFindBestBillIngredients",
        new[] { typeof(Bill), typeof(Pawn), typeof(Thing), typeof(List<ThingCount>),
            typeof(List<IngredientCount>) })]
    [HarmonyPriority(Priority.Low)]
    internal static class Patch_SDS_BillIngredientReachScope
    {
        public static void Prefix(Pawn pawn, out Pawn __state)
        {
            __state = SDS_MirrorReachGate.ScanningPawn;
            SDS_MirrorReachGate.ScanningPawn = pawn;
        }

        public static void Postfix(Pawn __state)
        {
            SDS_MirrorReachGate.ScanningPawn = __state;
        }
    }

    /// <summary>
    /// W68 账单配方取料：该 Pawn 无可达访问点时镜像不进入候选。
    /// 覆盖原版两条候选来源（IHaulSource 递归与区域枚举），拒绝后由原版自行给出缺料原因；
    /// 非镜像 / 无作用域 Pawn 一律原样放行。
    /// </summary>
    [HarmonyPatch(typeof(WorkGiver_DoBill), "IsUsableIngredient")]
    [HarmonyPriority(Priority.Low)]
    internal static class Patch_SDS_MirrorIngredientReachGate
    {
        public static bool Prefix(Thing t, ref bool __result)
        {
            try
            {
                if (t == null || !SDS_MirrorRegistry.Any || !SDS_MirrorRegistry.IsMirror(t))
                {
                    return true;
                }
                // 判据内部已处理无效 Pawn（返回 false = 放行）。
                if (!SDS_MirrorReachGate.Blocks(SDS_MirrorReachGate.ScanningPawn))
                {
                    return true;
                }
                __result = false;
                return false;
            }
            catch (Exception e)
            {
                SDS_Diag.ErrorOnce("镜像账单取料可达门判定失败（已交回原版）", e);
                return true;
            }
        }
    }

    /// <summary>
    /// W68 固定配料（生化舱 / 机械培育等）：该 Pawn 无可达访问点时，只要整份计划里
    /// 含镜像就按原版缺料处理。固定配料没有逐件谓词，只能在结果处复核（只读所选，不改实物）。
    /// </summary>
    [HarmonyPatch(typeof(WorkGiver_DoBill), nameof(WorkGiver_DoBill.TryFindBestFixedIngredients))]
    [HarmonyPriority(Priority.Low)]
    internal static class Patch_SDS_FixedIngredientReachGate
    {
        public static void Postfix(Pawn pawn, List<ThingCount> chosen, ref bool __result)
        {
            try
            {
                if (!__result || !SDS_MirrorReachGate.ContainsMirror(chosen)
                    || !SDS_MirrorReachGate.Blocks(pawn))
                {
                    return;
                }
                chosen.Clear();
                __result = false;
            }
            catch (Exception e)
            {
                SDS_Diag.ErrorOnce("固定配料镜像可达门判定失败（已交回原版）", e);
            }
        }
    }
}
