using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttackLookCastInstructionGame : TriggerInstructionGame
{
    internal const string Example = "look at the top seven cards of your library. "
        + "You may cast an instant or sorcery spell with mana value less than or equal to this creature's power "
        + "from among them without paying its mana cost. Put the rest on the bottom of your library in a random order";

    internal override string Id => "attack-look-cast";

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CannotChangeSource;
    internal override IReadOnlyList<string> Words => [Example];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        LookAndTakeEffectGame.Stock(game, you, [AttackLookCastEffectGame.Witness]);
        // Cast events can see the free spells too. Decline their subsequent offers.
        var picks = OrdinalCastGame.IsOrdinal(head) ? 1
            : head.Contains(" cast", StringComparison.Ordinal)
                && !head.Contains(" enters and whenever ", StringComparison.Ordinal) ? 2 : 6;
        for (var i = 0; i < picks; i++)
            game.Script(you).QueueLibraryPick(eligible => eligible.First());
        for (var i = 0; i < picks; i++)
            game.Script(you).QueueLibraryPick(_ => null);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var casts = game.Record<SpellCastEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        return times =>
        {
            Assert.Equal(times, casts.Count(cast => cast.Spell.Card.Name == AttackLookCastEffectGame.Witness));
            Assert.Empty(reveals);
        };
    }
}
