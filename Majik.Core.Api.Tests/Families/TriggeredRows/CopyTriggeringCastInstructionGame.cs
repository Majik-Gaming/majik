using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CopyTriggeringCastInstructionGame : TriggerInstructionGame
{
    internal override string Id => "copy-triggering-cast-or-draw";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is not YourCastEventGame ? "CR 601.2i, 707.10: the instruction needs the exact spell cast in this event." : null;
    internal override IReadOnlyList<string> Words => [CopyTriggeringCastInAGameTests.Instruction];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!YourCastEventGame.CountsSpellTargets(head) && !CastAtTargetGame.IsTargetingHead(head)) return;

        // The event offers two qualifying casts. Keep each copy's original target (CR 707.10c).
        game.Script(you).QueueTargets([]);
        game.Script(you).QueueTargets([]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var copies = game.Record<SpellCopiedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var hasTargets = game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>()
            .Any(spell => spell.ChosenTargets.Count != 0);
        return times =>
        {
            Assert.Equal(hasTargets ? 0 : times, draws.Count);
            Assert.All(draws, draw => Assert.Same(you, draw.Player));
            Assert.Equal(hasTargets ? times : 0, copies.Count);
            Assert.All(copies, copy => Assert.Same(you, copy.Spell.Controller));
        };
    }
}
