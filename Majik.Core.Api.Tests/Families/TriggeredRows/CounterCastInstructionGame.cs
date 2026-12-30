using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"counter that spell" after a cast (CR 608.2h, 701.6a): each of the two qualifying casts is countered.</summary>
internal sealed class CounterCastInstructionGame : TriggerInstructionGame
{
    internal override string Id => "counter-cast";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words == CounterCastRow.UnlessDiscard
            ? head is SelfBecomesTargetEventGame.OpposingSpell or SelfBecomesTargetEventGame.AnySpell ? null
                : "CR 115.7, 118.12a: these words refer to the spell that chose the source."
            : at is YourCastEventGame ? null : "CR 601.2i, 701.6a: these words refer to the spell cast in their own event.";

    internal override IReadOnlyList<string> Words => [CounterCastRow.Words, CounterCastRow.UnlessDiscard];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!YourCastEventGame.CountsSpellTargets(head) && !CastAtTargetGame.IsTargetingHead(head)) return;
        game.Script(you).QueueTargets([]);
        game.Script(you).QueueTargets([]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var countered = game.Record<SpellCounteredEvent>();
        return times => Assert.Equal(times, countered.Select(e => e.CounteredSpell).Distinct().Count());
    }
}
