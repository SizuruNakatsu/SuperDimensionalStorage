using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using System;
using System.Collections.Generic;
using Verse;
using Verse.AI;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// 镜像清单阀门（W67）：四个清单场景共用的唯一判据与唯一剥离实现。
    /// 判据只看登记身份（覆盖自定义 thingClass 回退成实物类的镜像），不看代理类型、不看 PlayerSellableNow。
    /// 阀门①交易 / ②发射 / ③编成 / ④装载；④复用③的同一清单，不另设挂点。
    /// </summary>
    // RULE:W67
    internal static class SDS_MirrorValve
    {
        /// <summary>唯一判据：登记身份即镜像，含回退成普通实物类的镜像。</summary>
        internal static bool Blocks(Thing thing)
        {
            return SDS_MirrorRegistry.IsMirror(thing);
        }

        /// <summary>阀门②：惰性枚举结果剥离（AllLaunchableThingsForTrade）。</summary>
        internal static IEnumerable<Thing> WithoutMirrors(IEnumerable<Thing> source)
        {
            if (source == null)
            {
                yield break;
            }
            foreach (Thing thing in source)
            {
                if (!Blocks(thing))
                {
                    yield return thing;
                }
            }
        }

        /// <summary>阀门③④：List 结果原地剥离（AllReachableColonyItems，装载清单复用同一来源）。</summary>
        internal static bool RemoveMirrors(List<Thing> things)
        {
            if (things == null)
            {
                return false;
            }
            bool removed = false;
            for (int i = things.Count - 1; i >= 0; i--)
            {
                if (Blocks(things[i]))
                {
                    things.RemoveAt(i);
                    removed = true;
                }
            }
            return removed;
        }

        /// <summary>
        /// 阀门①：交易 deal 清单级剥离（本地商人 / 轨道 / 远程 / 赠送共用）。
        /// 只删除「本次确实移除过镜像且两侧皆空」的行，避免误删没有 things 的特殊行。
        /// </summary>
        internal static bool StripTradeDeal(TradeDeal deal)
        {
            if (deal == null)
            {
                return true;
            }
            List<Tradeable> tradeables = deal.AllTradeables;
            for (int i = tradeables.Count - 1; i >= 0; i--)
            {
                Tradeable tradeable = tradeables[i];
                if (tradeable == null)
                {
                    continue;
                }
                if (RemoveMirrors(tradeable.thingsColony)
                    && tradeable.thingsColony.Count == 0 && tradeable.thingsTrader.Count == 0)
                {
                    tradeables.RemoveAt(i);
                }
            }
            for (int i = 0; i < tradeables.Count; i++)
            {
                Tradeable tradeable = tradeables[i];
                if (tradeable != null && ContainsMirror(tradeable.thingsColony))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool ContainsMirror(List<Thing> things)
        {
            if (things == null)
            {
                return false;
            }
            for (int i = 0; i < things.Count; i++)
            {
                if (Blocks(things[i]))
                {
                    return true;
                }
            }
            return false;
        }
    }

    // ============================ 7 个镜像行为守卫 ============================

    /// <summary>镜像代表"已经在超维仓库里"：让原版"必须放在储存区里"的路径自然看到它。</summary>
    [HarmonyPatch(typeof(StoreUtility), nameof(StoreUtility.IsInAnyStorage))]
    [HarmonyPriority(Priority.Low)]
    internal static class Patch_SDS_MirrorIsInStorage
    {
        public static void Postfix(Thing t, ref bool __result)
        {
            if (!__result && SDS_MirrorRegistry.Any && SDS_MirrorRegistry.IsMirror(t))
            {
                __result = true;
            }
        }
    }

    /// <summary>IsInValidStorage：镜像不是"等待搬运的松散物"，而是已在超维仓库里。</summary>
    [HarmonyPatch(typeof(StoreUtility), nameof(StoreUtility.IsInValidStorage))]
    [HarmonyPriority(Priority.Low)]
    internal static class Patch_SDS_MirrorIsInValidStorage
    {
        public static bool Prefix(Thing t, ref bool __result)
        {
            if (t == null || !SDS_MirrorRegistry.Any || !SDS_MirrorRegistry.IsMirror(t))
            {
                return true;
            }
            __result = true;
            return false;
        }
    }

    /// <summary>存储优先级取全局唯一来源，而不是走金库槽位得到的 Unstored。</summary>
    [HarmonyPatch(typeof(StoreUtility), nameof(StoreUtility.CurrentStoragePriorityOf))]
    [HarmonyPriority(Priority.Low)]
    internal static class Patch_SDS_MirrorStoragePriority
    {
        public static bool Prefix(Thing t, bool forced, ref StoragePriority __result)
        {
            if (t == null || !SDS_MirrorRegistry.Any || !SDS_MirrorRegistry.IsMirror(t))
            {
                return true;
            }
            __result = SDS_VanillaState.CurrentStoragePriority;
            return false;
        }
    }

    /// <summary>
    /// W53：镜像的"当前存储目的地"代理（每图一个、不 spawn、不注册），是镜像存储事实的唯一来源：
    /// `CurrentHaulDestinationOf` 返回它 → `IsInAnyStorage` / `IsInValidStorage` 为真、
    /// `CurrentStoragePriorityOf` 取存档级优先级；W52 的「严格更高优先级才流出」据此成立。
    /// Accepts 恒 true（镜像代表仓库里的实物）；HaulDestinationEnabled=false。
    /// </summary>
    internal sealed class SDS_MirrorHaulDestination : IHaulDestination
    {
        private static readonly Dictionary<Map, SDS_MirrorHaulDestination> cache =
            new Dictionary<Map, SDS_MirrorHaulDestination>();

        internal static void Reset()
        {
            cache.Clear();
        }

        private readonly StorageSettings settings;

        private SDS_MirrorHaulDestination(Map map)
        {
            Map = map;
            // 优先级只在 GetStoreSettings 里按存档级来源同步；构造期写入是重复赋值。
            settings = new StorageSettings(this);
        }

        internal static SDS_MirrorHaulDestination For(Map map)
        {
            if (map == null)
            {
                return null;
            }
            if (cache.TryGetValue(map, out SDS_MirrorHaulDestination proxy) && proxy != null)
            {
                return proxy;
            }
            if (cache.Count > 32)
            {
                cache.Clear();
            }
            proxy = new SDS_MirrorHaulDestination(map);
            cache[map] = proxy;
            return proxy;
        }

        public IntVec3 Position
        {
            get { return Map.Center; }
        }

        public Map Map { get; }

        public bool HaulDestinationEnabled
        {
            get { return false; }
        }

        public bool Accepts(Thing t)
        {
            return t != null && !t.Destroyed;
        }

        public bool StorageTabVisible
        {
            get { return false; }
        }

        public StorageSettings GetStoreSettings()
        {
            StoragePriority target = SDS_VanillaState.CurrentStoragePriority;
            if (settings.Priority != target)
            {
                settings.Priority = target;
            }
            return settings;
        }

        public StorageSettings GetParentStoreSettings()
        {
            return null;
        }

        public void Notify_SettingsChanged()
        {
        }
    }

    [HarmonyPatch(typeof(StoreUtility), nameof(StoreUtility.CurrentHaulDestinationOf))]
    [HarmonyPriority(Priority.Low)]
    internal static class Patch_SDS_MirrorHaulDestination
    {
        public static void Postfix(Thing t, ref IHaulDestination __result)
        {
            try
            {
                if (t == null || !SDS_MirrorRegistry.Any || !SDS_MirrorRegistry.IsMirror(t))
                {
                    return;
                }
                SDS_MirrorHaulDestination proxy = SDS_MirrorHaulDestination.For(t.MapHeld);
                if (proxy != null)
                {
                    __result = proxy;
                }
            }
            catch (Exception e)
            {
                SDS_Diag.ErrorOnce("镜像仓库代理解析失败（已忽略，保留原版目的地）", e);
            }
        }
    }

    [HarmonyPatch(typeof(TradeUtility), nameof(TradeUtility.AllLaunchableThingsForTrade))]
    [HarmonyPriority(Priority.Low)]
    internal static class Patch_SDS_MirrorNotLaunchable
    {
        public static void Postfix(ref IEnumerable<Thing> __result)
        {
            __result = SDS_MirrorValve.WithoutMirrors(__result);
        }
    }

    /// <summary>远行队编成 / 运输舱装载的原始清单里摘掉镜像（展示物另行注入）。</summary>
    [HarmonyPatch(typeof(CaravanFormingUtility), nameof(CaravanFormingUtility.AllReachableColonyItems))]
    [HarmonyPriority(Priority.Low)]
    internal static class Patch_SDS_MirrorNotCaravanItem
    {
        public static void Postfix(List<Thing> __result)
        {
            SDS_MirrorValve.RemoveMirrors(__result);
        }
    }
}
