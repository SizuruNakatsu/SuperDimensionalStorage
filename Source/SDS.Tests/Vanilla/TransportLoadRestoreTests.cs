using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Xunit;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// W48 读档恢复：保真桶按行独占（同容器内不复用），虚拟展示物每行新建，
    /// 避免多行共享同一展示物 / 同一桶。
    /// </summary>
    public class TransportLoadRestoreTests
    {
        [Fact]
        public void RestoreDisplay_SameKey_TakesDistinctBuckets_ThenFailsClosed()
        {
            CoreTestKit.EnsureGameStub();
            RulesTestEnv.Create(capacity: 30);
            try
            {
                ThingDef def = CoreTestKit.Def("W48Bucket_" + Guid.NewGuid().ToString("N"));
                Assert.True(SDS_PreserveHooks.Register(thing => thing != null && thing.def == def));
                Thing first = CoreTestKit.Make(def);
                Thing second = CoreTestKit.Make(def);
                SDS_StockKey key = new SDS_StockKey(def, null, -1, true);
                List<SDS_PreservedBucket> buckets = new List<SDS_PreservedBucket>
                {
                    new SDS_PreservedBucket { things = new List<Thing> { first } },
                    new SDS_PreservedBucket { things = new List<Thing> { second } }
                };
                List<List<Thing>> used = new List<List<Thing>>();

                Thing firstDisplay = SDS_TransportVirtual.TryGetRestoreDisplay(key, buckets, used, out _);
                Thing secondDisplay = SDS_TransportVirtual.TryGetRestoreDisplay(key, buckets, used, out _);
                Thing thirdDisplay = SDS_TransportVirtual.TryGetRestoreDisplay(key, buckets, used, out _);

                Assert.NotNull(firstDisplay);
                Assert.NotNull(secondDisplay);
                Assert.NotSame(firstDisplay, secondDisplay);
                Assert.Null(thirdDisplay);
                Assert.Equal(2, used.Count);
            }
            finally
            {
                SDS_PreserveHooks.Reset();
            }
        }

        [Fact]
        public void RestorePool_SingleBucket_SecondRowFailsClosed()
        {
            CoreTestKit.EnsureGameStub();
            RulesTestEnv env = RulesTestEnv.Create(capacity: 30);
            env.AddStructure(SDS_StructureKind.Core);
            try
            {
                ThingDef def = CoreTestKit.Def("W48Pool_" + Guid.NewGuid().ToString("N"));
                def.canLoadIntoCaravan = true;
                Assert.True(SDS_PreserveHooks.Register(thing => thing != null && thing.def == def));
                Assert.True(SDS_Rules.TryDeposit(CoreTestKit.Make(def), env.Port, out _));

                SDS_StockKey key = new SDS_StockKey(def, null, -1, true);
                SDS_TransportVirtual.SDS_TransportLoadRestorePool pool =
                    new SDS_TransportVirtual.SDS_TransportLoadRestorePool(null);
                Thing first = pool.TryGetRestoreDisplay(key);
                Thing second = pool.TryGetRestoreDisplay(key);

                Assert.NotNull(first);
                Assert.Null(second);
            }
            finally
            {
                SDS_PreserveHooks.Reset();
            }
        }

        [Fact]
        public void RestoreDisplay_VirtualKey_ReturnsDistinctInstances()
        {
            CoreTestKit.EnsureGameStub();
            ThingDef def = CoreTestKit.Def("W48Virtual_" + Guid.NewGuid().ToString("N"));
            SDS_StockKey key = new SDS_StockKey(def, null, -1);
            Thing first = SDS_OutputUtility.MakeRestoredDisplayThing(key);
            Thing second = SDS_OutputUtility.MakeRestoredDisplayThing(key);

            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.NotSame(first, second);
            Assert.True(SDS_OutputUtility.TryGetDisplayKey(first, out SDS_StockKey firstKey));
            Assert.True(firstKey.SameAs(key));
        }
    }
}
