using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using System;
using System.Collections.Generic;
using System.Reflection;
using Verse;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// "看得见"的唯一计数口径：目标量 = 本图可用端点 ? 账本量 : 0；补丁增量 = 目标量 − 原版已数到的物理曝光。
    /// 资源条 / 财富 / 可达性的读取补丁只消费这里，不各自推导"该加多少 / 该减多少"。
    /// </summary>
    internal static class SDS_Exposure
    {
        private const int CounterMinIntervalTicks = 30;

        private static readonly Dictionary<Map, SDS_ReadVersions> counterVersions =
            new Dictionary<Map, SDS_ReadVersions>();

        /// <summary>
        /// P11：本图「是否暴露网格」的同 tick 记忆化。
        /// 失效条件 = 换 tick 或端点版本变化；同一 tick 内电力翻转最坏滞后 1 tick。
        /// </summary>
        private struct MapVisibility
        {
            public int tick;
            public int endpointVersion;
            public bool value;
        }

        private static readonly Dictionary<Map, MapVisibility> mapVisibilityCache =
            new Dictionary<Map, MapVisibility>();
        private static ISDS_PortProvider visibilityPorts;

        /// <summary>ResourceCounter → Map 的反射结果缓存（P3）；容量上限防跨档滞留。</summary>
        private static readonly Dictionary<ResourceCounter, Map> counterMaps =
            new Dictionary<ResourceCounter, Map>();
        private static FieldInfo counterMapField;

        private static readonly List<SDS_StockKey> injectedKeys = new List<SDS_StockKey>();
        private static readonly List<SDS_StockKey> injectedMirrorKeys = new List<SDS_StockKey>();
        private static readonly List<SDS_StockKey> defKeyScratch = new List<SDS_StockKey>();
        private static readonly List<Thing> preservedScratch = new List<Thing>();
        private static readonly List<Thing> anchorScratch = new List<Thing>();
        private static readonly List<ISDS_Port> anchorPortScratch = new List<ISDS_Port>();

        // 资源条单次刷新内的保真按 def 聚合（P4）与槽组覆盖格缓存（P8）。
        private static readonly Dictionary<ThingDef, long> preservedCountByDef =
            new Dictionary<ThingDef, long>();
        private static bool counterPassActive;
        private static bool preservedAggBuilt;

        private struct GroupCoverKey : IEquatable<GroupCoverKey>
        {
            public Map map;
            public IntVec3 cell;

            public bool Equals(GroupCoverKey other)
            {
                return map == other.map && cell == other.cell;
            }

            public override bool Equals(object obj)
            {
                return obj is GroupCoverKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return ((map != null ? map.uniqueID : 0) * 397) ^ cell.GetHashCode();
                }
            }
        }

        private static readonly Dictionary<GroupCoverKey, int> groupCoverCache =
            new Dictionary<GroupCoverKey, int>();
        private static bool groupCoverActive;

        internal static void Reset()
        {
            counterVersions.Clear();
            mapVisibilityCache.Clear();
            visibilityPorts = null;
            counterMaps.Clear();
            counterMapField = null;
            injectedKeys.Clear();
            injectedMirrorKeys.Clear();
            defKeyScratch.Clear();
            preservedScratch.Clear();
            anchorScratch.Clear();
            anchorPortScratch.Clear();
            preservedCountByDef.Clear();
            counterPassActive = false;
            preservedAggBuilt = false;
            groupCoverCache.Clear();
            groupCoverActive = false;
        }

        /// <summary>
        /// 资源条单次注入的开始：开启 P4/P8 的单次刷新内缓存。
        /// 调用方必须在 finally 中调用 <see cref="EndCounterPass"/>。
        /// </summary>
        internal static void BeginCounterPass()
        {
            counterPassActive = true;
            preservedAggBuilt = false;
            preservedCountByDef.Clear();
            groupCoverActive = true;
            groupCoverCache.Clear();
        }

        internal static void EndCounterPass()
        {
            counterPassActive = false;
            preservedAggBuilt = false;
            preservedCountByDef.Clear();
            groupCoverActive = false;
            groupCoverCache.Clear();
        }

        /// <summary>ResourceCounter → Map 的惰性反射解析（P3）；未命中才反射。</summary>
        internal static Map MapOfCounter(ResourceCounter counter)
        {
            if (counter == null)
            {
                return null;
            }
            if (counterMaps.TryGetValue(counter, out Map map) && map != null && !map.Disposed)
            {
                return map;
            }
            if (counterMapField == null)
            {
                counterMapField = AccessTools.Field(typeof(ResourceCounter), "map");
            }
            map = counterMapField != null ? counterMapField.GetValue(counter) as Map : null;
            if (map != null)
            {
                if (counterMaps.Count >= 64)
                {
                    counterMaps.Clear();
                }
                counterMaps[counter] = map;
            }
            return map;
        }

        // ---------- 地图视角口径 / 暴露口径 ----------

        /// <summary>
        /// W69：玩家能否把视角切到这张图。
        /// 判据不新造语义，与原版 `MapParent.GetGizmos` 的「显示地图」按钮同源：
        /// 世界对象表里存在该图的 `MapParent` 且它可被选中；口袋图只进 `Find.World.pocketMaps`、
        /// 不在世界对象表，因此只有作为「当前图」时才成立。
        /// 除镜像删除 / 撤离外，按图维护 / 计数 / 诊断只处理返回 true 的图。
        /// </summary>
        // RULE:W69
        internal static bool IsPlayerViewable(Map map)
        {
            if (map == null || map.Disposed)
            {
                return false;
            }
            if (Find.CurrentMap == map)
            {
                return true;
            }
            MapParent parent = map.Parent;
            if (parent == null || parent.Destroyed || !parent.SelectableNow)
            {
                return false;
            }
            World world = Find.World;
            return world != null && world.worldObjects != null && world.worldObjects.Contains(parent);
        }

        /// <summary>
        /// 该图是否把超维库存暴露给原版枚举：玩家可切视角（W69） + G + 本图存在可用端点（建筑或 B 端口）。
        /// </summary>
        internal static bool MapExposesGrid(Map map)
        {
            if (map == null || map.Disposed || !IsPlayerViewable(map))
            {
                return false;
            }
            ISDS_PortProvider ports = SDS_Host.Ports;
            if (ports == null)
            {
                return false;
            }
            // 宿主被替换（测试 / 重装）：整表失效，避免把旧宿主的结论带进新宿主。
            if (!ReferenceEquals(visibilityPorts, ports))
            {
                mapVisibilityCache.Clear();
                visibilityPorts = ports;
            }
            int now = GenTicks.TicksGame;
            int endpointVersion = SDS_Rules.EndpointVersion;
            if (mapVisibilityCache.TryGetValue(map, out MapVisibility cached)
                && cached.tick == now && cached.endpointVersion == endpointVersion)
            {
                return cached.value;
            }
            bool value = ports.IsLocalUsable(map);
            if (mapVisibilityCache.Count >= 64)
            {
                mapVisibilityCache.Clear();
            }
            mapVisibilityCache[map] = new MapVisibility
            {
                tick = now,
                endpointVersion = endpointVersion,
                value = value
            };
            return value;
        }

        /// <summary>
        /// 本图暴露 / 金库锚点，按固定优先级：核心 → 锚点（Port）→ 其它建筑端点
        /// → 带芯片殖民者 → 带芯片机械体 / 其它 Pawn。同类按 thingIDNumber 最小者，
        /// 避免注册顺序变化导致金库锚点漂移。
        /// </summary>
        internal static bool TryGetExposureAnchor(Map map, out Thing anchor)
        {
            anchor = null;
            AppendExposureAnchors(map, anchorScratch);
            if (anchorScratch.Count == 0)
            {
                return false;
            }
            anchor = anchorScratch[0];
            return anchor != null;
        }

        /// <summary>
        /// 按金库落点优先级输出本图可用锚点：核心 → 锚点（Port）→ 其它建筑端点
        /// → 殖民者 → 其它 Pawn。调用方按列表顺序挑选第一个可用访问格。
        /// </summary>
        internal static void AppendExposureAnchors(Map map, List<Thing> into)
        {
            if (into == null)
            {
                return;
            }
            into.Clear();
            ISDS_PortProvider ports = SDS_Host.Ports;
            if (ports == null || map == null || !SDS_Rules.Available)
            {
                return;
            }
            SDS_EndpointQuery query = default;
            query.op = SDS_EndpointOp.Withdraw;
            query.map = map;
            query.requireReach = false;
            query.allowSelf = false;
            query.requireStock = false;
            anchorPortScratch.Clear();
            ports.AppendCandidates(query, anchorPortScratch);
            Thing bestCore = null;
            Thing bestPort = null;
            Thing bestOtherBuilding = null;
            Pawn bestColonist = null;
            Pawn bestOtherPawn = null;
            for (int i = 0; i < anchorPortScratch.Count; i++)
            {
                ISDS_Port port = anchorPortScratch[i];
                if (port == null || !port.Operational || port.Thing == null)
                {
                    continue;
                }
                if (port.Pawn == null)
                {
                    Thing thing = port.Thing;
                    if (thing is Building_SDS_Core)
                    {
                        if (bestCore == null || thing.thingIDNumber < bestCore.thingIDNumber)
                        {
                            bestCore = thing;
                        }
                    }
                    else if (thing is Building_SDS_Port)
                    {
                        if (bestPort == null || thing.thingIDNumber < bestPort.thingIDNumber)
                        {
                            bestPort = thing;
                        }
                    }
                    else if (bestOtherBuilding == null
                        || thing.thingIDNumber < bestOtherBuilding.thingIDNumber)
                    {
                        bestOtherBuilding = thing;
                    }
                    continue;
                }
                Pawn pawn = port.Pawn;
                bool playerColonist = pawn.Faction != null && pawn.Faction == Faction.OfPlayer
                    && pawn.RaceProps != null && pawn.RaceProps.Humanlike;
                if (playerColonist)
                {
                    if (bestColonist == null || pawn.thingIDNumber < bestColonist.thingIDNumber)
                    {
                        bestColonist = pawn;
                    }
                }
                else if (bestOtherPawn == null || pawn.thingIDNumber < bestOtherPawn.thingIDNumber)
                {
                    bestOtherPawn = pawn;
                }
            }
            if (bestCore != null)
            {
                into.Add(bestCore);
            }
            if (bestPort != null)
            {
                into.Add(bestPort);
            }
            if (bestOtherBuilding != null)
            {
                into.Add(bestOtherBuilding);
            }
            if (bestColonist != null)
            {
                into.Add(bestColonist);
            }
            if (bestOtherPawn != null)
            {
                into.Add(bestOtherPawn);
            }
        }

        /// <summary>规范暴露图：优先玩家主基地，否则第一张暴露图（同一份库存只在这里补一次）。</summary>
        internal static Map CanonicalExposureMap()
        {
            if (Current.Game == null)
            {
                return null;
            }
            try
            {
                Map home = Find.AnyPlayerHomeMap;
                if (home != null && MapExposesGrid(home))
                {
                    return home;
                }
                List<Map> maps = Find.Maps;
                if (maps == null)
                {
                    return null;
                }
                for (int i = 0; i < maps.Count; i++)
                {
                    if (maps[i] != null && MapExposesGrid(maps[i]))
                    {
                        return maps[i];
                    }
                }
            }
            catch (Exception e)
            {
                // 宿主未就绪（读档 / 测试壳）：本次按"无规范图"处理，不阻断任何读取路径。
                SDS_Diag.ErrorOnce("暴露/规范地图查询失败（本次按无暴露处理）", e);
            }
            return null;
        }

        // ---------- 资源条 ----------

        /// <summary>ResourceCounter 的单品类校正量。</summary>
        internal static long CounterAdjust(Map map, SDS_StockKey key, bool exposed)
        {
            ISDS_LedgerRead ledger = SDS_Core.Ledger;
            if (map == null || key == null || ledger == null)
            {
                return 0L;
            }
            long expected = exposed ? ledger.GetCount(key) : 0L;
            long physical = SDS_MirrorService.MirrorExposureOnResourceCounter(map, key);
            // 镜像存在但原版没有数到（迷雾 / 不新鲜）时目标为 0，不按账本兜底。
            if (physical == 0L && SDS_MirrorService.TryGetMirror(map, key, out _))
            {
                return 0L;
            }
            return expected - physical;
        }

        /// <summary>本图资源条里为某个 def 注入的总量（虚拟 + 保真，def 级唯一口径）。</summary>
        internal static long InjectedOnCounter(Map map, ThingDef def, bool exposed)
        {
            ISDS_LedgerRead ledger = SDS_Core.Ledger;
            if (map == null || def == null || ledger == null)
            {
                return 0L;
            }
            long total = 0L;
            ledger.CopyKeysForDef(def, injectedKeys);
            for (int i = 0; i < injectedKeys.Count; i++)
            {
                total += CounterAdjust(map, injectedKeys[i], exposed);
            }
            SDS_MirrorService.CopyMirrorKeys(map, injectedMirrorKeys);
            for (int i = 0; i < injectedMirrorKeys.Count; i++)
            {
                SDS_StockKey key = injectedMirrorKeys[i];
                if (key == null || key.thingDef != def || ContainsKey(injectedKeys, key))
                {
                    continue;
                }
                total += CounterAdjust(map, key, exposed);
            }
            if (exposed)
            {
                total += PreservedCountOfDef(def);
            }
            return total;
        }

        private static bool ContainsKey(List<SDS_StockKey> keys, SDS_StockKey key)
        {
            if (keys == null || key == null)
            {
                return false;
            }
            for (int i = 0; i < keys.Count; i++)
            {
                SDS_StockKey candidate = keys[i];
                if (ReferenceEquals(candidate, key)
                    || (candidate != null && candidate.SameAs(key)))
                {
                    return true;
                }
            }
            return false;
        }

        // ---------- 总量口径 ----------

        /// <summary>该 def 在超维空间里的物理总量（不扣预留）：虚拟按 def 汇总，保真按外壳 def 计件。</summary>
        internal static long LedgerTotalForDef(ThingDef def)
        {
            ISDS_LedgerRead ledger = SDS_Core.Ledger;
            if (ledger == null || def == null)
            {
                return 0L;
            }
            long total = 0L;
            defKeyScratch.Clear();
            ledger.CopyKeysForDef(def, defKeyScratch);
            for (int i = 0; i < defKeyScratch.Count; i++)
            {
                total += ledger.GetCount(defKeyScratch[i]);
            }
            return total + PreservedCountOfDef(def);
        }

        /// <summary>
        /// `PlayerItemAccessibilityUtility.Accessible` 的账本投影：
        /// 非镜像 holder 实物 + 账本 + 保真。是否接管由调用方的 <see cref="SDS_Selection.GridAccessibleFrom"/> 决定。
        /// </summary>
        internal static long AccessibleTotal(ThingDef def)
        {
            if (def == null)
            {
                return 0L;
            }
            return SDS_Selection.NonMirrorAccessibleCount(def) + LedgerTotalForDef(def);
        }

        /// <summary>保真通道按外壳 def 计件（与原版 ThingsOfDef 口径一致）。</summary>
        internal static long PreservedCountOfDef(ThingDef def)
        {
            ISDS_LedgerRead ledger = SDS_Core.Ledger;
            if (ledger == null || def == null)
            {
                return 0L;
            }
            if (counterPassActive)
            {
                EnsurePreservedAgg(ledger);
                return preservedCountByDef.TryGetValue(def, out long cached) ? cached : 0L;
            }
            long total = 0L;
            preservedScratch.Clear();
            ledger.AppendPreservedThings(preservedScratch);
            for (int i = 0; i < preservedScratch.Count; i++)
            {
                Thing thing = preservedScratch[i];
                if (thing != null && thing.def == def)
                {
                    total += thing.stackCount;
                }
            }
            return total;
        }

        /// <summary>资源条单次刷新内构建一次 def → 保真件数（P4）。</summary>
        private static void EnsurePreservedAgg(ISDS_LedgerRead ledger)
        {
            if (preservedAggBuilt)
            {
                return;
            }
            preservedAggBuilt = true;
            preservedCountByDef.Clear();
            if (ledger == null)
            {
                return;
            }
            preservedScratch.Clear();
            ledger.AppendPreservedThings(preservedScratch);
            for (int i = 0; i < preservedScratch.Count; i++)
            {
                Thing thing = preservedScratch[i];
                if (thing == null || thing.def == null)
                {
                    continue;
                }
                preservedCountByDef.TryGetValue(thing.def, out long count);
                preservedCountByDef[thing.def] = count + thing.stackCount;
            }
        }

        /// <summary>
        /// 该格被多少个原版 SlotGroup 覆盖（P8）：资源条单次刷新内按格缓存。
        /// 语义保留「同格可属于多个 SlotGroup」的重复计数口径。
        /// </summary>
        internal static int CoveringSlotGroupCount(Map map, IntVec3 cell)
        {
            if (map == null)
            {
                return 0;
            }
            if (!groupCoverActive)
            {
                return CountCoveringSlotGroups(map, cell);
            }
            GroupCoverKey key = new GroupCoverKey { map = map, cell = cell };
            if (groupCoverCache.TryGetValue(key, out int cached))
            {
                return cached;
            }
            int count = CountCoveringSlotGroups(map, cell);
            groupCoverCache[key] = count;
            return count;
        }

        private static int CountCoveringSlotGroups(Map map, IntVec3 cell)
        {
            HaulDestinationManager manager = map.haulDestinationManager;
            if (manager == null)
            {
                return 0;
            }
            List<SlotGroup> groups = manager.AllGroupsListForReading;
            int containing = 0;
            for (int i = 0; i < groups.Count; i++)
            {
                SlotGroup group = groups[i];
                if (group != null && group.CellsList.Contains(cell))
                {
                    containing++;
                }
            }
            return containing;
        }

        // ---------- 财富 ----------

        /// <summary>
        /// WealthWatcher 的单图校正量：
        ///  规范图 = 账本虚拟财富 + 保真 − 本图实际镜像财富；
        ///  其它图 / 不暴露图 / 不计入财富 = − 本图实际镜像财富。
        /// </summary>
        internal static float WealthAdjust(Map map)
        {
            ISDS_LedgerRead ledger = SDS_Core.Ledger;
            if (map == null || ledger == null)
            {
                return 0f;
            }
            float actual = SDS_MirrorService.MirrorWealthOn(map);
            if (SDS_Config.ExcludeGridFromWealth)
            {
                return -actual;
            }
            if (!MapExposesGrid(map) || CanonicalExposureMap() != map)
            {
                return -actual;
            }
            return LedgerVirtualWealth(map) + PreservedWealth() - actual;
        }

        private static float LedgerVirtualWealth(Map map)
        {
            ISDS_LedgerRead ledger = SDS_Core.Ledger;
            if (map == null || ledger == null)
            {
                return 0f;
            }
            float sum = 0f;
            IReadOnlyList<SDS_StockEntry> snapshot = ledger.SnapshotView;
            for (int i = 0; i < snapshot.Count; i++)
            {
                SDS_StockEntry entry = snapshot[i];
                if (entry == null || entry.key == null || entry.key.preserved
                    || entry.key.thingDef == null || entry.count <= 0
                    || !entry.key.thingDef.EverHaulable)
                {
                    continue;
                }
                if (SDS_MirrorService.TryGetMirror(map, entry.key, out Thing mirror))
                {
                    if (mirror != null && mirror.Spawned && !mirror.PositionHeld.Fogged(map))
                    {
                        sum += mirror.MarketValue * mirror.stackCount;
                    }
                    continue;
                }
                // 镜像缺失（建镜失败窗口）：按账本单位市值兜底。
                Thing probe = SDS_OutputUtility.CachedDisplayThing(entry.key);
                if (probe != null)
                {
                    sum += probe.MarketValue * entry.count;
                }
            }
            return sum;
        }

        internal static float PreservedWealth()
        {
            ISDS_LedgerRead ledger = SDS_Core.Ledger;
            if (ledger == null)
            {
                return 0f;
            }
            float total = 0f;
            preservedScratch.Clear();
            ledger.AppendPreservedThings(preservedScratch);
            for (int i = 0; i < preservedScratch.Count; i++)
            {
                Thing thing = preservedScratch[i];
                if (thing != null && !thing.Destroyed && thing.def != null && thing.def.EverHaulable)
                {
                    total += thing.MarketValue * thing.stackCount;
                }
            }
            return total;
        }

        // ---------- 资源条刷新 ----------

        private static SDS_ReadVersions Capture()
        {
            return SDS_Rules.CaptureReadVersions();
        }

        internal static bool TryBeginCounterRefresh(Map map)
        {
            if (map == null || map.resourceCounter == null)
            {
                return false;
            }
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            // 原版这一 tick 自己会整表重算，不做第二遍。
            if (now % 204 == 0)
            {
                return false;
            }
            SDS_ReadVersions version = Capture();
            bool known = counterVersions.TryGetValue(map, out SDS_ReadVersions seen);
            if (known && SDS_Rules.SameReadVersions(version, seen))
            {
                return false;
            }
            // seen.tick 与 now 取同一游戏 tick，无需第二张刷新时间表。
            if (known && now - seen.tick < CounterMinIntervalTicks)
            {
                return false;
            }
            if (!MapExposesGrid(map))
            {
                return false;
            }
            if (counterVersions.Count > 32)
            {
                counterVersions.Clear();
            }
            counterVersions[map] = version;
            return true;
        }

        internal static void ForceCounterRefresh(Map map)
        {
            if (map == null || map.resourceCounter == null)
            {
                return;
            }
            int now = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
            if (counterVersions.TryGetValue(map, out SDS_ReadVersions seen) && seen.tick == now)
            {
                return;
            }
            if (counterVersions.Count > 32)
            {
                counterVersions.Clear();
            }
            counterVersions[map] = Capture();
            map.resourceCounter.UpdateResourceCounts();
        }
    }
}
