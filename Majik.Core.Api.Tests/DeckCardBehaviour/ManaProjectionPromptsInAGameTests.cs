using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class ManaProjectionPromptsInAGameTests
{
    [Theory]
    [InlineData(ZoneType.Hand, "Grizzly Bears", false)]
    [InlineData(ZoneType.Hand, "Tarmogoyf", false)]
    [InlineData(ZoneType.Library, "Grizzly Bears", false)]
    [InlineData(ZoneType.Library, "Tarmogoyf", false)]
    [InlineData(ZoneType.Hand, "Grizzly Bears", true)]
    [InlineData(ZoneType.Hand, "Tarmogoyf", true)]
    [InlineData(ZoneType.Library, "Grizzly Bears", true)]
    [InlineData(ZoneType.Library, "Tarmogoyf", true)]
    public async Task AnOpponentsHiddenCardDoesNotChangeThePaymentOffer(ZoneType zone, string hidden, bool keywordRead)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Shivan Dragon");
        var privateCard = game.Place(game.Bob, hidden, zone);
        var filter = ObjectFilter.Is(CardType.Creature)
            & (keywordRead ? ObjectFilter.HasKeyword("Flying") : ObjectFilter.PowerAtLeast(4));
        var first = Gate("First source");
        var second = Gate("Second source");

        var view = await PayThroughRemote(game, "BB", first, second);

        view.PayableSources.Should().NotContain(source => source.PermanentId == privateCard.InstanceId);
        privateCard.Zone.Should().Be(zone);

        Permanent Gate(string name)
        {
            var source = game.Place(game.Alice, new Artifact(name, ""));
            var mana = new ManaAbility(source, game.Alice, ManaCost.Parse("B"), ManaRead.Controls(source, filter));
            source.AddAbility(mana);
            mana.CanActivate().Should().BeTrue();
            return source;
        }
    }

    [Theory]
    [InlineData(ZoneType.Hand, "Grizzly Bears", false)]
    [InlineData(ZoneType.Hand, "Tarmogoyf", false)]
    [InlineData(ZoneType.Library, "Grizzly Bears", false)]
    [InlineData(ZoneType.Library, "Tarmogoyf", false)]
    [InlineData(ZoneType.Hand, "Grizzly Bears", true)]
    [InlineData(ZoneType.Hand, "Tarmogoyf", true)]
    [InlineData(ZoneType.Library, "Grizzly Bears", true)]
    [InlineData(ZoneType.Library, "Tarmogoyf", true)]
    [InlineData(ZoneType.Graveyard, "Tarmogoyf", false)]
    [InlineData(ZoneType.Graveyard, "Tarmogoyf", true)]
    public async Task AZoneCountDoesNotIntroduceHiddenCharacteristicsToThePaymentOffer(ZoneType zone, string hidden, bool indirect)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Shivan Dragon");
        var reader = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var cardInCount = game.Place(game.Bob, hidden, zone);
        var needsCardType = zone == ZoneType.Graveyard;
        var creature = ObjectFilter.Is(CardType.Creature);
        game.Services.Effects.Register(PtEffects.ForEach(reader,
            Quantity.Count(Selector.CardsIn(zone, needsCardType ? creature : null)), 1, 1));
        reader.GetEffectivePower().Should().Be(3);

        if (indirect)
        {
            var army = game.Place(game.Alice, new Creature("Army", "", 1, 1));
            game.Services.Effects.Register(PtEffects.WhileYouControl(army, creature & ObjectFilter.PowerAtLeast(4), 6, 6));
            army.GetEffectivePower().Should().Be(7);
        }
        var condition = indirect ? creature & ObjectFilter.PowerAtLeast(7) : ObjectFilter.YouControlTotalPower(4);
        var first = Gate("First source");
        var second = Gate("Second source");
        var prefix = ManaPaymentState.Start(game.Alice).Advance(first.Abilities.OfType<ManaAbility>().Single(), ManaSpendContext.None)
            .Single().After;
        var projected = prefix.CharacteristicView(Sublayer.PtSwitch, needsBoardFacts: true)!;
        projected.View.TryGet(cardInCount.Ref, out _).Should().Be(needsCardType);
        projected.View[reader.Ref].Power.Should().Be(3);

        var view = await PayThroughRemote(game, "BB", first, second);

        view.PayableSources.Should().NotContain(source => source.PermanentId == cardInCount.InstanceId);
        cardInCount.Zone.Should().Be(zone);
        reader.GetEffectivePower().Should().Be(3);

        Permanent Gate(string name)
        {
            var source = game.Place(game.Alice, new Artifact(name, ""));
            var ability = new ManaAbility(source, game.Alice, ManaCost.Parse("B"), ManaRead.Controls(source, condition));
            source.AddAbility(ability);
            ability.CanActivate().Should().BeTrue();
            return source;
        }
    }

    [Fact]
    public async Task ReplayedPaymentUsesKnownPowerAfterSwappingAnOpaqueValueToToughness()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var witness = game.Place(you, new Creature("Switch witness", "", 1, 4));
        witness.DefinePowerToughness(new CharacteristicPowerToughness(Power: _ => 1));
        game.Services.Effects.Register(PtEffects.SwitchPt(witness));
        witness.GetEffectivePower().Should().Be(4);
        var forest = (Permanent)game.Place(you, "Forest");
        var gate = game.Place(you, new Artifact("Switch gate", ""));
        gate.AddAbility(new ManaAbility(gate, you, ManaCost.Parse("B"),
            ManaRead.Controls(gate, ObjectFilter.PowerAtLeast(4))));
        var request = TestPayments.Request(you, "GB");
        var plan = request.PlanWith([ManaAbilityUse.Of(forest, 0), ManaAbilityUse.Of(gate, 0)]);
        var context = game.Context();
        Payment.Validate(request.Cost, plan, request.Context).IsValid.Should().BeTrue();
        var decision = BotDecisionCodec.EncodePayment(PaymentAnswer.Of(plan), request);
        var json = System.Text.Json.JsonSerializer.Serialize<BotDecisionPayload>(decision);
        var replayed = BotDecisionCodec.DecodePayment(System.Text.Json.JsonSerializer.Deserialize<BotDecisionPayload>(json)!, context, request);
        replayed.Plan!.Activations.Should().Equal(plan.Activations);
        replayed.Plan.Assignments.Should().Equal(plan.Assignments);
        (await Payment.ExecuteAsync(request.Cost, replayed.Plan, request.Context, context)).Paid.Should().BeTrue();
        forest.IsTapped.Should().BeTrue();
        gate.IsTapped.Should().BeTrue();
        you.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData("animation")]
    [InlineData("control")]
    [InlineData("rules")]
    public async Task AnUnrelatedLegacyExtensionDoesNotRemoveIndependentForests(string extension)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        if (extension == "animation")
        {
            var kaito = game.Enter(game.Alice, KaitoBaneOfNightmaresFactory.Create(game.Alice, null, game.Services.Effects, () => true));
            CountersService.Add(kaito, CounterType.Loyalty);
            kaito.IsEffectivelyCreature().Should().BeTrue();
            game.Enter(game.Bob, DryadOfTheIlysianGroveFactory.Create(game.Bob, game.Services.Effects, game.Services.EventBus));
        }
        else if (extension == "control")
        {
            var keeper = game.Place(game.Bob, "Sower of Temptation");
            var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            game.Services.Effects.Register(ControlEffects.GainWhile(bears, game.Bob, keeper,
                new DurationDef.Conditional(Seq.Of(new DurationCondition(DurationObject.Source, DurationState.ControlledByYou)))));
            bears.Controller.Should().BeSameAs(game.Bob);
        }
        else
        {
            game.Enter(game.Bob, LeoninArbiterFactory.Create(game.Bob, game.Services.Effects));
            game.Enter(game.Bob, DryadOfTheIlysianGroveFactory.Create(game.Bob, game.Services.Effects, game.Services.EventBus));
        }
        var first = (Permanent)game.Place(game.Alice, "Forest");
        var second = (Permanent)game.Place(game.Alice, "Forest");

        await PayThroughRemote(game, "GG", first, second);
    }

    private static async Task<ManaPaymentViewDto> PayThroughRemote(TestGame game, string mana, params Permanent[] sources)
    {
        var agent = new RemoteAgent(game.Alice, id => game.Players.SelectMany(p => p.Zones.Battlefield.CardsView)
            .SingleOrDefault(card => card.InstanceId == id));
        ManaPaymentViewDto? view = null;
        agent.PromptRaised = (_, payload, _) => view = payload?.ManaPayment;
        var request = TestPayments.Request(game.Alice, mana);
        var pending = agent.ChoosePaymentAsync(game.Context(), request);
        view.Should().NotBeNull();
        view!.AutoPayAvailable.Should().BeTrue();
        view.Proposal.Should().NotBeNull();
        view.PayableSources!.Select(source => source.PermanentId).Should().BeEquivalentTo(sources.Select(s => s.InstanceId));
        var ordered = Payment.PlanWith(request.Cost, request.Context, sources.Select(s => ManaAbilityUse.Of(s, 0)).ToArray());
        Payment.Validate(request.Cost, ordered, request.Context).IsValid.Should().BeTrue();

        agent.Submit(new ChooseManaCommand(sources.Select(s => s.InstanceId).ToArray()) { PlayerId = game.Alice.Id });
        var answer = await pending.WaitAsync(HangGuard.Bound);
        (await Payment.ExecuteAsync(request.Cost, answer.Plan!, request.Context, game.Context())).Paid.Should().BeTrue();
        sources.Should().OnlyContain(source => source.IsTapped);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        return view;
    }
}
