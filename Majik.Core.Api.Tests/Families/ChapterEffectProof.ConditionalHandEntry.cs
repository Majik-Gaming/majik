using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal abstract partial class ChapterEffectProof
{
    private sealed class ConditionalHandEntry(Scene scene) : ChapterEffectProof
    {
        private readonly List<Permanent> _chosen = [];
        private bool _stocked;

        internal override void BeforeChapter()
        {
            if (!_stocked)
            {
                scene.Game.Place(scene.You, "Forest");
                scene.Game.Place(scene.You, "Forest");
                scene.Game.Place(scene.Game.Players.First(seat => seat != scene.You), "Island");
                _stocked = true;
            }
            var card = (Permanent)scene.Game.Place(scene.You, "Stonecoil Serpent", ZoneType.Hand);
            _chosen.Add(card);
            scene.Game.Script(scene.You).QueueFromHand(card);
        }

        internal override int EachTime(EffectDef expected) => 1;

        internal override int Done() => _chosen.Count(card => card.Zone == ZoneType.Battlefield);

        internal override void Check(EffectDef expected, int turns) =>
            Assert.All(_chosen, card =>
            {
                Assert.Equal(ZoneType.Battlefield, card.Zone);
                Assert.Equal(2, card.Counters.Count(CounterType.PlusOnePlusOne));
            });
    }
}
