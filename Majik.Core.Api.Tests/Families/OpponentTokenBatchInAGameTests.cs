using System.Collections.Immutable;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed partial class OpponentTokenBatchInAGameTests
{
    private const string Klingons = "for each opponent, you create a 2/1 red Klingon Warrior creature token with haste";
    private const string Robots = "for each opponent, you create a 2/2 colorless Robot Villain artifact creature token";
    private const string Villains = "for each opponent, you create a 2/1 black Villain creature token with menace";
    private const string SpellFamily = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = OpponentCreatureTokensSpellRow.Partition;
    private const string Saga = "II — For each opponent, you create a 2/1 red Klingon Warrior creature token with haste.";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(SpellFamily, Scenario.Baseline, Partition = Row)]
    [ProvesFamily(SpellFamily, Scenario.ThreeSeats, Partition = Row)]
    public async Task TheResolvingControllerCreatesTheWholeBatch(int seats)
    {
        using var game = Table(seats);
        var card = PutSpell(game, game.Alice, Villains);
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();

        var tokens = Tokens(game.Alice).ToArray();
        Assert.Equal(seats - 1, tokens.Length);
        Assert.All(tokens, token =>
        {
            Assert.Equal("Villain Token", token.Name);
            Assert.True(token.HasEffectiveKeyword("Menace"));
            Assert.Same(game.Alice, token.Owner);
        });
        Assert.All(game.Game.Players.Skip(1), opponent => Assert.Empty(Tokens(opponent)));
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(2, true, false)]
    [InlineData(4, true, false)]
    [InlineData(4, false, true)]
    public async Task ChapterTwoCreatesOneReplaceableBatchAndOneWatcherFiring(int seats, bool artifacts, bool limited)
    {
        using var game = Table(seats);
        var words = artifacts ? Robots : Klingons;
        if (limited)
            game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
                (intent, _) => ReferenceEquals(intent.Controller, game.Alice),
                (intent, _) => intent with { Count = Math.Min(intent.Count, 2) }));
        else
            await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");
        var watch = CardDefinition.Enchantment("Batch Watcher", "{0}")
            .WithAbility(new TriggeredAbilityDef(
                new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature), OneOrMore: true),
                new EffectDef.GainLife(QuantityDef.Of(1))))
            .Build();
        await game.EnterAsync(game.Alice, (Permanent)DefinitionBuild.Build(watch, game.Alice));
        var life = game.Alice.LifeTotal;
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => ReferenceEquals(intent.Controller, game.Alice),
            (intent, _) => intent with { Count = Math.Min(intent.Count, 4) },
            tag: "Token limit"));
        game.Services.Replacements.OrderChooser = (_, options) =>
            options[0].Contains("Parallel Lives", StringComparison.Ordinal) ? 0 : 1;
        var saga = await ChapterSagaGame.Enter(game, game.Alice, ChapterSagaGame.Lines(("II", words + ".")));
        Assert.Empty(Tokens(game.Alice));

        var moves = game.Record<CardMovedEvent>();
        ChapterSagaGame.Change(game, saga, 1);
        await game.ResolveAsync();

        var tokens = Tokens(game.Alice).ToArray();
        Assert.Equal(limited ? 2 : 2 * (seats - 1), tokens.Length);
        var entry = Assert.Single(moves.Where(move => move.Card is Permanent { IsToken: true })
            .Select(move => move.Simultaneous).Distinct());
        Assert.NotNull(entry);
        Assert.Equal(life + 1, game.Alice.LifeTotal);
        Assert.All(tokens, token =>
        {
            Assert.Equal(artifacts ? "Robot Villain Token" : "Klingon Warrior Token", token.Name);
            Assert.Equal(artifacts, token.HasType(CardType.Artifact));
            Assert.Equal(!artifacts, token.HasEffectiveKeyword("Haste"));
            Assert.Equal((2, artifacts ? 2 : 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
            Assert.Equal(artifacts ? Array.Empty<ManaColor>() : [ManaColor.Red], token.GetEffectiveColors());
        });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheFiringKeepsItsControllerAfterTheStolenSagaLeaves(int seats)
    {
        using var game = Table(seats);
        var saga = await ChapterSagaGame.Enter(game, game.Alice, Saga);
        using (game.Game.EnterScope())
        {
            saga.ChangeController(game.Bob);
            ChapterSagaGame.Change(game, saga, 1);
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            saga.ChangeController(game.Alice);
        }
        await ScenarioKit.Cast(game, game.Alice, "Disenchant", "1W", saga);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, saga.Zone);
        Assert.Equal(seats - 1, Tokens(game.Bob).Count());
        Assert.Empty(Tokens(game.Alice));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AFinalChapterCopyCountsItsOwnOpponentsAndDoesNotHoldTheSaga(int seats, bool removeOriginal)
    {
        using var game = Table(seats);
        var saga = await ChapterSagaGame.Enter(game, game.Alice, Saga);
        var stack = game.Services.Stack;
        using (game.Game.EnterScope())
        {
            ChapterSagaGame.Change(game, saga, 1);
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        }

        var original = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
        var copy = OntoTheStack.TryCopyTrigger(stack, original, game.Bob, game.Services.EventBus);
        Assert.NotNull(copy);
        var sagaState = saga.SagaState!;
        Assert.True(sagaState.ChapterTriggerOnStack);
        Assert.Equal(2, ChapterSagaGame.Lore(saga));
        if (seats == 4) game.Game.Leave(game.Players[3], LeaveReason.Conceded);
        if (removeOriginal)
        {
            Assert.True(OracleSpellBinder.CounterSpell(stack, original));
            Assert.False(sagaState.ChapterTriggerOnStack);
            // A fork knows the copy as one: it does not hold the Saga there either, and resolves apart from this game.
            var fork = SandboxGame.From(game.Players, new GameRandom(3), _ => new ScriptedAgent { PlainAnswers = true },
                stack, game.Services.TurnState, game.Services.Cards);
            Assert.True(fork.State.IsComplete);
            Assert.False(((Permanent)fork.State.CardMap[saga.InstanceId]).SagaState!.ChapterTriggerOnStack);
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            Assert.Equal(2, Tokens(fork.Game.Players[1]).Count());
            Assert.Empty(Tokens(game.Bob));
            game.CheckStateBasedActions();
            Assert.Equal(ZoneType.Graveyard, saga.Zone);
            Assert.Same(copy, stack.Top);
        }
        else game.Leave(saga, ZoneType.Graveyard);
        var moves = game.Record<CardMovedEvent>();

        await game.ResolveAsync();

        var expected = seats == 4 ? 2 : 1;
        Assert.Equal(expected, Tokens(game.Bob).Count());
        Assert.Equal(removeOriginal ? 0 : expected, Tokens(game.Alice).Count());
        if (seats == 4)
            Assert.Equal(removeOriginal ? 1 : 2, moves.Where(move => move.Card is Permanent { IsToken: true })
                .Select(move => move.Simultaneous).Distinct().Count());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATokenCopyOfTheSagaStartsItsOwnChapterAndCreatesForItsController(int seats)
    {
        using var game = Table(seats);
        var original = await ChapterSagaGame.Enter(game, game.Alice, Saga);
        Permanent copy;
        using (game.Game.EnterScope())
            copy = TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones).Single();

        Assert.Equal(1, ChapterSagaGame.Lore(copy));
        ChapterSagaGame.Change(game, copy, 1);
        await game.ResolveAsync();

        Assert.Equal(seats - 1, Tokens(game.Bob).Count(card => card.Name == "Klingon Warrior Token"));
        Assert.Empty(Tokens(game.Alice));
        Assert.Equal(1, ChapterSagaGame.Lore(original));
    }

    [Fact]
    [ProvesFamily(SpellFamily, Scenario.Replacement, Partition = Row)]
    public async Task ACountedSpellIsDoubledAsOneBatch()
    {
        using var game = Table(4);
        await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");
        Assert.True(await game.CastAsync(game.Alice, PutSpell(game, game.Alice, Villains)));
        var batches = game.Record<CardsMovedTogetherEvent>();

        await game.ResolveAsync();

        var entries = Assert.Single(batches, batch =>
            batch.Moves.Moves.Any(move => move.Card is Permanent { IsToken: true }));
        Assert.Equal(6, entries.Moves.Moves.Count);
        Assert.Equal(6, Tokens(game.Alice).Count());
    }

    [Fact]
    [ProvesFamily(SpellFamily, Scenario.ControlChange, Partition = Row)]
    [ProvesFamily(SpellFamily, Scenario.LastKnownInformation, Partition = Row)]
    public async Task ASpellCastFromAnotherPlayersExileWorksAfterTheOriginalIsCountered()
    {
        using var game = Table(4);
        var original = PutSpell(game, game.Alice, Villains);
        Assert.True(await game.CastAsync(game.Alice, original));
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Empty(Tokens(game.Alice));

        var card = PutSpell(game, game.Alice, Villains, ZoneType.Exile);
        game.SetTurn(game.Bob);
        ExilePlayPermission.Grant(card, game.Bob, PermittedCastPrice.ItsManaCost);
        var way = PlayPermissions.Casts(game.Bob, game.Players, game.Bob, 1).Single(option => option.Card == card);
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(card, [], AlternativeCost: way.Cost)));
        await game.ResolveAsync();

        Assert.Equal(3, Tokens(game.Bob).Count());
        Assert.Empty(Tokens(game.Alice));
    }

    [Fact]
    public async Task ForksCountTheirOwnSeatsWhenTheActivePlayerLeaves()
    {
        using var game = Table(4);
        game.SetTurn(game.Bob);
        var saga = await ChapterSagaGame.Enter(game, game.Alice, Saga);
        ChapterSagaGame.Change(game, saga, 1);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Bob);
        var fork = SandboxGame.From(game.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards!);
        Assert.True(fork.State.IsComplete);

        using (fork.Driver.Open())
        {
            fork.Game.Leave(fork.Game.Players[1], LeaveReason.Conceded);
            await fork.Driver.PriorityRoundAsync();
        }
        Assert.Equal(2, Tokens(fork.Game.Players[0]).Count());
        Assert.False(game.Bob.HasLost);
        Assert.Empty(Tokens(game.Alice));

        await game.ResolveAsync();
        Assert.Equal(3, Tokens(game.Alice).Count());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(SpellFamily, Scenario.Copy, Partition = Row)]
    public async Task ASpellCopyMakesItsOwnMultipliedBatch(int seats)
    {
        using var game = Table(seats);
        var card = PutSpell(game, game.Alice, "create three 1/1 white Human creature tokens for each opponent");
        Assert.True(await game.CastAsync(game.Alice, card));
        await ScenarioKit.Cast(game, game.Bob, "Twincast", "UU", game.Services.Stack.Top!);

        await game.ResolveAsync();

        Assert.Equal(3 * (seats - 1), Tokens(game.Alice).Count());
        Assert.Equal(3 * (seats - 1), Tokens(game.Bob).Count());
        Assert.All(Tokens(game.Bob), token => Assert.Same(game.Bob, token.Owner));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachBotUsesTheCurrentOpponentCountToOrderTheChapter(int seats)
    {
        using var game = Table(seats);
        var definition = CardDefinition.Enchantment("Two Chapter Firings", "{0}").WithSubtypes(CardSubtype.Saga)
            .WithAbility(new ChapterDef(Seq.Of(1), Read(Klingons)))
            .WithAbility(new ChapterDef(Seq.Of(1), Read("create a 2/2 green Bear creature token. Exile it at the beginning of the next end step")))
            .Build();
        await game.EnterAsync(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToArray();
        Assert.Equal(2, firings.Length);
        var counted = Assert.Single(firings, firing => TokenTriggerValue.Of(firing) == seats - 1);
        var fingerprint = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        var context = game.Context(game.Alice);
        var engineOrder = await new HeuristicBotAgent().OrderTriggersAsync(context, firings);
        var clientOrder = await new BotPlayerAgent(game.Alice, new BotConfig("Midrange")).OrderTriggersAsync(context, firings);
        Assert.Same(counted, seats == 4 ? engineOrder[0] : engineOrder[1]);
        Assert.Same(counted, seats == 4 ? clientOrder[1] : clientOrder[0]);
        Assert.Equal(fingerprint, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 100)]
    public async Task AnEmptyCountDoesNothingAndAHundredEntrantsStillFormOneBatch(bool hasOpponent, int expected)
    {
        using var game = Table(2);
        using var scope = game.Game.EnterScope();
        if (!hasOpponent) game.Game.Leave(game.Bob, LeaveReason.Conceded);
        var batches = game.Record<CardsMovedTogetherEvent>();
        var effect = Read(Klingons) with { Count = new QuantityDef.Scaled(new QuantityDef.Opponents(), 100) };

        await effect.Resolve(new EffectContext(new ResolutionContext(game.Alice, null, game.Context(game.Alice), []), null));

        Assert.Equal(expected, Tokens(game.Alice).Count());
        if (hasOpponent) Assert.Equal(expected, Assert.Single(batches).Moves.Moves.Count);
        else Assert.Empty(batches);
    }

    [Theory] // CR 704.5j: each entrant is a legend of one name, and their controller keeps one.
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALegendaryBatchEntersWholeAndItsControllerKeepsOne(int seats)
    {
        using var game = Table(seats);
        var card = PutSpell(game, game.Alice,
            "for each opponent, create Voja, Friend to Elves, a legendary 3/3 green and white Wolf creature token");
        Assert.True(await game.CastAsync(game.Alice, card));
        var moves = game.Record<CardMovedEvent>();
        object? kept = null;
        if (seats == 4)
            game.Script(game.Alice).QueueChoice(options =>
            {
                Assert.Equal(3, options.Count);
                kept = options[1];
                return [kept];
            });

        await game.ResolveAsync();

        Assert.Equal(seats - 1, moves.Count(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true }));
        var legend = Assert.Single(Tokens(game.Alice));
        Assert.Equal("Voja, Friend to Elves", legend.Name);
        if (seats == 4) Assert.Same(kept, legend);
    }

    [Fact] // CR 102.3: a teammate is no opponent, for the count as for every other "each opponent".
    public async Task ATeammateIsNotCounted()
    {
        using var game = new TestGame(carol: new(), dave: new(),
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 1).Add(2, 0).Add(3, 1));
        var card = PutSpell(game, game.Alice, Villains);
        Assert.True(await game.CastAsync(game.Alice, card));
        Assert.Equal(2, Read(Villains).Count.For(game.Alice));

        await game.ResolveAsync();

        Assert.Equal(2, Tokens(game.Alice).Count());
    }

    [Theory]
    [InlineData(Klingons, 1)]
    [InlineData(Robots, 1)]
    [InlineData(Villains, 1)]
    [InlineData("for each opponent, create two 2/2 green Bear creature tokens", 2)]
    [InlineData("create three 1/1 white Human creature tokens for each opponent", 3)]
    [InlineData("create a 1/1 black Rat creature token for each opponent you have", 1)]
    [InlineData("for each opponent, create Voja, Friend to Elves, a legendary 3/3 green and white Wolf creature token", 1)]
    public void OnlyTheCountChangesTheTokenShapeAndTheWordingRoundTrips(string words, int each)
    {
        var effect = Read(words);
        Assert.Equal(each, effect.OpponentMultiplier);
        Assert.False(effect.EachPlayer);
        Assert.Equal(words, Grammar.Engine.Start().Render(NodeKind.Effect, effect));
        Assert.Contains("new QuantityDef.Opponents", effect.SourceIn(new DefinitionSourceWriter("Token Batch Fixture")),
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("for each opponent who attacked you, create a 1/1 white Human creature token")]
    [InlineData("for each opponent you attacked this turn, create a tapped and attacking 2/1 red Klingon Warrior creature token with haste")]
    [InlineData("for each opponent, create a 1/1 white Human creature token that's tapped and attacking that player")]
    [InlineData("for each opponent, you create a 2/2 black Zombie creature token unless that player sacrifices a creature of their choice")]
    [InlineData("for each opponent, that player creates a 1/1 white Human creature token")]
    [InlineData("create a 1/1 white Human creature token for each opponent who controls a creature")]
    [InlineData("for each opponent, create a 1/1 white Human creature token for each opponent")]
    public void AnOpponentSpecificRiderIsUnread(string words) =>
        Assert.Null(Grammar.Engine.Start().Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, new Phrase(words)));

    [Theory]
    [InlineData("Age of Ultron", 2)]
    [InlineData("Birth of the Imperium", 1)]
    [InlineData("Endless Ranks of HYDRA", 1)]
    [InlineData("Sins of the Father", 2)]
    [InlineData("Vault 11: Voter's Dilemma", 1)]
    public void ThePrintedOperandHasOneReaderAndSource(string name, int number)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(card), printed => printed.Number == number);
        var owner = Assert.Single(DefinitionGenerator.Readers, family => family.Read(card, line) is not null);
        var reading = owner.Read(card, line)!;
        Assert.Equal(line.RecordText, owner.TryRender(reading));
        Assert.Equal(reading, owner.Uncite(owner.Cite(reading), card));
        var effect = owner is SpellLineFamily spell ? spell.DefineSpell(reading)!.Effect
            : Assert.IsType<ChapterDef>(Assert.Single(owner.Define(reading)!.Value)).Effect;
        Assert.NotNull(Assert.IsType<EffectDef.CreateCreatureTokens>(effect).SourceIn(new DefinitionSourceWriter(name)));
    }

    private static TestGame Table(int seats) =>
        new(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static Card PutSpell(TestGame game, Player player, string words, ZoneType zone = ZoneType.Hand)
    {
        var row = new CardEntity { Name = "Token Batch Fixture", TypeLine = "Sorcery", ManaCost = "{0}", Layout = "normal",
            OracleText = char.ToUpperInvariant(words[0]) + words[1..] + "." };
        var definition = DefinitionGenerator.Generate(row).Card!.Definition;
        return game.Place(player, (Card)DefinitionBuild.Build(definition, player), zone);
    }

    private static EffectDef.CreateCreatureTokens Read(string words) =>
        Assert.IsType<EffectDef.CreateCreatureTokens>(
            Grammar.Engine.Start().Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, new Phrase(words)));

    internal static IEnumerable<Permanent> Tokens(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken);
}
