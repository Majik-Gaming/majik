using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

public sealed class GreatestManaValuePaymentTests(ITestOutputHelper output)
{
    private static readonly QuantityDef Amount = new QuantityDef.InView(Quantity.GreatestManaValue(
        Selector.Permanents(new ObjectFilter.IsCommander() & ObjectFilter.YouControl)));

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ASpellCanPayInTheOnlyOrderThatMakesEnoughMana(bool fourSeats, bool gainsControl)
    {
        using var game = fourSeats ? new TestGame(carol: new(), dave: new()) : new TestGame();
        game.SetTurn(game.Alice);
        var chair = Chair(game);
        var commander = Commander(game);
        var tower = game.Place(game.Alice, "Phyrexian Tower");
        var victim = commander;
        if (gainsControl)
        {
            // Sacrificing the keeper ends the control effect and returns the commander.
            victim = game.Place(game.Alice, new Creature("Keeper", "{G}", 1, 1));
            game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(commander, game.Bob, victim));
        }
        var spell = game.Place(game.Alice, new Artifact("Fixture Spell", "{R}{R}{R}{R}{B}{B}"), ZoneType.Hand);
        var total = TotalCost.OfMana(ManaCost.Parse(spell.ManaCost), ManaSpendContext.None);
        Payment.IsPayable(total, PaymentContext.For(game.Alice)).Should().BeTrue();

        var red = ManaAbilityUse.Of(chair, 3);
        var black = ManaAbilityUse.Of(tower, 1) with { CostObjects = [victim] };
        var sequence = gainsControl ? new[] { black, red } : [red, black];
        game.Script(game.Alice).QueueMana(request =>
        {
            var plan = request.PlanWith(sequence);
            request.Check(PaymentAnswer.Of(plan)).Should().BeNull();
            return PaymentAnswer.Of(plan);
        });
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        spell.Zone.Should().Be(ZoneType.Stack);
        victim.Zone.Should().Be(ZoneType.Graveyard);
        if (gainsControl) commander.Controller.Should().BeSameAs(game.Alice);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData("stolen", 4)]
    [InlineData("copied", 6)]
    [InlineData("face down", 0)]
    [InlineData("phased out", 0)]
    public async Task PreviewAndResolutionUseCurrentCharacteristicsAndControl(string position, int expected)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var chair = Chair(game);
        Commander(game, "{10}{G}", zone: ZoneType.Command);
        var lent = Commander(game, "{9}{G}");
        var stolen = Commander(game, owner: game.Bob);
        game.Services.Effects.Register(ControlEffects.Gain(lent, game.Bob));
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Alice));
        var donor = game.Place(game.Alice, new Creature("Copy donor", "{5}{U}", 2, 2));
        var copy = game.Place(game.Alice, new Creature("Ordinary copy", "{1}{G}", 2, 2));
        CopyEffects.RegisterCopy(game.Services.Effects, copy, lent, expiresAtEndOfTurn: true);
        if (position == "copied") CopyEffects.RegisterCopy(game.Services.Effects, stolen, donor, expiresAtEndOfTurn: true);
        if (position == "face down") stolen.MarkFaceDown();
        if (position == "phased out") stolen.SetPhasedStatus(new(game.Alice.Id));

        var ability = chair.Abilities.OfType<ManaAbility>().ElementAt(3);
        ability.ManaGenerated.TotalValue.Should().Be(expected);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(chair, ability))).Should().BeTrue();
        chair.IsTapped.Should().BeTrue();
        game.Services.Stack.Count.Should().Be(0);
        game.Alice.ManaPool.Units.Should().HaveCount(expected).And.OnlyContain(unit => unit.Color == ManaColor.Red);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCanPayWithTheOfferedCountOnTheLiveBoardAndInAFork(bool desktopBot)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var chair = Chair(game);
        Commander(game);
        game.AddMana(game.Alice, "{R}");
        var cost = TotalCost.OfMana(ManaCost.Parse("{R}{R}{R}{R}{R}"), ManaSpendContext.None);
        var request = new PaymentRequest(cost, PaymentContext.For(game.Alice), null);
        request.Abilities.Single(offer => offer.Use == ManaAbilityUse.Of(chair, 3)).Makes.Should().HaveCount(4);

        var clone = GameStateCloner.Clone(game.Players);
        var payer = clone.PlayerFor(game.Alice);
        using (payer.Game!.EnterScope())
        {
            var simulated = new PaymentRequest(cost, PaymentContext.For(payer), null);
            simulated.Proposal!.Activations.Should().Equal(request.Proposal!.Activations);
        }

        IPlayerAgent agent = desktopBot ? new BotPlayerAgent(game.Alice, new BotConfig("default")) : new HeuristicBotAgent();
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, 0);
        var answer = await agent.ChoosePaymentAsync(game.Context(), request);
        request.Check(answer).Should().BeNull();
        StateFingerprint.Of(game.Players, game.Services.Stack, 0).Should().Be(before);
    }

    [Fact]
    public void TwoStableCountedSourcesCanPayBesideASacrificeOutlet()
    {
        using var game = new TestGame();
        Chair(game);
        Chair(game);
        var commander = Commander(game);
        var lesser = Commander(game, "{R}");
        lesser.AddSubtype(CardSubtype.Goblin);
        game.Place(game.Alice, "Skirk Prospector");
        var cost = ManaCost.Parse("{R}{R}{R}{R}{R}{R}{R}{R}{R}");
        var verdict = TotalCost.OfMana(cost, ManaSpendContext.None);
        Payment.IsPayable(verdict, PaymentContext.For(game.Alice)).Should().BeTrue();
        commander.AddSubtype(CardSubtype.Goblin);
        Payment.IsPayable(verdict, PaymentContext.For(game.Alice)).Should().BeTrue();
        Payment.IsPayable(TotalCost.OfMana(ManaCost.Parse("{12}"), ManaSpendContext.None),
            PaymentContext.For(game.Alice)).Should().BeFalse();
    }

    // CR 605.2, 106.5. The player may tap for zero. A payment and a bot have no use for it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ZeroIsNotOfferedToAPaymentUnlessAnEarlierActivationCanRaiseIt(bool canRise)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var chair = Chair(game);
        game.Place(game.Alice, "Phyrexian Tower");
        var keeper = game.Place(game.Alice, new Creature("Keeper", "{G}", 1, 1));
        if (canRise) game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(Commander(game), game.Bob, keeper));
        else Commander(game, owner: game.Bob);

        var request = new PaymentRequest(TotalCost.OfMana(ManaCost.Parse("{R}{R}{R}"), ManaSpendContext.None),
            PaymentContext.For(game.Alice), null);
        request.Abilities.Count(offer => offer.Source == chair && offer.Makes.Count == 0).Should().Be(canRise ? 5 : 0);
        request.Abilities.Count(offer => offer.Source == chair && offer.Makes.Count == 3).Should().Be(5);
        request.Options.Sources.Single(option => option.Source == chair).Produces.Contains("{?}").Should().Be(canRise);

        var zero = chair.Abilities.OfType<ManaAbility>().First();
        ManaAbility.TapsForNothing(zero).Should().BeTrue();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(chair, zero))).Should().BeTrue();
        chair.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    // CR 601.2g. While control and mana values stay fixed, the opening amount bounds a maximum that can fall.
    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(40)]
    public void ACostOutOfReachBesideAnAltarNeedsNoSearch(int creatures)
    {
        using var game = new TestGame();
        using var faults = EngineDiagnostics.Collect();
        Chair(game);
        var commander = Commander(game);
        for (var i = 1; i < creatures; i++) game.Place(game.Alice, new Creature($"Creature {i}", "{G}", i, 1));
        game.Place(game.Alice, "Phyrexian Altar");
        var before = ManaPaymentResolver.OrderedSearchStatesTotal;
        Payable(4 + creatures + 1).Should().BeFalse();
        (ManaPaymentResolver.OrderedSearchStatesTotal - before).Should().Be(0);
        Payable(4 + creatures).Should().BeTrue("the chair is tapped before the commander is sacrificed");
        faults.Faults.Should().BeEmpty();
        commander.Zone.Should().Be(ZoneType.Battlefield);

        bool Payable(int amount) => Payment.IsPayable(
            TotalCost.OfMana(ManaCost.Parse($"{{{amount}}}"), ManaSpendContext.None), PaymentContext.For(game.Alice));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void OrdinaryBoardsKeepTheirSearchCost(int count)
    {
        using var game = new TestGame(seed: 4983);
        game.Place(game.Alice, "Mountain");
        for (var i = 0; i < count; i++)
        {
            Commander(game);
            ((Permanent)game.Place(game.Alice, "Phyrexian Tower")).ClearSummoningSickness();
        }
        var cost = ManaCost.Parse("{R}");
        var context = PaymentContext.For(game.Alice);
        var options = Payment.ManaSources(game.Alice).Select(card => context.Search.ManualAbilities(game.Alice, card, null, cost))
            .Where(group => group.Count > 0).ToArray();
        var before = StateFingerprint.Of(game.Players, null, 0);
        List<IManaAbility>? plan = null;
        long states = 0;
        var bytes = AllocationMeasurement.MinimumBytes(() =>
        {
            var start = ManaPaymentResolver.OrderedSearchStatesTotal;
            plan = ManaPaymentResolver.FindPayment(game.Alice.ManaPool, options, cost, null, everySource: false);
            states = ManaPaymentResolver.OrderedSearchStatesTotal - start;
        });
        plan.Should().ContainSingle();
        StateFingerprint.Of(game.Players, null, 0).Should().Be(before);
        output.WriteLine($"{count} commanders and outlets: {states} ordered states, {bytes} bytes");
    }

    internal static Permanent Chair(TestGame game)
    {
        var definition = CardDefinition.Artifact("Fixture Mana Seat", "{6}")
            .WithAbility(new TapManaDef(default, Counted: new(Amount)))
            .WithAbility(new TapManaDef(Seq.Of("{W}{W}{W}", "{U}{U}{U}", "{B}{B}{B}", "{R}{R}{R}", "{G}{G}{G}")))
            .Build();
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
    }

    internal static Creature Commander(TestGame game, string cost = "{3}{G}", Player? owner = null,
        ZoneType zone = ZoneType.Battlefield)
    {
        owner ??= game.Alice;
        var commander = game.Place(owner, new Creature("Fixture Commander", cost, 2, 2), zone);
        game.Game.Commanders.Designate(commander, owner, cards: null);
        return commander;
    }
}
