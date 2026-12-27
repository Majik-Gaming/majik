using Majik.Bot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed partial class TokensForExiledCreaturesInAGameTests
{
    internal const string Name = "Curse of the Swine";
    private const string Boar = "Boar Token";
    private const string Family = "line.spell-instruction";
    private const string Row = TokensForExiledCreaturesSpellGame.Partition;

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    [SecondEffectCase]
    public async Task OnlyCommittedExilesPayTheirLastControllers()
    {
        using var game = Table(4);
        var exiled = game.Place(game.Bob, "Grizzly Bears");
        var redirected = game.Place(game.Bob, "Ornithopter");
        var stolen = Assert.IsAssignableFrom<Permanent>(game.Place(game.Players[3], "Darksteel Myr"));
        var spell = game.Place(game.Alice, Name, ZoneType.Hand);
        game.Services.Replacements.Register<ZoneMoveIntent>(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, redirected) && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Hand }));
        game.Script(game.Alice).QueueTargets([exiled, redirected, stolen]);
        await ScenarioKit.CastForX(game, game.Alice, spell, 3, "3UU");
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Carol));
        var moves = game.Record<CardMovedEvent>();

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, exiled.Zone);
        Assert.Equal(ZoneType.Hand, redirected.Zone);
        Assert.Equal(ZoneType.Exile, stolen.Zone);
        var departures = moves.Where(move => move.FromZone == ZoneType.Battlefield).ToArray();
        Assert.Equal(3, departures.Length);
        Assert.NotNull(Assert.Single(departures.Select(move => move.Simultaneous).Distinct()));
        var tokens = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card.Name == Boar).ToArray();
        Assert.Equal(2, tokens.Length);
        Assert.NotNull(Assert.Single(tokens.Select(move => move.Simultaneous).Distinct()));
        Assert.Equal(new[] { game.Bob, game.Carol }, tokens.Select(move => move.Card.Owner));
        Assert.All(tokens, move => Assert.Same(move.Card.Owner, move.Card.Controller));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task WholeSpellBesideRestInPeace(int seats) =>
        new TokensForExiledCreaturesSpellGame().Play(Name, Variant.Plain, seats, restInPeace: true);

    [Fact]
    public void TheParagraphRoundTripsAndTheInstalledDefinitionMatches()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Name)!;
        var family = new InstructionSpellFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, card.OracleText!));
        Assert.Equal(Row, InstructionSpellFamily.PartitionOf(reading));
        Assert.Equal(card.OracleText, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        Assert.Equal(spell, DefinitionGenerator.Generate(card).Card!.Definition.Faces[0].Spell);
        using var game = Table(2);
        Assert.Equal(spell, game.Place(game.Alice, Name, ZoneType.Hand).Definition!.Faces[0].Spell);
        Assert.True(Assert.Single(spell.Targets).CountIsX);

        foreach (var near in new TokensForExiledCreaturesSpellGame().OtherWords)
            Assert.Null(family.Read(card, SliceInfo.Sentence(near) + "."));
        Assert.Null(family.Read(new CardEntity { Name = "Fixture", TypeLine = "Sorcery", ManaCost = "{U}" },
            TokensForExiledCreaturesSpellGame.Printed));
    }

    [Fact]
    public async Task ZeroTargetsResolves()
    {
        using var game = Table(2);
        var creature = game.Place(game.Bob, "Grizzly Bears");
        var spell = await Cast(game);
        var resolved = game.Record<StackObjectResolvedEvent>();
        await game.ResolveAsync();
        Assert.Contains(resolved, entry => ReferenceEquals(entry.StackObject, spell));
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Empty(Boars(game.Bob));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProtectedTargetAndABlinkedTargetNeverPay(bool protectBoth)
    {
        using var game = Table(4);
        var blinked = game.Place(game.Bob, "Grizzly Bears");
        var other = game.Place(game.Carol, "Ornithopter");
        var spell = await Cast(game, blinked, other);
        var resolved = game.Record<StackObjectResolvedEvent>();
        await ScenarioKit.Cast(game, game.Bob, "Flicker of Fate", "1W", blinked);
        if (protectBoth) await ScenarioKit.Cast(game, game.Carol, "Blossoming Defense", "G", other);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, blinked.Zone);
        Assert.Empty(Boars(game.Bob));
        Assert.Equal(!protectBoth, resolved.Any(entry => ReferenceEquals(entry.StackObject, spell)));
        Assert.Equal(protectBoth ? ZoneType.Battlefield : ZoneType.Exile, other.Zone);
        Assert.Equal(protectBoth ? 0 : 1, Boars(game.Carol).Count());
    }

    [Fact]
    public async Task APreventedMoveDoesNotPayButATokenDoes()
    {
        using var game = Table(2);
        await ScenarioKit.Cast(game, game.Bob, "Raise the Alarm", "1W");
        await game.ResolveAsync();
        var token = game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().First(card => card.IsToken);
        var saved = game.Place(game.Bob, "Serra Angel");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, saved) && move.ToZone == ZoneType.Exile, (_, _) => null));
        var moves = game.Record<CardMovedEvent>();
        await Cast(game, token, saved);
        await game.ResolveAsync();
        Assert.Contains(moves, move => move.Card == token && move.ToZone == ZoneType.Exile);
        Assert.Equal(ZoneType.Battlefield, saved.Zone);
        Assert.Single(Boars(game.Bob));
    }

    [Fact]
    [SecondEffectCase]
    public async Task WhetherItWasACreatureIsReadAtDeparture()
    {
        using var game = Table(2);
        var artifact = (Permanent)game.Place(game.Bob, "Ornithopter");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == artifact && move.ToZone == ZoneType.Exile, (move, _) =>
            {
                game.Services.Effects.Register(TypeEffects.NotACreature(artifact));
                return move;
            }));
        await Cast(game, artifact);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, artifact.Zone);
        Assert.Empty(Boars(game.Bob));
    }

    [Fact]
    public async Task ACommanderStillPaysWhenItsOwnerMovesItToTheCommandZone()
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]),
            bob: new TestSeat(Commanders: ["Ragavan, Nimble Pilferer"]));
        game.SetTurn(game.Alice);
        var commander = game.Enter(game.Bob, game.CommandersOf(game.Bob)[0]);
        game.Script(game.Bob).QueueYesNo(true);
        var moves = game.Record<CardMovedEvent>();
        await Cast(game, commander);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Command, commander.Zone);
        Assert.Equal(new[] { ZoneType.Exile, ZoneType.Command },
            moves.Where(move => move.Card == commander).Select(move => move.ToZone));
        Assert.Single(Boars(game.Bob));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    [SecondEffectCase]
    public async Task ACopyPaysOnlyForItsOwnTargets(bool sourceGone)
    {
        using var game = Table(4);
        var first = game.Place(game.Bob, "Serra Angel");
        var second = game.Place(game.Carol, "Grizzly Bears");
        var original = await Cast(game, first);
        game.Script(game.Bob).QueueTargets([original]);
        game.Script(game.Bob).QueueTargets([second]);
        await ScenarioKit.Cast(game, game.Bob, "Twincast", "UU");
        if (sourceGone)
        {
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Bob));
            Assert.True(Assert.IsType<Spell>(game.Services.Stack.Top).IsCopy);
            await ScenarioKit.Cast(game, game.Carol, "Counterspell", "UU", original);
        }
        await game.ResolveAsync();

        Assert.Equal(sourceGone ? ZoneType.Battlefield : ZoneType.Exile, first.Zone);
        Assert.Equal(ZoneType.Exile, second.Zone);
        Assert.Equal(sourceGone ? 0 : 1, Boars(game.Bob).Count());
        Assert.Single(Boars(game.Carol));
        Assert.Empty(Boars(game.Alice));
    }

    [Theory]
    [InlineData(0, 6)]
    [InlineData(1, 5)]
    public async Task ReplacementOrderChangesOnlyOneCreatorsBatch(int first, int count)
    {
        using var game = Table(4);
        var bob = game.Place(game.Bob, "Ornithopter");
        var carol = game.Place(game.Carol, "Serra Angel");
        var secondCarol = game.Place(game.Carol, "Grizzly Bears");
        CompetingReplacements(game);
        game.Script(game.Carol).QueueReplacementOrder(first);
        var moves = game.Record<CardMovedEvent>();
        await Cast(game, bob, carol, secondCarol);
        await game.ResolveAsync();
        Assert.Single(Boars(game.Bob));
        Assert.Equal(count, Boars(game.Carol).Count());
        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card.Name == Boar).ToArray();
        Assert.Equal(count + 1, entries.Length);
        Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
    }

    [Fact]
    public async Task AnotherCreatorsReplacementCanChangeTheTokenKind()
    {
        using var game = Table(4);
        var bob = game.Place(game.Bob, "Ornithopter");
        var carol = game.Place(game.Carol, "Serra Angel");
        var cat = new TokenFactory.TokenSpec(1, 1, [Majik.Core.Cards.Types.CardSubtype.Cat]);
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Controller == game.Carol, (intent, _) => intent with { Spec = cat }));
        await Cast(game, bob, carol);
        await game.ResolveAsync();
        Assert.Single(Boars(game.Bob));
        var changed = Assert.Single(game.Carol.Zones.Battlefield.CardsView);
        Assert.Equal("Cat Token", changed.Name);
        Assert.Same(game.Carol, changed.Owner);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsChooseOnlyTheProfitableExile(bool client)
    {
        using var game = Table(4);
        var small = game.Place(game.Bob, "Ornithopter");
        var doubled = game.Place(game.Carol, "Savannah Lions");
        game.Place(game.Carol, "Parallel Lives");
        var worthTaking = game.Place(game.Carol, "Craw Wurm");
        game.Place(game.Alice, "Serra Angel");
        var spell = game.Place(game.Alice, Name, ZoneType.Hand);
        game.AddMana(game.Alice, "4UU");
        game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        Assert.True(await game.CastAsync(game.Alice, spell));
        var announced = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(1, announced.ChosenX);
        Assert.Same(worthTaking, Assert.Single(Assert.Single(announced.AnnouncedTargets!)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, small.Zone);
        Assert.Equal(ZoneType.Battlefield, doubled.Zone);
        Assert.Equal(2, Boars(game.Carol).Count());
    }

    // The Boar replaces the creature: a body no better than it, or whose enters ability is spent, is not worth the card.
    [Theory]
    [InlineData("Grizzly Bears", false, false)]
    [InlineData("Savannah Lions", false, false)]
    [InlineData("Elvish Visionary", false, false)]
    [InlineData("Craw Wurm", false, true)]
    [InlineData("Llanowar Elves", false, true)]
    [InlineData("Savannah Lions", true, false)]
    [InlineData("Craw Wurm", true, false)]
    public async Task BothBotsCastItOnlyForACreatureBetterThanTheBoar(string creature, bool own, bool casts)
    {
        foreach (var client in new[] { false, true })
            foreach (var seats in new[] { 2, 4 })
            {
                using var floor = TestGame.AtLeastSeats(seats);
                using var game = new TestGame(alice: new(Deck: [.. Enumerable.Repeat("Island", 12)]), bob: new(Deck: ScenarioKit.Library));
                for (var i = 0; i < 5; i++) game.Place(game.Alice, "Island");
                var spell = game.Place(game.Alice, Name, ZoneType.Hand);
                var target = game.Place(own ? game.Alice : game.Bob, creature);
                game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
                await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 3);
                Assert.Equal(casts ? ZoneType.Graveyard : ZoneType.Hand, spell.Zone);
                Assert.Equal(casts ? ZoneType.Exile : ZoneType.Battlefield, target.Zone);
            }
    }

    [Theory]
    [InlineData("Island")]
    [InlineData("Craw Wurm")]
    public async Task AFaceDownPermanentWasACreature(string print)
    {
        using var game = Table(2);
        var card = game.Place(game.Bob, print, ZoneType.Hand);
        using (game.Game.EnterScope()) ManifestEffect.ManifestCard(game.Bob, card, game.Services.Zones);
        await Cast(game, Assert.Single(game.Bob.Zones.Battlefield.CardsView));
        await game.ResolveAsync();
        Assert.Equal(print, Assert.Single(game.Bob.Zones.Exile.CardsView).Name);
        Assert.Single(Boars(game.Bob));
    }

    [Fact]
    public async Task ACreatorWhoLeavesWhileALaterOneChoosesGetsNothing()
    {
        using var game = Table(4);
        var bob = game.Place(game.Bob, "Grizzly Bears");
        var carol = game.Place(game.Carol, "Ornithopter");
        CompetingReplacements(game);
        await Cast(game, bob, carol);
        var choice = new DeferredReplacementChoice();
        game.SetAgent(game.Carol, choice);
        var resolving = game.ResolveAsync();
        try
        {
            Assert.Same(choice.Asked.Task, await Task.WhenAny(resolving, choice.Asked.Task).WaitAsync(HangGuard.Bound));
            _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        }
        finally
        {
            choice.Answer.TrySetResult(0);
        }
        await resolving.WaitAsync(HangGuard.Bound);
        Assert.Empty(Boars(game.Bob));
        Assert.Equal(4, Boars(game.Carol).Count());
    }

    [Fact]
    public async Task AOneHundredTargetCastCreatesOneBatchAcrossThreeControllers()
    {
        using var game = Table(4);
        var targets = Enumerable.Range(0, 100).Select(i => game.Place(game.Players[1 + i % 3], "Ornithopter")).ToArray();
        var moves = game.Record<CardMovedEvent>();
        await Cast(game, targets);
        await game.ResolveAsync();
        Assert.All(targets, card => Assert.Equal(ZoneType.Exile, card.Zone));
        Assert.Equal(new[] { 0, 34, 33, 33 }, game.Players.Select(player => Boars(player).Count()));
        Assert.NotNull(Assert.Single(moves.Where(move => move.ToZone == ZoneType.Battlefield)
            .Select(move => move.Simultaneous).Distinct()));
    }

    private static async Task<Spell> Cast(TestGame game, params object[] targets)
    {
        var spell = game.Place(game.Alice, Name, ZoneType.Hand);
        if (targets.Length > 0) game.Script(game.Alice).QueueTargets(targets);
        return await ScenarioKit.CastForX(game, game.Alice, spell, targets.Length, $"{targets.Length}UU");
    }

    private static IEnumerable<Permanent> Boars(Player player) => player.Zones.Battlefield.CardsView.OfType<Permanent>()
        .Where(card => card.IsToken && card.Name == Boar);

    private static void CompetingReplacements(TestGame game)
    {
        game.Services.Replacements.Register(TokenDoublerReplacement.ForController(game.Carol));
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Controller == game.Carol,
            (intent, _) => intent with { Count = intent.Count + 1 }, tag: "Add one token"));
    }

    private static TestGame Table(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var game = new TestGame();
        game.SetTurn(game.Alice);
        return game;
    }
}
