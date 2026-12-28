using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardText;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Stack;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CommanderToHandInAGameTests
{
    internal static Card Designate(TestGame game, Player owner)
    {
        var card = game.Place(owner, "Isamaru, Hound of Konda", ZoneType.Command);
        game.Game.Commanders.Designate(card, owner, EmbeddedCardRepository.Shared);
        return card;
    }

    private const string Beacon = "Command Beacon";
    private const string ActivationFamily = "line.simple-activation";
    private const string Partition = "put-owned-commander";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(ActivationFamily, Scenario.Baseline, Partition = Partition)]
    [ProvesFamily(ActivationFamily, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task PrintedActivationPaysItsCostsAndMovesOnlyTheOwnedCommander(int seats)
    {
        using var game = CommanderTable(seats);
        var you = game.Alice;
        game.SetTurn(you);
        var printing = EmbeddedCardRepository.Shared.GetByName(Beacon)!;
        var family = new SimpleActivationFamily();
        var line = Assert.Single(printing.OracleText!.Split('\n'), text => text.Contains("command zone", StringComparison.Ordinal));
        var reading = Assert.IsType<LineReading>(family.Read(printing, line));
        var definition = CardDefinition.Land(Beacon).WithAbility(family.Define(reading)!.Value.Single()).Build();
        var source = game.Place(you, (Permanent)DefinitionBuild.Build(definition, you));
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var commander = Assert.Single(game.CommandersOf(you));
        var draws = game.Record<CardDrawnEvent>();
        game.Script(you).QueueYesNo(false);
        game.Script(you).QueueFromPile(options =>
        {
            Assert.Same(commander, Assert.Single(options));
            return commander;
        });

        Assert.True(await game.ActivateAsync(you, ability));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Command, commander.Zone);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, commander.Zone);
        Assert.Empty(draws);
        Assert.True(HandReveals.IsVisibleTo(commander, game.Bob));
        Assert.All(game.Players.Where(player => player != you).SelectMany(game.CommandersOf),
            opponentCommander => Assert.Equal(ZoneType.Command, opponentCommander.Zone));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [ProvesFamily(ActivationFamily, Scenario.ThreeSeats, Partition = Partition)]
    [ProvesFamily(ActivationFamily, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(ActivationFamily, Scenario.Replacement, Partition = Partition)]
    [SecondEffectCase]
    public async Task TheWholeLandMakesManaAndItsStolenActivationCanBeReplaced(int seats, bool replace)
    {
        using var game = CommanderTable(seats);
        var you = seats == 3 ? game.Bob : game.Alice;
        var owner = you == game.Alice ? game.Bob : game.Alice;
        game.SetTurn(you);
        var source = (Permanent)game.Place(owner, Beacon);
        game.Services.Effects.Register(ControlEffects.Gain(source, you));
        var usingMana = game.Place(you, "Sol Ring", ZoneType.Hand);
        Assert.True(await game.CastAsync(you, usingMana));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, usingMana.Zone);
        Assert.True(source.IsTapped);
        var ability = Transfer(source);
        Assert.False(await game.ActivateAsync(you, ability));
        source.Untap();
        source.SetPhasedStatus(new(you.Id));
        Assert.False(await game.ActivateAsync(you, ability));
        source.SetPhasedStatus(null);
        var commander = Assert.Single(game.CommandersOf(you));
        var mana = you == game.Bob ? "W" : "1R";
        game.AddMana(you, mana);
        Assert.True(await game.CastAsync(you, commander));
        await game.ResolveAsync();
        game.Leave(commander, ZoneType.Command);
        var before = commander.Ref;
        game.Script(you).QueueYesNo(replace);
        Assert.True(await game.ActivateAsync(you, ability));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        await game.ResolveAsync();

        Assert.Contains("instead of your hand", Assert.Single(game.Script(you).YesNoAsked), StringComparison.Ordinal);
        Assert.Equal(replace ? ZoneType.Command : ZoneType.Hand, commander.Zone);
        Assert.Equal(ZoneType.Command, Assert.Single(game.CommandersOf(owner)).Zone);
        if (replace)
        {
            Assert.Equal(before, commander.Ref);
            return;
        }

        game.AddMana(you, mana);
        Assert.True(await game.CastAsync(you, commander));
        await game.ResolveAsync();
        Assert.True(game.Game.Commanders.IsCommander(commander));
        game.Leave(commander, ZoneType.Command);
        Assert.Equal(2, game.Game.Commanders.TaxOn(commander, you));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(ActivationFamily, Scenario.Copy, Partition = Partition)]
    public async Task PartnersAreChosenAgainForTheCopiedActivation(int seats)
    {
        using var game = CommanderTable(seats, partners: true);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Beacon);
        var noncommander = game.Place(you, "Grizzly Bears", ZoneType.Command);
        var commanders = game.CommandersOf(you).ToArray();
        game.Script(you).QueueFromPile(options =>
        {
            Assert.Equal(commanders, options);
            return commanders[1];
        });
        game.Script(you).QueueFromPile(options =>
        {
            Assert.Same(commanders[0], Assert.Single(options));
            return commanders[0];
        });
        game.Script(you).QueueYesNo(false);
        game.Script(you).QueueYesNo(false);
        var ability = Transfer(source);

        Assert.True(await game.ActivateAsync(you, ability));
        var original = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        OntoTheStack.CopyActivation(game.Services.Stack, original, you, game.Services.EventBus);
        await game.ResolveAsync();

        Assert.All(commanders, commander => Assert.Equal(ZoneType.Hand, commander.Zone));
        Assert.Equal(ZoneType.Command, noncommander.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsMoveATaxedCommanderWhenTheLandIsSpare(int seats, bool shippedBot)
    {
        using var game = CommanderTable(seats);
        var you = game.Alice;
        game.Place(you, "Colossal Dreadmaw", ZoneType.Library);
        game.Place(you, "Mountain");
        game.Place(you, "Mountain");
        var source = game.Place(you, Beacon);
        var commander = Assert.Single(game.CommandersOf(you));
        game.Game.Commanders.NoteCastFromCommandZone(commander, you);
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (!shippedBot && step.StepType == StepStateType.PreCombatMain) game.AddMana(you, "1R");
        });
        game.SetAgent(you, shippedBot ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", 1)) : new HeuristicBotAgent());

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Battlefield, commander.Zone);
        Assert.Equal(1, game.Game.Commanders.CastsFromCommandZone(commander.Ref.CardId, you.Id));
    }

    public static IEnumerable<object[]> CommanderCastSeeds() =>
        Enumerable.Range(1, 10).Select(seed => new object[] { seed, seed % 4 < 2 ? 2 : 4, seed % 2 == 0 });

    [Theory]
    [MemberData(nameof(CommanderCastSeeds))]
    public async Task BothBotsWaitUntilTheyCanCastTheCommanderAfterSacrificingTheLand(int seed, int seats, bool shippedBot)
    {
        using var game = new TestGame(alice: new(Commanders: ["Kamahl, Pit Fighter"]),
            bob: new(Commanders: ["Isamaru, Hound of Konda"]),
            carol: seats == 4 ? new(Commanders: ["Thalia, Guardian of Thraben"]) : null,
            dave: seats == 4 ? new(Commanders: ["Ragavan, Nimble Pilferer"]) : null,
            seed: seed, format: GameFormat.Commander);
        var you = game.Alice;
        var commander = Assert.Single(game.CommandersOf(you));
        game.Game.Commanders.NoteCastFromCommandZone(commander, you);
        var land = game.Place(you, Beacon);
        for (var i = 0; i < 4; i++) game.Place(you, "Mountain");
        var readyTurn = 2 + seed % 3;
        var turn = 1;
        int? sacrificed = null;
        int? cast = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == land && move.ToZone == ZoneType.Graveyard) sacrificed ??= turn;
        });
        game.Services.EventBus.Subscribe<SpellCastEvent>(spell =>
        {
            if (spell.Spell.Card == commander) cast ??= turn;
        });
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (!shippedBot && step.StepType == StepStateType.PreCombatMain && turn == readyTurn)
                game.AddMana(you, "4RR");
        });
        game.SetAgent(you, shippedBot ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", seed)) : new HeuristicBotAgent());

        for (; turn <= readyTurn; turn++)
        {
            if (turn == readyTurn)
            {
                game.Place(you, "Mountain");
                game.Place(you, "Mountain");
            }
            game.Place(you, "Colossal Dreadmaw", ZoneType.Library);
            await game.RunTurnAsync(you, turn: turn + 1);
        }

        Assert.Equal(readyTurn, cast);
        Assert.NotNull(sacrificed);
        Assert.Equal(0, readyTurn - sacrificed.Value);
    }

    [Fact]
    public void AnOpponentsEndStepIsOnlyWorthUsingBeforeTheBotsOwnTurn()
    {
        using var game = CommanderTable(4);
        var you = game.Alice;
        game.Place(you, "Mountain");
        game.Place(you, "Mountain");
        var land = game.Place(you, Beacon);
        game.Game.Commanders.NoteCastFromCommandZone(Assert.Single(game.CommandersOf(you)), you);

        Assert.False(WorthAtEndOf(game.Bob));
        Assert.True(WorthAtEndOf(game.Players[^1]));
        game.Services.ExtraTurns.EnqueueExtraTurn(game.Bob);
        Assert.False(WorthAtEndOf(game.Players[^1]));

        bool WorthAtEndOf(Player active) => CommanderToHandPolicy.Worth(
            new GameContext(you, game.Players, active, 1, StepStateType.End, game.Services.Stack), land);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsUseAHandEntryAbilityWithoutWaitingForTax(int seats, bool shippedBot)
    {
        using var game = CommanderTable(seats);
        var you = game.Alice;
        game.Place(you, "Island", ZoneType.Library);
        var piper = (Permanent)game.Place(you, "Elvish Piper");
        piper.ClearSummoningSickness();
        var land = game.Place(you, Beacon);
        var commander = Assert.Single(game.CommandersOf(you));
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.PreCombatMain) game.AddMana(you, "G");
        });
        game.SetAgent(you, shippedBot ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", 1)) : new HeuristicBotAgent());

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Contains(commander.Zone, new[] { ZoneType.Hand, ZoneType.Battlefield });
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsKeepTheManaNeededForAHandEntryAbility(int seats, bool shippedBot)
    {
        using var game = CommanderTable(seats);
        var you = game.Alice;
        game.Place(you, "Shock", ZoneType.Library);
        game.Place(you, "Quicksilver Amulet");
        for (var i = 0; i < 3; i++) game.Place(you, "Wastes");
        var land = game.Place(you, Beacon);
        game.SetAgent(you, shippedBot ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", 1)) : new HeuristicBotAgent());

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.Equal(ZoneType.Command, Assert.Single(game.CommandersOf(you)).Zone);
    }

    [Theory]
    [InlineData("Put your commander into your hand from the command zone.")]
    [InlineData("You may put a commander you own from the command zone onto the battlefield.")]
    [ProvesFamily("line.spell-instruction", Scenario.Baseline, Partition = "put-owned-commander")]
    public Task ASpellReadsTheDestinationAndOptionality(string words)
    {
        var family = new InstructionSpellFamily();
        var printed = new CardEntity { Name = "Commander instruction fixture", TypeLine = "Instant", OracleText = words };
        var reading = Assert.IsType<LineReading>(family.Read(printed, words));
        Assert.Equal(words, family.TryRender(reading));
        return ProofRunner.For(new InstructionSpellProof()).Baseline(reading);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AModeAndASpellSequenceReadTheSameInstruction(bool modal)
    {
        const string move = "Put your commander into your hand from the command zone.";
        const string gain = "You gain 3 life.";
        var words = modal ? $"Choose one —\n• {gain}\n• {move}" : $"{move} Then {gain.ToLowerInvariant()}";
        var printed = new CardEntity { Name = "Commander spell fixture", TypeLine = "Sorcery", ManaCost = "{1}", OracleText = words };
        WholeLineFamily family = modal ? new ModalSpellFamily() : new OrderedStepsSpellFamily();
        var paragraph = PrintedLines.Of(printed).Single(line => line.Number > 0);
        var reading = Assert.IsType<LineReading>(family.Read(printed, paragraph));
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        using var game = new TestGame();
        var you = game.Alice;
        var commander = Designate(game, you);
        var card = CardDefinition.Sorcery(printed.Name, printed.ManaCost)
            .Spell(_ => { }, spell.Effect).Build();
        var fixture = game.Place(you, DefinitionBuild.Build(card, you), ZoneType.Hand);
        var life = you.LifeTotal;
        if (modal) game.Script(you).QueueMode(1);

        game.AddMana(you, "C");
        Assert.True(await game.CastAsync(you, fixture));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, commander.Zone);
        Assert.Equal(life + (modal ? 0 : 3), you.LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ATurnTriggerWithAConditionOffersTheSameMove(int seats, bool optional)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var commander = Designate(game, you);
        var word = optional ? "you may put" : "put";
        var words = $"At the beginning of your upkeep, if you control an artifact, {word} your commander into your hand from the command zone.";
        var host = new CardEntity { Name = "Commander trigger fixture", TypeLine = "Creature", OracleText = words };
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(host, words));
        var builder = CardDefinition.Creature(host.Name, "", 2, 2).WithAbility(family.Define(reading)!.Value.Single());
        game.Place(you, (Permanent)DefinitionBuild.Build(builder.Build(), you));
        game.SetTurn(you);

        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(ZoneType.Command, commander.Zone);

        game.Place(you, "Sol Ring");
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(ZoneType.Hand, commander.Zone);
    }

    [Fact]
    public async Task ThePendingActivationCanResolveDifferentlyInAFork()
    {
        using var game = CommanderTable(4);
        var you = game.Alice;
        var source = game.Place(you, Beacon);
        var commander = Assert.Single(game.CommandersOf(you));
        Assert.True(await game.ActivateAsync(you, Transfer(source)));

        var fork = SandboxGame.From(game.Players, new GameRandom(359237572), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueYesNo(true);
            return script;
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

        game.Script(you).QueueYesNo(false);
        await game.ResolveAsync();
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        Assert.Equal(ZoneType.Hand, commander.Zone);
        var copy = fork.State.PlayerFor(you);
        Assert.Equal(commander.Ref.CardId, Assert.IsAssignableFrom<Card>(Assert.Single(copy.Zones.Command.CardsView)).Ref.CardId);
        Assert.Empty(copy.Zones.Hand.CardsView);
    }

    [Fact]
    public async Task WithoutACommanderTheSacrificeIsStillPaid()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, Beacon);
        var ability = Transfer(source);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
    }

    private static TestGame CommanderTable(int seats, bool partners = false) => new(
        alice: new(Commanders: partners ? ["Kraum, Ludevic's Opus", "Tymna the Weaver"] : ["Kari Zev, Skyship Raider"]),
        bob: new(Commanders: ["Isamaru, Hound of Konda"]),
        carol: seats >= 3 ? new(Commanders: ["Thalia, Guardian of Thraben"]) : null,
        dave: seats == 4 ? new(Commanders: ["Ragavan, Nimble Pilferer"]) : null,
        format: GameFormat.Commander);

    internal static ActivatedAbility Transfer(ICard source) =>
        Assert.Single(source.Abilities.OfType<ActivatedAbility>(), ability => ability is not IManaAbility);
}
