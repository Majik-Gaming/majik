using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReplayedFilterPaymentKeepsBothSourcesOfTheGreenMana(bool stolen, bool fundWithBonus)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var verge = (Permanent)game.Place(you, "Hushwood Verge");
        game.SetTurn(game.Bob);
        var mountain = (Permanent)game.Place(game.Bob, "Mountain");
        var claim = game.Place(game.Bob, "Sea's Claim", ZoneType.Hand);
        game.AddMana(game.Bob, "U");
        Assert.True(await game.CastAsync(game.Bob, claim, mountain));
        await game.ResolveAsync();
        Assert.True(CurrentCharacteristics.HasSubtype(mountain, CardSubtype.Island));
        game.SetTurn(you);
        var sun = (Permanent)await game.EnterAsync(stolen ? game.Bob : you, "Caged Sun");
        ColorChoice.Of(sun)!.Choose(ManaColor.Green);
        if (stolen) game.Services.Effects.Register(ControlEffects.Gain(sun, you));

        var other = (Permanent)game.Place(you, "Forest");
        var forest = (Permanent)game.Place(you, "Forest");
        var filter = game.Place(you, new Land("Green to black"));
        filter.AddAbility(ManaAbility.ForManaAndTap(filter, you, ManaCost.Parse("B"), ManaCost.Parse("G")));
        var sources = new[] { verge, other, forest, filter };
        var request = TestPayments.Request(you, "BGW");
        var agent = new RemoteAgent(you, id => sources.SingleOrDefault(card => card.InstanceId == id));
        var records = new List<BotDecisionRecord>();
        var recorder = new RecordingPlayerAgent(agent, record => { records.Add(record); return Task.CompletedTask; });
        var context = game.Context();
        var pending = recorder.ChoosePaymentAsync(context, request);
        var view = agent.PendingPayload!.ManaPayment!;
        view.PayableSources!.Select(source => source.PermanentId).Should().BeEquivalentTo(sources.Select(source => source.InstanceId));
        view.Proposal.Should().NotBeNull();
        string Key(Permanent card, string mana) =>
            view.Units!.Single(unit => unit.SourceId == card.InstanceId && unit.Mana == mana).Key;
        ManaAbilityUseDto Using(Permanent card, string key) =>
            new(card.InstanceId, view.Abilities!.Single(ability => ability.PermanentId == card.InstanceId
                && ability.UnitKeys.Contains(key)).Ability);

        var green = Key(forest, "{G}");
        var bonus = Key(sun, "{G}");
        var white = Key(verge, "{W}");
        var black = Key(filter, "{B}");
        var proposed = new PaymentPlanDto([Using(forest, green), Using(verge, white), Using(filter, black)],
            [new(white, "{W}"), new(fundWithBonus ? green : bonus, "{G}"), new(black, "{B}")]);
        agent.Submit(new ChooseManaCommand([], Plan: proposed) { PlayerId = you.Id });
        var recorded = await pending.WaitAsync(HangGuard.Bound);
        Assert.Null(request.Check(recorded));

        var replay = new ScriptedPlayerAgent(JsonSerializer.Deserialize<BotDecisionRecord[]>(JsonSerializer.Serialize(records))!);
        var answer = await replay.ChoosePaymentAsync(context, request);
        Assert.True(replay.Exhausted);
        Assert.Null(request.Check(answer));
        var plan = Assert.IsType<PaymentPlan>(answer.Plan);
        plan.Activations.Select(activation => activation.Source).Should().Equal(forest.Ref, verge.Ref, filter.Ref);
        plan.Assignments.Should().Equal(recorded.Plan!.Assignments);
        var funding = Assert.Single(plan.Activations.Single(activation => activation.Source == filter.Ref).ActivationPayment!);
        funding.Source.Should().Be(fundWithBonus ? sun.Ref : forest.Ref);

        var receipt = await Payment.ExecuteAsync(request.Cost, plan, request.Context, context);
        receipt.Paid.Should().BeTrue();
        receipt.Spent.Select(unit => unit.Source)
            .Should().BeEquivalentTo([verge.Ref, filter.Ref, fundWithBonus ? forest.Ref : sun.Ref]);
        other.IsTapped.Should().BeFalse();
        you.ManaPool.IsEmpty.Should().BeTrue();
        game.Bob.ManaPool.IsEmpty.Should().BeTrue();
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
