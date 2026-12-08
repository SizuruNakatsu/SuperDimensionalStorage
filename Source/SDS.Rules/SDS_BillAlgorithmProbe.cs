using System;
using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// 原版配料算法的唯一反射探针（P2 复核）：
    /// Vanilla 的虚拟 / 保真兜底与 ThirdModCompat 的保真适配器共用同一份签名解析与缓存。
    /// 入 / 出：无游戏状态，只解析并缓存 MethodInfo；签名不符时返回 false（调用方整块跳过）。
    /// 区别：与各调用点自行 AccessTools / SDS_CompatTools 解析不同，本类是唯一解析点。
    /// </summary>
    internal static class SDS_BillAlgorithmProbeImpl
    {
        private static MethodInfo findInSet;
        private static bool findInSetResolved;
        private static MethodInfo findInSetNoMix;
        private static bool findInSetNoMixResolved;

        /// <summary>TryFindBestBillIngredientsInSet 探针。入：无。出：true = 已解析。</summary>
        internal static bool TryGetFinder(out MethodInfo method)
        {
            if (!findInSetResolved)
            {
                findInSetResolved = true;
                findInSet = Resolve("TryFindBestBillIngredientsInSet",
                    new[]
                    {
                        typeof(List<Thing>), typeof(Bill), typeof(List<ThingCount>),
                        typeof(IntVec3), typeof(bool), typeof(List<IngredientCount>)
                    });
            }
            method = findInSet;
            return method != null;
        }

        /// <summary>TryFindBestIngredientsInSet_NoMixHelper 探针。入：无。出：true = 已解析。</summary>
        internal static bool TryGetNoMixFinder(out MethodInfo method)
        {
            if (!findInSetNoMixResolved)
            {
                findInSetNoMixResolved = true;
                findInSetNoMix = Resolve("TryFindBestIngredientsInSet_NoMixHelper",
                    new[]
                    {
                        typeof(List<Thing>), typeof(List<IngredientCount>), typeof(List<ThingCount>),
                        typeof(IntVec3), typeof(bool), typeof(List<IngredientCount>), typeof(Bill)
                    });
            }
            method = findInSetNoMix;
            return method != null;
        }

        /// <summary>按精确签名解析 private static 方法；找不到返回 null。</summary>
        private static MethodInfo Resolve(string name, Type[] parameters)
        {
            return typeof(WorkGiver_DoBill).GetMethod(name,
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null, parameters, null);
        }
    }
}
