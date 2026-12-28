using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Targeting;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DiscardReflexiveInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeclinedOrImpossibleActionCreatesNoFiring(bool decline)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island"]));
        var source = ActionFixture(game, new EffectDef.Discard(1) { UpTo = decline }, filter: null);
        if (decline)
        {
            game.Place(game.Alice, "Shock", ZoneType.Hand);
            game.Script(game.Alice).QueueFromHand(_ => null);
        }
        var discarded = game.Record<DiscardedEvent>();

        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await ResolveActivation(game);

        discarded.Should().BeEmpty();
        game.Services.Triggers.PendingCount.Should().Be(0);
        game.Script(game.Alice).TargetRequestsSeen.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGroupIsOneActionEvenWhenTwoCardsMatch(bool filter)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island"]));
        var source = ActionFixture(game, new EffectDef.Discard(2), filter ? !ObjectFilter.Is(CardType.Land) : null);
        game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        var discarded = game.Record<DiscardedEvent>();

        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await ResolveActivation(game);

        discarded.Should().HaveCount(2);
        discarded[0].Together.Should().BeSameAs(discarded[1].Together);
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();
        game.Alice.Zones.Hand.CardsView.Should().ContainSingle().Which.Name.Should().Be("Island");
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("nonland", false)]
    [InlineData("nonland", true)]
    public async Task HiddenDestinationsNeedARevealOnlyForACharacteristic(string? qualifier, bool revealed)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island"]));
        var source = ActionFixture(game, new EffectDef.Discard(1), qualifier is null ? null : !ObjectFilter.Is(CardType.Land));
        var card = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => intent.FromZone == ZoneType.Hand && intent.Card == card,
            (intent, _) => intent with { ToZone = ZoneType.Library }, oneShot: true));
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (revealed && move.Card == card && move.ToZone == ZoneType.Library)
                HiddenZoneReveals.DuringInstruction(card, ZoneType.Library, game.Alice);
        });

        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await ResolveActivation(game);

        card.Zone.Should().Be(ZoneType.Library);
        game.Services.Triggers.PendingCount.Should().Be(qualifier is null || revealed ? 1 : 0);
    }

    private static Permanent ActionFixture(TestGame game, EffectDef.Discard action, ObjectFilter? filter)
    {
        var second = new TriggeredAbilityDef(new TriggerDef.Reflexive(), new EffectDef.Draw(QuantityDef.Of(1)));
        var effect = new EffectDef.WhenYouDo(action, new ActionResultCondition(filter), second);
        var definition = CardDefinition.Artifact("Discard result fixture", "{0}")
            .WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), default, effect, TimingDef.AnyTime));
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
    }
}
