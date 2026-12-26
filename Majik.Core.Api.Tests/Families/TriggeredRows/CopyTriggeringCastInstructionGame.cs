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
    internal override IReadOnlyList<string> Words => [CopyTriggeringCastInAGameTests.Instruction];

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
