using System.Collections.Generic;
using RimWorld;
using Verse;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// 端点候选与可用性事实（§6.3）：枚举建筑 / Pawn / 机械体，本图可用性。
    /// 每次现读 Instance.State；建筑列表按 SDS_Rules.EndpointVersion 缓存，Pawn 实时扫描。
    /// </summary>
    internal sealed partial class SDS_EndpointProvider : ISDS_PortProvider
    {
        // P5：Pawn 句柄按「pawn + isSelf」复用；建筑句柄直接复用建筑自身的懒加载句柄。
        private const int PawnHandleCacheThreshold = 256;
        private static readonly Dictionary<Pawn, SDS_EndpointHandle> pawnHandles =
            new Dictionary<Pawn, SDS_EndpointHandle>();
        private static readonly Dictionary<Pawn, SDS_EndpointHandle> selfHandles =
            new Dictionary<Pawn, SDS_EndpointHandle>();

        /// <summary>E1：新档 / 退出时清空句柄缓存（句柄持有 Pawn 引用）。</summary>
        internal static void ResetHandleCaches()
        {
            pawnHandles.Clear();
            selfHandles.Clear();
        }

        private static SDS_EndpointHandle CachedBuildingHandle(Thing thing, ISDS_StorageEndpoint endpoint)
        {
            if (thing is Building_SDS_Core core)
            {
                return core.EndpointHandle;
            }
            if (thing is Building_SDS_Port port)
            {
                return port.EndpointHandle;
            }
            return SDS_EndpointHandle.ForBuilding(endpoint);
        }

        private static SDS_EndpointHandle CachedPawnHandle(Pawn pawn, bool self)
        {
            if (pawn == null)
            {
                return null;
            }
            Dictionary<Pawn, SDS_EndpointHandle> cache = self ? selfHandles : pawnHandles;
            if (cache.TryGetValue(pawn, out SDS_EndpointHandle cached) && cached != null)
            {
                return cached;
            }
            if (cache.Count >= PawnHandleCacheThreshold)
            {
                PrunePawnHandles(cache);
            }
            SDS_EndpointHandle handle = SDS_EndpointHandle.ForPawn(pawn, self);
            if (handle != null)
            {
                cache[pawn] = handle;
            }
            return handle;
        }

        private static void PrunePawnHandles(Dictionary<Pawn, SDS_EndpointHandle> cache)
        {
            List<Pawn> stale = null;
            foreach (KeyValuePair<Pawn, SDS_EndpointHandle> pair in cache)
            {
                Pawn pawn = pair.Key;
                if (pawn == null || pawn.Destroyed || !pawn.Spawned)
                {
                    (stale ?? (stale = new List<Pawn>())).Add(pawn);
                }
            }
            if (stale != null)
            {
                for (int i = 0; i < stale.Count; i++)
                {
                    if (stale[i] != null)
                    {
                        cache.Remove(stale[i]);
                    }
                }
            }
            if (cache.Count >= PawnHandleCacheThreshold)
            {
                cache.Clear();
            }
        }

        public void AppendCandidates(in SDS_EndpointQuery query, List<ISDS_Port> into)
        {
            if (into == null)
            {
                return;
            }
            Map map = query.map;
            if (map == null && query.actor != null)
            {
                map = query.actor.Map;
            }
            if (map == null || map.Disposed)
            {
                return;
            }
            SDS_VanillaState state = State();
            if (state == null)
            {
                return;
            }

            // 建筑端点：是否此刻可用（通电 / 本图有核心）留给 Core 的硬门实时判定。
            List<Thing> structures = state.StructuresOn(map);
            for (int i = 0; i < structures.Count; i++)
            {
                Thing thing = structures[i];
                if (thing == null || thing.Destroyed || !thing.Spawned || thing.Map != map
                    || ReferenceEquals(thing, query.actor))
                {
                    continue;
                }
                ISDS_StorageEndpoint endpoint = thing as ISDS_StorageEndpoint;
                if (endpoint == null)
                {
                    continue;
                }
                SDS_EndpointHandle handle = CachedBuildingHandle(thing, endpoint);
                if (handle != null)
                {
                    into.Add(handle);
                }
            }

            // 人端口：带芯片（含继承主人芯片的机械体）一律入候选，可用性实时判定。
            if (map.mapPawns != null)
            {
                IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
                for (int i = 0; i < pawns.Count; i++)
                {
                    Pawn pawn = pawns[i];
                    if (pawn == null || !pawn.Spawned || pawn.Map != map || pawn.Dead
                        || ReferenceEquals(pawn, query.actor))
                    {
                        continue;
                    }
                    if (SDS_ImplantUtility.EffectiveChipDef(pawn) == null)
                    {
                        continue;
                    }
                    into.Add(CachedPawnHandle(pawn, false));
                }
            }

            // 自身端口最后加入：距离恒 0，同距离时 Core 的排序会让它胜出。
            if (query.allowSelf && query.actor != null)
            {
                ISDS_Port self;
                if (TryGetSelfPort(query.actor, out self))
                {
                    into.Add(self);
                }
            }
        }

        public bool TryGetPort(Thing thing, out ISDS_Port port)
        {
            port = null;
            if (thing == null)
            {
                return false;
            }
            ISDS_StorageEndpoint endpoint = thing as ISDS_StorageEndpoint;
            if (endpoint != null)
            {
                port = CachedBuildingHandle(thing, endpoint);
                return port != null;
            }
            Pawn pawn = thing as Pawn;
            if (pawn != null && SDS_ImplantUtility.IsPortOperational(pawn))
            {
                port = CachedPawnHandle(pawn, false);
                return true;
            }
            return false;
        }

        public bool TryGetSelfPort(Pawn pawn, out ISDS_Port port)
        {
            port = null;
            if (pawn == null || pawn.Dead || !pawn.Spawned || pawn.Map == null)
            {
                return false;
            }
            if (!SDS_ImplantUtility.IsPortOperational(pawn))
            {
                return false;
            }
            port = CachedPawnHandle(pawn, true);
            return true;
        }

        /// <summary>本图可用：G &&（本图有可用核心 || 本图有可用 B 端口）。</summary>
        public bool IsLocalUsable(Map map)
        {
            if (map == null || map.Disposed || !SDS_Rules.Available)
            {
                return false;
            }
            return SDS_Rules.MapHasOperationalCore(map) || HasUsableBEndpointOn(map);
        }

        private bool HasUsableBEndpointOn(Map map)
        {
            if (map == null || map.mapPawns == null || !SDS_Rules.Available)
            {
                return false;
            }
            HediffDef chipB = SDS_HediffDefOf.ChipB;
            if (chipB == null)
            {
                return false;
            }
            IReadOnlyList<Pawn> pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn pawn = pawns[i];
                if (pawn == null || !pawn.Spawned || pawn.Map != map || pawn.Dead)
                {
                    continue;
                }
                if (SDS_ImplantUtility.EffectiveChipDef(pawn) == chipB
                    && SDS_ImplantUtility.IsPortOperational(pawn))
                {
                    return true;
                }
            }
            return false;
        }

        private static SDS_VanillaState State()
        {
            SDS_GameComponent_Grid grid = SDS_GameComponent_Grid.Instance;
            return grid != null ? grid.State : null;
        }
    }
}

