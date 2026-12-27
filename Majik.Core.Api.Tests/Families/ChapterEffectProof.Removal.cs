using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal abstract partial class ChapterEffectProof
{
    private sealed class Removal(ChapterDef frame, Scene scene) : ChapterEffectProof
    {
        private readonly List<Card> _picks = [];

        internal override void BeforeChapter()
        {
            var name = frame.Targets[0].Description == "target land" ? "Forest" : "Ornithopter";
            var target = scene.Game.Place(scene.Game.Bob, name);
            _picks.Add(target);
            scene.Game.Script(scene.You).QueueTargets([target]);
        }

        internal override int EachTime(EffectDef expected) => 1;

        internal override int Done() => _picks.Count(card => card.Zone != ZoneType.Battlefield);

        internal override void Check(EffectDef expected, int turns)
        {
            var destination = expected is EffectDef.Destroy ? ZoneType.Graveyard : ZoneType.Exile;
            _picks.Should().OnlyContain(card => card.Zone == destination);
        }
    }
}
