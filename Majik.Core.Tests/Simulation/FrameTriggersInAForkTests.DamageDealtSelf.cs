using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.TestSupport;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class DamageDealtSelfForkCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.DamageDealtSelf(),
            new EffectDef.GainLife(new QuantityDef.TriggeringEventAmount(TriggerAmountKind.DamageDealt)), Fire);

        private static Task Fire(TestGame game, Permanent bearer)
        {
            using (DamageFunnel.Simultaneously())
            {
                DamageFunnel.Deal(game.Bob, 3, bearer);
                DamageFunnel.Deal(game.Carol, 4, bearer);
            }

            game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>()
                .Should().ContainSingle().Which.TriggeringAmount.Should().Be(7);
            return Task.CompletedTask;
        }
    }
}
