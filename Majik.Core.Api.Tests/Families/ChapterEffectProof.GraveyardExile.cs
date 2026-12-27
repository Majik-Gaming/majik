using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal abstract partial class ChapterEffectProof
{
    private sealed class GraveyardExile(Scene scene) : ChapterEffectProof
    {
        private readonly List<Card> _placed = [];
        private readonly List<LifeChangedEvent> _changes = scene.Game.Record<LifeChangedEvent>();

        internal override void BeforeChapter()
        {
            _placed.Add(scene.Game.Place(scene.You, "Grizzly Bears", ZoneType.Graveyard));
            _placed.Add(scene.Game.Place(scene.You, "Ornithopter", ZoneType.Graveyard));
            _placed.Add(scene.Game.Place(scene.You, "Forest", ZoneType.Graveyard));
            scene.Game.Script(scene.You).QueueTargets([scene.You]);
        }

        internal override int EachTime(EffectDef expected) => 2 * (scene.Game.Players.Count - 1);

        internal override int Done() => _changes.Sum(change => change.PreviousLife - change.NewLife);

        internal override void Check(EffectDef expected, int turns)
        {
            _placed.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
            _changes.Should().OnlyContain(change => change.Player != scene.You && change.PreviousLife - change.NewLife == 2);
        }
    }
}
