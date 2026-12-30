using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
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
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    public async Task ACopyAddsItsManaForTheCopysController(int seats, bool ownCopy)
    {
        using var game = Table(seats);
        var copier = ownCopy ? game.Alice : game.Players.Last();
        await ScenarioKit.Cast(game, game.Alice, Ritual, "{B}");
        await ScenarioKit.Cast(game, copier, ScenarioKit.SpellCopier, "{R}{R}", game.Services.Stack.Top!);
        await game.ResolveAsync();

        copier.ManaPool.Total.Should().Be(ownCopy ? 6 : 3);
        game.Alice.ManaPool.Total.Should().Be(ownCopy ? 6 : 3);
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
        var ritual = game.Place(game.Alice, Ritual, ZoneType.Hand);
        var rats = game.Place(game.Alice, "Mind Sludge", ZoneType.Hand); // {4}{B}

        (await game.CastAsync(game.Alice, rats, game.Bob)).Should().BeFalse();

        ritual.Zone.Should().Be(ZoneType.Hand);
        game.Alice.ManaPool.Total.Should().Be(0);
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
