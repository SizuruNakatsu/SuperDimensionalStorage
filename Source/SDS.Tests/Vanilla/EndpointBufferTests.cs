using System.Collections.Generic;
using RimWorld;
using Verse;
using Xunit;

namespace SuperDimensionalStorage
{
    /// <summary>
    /// 修复二（失败退路）的 Vanilla 侧回归：输入缓冲的 flush 不可重入。
    /// 构造「def 可销毁、但 Destroy 不生效」的实物（模拟第三方 Thing 子类覆写 Destroy），
    /// 走与第三方容器契约相同的 ThingOwner.TryAdd 入口；断言失败回挂只记录一次、不递归。
    /// </summary>
    public class EndpointBufferTests
    {
        [Fact]
        public void FailedFlush_DoesNotReenterBuffer()
        {
            ProgramState previousState = Current.ProgramState;
            LoadSaveMode previousScribe = Scribe.mode;
            RulesTestEnv env = RulesTestEnv.Create(capacity: 30);
            env.AddStructure(SDS_StructureKind.Core);
            Current.ProgramState = ProgramState.Playing;
            Scribe.mode = LoadSaveMode.Inactive;
            try
            {
                ThingDef itemDef = CoreTestKit.Def("W66Sticky_" + System.Guid.NewGuid().ToString("N"));
                itemDef.thingClass = typeof(StickyThing);
                StickyThing thing = (StickyThing)CoreTestKit.Make(itemDef, 3);

                ThingDef endpointDef = CoreTestKit.Def("W66BufferEndpoint");
                endpointDef.thingClass = typeof(FakeEndpoint);
                FakeEndpoint endpoint = (FakeEndpoint)CoreTestKit.Make(endpointDef);
                SDS_EndpointBuffer buffer = (SDS_EndpointBuffer)endpoint.InputBuffer;

                // 外部写入 → 立即 flush → 销毁未生效 → 回挂缓冲（旧实现会再次触发 flush 直至栈溢出）。
                Assert.True(buffer.TryAdd(thing, false));
                Assert.Equal(1, thing.DestroyCalls);
                Assert.Single(buffer);
                Assert.Same(thing, buffer[0]);
                Assert.Equal(3, thing.stackCount);
                Assert.False(thing.Destroyed);
                Assert.Equal(0L, env.Ledger.GetCount(new SDS_StockKey(itemDef, null, -1)));
            }
            finally
            {
                Scribe.mode = previousScribe;
                Current.ProgramState = previousState;
            }
        }

        /// <summary>销毁永远不生效：模拟第三方 Thing 子类覆写 Destroy。</summary>
        private sealed class StickyThing : Thing
        {
            public int DestroyCalls;

            public override void Destroy(DestroyMode mode)
            {
                DestroyCalls++;
            }
        }

        /// <summary>最小端点壳：只为让 SDS_EndpointBuffer 拿到 ISDS_StorageEndpoint 与可用性事实。</summary>
        private sealed class FakeEndpoint : Thing, ISDS_StorageEndpoint
        {
            private readonly ThingOwner buffer;

            public FakeEndpoint()
            {
                buffer = new SDS_EndpointBuffer(this);
            }

            public bool Operational => true;

            public ThingOwner InputBuffer => buffer;

            bool IHaulDestination.HaulDestinationEnabled => true;

            bool IHaulDestination.Accepts(Thing t)
            {
                return SDS_EndpointUtility.Accepts(SDS_EndpointHandle.ForBuilding(this), t, false);
            }

            int IHaulEnroute.SpaceRemainingFor(ThingDef stuff)
            {
                return SDS_EndpointUtility.EnrouteSpace;
            }

            StorageSettings IStoreSettingsParent.GetStoreSettings()
            {
                return null;
            }

            StorageSettings IStoreSettingsParent.GetParentStoreSettings()
            {
                return null;
            }

            bool IStoreSettingsParent.StorageTabVisible => false;

            void IStoreSettingsParent.Notify_SettingsChanged()
            {
            }

            ThingOwner IThingHolder.GetDirectlyHeldThings()
            {
                return buffer;
            }

            void IThingHolder.GetChildHolders(List<IThingHolder> outChildren)
            {
            }
        }
    }
}
