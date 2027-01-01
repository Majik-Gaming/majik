using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task APlayerHitCarriesTheDamagedSeatWhenTheSourceBlinks(bool stacked, bool supplied) =>
        CarriedAsync("watched damage to a player", new(
            new TriggerDef.WatchedDamage(new(DamageSubjectKind.Self, Self: "this creature"),
                new(DamageSubjectKind.Player, TriggerPlayer.AnOpponent), DamageFrequency.Pair),
            new EffectDef.PlayersDiscard(new Drawers.TriggeringPlayer(), 1, AtRandom: true),
            (game, bearer) =>
            {
                game.Place(game.Bob, "Forest", ZoneType.Hand);
                game.Place(game.Bob, "Swamp", ZoneType.Hand);
                game.Place(game.Carol, "Island", ZoneType.Hand);
                var original = bearer.Ref;
                DamageFunnel.Deal(game.Bob, 2, bearer);
                game.Leave(bearer, ZoneType.Exile);
                game.MoveOntoBattlefield(game.Alice, bearer);
                bearer.Ref.Should().NotBe(original);
                return Task.CompletedTask;
            }), stacked, supplied);

    private sealed class WatchedDamageForkCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.WatchedDamage(
            new(DamageSubjectKind.Any), new(DamageSubjectKind.Permanent, TriggerPlayer.AnOpponent, ObjectFilter.Is(CardType.Creature)),
            DamageFrequency.Recipient, Receiving: true),
            new EffectDef.GainLife(new QuantityDef.TriggeringEventAmount(TriggerAmountKind.DamageReceived)), Fire);

        private static Task Fire(TestGame game, Permanent bearer)
        {
            var victim = game.Place(game.Bob, new Creature("Victim", "", 1, 8));
            using (DamageFunnel.Simultaneously())
            {
                DamageFunnel.Deal(victim, 2, bearer);
                DamageFunnel.Deal(victim, 3, game.Place(game.Carol, new Creature("Dealer", "", 1, 1)));
            }
            var firing = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>().Should().ContainSingle().Which;
            firing.TriggeringAmount.Should().Be(5);
            firing.TriggeringObject!.Object.Should().Be(victim.Ref);
            return Task.CompletedTask;
        }
    }
}
