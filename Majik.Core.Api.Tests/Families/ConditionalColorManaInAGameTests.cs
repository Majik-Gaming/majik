using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Both resolutions of the same activation, across its own tap and
/// earlier payments. The card keeps five choices at either amount.</summary>
[Trait("Category", "Guard")]
[PlaysFamily(ConditionalColorManaFamily.FamilyName)]
public sealed class ConditionalColorManaInAGameTests
{
    private const string Caryatid = "Ilysian Caryatid";
    public static TheoryData<string> Cards => FamilyRegistry.Reader<ConditionalColorManaFamily>().Cards();
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    [Fact]
    public async Task IndependentLandsStayCompactBesidePostTapPower()
    {
        // Start small so an order-search regression fails before the larger boards.
        foreach (var (lands, hasPower, mixed) in new[]
                 { (8, false, false), (14, true, false), (20, false, false),
                     (20, true, false), (12, false, true), (12, true, true) })
            await AssertBoundedPayment(lands, hasPower, mixed);
    }

    [Theory]
    [InlineData("Treasure")]
    [InlineData("Karplusan Forest")]
    [InlineData("Talisman of Impulse")]
    [InlineData("Phyrexian Altar")]
    [InlineData("Springleaf Drum")]
    public async Task IndependentLandsStayCompactBesideACostedSource(string extra)
    {
        // Run the smallest board first so a regression fails before the large search.
        foreach (var lands in new[] { 8, 14, 20 })
        foreach (var hasPower in new[] { false, true })
            await AssertBoundedPayment(lands, hasPower, mixed: false, extra);
    }

    [Theory]
    [InlineData("Paradise Druid", 0, "Garruk's Uprising", false)]
    [InlineData("Paradise Druid", 0, "Garruk's Uprising", true)]
    [InlineData("Dungrove Elder", 0, "Garruk's Uprising", false)]
    [InlineData("Dungrove Elder", 0, "Garruk's Uprising", true)]
    [InlineData("Paradise Druid", 0, "Regal Imperiosaur", false)]
    [InlineData("Paradise Druid", 0, "Surrak and Goreclaw", false)]
    [InlineData("Paradise Druid", 4, "Swiftfoot Boots", false)]
    [InlineData("Paradise Druid", 4, "Tangleweave Armor", false)]
    [InlineData(null, 7, "Garruk's Uprising", false)]
    [InlineData("Karplusan Forest", 5, "Garruk's Uprising", false)]
    [InlineData(null, 0, "Innkeeper's Talent", false)]
    public async Task PowerReadsStayCompactBesideStockContinuousEffects(string? extra, int treasures, string writer,
        bool opponent)
    {
        foreach (var lands in new[] { 8, 12, 20 })
        foreach (var hasPower in new[] { false, true })
            await AssertBoundedPayment(lands, hasPower, mixed: false, extra, treasures, writer, opponent);
    }

    private static async Task AssertBoundedPayment(int lands, bool hasPower, bool mixed, string? extra = null,
        int treasures = 0, string? writer = null, bool opponent = false)
    {
        using var game = new TestGame(carol: new(), dave: new(), playersGame: true);
        game.SetTurn(game.Alice, turn: 6);
        var source = (Permanent)game.Place(game.Alice, Caryatid);
        source.ClearSummoningSickness();
        var witness = (Permanent)game.Place(game.Alice, hasPower ? "Shivan Dragon" : "Hill Giant");
        if (writer is not null)
        {
            var continuous = (Permanent)game.Place(opponent ? game.Bob : game.Alice, writer);
            if (writer is "Swiftfoot Boots" or "Tangleweave Armor") continuous.AttachTo(witness);
        }
        for (var i = 0; i < lands; i++)
        {
            if (mixed)
            {
                var land = new Land($"Land {i}") { Owner = game.Alice, Controller = game.Alice };
                land.AddAbility(new ManaAbility(land, game.Alice, ManaCost.Parse(i % 2 == 0 ? "G" : "U")));
                game.Place(game.Alice, land);
            }
            else game.Place(game.Alice, "Forest");
        }

        if (extra == "Treasure") TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        else if (extra is not null)
        {
            var permanent = (Permanent)game.Place(game.Alice, extra);
            if (extra == "Paradise Druid") permanent.ClearSummoningSickness();
        }
        for (var i = 0; i < treasures; i++)
            TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        if (treasures > 0 && extra == "Karplusan Forest")
            game.Place(game.Alice, "Talisman of Impulse");

        var extraMana = extra switch
        {
            "Phyrexian Altar" => 2,
            "Karplusan Forest" when treasures > 0 => 2,
            null or "Dungrove Elder" => 0,
            _ => 1,
        };
        var doubleOutput = hasPower || extra == "Dungrove Elder" || writer is "Surrak and Goreclaw" or "Regal Imperiosaur";
        var maximum = lands + (doubleOutput ? 2 : 1) + extraMana + treasures;
        var context = PaymentContext.For(game.Alice);
        foreach (var amount in new[] { maximum, maximum + 1 })
        {
            var cost = TotalCost.OfMana(ManaCost.Parse($"{{{amount - 1}}}G"), ManaSpendContext.None);
            ManaPaymentResolver.ResetSearchStates();
            Assert.Equal(amount == maximum, Payment.IsPayable(cost, context));
            var states = ManaPaymentResolver.SearchStatesTotal;
            Assert.True(states <= 32 * lands, $"Visited {states} states on {lands} lands for {amount} mana.");
        }

        var hurricane = game.Place(game.Alice, "Hurricane", ZoneType.Hand);
        var remote = new RemoteAgent(game.Alice, id => id == hurricane.InstanceId ? hurricane : null);
        ManaPaymentResolver.ResetSearchStates();
        var pending = remote.ChooseXAsync(game.Context(game.Alice), hurricane);
        var maxX = remote.PendingPayload?.MaxX;
        var hintStates = ManaPaymentResolver.SearchStatesTotal;
        remote.Submit(new ChooseXCommand(0) { PlayerId = game.Alice.Id });
        Assert.Equal(0, await pending.WaitAsync(HangGuard.Bound));
        Assert.Equal(maximum - 1, maxX);
        Assert.True(hintStates <= 64 * lands, $"Visited {hintStates} states for the X hint on {lands} lands.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlanSpendsCaryatidAndTreasureManaInAnExecutableOrder(bool treasureCountsForPower)
    {
        using var game = Position(4);
        var payer = game.Alice;
        var source = PutSource(game, payer);
        var witness = (Permanent)(treasureCountsForPower
            ? game.Place(payer, DefinitionBuild.Build(
                CardDefinition.CreatureWithTwoStars("Treasure count fixture", "{G}")
                    .WithAbility(new ControlledSubtypePowerToughnessDef(CardType.Artifact, CardSubtype.Treasure)), payer))
            : game.Place(payer, "Shivan Dragon"));
        var treasure = TokenFactory.CreateTreasure(payer, game.Services.Zones);
        for (var i = 0; i < 3; i++) TokenFactory.CreateTreasure(payer, game.Services.Zones);

        var request = TestPayments.Request(payer, "UGG");
        var plan = Assert.IsType<PaymentPlan>(request.PlanFrom([treasure, source]));
        if (treasureCountsForPower)
            plan.Activations.Select(use => use.Source).Should().Equal(source.Ref, treasure.Ref);
        plan.Assignments.Count(assign => assign.Unit.Source == source.Ref).Should().Be(2);
        plan.Assignments.Count(assign => assign.Unit.Source == treasure.Ref).Should().Be(1);
        (await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid.Should().BeTrue();
        source.IsTapped.Should().BeTrue();
        witness.GetEffectivePower().Should().Be(treasureCountsForPower ? 3 : 5);
        payer.Zones.Battlefield.CardsView.Should().NotContain(treasure);
        payer.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimPlaysItsPrintedLine(string name)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var rises in new[] { false, true })
        foreach (var (color, index) in "WUBRG".Select((symbol, index) => (symbol.ToString(), index)))
        {
            using var game = Position(seats);
            var player = game.Players[^1];
            game.SetTurn(player, turn: 2);
            var source = PutSource(game, player, name);
            var lord = (Permanent)game.Place(player, "Grizzly Bears");
            AddOwnTapPower(game.Services.Effects, lord, rises);
            game.Place(game.Alice, "Shivan Dragon");
            var abilities = source.EffectiveAbilities.OfType<ManaAbility>().ToArray();

            source.GetEffectivePower().Should().Be(rises ? 3 : 4);
            abilities.Select(a => a.ManaGenerated.ToString())
                .Should().Equal("WUBRG".Select(c => new string(c, rises ? 2 : 1)));
            abilities.Should().OnlyContain(a => a.CanActivate());
            var doubled = TotalCost.OfMana(ManaCost.Parse(color + color), ManaSpendContext.None);
            Payment.IsPayable(doubled, PaymentContext.For(player)).Should().Be(rises);
            source.IsTapped.Should().BeFalse();
            player.ManaPool.IsEmpty.Should().BeTrue();

            (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(source, abilities[index]))).Should().BeTrue();
            source.IsTapped.Should().BeTrue();
            source.GetEffectivePower().Should().Be(rises ? 4 : 3);
            player.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(string.Concat(Enumerable.Repeat(color, rises ? 2 : 1)))));
            player.ManaPool.Units.Should().OnlyContain(unit => unit.Source == source.Ref);
            game.Services.Stack.Count.Should().Be(0);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task EarlierTapChangesWhichPlanCanPay(bool witnessFirst, bool throughKeyword)
    {
        using var game = Position(4);
        var source = PutSource(game, game.Alice);
        var witness = game.Place(game.Alice, new Creature("Elf witness", "", 3, 3, subtypes: [CardSubtype.Elf]));
        witness.ClearSummoningSickness();
        witness.AddAbility(new ManaAbility(witness, game.Alice, ManaCost.Parse("W")));
        var lord = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        if (throughKeyword)
        {
            game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf, power: 0, toughness: 0,
                grantedKeywords: ["Trample"], tappedOnly: true));
            game.Services.Effects.Register(PtEffects.Lord(lord, "Trample"));
        }
        else game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Elf, tappedOnly: true));
        var mana = ManaCost.Parse("WBB");
        var total = TotalCost.OfMana(mana, ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var black = ManaAbilityUse.Of(source, 2);
        var white = ManaAbilityUse.Of(witness, 0);
        var plan = Payment.PlanWith(total, context, witnessFirst ? [white, black] : [black, white]);

        Payment.IsPayable(total, context).Should().BeTrue();
        Payment.Validate(total, plan, context).IsValid.Should().Be(witnessFirst);
        (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().Be(witnessFirst);
        (source.IsTapped, witness.IsTapped).Should().Be((witnessFirst, witnessFirst));
        witness.GetEffectivePower().Should().Be(witnessFirst ? 4 : 3);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EarlierSacrificeCanRemoveTheOnlyWitness(bool sacrificeFirst)
    {
        using var game = Position(2);
        var source = PutSource(game, game.Alice);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var witness = game.Place(game.Alice, "Shivan Dragon");
        var total = TotalCost.OfMana(ManaCost.Parse("WBB"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var black = ManaAbilityUse.Of(source, 2);
        var white = ManaAbilityUse.Of(altar, 0) with { CostObjects = [witness] };
        var plan = Payment.PlanWith(total, context, sacrificeFirst ? [white, black] : [black, white]);

        Payment.Validate(total, plan, context).IsValid.Should().Be(!sacrificeFirst);
        (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().Be(!sacrificeFirst);
        source.IsTapped.Should().Be(!sacrificeFirst);
        witness.Zone.Should().Be(sacrificeFirst ? ZoneType.Battlefield : ZoneType.Graveyard);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData("Serra Ascendant", false)]
    [InlineData("Dungrove Elder", true)]
    public async Task ASpellCanSpendTheGuaranteedSingleBesideUnprojectablePower(string creature, bool talent)
    {
        using var game = Position(2);
        var source = PutSource(game, game.Alice);
        var forest = game.Place(game.Alice, "Forest");
        game.Place(game.Alice, creature);
        if (talent) game.Place(game.Alice, "Innkeeper's Talent");
        var bear = game.Place(game.Alice, "Runeclaw Bear", ZoneType.Hand);

        (await game.CastAsync(game.Alice, bear)).Should().BeTrue();
        source.IsTapped.Should().BeTrue();
        ((Permanent)forest).IsTapped.Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(20)]
    [InlineData(30)]
    public async Task ARecordedFilterSpendsTheGuaranteedUnitAndLeavesAnySurplus(int life)
    {
        using var game = Position(2);
        var payer = game.Alice;
        payer.SetLifeTotal(life);
        var source = PutSource(game, payer);
        game.Place(payer, "Serra Ascendant");
        var forest = game.Place(payer, "Forest");
        var signet = game.Place(payer, "Izzet Signet");
        var request = TestPayments.Request(payer, "URG");
        var plan = Payment.PlanWith(request.Cost, request.Context,
            [ManaAbilityUse.Of(source, 3), ManaAbilityUse.Of(forest, 0), ManaAbilityUse.Of(signet, 0)]);
        var funding = Assert.Single(plan.Activations[2].ActivationPayment!);
        funding.Source.Should().Be(source.Ref);
        funding.Color.Should().Be(ManaColor.Red);

        var payload = BotDecisionCodec.EncodePayment(PaymentAnswer.Of(plan), request);
        var json = JsonSerializer.Serialize<BotDecisionPayload>(payload);
        var replay = BotDecisionCodec.DecodePayment(JsonSerializer.Deserialize<BotDecisionPayload>(json)!,
            game.Context(), request);
        replay.Plan!.Assignments.Should().Equal(plan.Assignments);
        replay.Plan.Activations[2].ActivationPayment.Should().Equal(funding);
        var context = request.Context with { Decisions = game.Services.Decisions };
        var receipt = await Payment.ExecuteAsync(request.Cost, replay.Plan, context, game.Context());
        receipt.Paid.Should().BeTrue();
        receipt.Spent.Select(unit => unit.Source).Should().BeEquivalentTo([signet.Ref, signet.Ref, forest.Ref]);
        if (life == 30) payer.ManaPool.Units.Should().Equal(funding);
        else payer.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASeparateKnownWitnessCanFundTheLargerOutputBesideAnUnprojectableOne(bool knownWitness)
    {
        using var game = Position(2);
        var source = PutSource(game, game.Alice);
        var witness = game.Place(game.Alice, new Creature("Opaque witness", "", 0, 2));
        witness.DefinePowerToughness(CharacteristicPowerToughness.Each(_ => 4));
        if (knownWitness) game.Place(game.Alice, "Shivan Dragon");
        var total = TotalCost.OfMana(ManaCost.Parse("GG"), ManaSpendContext.None);
        var context = PaymentContext.For(game.Alice);
        var use = ManaAbilityUse.Of(source, 4);
        var plan = Payment.PlanWith(total, context, [use]);

        Payment.IsPayable(total, context).Should().Be(knownWitness);
        Payment.Validate(total, plan, context).IsValid.Should().Be(knownWitness);
        source.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();

        if (knownWitness)
        {
            (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().BeTrue();
            source.IsTapped.Should().BeTrue();
            return;
        }

        var green = source.EffectiveAbilities.OfType<ManaAbility>().ElementAt(4);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, green))).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("GG")));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCurrentControllerGetsTheManaAndSuppliesTheWitness(int seats)
    {
        using var game = Position(seats);
        var player = game.Players[^1];
        var source = PutSource(game, game.Alice);
        var oldWitness = (Permanent)game.Place(game.Alice, "Shivan Dragon");
        game.Services.Effects.Register(ControlEffects.Gain(source, player));
        game.SetTurn(player, turn: 2);
        source.ClearSummoningSickness();
        var red = source.EffectiveAbilities.OfType<ManaAbility>().ElementAt(3);
        red.ManaGenerated.Should().Be(ManaCost.Parse("R"));
        game.Services.Effects.Register(ControlEffects.Gain(oldWitness, player));
        red.ManaGenerated.Should().Be(ManaCost.Parse("RR"));

        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(source, red))).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        player.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("RR")));
    }

    [Fact]
    public async Task ACopyAndAForkReadTheirOwnBoard()
    {
        using var game = Position(2);
        var source = PutSource(game, game.Alice);
        var lord = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        AddOwnTapPower(game.Services.Effects, lord, rises: true);
        game.Script(game.Bob).QueueFromPile(source);
        var copy = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        await game.ResolveAsync();
        game.SetTurn(game.Bob, turn: 2);
        copy.ClearSummoningSickness();
        var copyMana = copy.EffectiveAbilities.OfType<ManaAbility>().ElementAt(1);
        (await game.ActAsync(game.Bob, new PriorityAction.ActivateManaAbility(copy, copyMana))).Should().BeTrue();
        game.Bob.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("U")));

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        using (fork.Driver.Open())
        {
            var you = fork.Game.Players[0];
            fork.Driver.SetPosition(you, 2, StepStateType.PreCombatMain);
            var forked = Assert.IsAssignableFrom<Permanent>(fork.State.CardMap[source.InstanceId]);
            var green = forked.EffectiveAbilities.OfType<ManaAbility>().ElementAt(4);
            green.Source.Should().BeSameAs(forked);
            (await fork.Driver.ActAsync(you, new PriorityAction.ActivateManaAbility(forked, green))).Should().BeTrue();
            you.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("GG")));
        }
        source.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ARealPaymentPromptQuotesThePostTapAmountAndReplaysTheDecision(int seats, bool cancel)
    {
        LiveTable Setup()
        {
            var caster = new Seat(Hand: ["Mind Stone"], Battlefield: [Caryatid, "Grizzly Bears"]);
            var table = seats == 2 ? LiveTable.Create(caster, new()) : LiveTable.Create(caster, new(), new(), new());
            table.KeepOpeningHands = true;
            var lord = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
            AddOwnTapPower(table.Facade.Game.Services.Effects, lord, rises: true);
            return table;
        }

        var table = Setup();
        using var facade = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Caryatid);
        var spell = table.In(table.Alice, ZoneType.Hand, "Mind Stone");
        GameSnapshot? after = null;
        ZoneType? spellAtSave = null;
        var sawQuote = false;
        var activation = RecordActivations(facade);
        table.ManaAnswer = prompt =>
        {
            var quote = Assert.IsType<ManaPaymentViewDto>(prompt.ManaPayment);
            quote.AutoPayAvailable.Should().BeTrue();
            var choices = quote.Abilities!.Where(a => a.PermanentId == source.InstanceId).ToArray();
            choices.Select(a => a.Produces)
                .Should().Equal("{W}{W}", "{U}{U}", "{B}{B}", "{R}{R}", "{G}{G}");
            source.IsTapped.Should().BeFalse();
            source.GetEffectivePower().Should().Be(3);
            sawQuote = true;
            if (cancel) return new CancelCastCommand();
            var red = choices.Single(a => a.Produces == "{R}{R}");
            return new ChooseManaCommand([], Plan: new PaymentPlanDto([new(red.PermanentId, red.Ability)]));
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell), () =>
        {
            spellAtSave = spell.Zone;
            after = facade.SaveSnapshot();
            return null;
        }));

        table.Problems.Should().BeEmpty();
        sawQuote.Should().BeTrue();
        source.IsTapped.Should().Be(!cancel);
        source.GetEffectivePower().Should().Be(cancel ? 3 : 4);
        if (cancel) spellAtSave.Should().Be(ZoneType.Hand);
        else spellAtSave.Should().Be(ZoneType.Battlefield);
        table.Alice.ManaPool.IsEmpty.Should().BeTrue();
        var expectedActivations = cancel ? Array.Empty<ManaCost>() : new[] { ManaCost.Parse("RR") };
        activation.Should().Equal(expectedActivations);
        var copy = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(after)))!;
        List<ManaCost>? replayedActivation = null;
        using var replay = await GameFacade.FromSnapshot(copy, () => Setup().Facade,
            onFacadeCreated: replayed => replayedActivation = RecordActivations(replayed)).WaitAsync(HangGuard.Bound);
        var replayedSource = replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == Caryatid);
        replayedSource.IsTapped.Should().Be(!cancel);
        replayedSource.GetEffectivePower().Should().Be(cancel ? 3 : 4);
        if (cancel) replay.Alice.Zones.Hand.GetCards().Should().Contain(card => card.Name == "Mind Stone");
        replay.Alice.ManaPool.IsEmpty.Should().BeTrue();
        replayedActivation.Should().Equal(expectedActivations);
    }

    private static List<ManaCost> RecordActivations(GameFacade facade)
    {
        var amounts = new List<ManaCost>();
        facade.EventBus.Subscribe<ManaAbilityActivatedEvent>(activation =>
        {
            if (activation.Source is ICard { Name: Caryatid }) amounts.Add(activation.ManaGenerated);
        });
        return amounts;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheCompleteCardIsAdmitted(int seats) =>
        CardPlayability.RefusedIn([Caryatid], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    private static TestGame Position(int seats) => new(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static Permanent PutSource(TestGame game, Player player, string name = Caryatid)
    {
        var source = (Permanent)game.Place(player, name);
        source.ClearSummoningSickness();
        return source;
    }

    private static void AddOwnTapPower(ContinuousEffectsService effects, Permanent lord, bool rises)
    {
        effects.Register(PtEffects.Lord(lord, CardSubtype.Plant, power: rises ? 2 : 3, toughness: 0));
        effects.Register(PtEffects.Lord(lord, CardSubtype.Plant, power: rises ? 1 : -1, toughness: 0, tappedOnly: true));
    }
}
