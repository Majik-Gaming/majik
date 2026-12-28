using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    // CR 603.3a, 603.10a: a paid sacrifice is carried with the waiting or stacked firing.
    private sealed class SacrificesCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.Sacrifices(ObjectFilter.Is(CardSubtype.Clue)),
            new EffectDef.Draw(QuantityDef.Of(1)), async (game, _) =>
            {
                var clue = TokenFactory.CreateClue(game.Alice, game.Services.Zones);
                var crack = Assert.Single(clue.Abilities.OfType<IActivatedAbility>());
                game.AddMana(game.Alice, "2");
                Assert.True(await game.ActivateAsync(game.Alice, crack));
                using var scope = game.Game.EnterScope();
                await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
            });
    }
}
