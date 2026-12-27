using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CopyCastInstructionGame : TriggerInstructionGame
{
    internal override string Id => "copy-cast";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is not YourCastEventGame ? "CR 601.2i, 707.10: the instruction needs the exact spell cast in this event." : null;
    internal override IReadOnlyList<string> Words => [CopyCastRow.Words];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (head != CastWithTargetsInAGameTests.Head) return;
        game.Script(you).QueueTargets([]);
        game.Script(you).QueueTargets([]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var copies = game.Record<SpellCopiedEvent>();
        return times =>
        {
            Assert.Equal(times, copies.Count);
            Assert.All(copies, copy => Assert.Same(you, copy.Spell.Controller));
        };
    }
}
