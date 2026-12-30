using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>Spells and triggered abilities whose instruction adds mana (CR 106.4, 605.1b, 605.5b).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Plays mana spells and mana triggers in real games, with both bots.")]
[OwnCardRows("when the added mana arrives, when it is lost and whether a bot casts for it, which playing a line does not show")]
public sealed class ManaSpellsAndTriggersInAGameTests(ITestOutputHelper output)
{
    private const string Ritual = "Dark Ritual";
    private const string Song = "Seething Song";
    private const string Cobra = "Lotus Cobra";
    private const string Raptor = "Hulking Raptor";

    public enum Seat { EngineBot, ClientBot }

    private static TestGame Table(int seats = 2) =>
        new(carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null);

    private static IPlayerAgent Bot(Player player, Seat seat) =>
        seat == Seat.EngineBot ? new HeuristicBotAgent() : Majik.Bot.BotSeat.Create(player, "Default", 1, "heuristic");

    [Theory]
    [InlineData(2, Ritual, "{B}", ManaColor.Black, 3)]
    [InlineData(4, Ritual, "{B}", ManaColor.Black, 3)]
    [InlineData(2, Song, "{R}{C}{C}", ManaColor.Red, 5)]
    [InlineData(4, Song, "{R}{C}{C}", ManaColor.Red, 5)]
    [InlineData(2, "Pyretic Ritual", "{R}{C}", ManaColor.Red, 3)]
    [InlineData(4, "Pyretic Ritual", "{R}{C}", ManaColor.Red, 3)]
    public async Task TheSpellAddsItsManaOnlyAsItResolves(int seats, string name, string cost, ManaColor color, int count)
    {
        using var game = Table(seats);
        var countered = await ScenarioKit.Cast(game, game.Alice, name, cost);
        var counter = game.Place(game.Players.Last(), "Counterspell", ZoneType.Hand);
        game.AddMana(game.Players.Last(), "{U}{U}");
        (await game.CastAsync(game.Players.Last(), counter, game.Services.Stack.Top!)).Should().BeTrue();
        await game.ResolveAsync();
        countered.Zone.Should().Be(ZoneType.Graveyard);
        game.Players.Should().OnlyContain(player => player.ManaPool.Total == 0);

        var spell = await ScenarioKit.Cast(game, game.Alice, name, cost);
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();

        game.Alice.ManaPool.Units.Should().HaveCount(count).And.OnlyContain(unit =>
            unit.Color == color && unit.Source.CardId == spell.InstanceId && unit.Lasts == ManaDuration.Step);
        game.Players.Where(player => player != game.Alice).Should().OnlyContain(player => player.ManaPool.Total == 0);

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Theory]
    [InlineData(2, false, Ritual, "{B}", ManaColor.Black, 3)]
    [InlineData(4, false, Ritual, "{B}", ManaColor.Black, 3)]
    [InlineData(2, true, Ritual, "{B}", ManaColor.Black, 3)]
    [InlineData(2, true, Song, "{R}{C}{C}", ManaColor.Red, 5)]
    [InlineData(2, true, "Pyretic Ritual", "{R}{C}", ManaColor.Red, 3)]
    public async Task ACopyAddsItsManaForTheCopysController(int seats, bool ownCopy, string name, string price,
        ManaColor color, int amount)
    {
        using var game = Table(seats);
        var copier = ownCopy ? game.Alice : game.Players.Last();
        await ScenarioKit.Cast(game, game.Alice, name, price);
        await ScenarioKit.Cast(game, copier, ScenarioKit.SpellCopier, "{R}{R}", game.Services.Stack.Top!);
        await game.ResolveAsync();

        foreach (var player in game.Players)
        {
            var copies = (player == game.Alice ? 1 : 0) + (player == copier ? 1 : 0);
            player.ManaPool.Total.Should().Be(copies * amount);
            player.ManaPool.CountsFor(ManaSpendContext.None)[color].Should().Be(copies * amount);
        }
    }

    [Theory]
    [InlineData(2, 6, 3)]
    [InlineData(4, 6, 3)]
    [InlineData(2, 7, 5)]
    [InlineData(4, 10, 5)]
    public async Task CabalRitualCountsSevenCardsInItsCastersGraveyard(int seats, int cards, int count)
    {
        using var game = Table(seats);
        for (var i = 0; i < cards; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        for (var i = 0; i < 9; i++) game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        await ScenarioKit.Cast(game, game.Alice, "Cabal Ritual", "{B}{C}");

        await game.ResolveAsync();

        game.Alice.ManaPool.Units.Should().HaveCount(count).And.OnlyContain(unit => unit.Color == ManaColor.Black);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CrumblingVestigeEntersTappedAndAddsTheChosenColorOnce(int seats)
    {
        using var game = Table(seats);
        game.Script(game.Alice).QueueChoice(_ => [ManaColor.Blue]);

        var vestige = (Permanent)await game.EnterAsync(game.Alice, "Crumbling Vestige");
        await game.ResolveAsync();

        vestige.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.Units.Should().ContainSingle().Which.Color.Should().Be(ManaColor.Blue);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BurningTreeEmissaryAddsRedAndGreenAsItEnters(int seats)
    {
        using var game = Table(seats);

        await game.EnterAsync(game.Alice, "Burning-Tree Emissary");
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();

        game.Alice.ManaPool.Units.Select(unit => unit.Color).Should().BeEquivalentTo([ManaColor.Red, ManaColor.Green]);
    }

    [Fact]
    public async Task ARitualInHandIsNeverAManaSource()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, "Swamp");
        var ritual = game.Place(game.Alice, Ritual, ZoneType.Hand);
        var removal = game.Place(game.Alice, "Murder", ZoneType.Hand); // {1}{B}{B}
        var target = game.Place(game.Bob, "Grizzly Bears");

        (await game.CastAsync(game.Alice, removal, target)).Should().BeFalse();

        ritual.Zone.Should().Be(ZoneType.Hand);
        game.Alice.ManaPool.Total.Should().Be(0);
        (await game.CastAsync(game.Alice, ritual)).Should().BeTrue();
        (await game.CastAsync(game.Alice, removal, target)).Should().BeFalse();
        await game.ResolveAsync();
        (await game.CastAsync(game.Alice, removal, target)).Should().BeTrue();
        await game.ResolveAsync();
        target.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ThePendingLandfallTriggerCannotPayForAResponse()
    {
        var table = LiveTable.Create(new(Hand: ["Swamp", Ritual, "Opt"], Battlefield: [Cobra]), new());
        using var facade = table.Facade;
        var swamp = table.In(table.Alice, ZoneType.Hand, "Swamp");
        var ritual = table.In(table.Alice, ZoneType.Hand, Ritual);
        var opt = table.In(table.Alice, ZoneType.Hand, "Opt");
        var offers = table.InMain(() => new PlayLandCommand(swamp.InstanceId));
        var responded = false;
        await table.RunAsync(prompt =>
        {
            if (responded || table.StackCount != 1) return offers(prompt);
            // CR 605.1b, 605.5b. The Swamp pays for Ritual. The pending choice cannot pay for Opt.
            prompt.LegalActions!.CastableCardIds.Should().Contain(ritual.InstanceId).And.NotContain(opt.InstanceId);
            responded = true;
            return LiveTable.Cast(ritual);
        });

        table.Problems.Should().BeEmpty();
        responded.Should().BeTrue();
        var payment = table.Prompts.Single(p => p.ManaPayment is not null).ManaPayment!;
        payment.PayableSources!.Select(source => source.PermanentId).Should().Equal(swamp.InstanceId);
        table.Prompts.FindIndex(p => p.Label == $"{Cobra}: mana color")
            .Should().BeGreaterThan(table.Prompts.FindIndex(p => p.ManaPayment is not null));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyTheCurrentControllersLandsMakeTheCobraAsk(int seats)
    {
        using var game = Table(seats);
        var cobra = game.Place(game.Alice, Cobra);
        var controller = game.Players.Last();
        game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain((Permanent)cobra, controller));

        game.Enter(game.Alice, "Forest");
        game.Enter(controller, "Grizzly Bears");
        await game.ResolveAsync();
        game.Players.Should().OnlyContain(player => player.ManaPool.Total == 0);

        game.Script(controller).QueueChoice(options =>
        {
            options.Should().Equal(ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green);
            return [ManaColor.Blue];
        });
        game.Enter(controller, "Forest");
        await game.ResolveAsync();

        controller.ManaPool.Units.Should().ContainSingle().Which.Color.Should().Be(ManaColor.Blue);
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public async Task EachLandMakesItsOwnTriggerAndARemovedCobraStillAdds()
    {
        using var game = new TestGame();
        var cobra = game.Place(game.Alice, Cobra);
        for (var i = 0; i < 2; i++) game.Script(game.Alice).QueueChoice(_ => [ManaColor.Red]);
        game.Enter(game.Alice, "Forest");
        game.Enter(game.Alice, "Island");
        ScenarioKit.Leave(game, cobra);

        await game.ResolveAsync();

        game.Alice.ManaPool.CountsFor(ManaSpendContext.None)[ManaColor.Red].Should().Be(2);
    }

    [Theory]
    [InlineData(Cobra, "Forest")]
    [InlineData(Raptor, null)]
    public async Task ACounteredManaTriggerAddsNothingAndAsksNothing(string name, string? land)
    {
        using var game = new TestGame();
        game.Place(game.Alice, name);
        var stifle = game.Place(game.Bob, "Stifle", ZoneType.Hand);
        game.Place(game.Bob, "Island");
        game.Script(game.Alice).QueueChoice(_ => throw new InvalidOperationException("no color is asked"));
        if (land is not null) game.Enter(game.Alice, land);
        else game.SetTurn(game.Alice, StepStateType.Draw);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, context =>
        {
            game.Script(game.Bob).QueueTargets([context.Stack.Top!]);
            return new PriorityAction.CastSpell(stifle, []);
        });

        if (land is not null) await game.ResolveAsync();
        else await game.BeginStepAsync(StepStateType.PreCombatMain);

        stifle.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Theory]
    [InlineData(Seat.EngineBot, Ritual)]
    [InlineData(Seat.ClientBot, Ritual)]
    [InlineData(Seat.EngineBot, Song)]
    [InlineData(Seat.ClientBot, Song)]
    public async Task ABotKeepsAManaSpellThatWouldBuyNothing(Seat seat, string name)
    {
        using var game = new TestGame();
        var land = name == Ritual ? "Swamp" : "Mountain";
        for (var i = 0; i < 3; i++) game.Place(game.Alice, land);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetAgent(game.Alice, Bot(game.Alice, seat));

        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(Seat.EngineBot)]
    [InlineData(Seat.ClientBot)]
    public async Task ABotKeepsARitualItsManaCannotFinishPayingFor(Seat seat)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Swamp");
        var ritual = game.Place(game.Alice, Ritual, ZoneType.Hand);
        game.Place(game.Alice, "Grave Titan", ZoneType.Hand); // {4}{B}{B}: one Swamp and a Ritual make three.

        (await Bot(game.Alice, seat).ChoosePriorityActionAsync(game.Context(game.Alice)))
            .Should().Be(PriorityAction.Pass);
        ritual.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(Seat.EngineBot, 6, false)]
    [InlineData(Seat.ClientBot, 6, false)]
    [InlineData(Seat.EngineBot, 7, true)]
    [InlineData(Seat.ClientBot, 7, true)]
    public async Task ABotCountsWhatCabalRitualWouldAddNow(Seat seat, int cards, bool casts)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, "Swamp");
        var ritual = game.Place(game.Alice, "Cabal Ritual", ZoneType.Hand);
        var titan = game.Place(game.Alice, "Grave Titan", ZoneType.Hand); // {4}{B}{B}: the third Swamp and five black make six, three black make four.
        game.Place(game.Alice, "Swamp");
        for (var i = 0; i < cards; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        game.SetAgent(game.Alice, Bot(game.Alice, seat));

        await game.ResolveAsync();

        ritual.Zone.Should().Be(casts ? ZoneType.Graveyard : ZoneType.Hand);
        titan.Zone.Should().Be(casts ? ZoneType.Battlefield : ZoneType.Hand);
    }

    [Theory]
    [InlineData(Seat.EngineBot)]
    [InlineData(Seat.ClientBot)]
    public async Task ABotCastsARitualForWhatItPaysFor(Seat seat)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Swamp");
        var ritual = game.Place(game.Alice, Ritual, ZoneType.Hand);
        var specter = game.Place(game.Alice, "Hypnotic Specter", ZoneType.Hand); // {1}{B}{B}
        game.SetAgent(game.Alice, Bot(game.Alice, seat));

        await game.ResolveAsync();

        ritual.Zone.Should().Be(ZoneType.Graveyard);
        specter.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(Seat.EngineBot)]
    [InlineData(Seat.ClientBot)]
    public async Task ABotCastsSeethingSongForAFiveDrop(Seat seat)
    {
        using var game = new TestGame();
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        var song = game.Place(game.Alice, Song, ZoneType.Hand);
        var elemental = game.Place(game.Alice, "Fire Elemental", ZoneType.Hand); // {3}{R}{R}
        game.SetAgent(game.Alice, Bot(game.Alice, seat));

        await game.ResolveAsync();

        song.Zone.Should().Be(ZoneType.Graveyard);
        elemental.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(Seat.EngineBot, false)]
    [InlineData(Seat.ClientBot, false)]
    [InlineData(Seat.EngineBot, true)]
    [InlineData(Seat.ClientBot, true)]
    public async Task ABotSacrificesForManaOnlyWithSomethingToSpendItOn(Seat seat, bool titanInHand)
    {
        using var game = new TestGame();
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Swamp");
        var goblin = game.Place(game.Alice, "Raging Goblin");
        var culling = game.Place(game.Alice, "Culling the Weak", ZoneType.Hand);
        // {4}{B}{B}: two Swamps and four black make six.
        var titan = titanInHand ? game.Place(game.Alice, "Grave Titan", ZoneType.Hand) : null;
        game.SetAgent(game.Alice, Bot(game.Alice, seat));

        await game.ResolveAsync();

        output.WriteLine($"{seat} {titanInHand}: culling {culling.Zone}, goblin {goblin.Zone}, titan {titan?.Zone}");
        if (titan is null)
        {
            culling.Zone.Should().Be(ZoneType.Hand);
            goblin.Zone.Should().Be(ZoneType.Battlefield);
        }
        else
        {
            titan.Zone.Should().Be(ZoneType.Battlefield);
            goblin.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [Theory]
    [InlineData(Seat.EngineBot)]
    [InlineData(Seat.ClientBot)]
    public async Task ABotCastsWhatItCanAffordWithoutTheRitual(Seat seat)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, "Swamp");
        var ritual = game.Place(game.Alice, Ritual, ZoneType.Hand);
        var corpse = game.Place(game.Alice, "Walking Corpse", ZoneType.Hand); // {1}{B}
        game.SetAgent(game.Alice, Bot(game.Alice, seat));

        await game.ResolveAsync();

        corpse.Zone.Should().Be(ZoneType.Battlefield);
        ritual.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(Seat.EngineBot)]
    [InlineData(Seat.ClientBot)]
    public async Task ABotKeepsARitualWhenItsFollowUpMayNotBeCastNow(Seat seat)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, Ritual, ZoneType.Hand);
        game.Place(game.Alice, "Hypnotic Specter", ZoneType.Hand);
        game.SetTurn(game.Bob);

        (await Bot(game.Alice, seat).ChoosePriorityActionAsync(game.Context(game.Alice)))
            .Should().Be(PriorityAction.Pass);
    }

    [Fact]
    public async Task AGraveyardEmptiedInResponseChangesTheRitual()
    {
        using var game = Table(4);
        for (var i = 0; i < 7; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        await ScenarioKit.Cast(game, game.Alice, "Cabal Ritual", "{B}{C}");
        // CR 608.2c, 608.2n. The spell is still on the stack as it counts.
        using (game.Game.EnterScope())
            foreach (var card in game.Alice.Zones.Graveyard.GetCards().ToList())
                game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);

        await game.ResolveAsync();

        game.Alice.ManaPool.Black.Should().Be(3);
    }

    [Fact]
    public async Task TheDeathTriggerResolvesBeforeTheSpellThatCostTheCreature()
    {
        using var game = Table(4);
        var creature = game.Place(game.Alice, "Cathodion");
        var amounts = new List<int>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(
            _ => amounts.Add(game.Alice.ManaPool.Total));

        await ScenarioKit.Cast(game, game.Alice, "Culling the Weak", "{B}");
        creature.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();

        amounts.Should().Equal(3, 7); // CR 601.2h, 603.3.
        game.Alice.ManaPool.Colorless.Should().Be(3);
        game.Alice.ManaPool.Black.Should().Be(4);
    }

    [Theory]
    [InlineData(Seat.EngineBot)]
    [InlineData(Seat.ClientBot)]
    public async Task ABotTapsOnlyForTheMissingMana(Seat seat)
    {
        using var game = Table(4);
        var first = (Permanent)game.Place(game.Alice, "Swamp");
        var second = (Permanent)game.Place(game.Alice, "Swamp");
        game.AddMana(game.Alice, "{B}");
        var spell = game.Place(game.Alice, "Walking Corpse", ZoneType.Hand);
        game.SetAgent(game.Alice, Bot(game.Alice, seat));

        await game.ResolveAsync();

        spell.Zone.Should().Be(ZoneType.Battlefield);
        first.IsTapped.Should().NotBe(second.IsTapped);
        game.Alice.ManaPool.Total.Should().Be(0);
    }

    [Fact]
    public async Task AnUnseatedControllerKeepsTheDefaultColor()
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var source = game.Place(game.Alice, Cobra);
        var trigger = source.Abilities.OfType<TriggeredAbility>().Single();
        game.Services.Decisions.Unseat(game.Alice);
        AgentRegistry.Remove(game.Alice);
        var resolution = new ResolutionContext(game.Alice, null, game.Context(game.Alice), []);
        resolution.Decisions.IsSeated(game.Alice).Should().BeFalse();

        await trigger.DefinedEffect!.Resolve(new EffectContext(resolution, source));

        game.Alice.ManaPool.Green.Should().Be(1);
    }

    [Theory]
    [InlineData(Seat.EngineBot, "Gurmag Angler")]
    [InlineData(Seat.ClientBot, "Gurmag Angler")]
    [InlineData(Seat.EngineBot, "Scatter the Seeds")]
    [InlineData(Seat.ClientBot, "Scatter the Seeds")]
    [InlineData(Seat.EngineBot, "Grave Titan")]
    [InlineData(Seat.ClientBot, "Grave Titan")]
    public async Task ABotCanFinishPayingWithDelveConvokeOrASecondRitual(Seat seat, string name)
    {
        using var game = Table(4);
        var alice = game.Alice;
        game.Place(alice, "Swamp");
        game.Place(alice, Ritual, ZoneType.Hand);
        switch (name)
        {
            case "Gurmag Angler": // {6}{B}, four cards for delve (CR 702.66a).
                for (var i = 0; i < 4; i++) game.Place(alice, "Forest", ZoneType.Graveyard);
                break;
            case "Scatter the Seeds": // {3}{G}{G}, the Bears pay both green symbols (CR 702.51a).
                for (var i = 0; i < 2; i++) game.Place(alice, "Grizzly Bears");
                break;
            default: // {4}{B}{B}, two Swamps and two Rituals make six.
                game.Place(alice, "Swamp");
                game.Place(alice, Ritual, ZoneType.Hand);
                break;
        }
        var spell = game.Place(alice, name, ZoneType.Hand);
        game.SetAgent(alice, Bot(alice, seat));
        var casts = game.Record<SpellCastEvent>();

        await game.ResolveAsync();

        // Delve can exile the Ritual itself (CR 702.66a). Check the casts in order.
        casts.Select(c => c.Spell.Card.Name).Should().Equal(name == "Grave Titan"
            ? new[] { Ritual, Ritual, name } : new[] { Ritual, name });
        spell.Zone.Should().Be(name == "Scatter the Seeds" ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(Seat.EngineBot, "Matter Reshaper")]
    [InlineData(Seat.ClientBot, "Matter Reshaper")]
    [InlineData(Seat.EngineBot, "Murder")]
    [InlineData(Seat.ClientBot, "Murder")]
    public async Task ABotHoldsTheRitualForAMissingColorlessSymbolOrTarget(Seat seat, string name)
    {
        using var game = Table(4);
        game.Place(game.Alice, "Swamp");
        var ritual = game.Place(game.Alice, Ritual, ZoneType.Hand);
        // Three black cannot pay {2}{C} (CR 107.4c) or give Murder a target (CR 601.2c).
        game.Place(game.Alice, name, ZoneType.Hand);
        game.SetAgent(game.Alice, Bot(game.Alice, seat));

        await game.ResolveAsync();

        ritual.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(Ritual)]
    [InlineData("Walking Corpse")]
    public void TheHoldsQuestionStaysSmallWithAFullHand(string name)
    {
        using var game = new TestGame();
        for (var i = 0; i < 8; i++) game.Place(game.Alice, "Swamp");
        var asked = game.Place(game.Alice, name, ZoneType.Hand);
        foreach (var other in new[] { "Grave Titan", "Hypnotic Specter", "Wind Drake", "Fire Elemental", "Lightning Bolt", "Shivan Dragon" })
            game.Place(game.Alice, other, ZoneType.Hand);
        using var scope = game.Game.EnterScope();
        var context = game.Context(game.Alice);
        var definition = context.SpellDefinitions?.Invoke(asked, game.Alice);
        const int Calls = 100;

        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < Calls; i++)
                if (definition is not null) CastJudge.AddsManaForNothing(context, asked, definition);
        });

        output.WriteLine($"{name}: {bytes.ObservedBytes / Calls} bytes a question");
        bytes.AtMost(Calls * (name == Ritual ? 400_000 : 64), "eight lands and a full hand");
    }

    [Theory]
    [InlineData(Seat.EngineBot)]
    [InlineData(Seat.ClientBot)]
    public async Task ABotTakesTheCobrasManaInTheColorItsHandNeeds(Seat seat)
    {
        using var game = new TestGame();
        game.Place(game.Alice, Cobra);
        var drake = game.Place(game.Alice, "Wind Drake", ZoneType.Hand); // {2}{U}: only the Cobra can make blue.
        game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, "Swamp");
        game.SetAgent(game.Alice, Bot(game.Alice, seat));
        game.Enter(game.Alice, "Swamp");

        await game.ResolveAsync();

        drake.Zone.Should().Be(ZoneType.Battlefield);
    }
}
