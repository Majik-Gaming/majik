using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("The counter-to-exile cohort competes with a replacement of exile at two and four seats.")]
public sealed class CounterExileInAGameTests
{
    internal const string Dissipate = "Dissipate";

    [Theory, InlineData(2), InlineData(4)]
    public async Task CounteredAndExiledAreSeparateFacts(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Bob);
        var target = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand), "U");
        var card = Assert.IsAssignableFrom<Card>(target.Card);
        var stackRef = card.Ref;
        await ScenarioKit.Cast(game, game.Alice, ScenarioKit.SpellCopier, "RR", target);
        await ResolveTop(game);
        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.True(copy.IsCopy);

        var copied = await Counter(game, copy);
        Assert.True(copied.WasCountered);
        Assert.Null(copied.ExiledObject);
        Assert.Equal(stackRef, card.Ref);
        Assert.Equal(ZoneType.Stack, card.Zone);

        var original = await Counter(game, target);
        Assert.True(original.WasCountered);
        Assert.Equal(card.Ref, original.ExiledObject);
        Assert.NotEqual(stackRef, card.Ref);
        Assert.Same(card, game.Game.TryGet(original.ExiledObject!.Value));
        Assert.Contains(card, game.Bob.Zones.Exile.GetCards());
    }

    [ReleaseCardTheory, SecondEffectCase]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Assert Authority", "1UU", 2)]
    [InlineData("Assert Authority", "1UU", 4)]
    [InlineData("Defabricate", "1U", 2)]
    [InlineData("Defabricate", "1U", 4)]
    [InlineData("Deny Existence", "2U", 2)]
    [InlineData("Deny Existence", "2U", 4)]
    [InlineData("Deny the Divine", "2U", 2)]
    [InlineData("Deny the Divine", "2U", 4)]
    [InlineData(Dissipate, "1UU", 2)]
    [InlineData(Dissipate, "1UU", 4)]
    [InlineData("Liquify", "2U", 2)]
    [InlineData("Liquify", "2U", 4)]
    public async Task ExileCanBeRedirectedWithoutUndoingTheCounter(string name, string mana, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Bob);
        var modal = name == "Defabricate";
        var targetCard = game.Place(game.Bob, modal ? "Mind Stone" : "Grizzly Bears", ZoneType.Hand);
        var target = await CannotBeCounteredGames.Cast(game, game.Bob, targetCard, modal ? "2" : "1G");
        foreach (var artifact in new[] { "Sol Ring", "Ornithopter", "Memnite", "Darksteel Citadel" })
            game.Place(game.Alice, artifact);
        game.Services.Replacements.Register(Redirect(target.Card, ZoneType.Hand));
        var moves = game.Record<CardMovedEvent>();
        var counters = game.Record<SpellCounteredEvent>();

        if (modal) game.Script(game.Alice).QueueMode(0);
        await ScenarioKit.Cast(game, game.Alice, name, mana, target);
        await game.ResolveAsync();

        Assert.Same(target, Assert.Single(counters).CounteredSpell);
        var move = Assert.Single(moves, moved => ReferenceEquals(moved.Card, target.Card));
        Assert.Equal((ZoneType.Stack, ZoneType.Hand), (move.FromZone, move.ToZone));
        Assert.Contains(target.Card, game.Bob.Zones.Hand.GetCards());
        Assert.DoesNotContain(target.Card, game.Bob.Zones.Exile.GetCards());
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task DissipateCanTargetAnUncounterableSpell(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var tyrant = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Carnage Tyrant", ZoneType.Hand), "4GG");
        var counters = game.Record<SpellCounteredEvent>();
        var failed = await Counter(game, tyrant);
        Assert.False(failed.WasCountered);
        Assert.Null(failed.ExiledObject);
        await ScenarioKit.Cast(game, game.Alice, Dissipate, "1UU", tyrant);
        await ResolveTop(game);
        Assert.Equal(ZoneType.Stack, tyrant.Card.Zone);
        Assert.Same(tyrant, game.Services.Stack.Top);
        Assert.Empty(counters);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task FlashbackMovesDirectlyFromStackToExile(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, "Think Twice", ZoneType.Graveyard);
        game.AddMana(game.Bob, "2U");
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(card, [],
            AlternativeCost: new Majik.Core.Costs.FlashbackAlternativeCost(Majik.Core.ValueObjects.ManaCost.Parse("{2}{U}")))));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        var moves = game.Record<CardMovedEvent>();
        await ScenarioKit.Cast(game, game.Alice, Dissipate, "1UU", spell);
        await game.ResolveAsync();
        var move = Assert.Single(moves, moved => ReferenceEquals(moved.Card, card));
        Assert.Equal((ZoneType.Stack, ZoneType.Exile), (move.FromZone, move.ToZone));
        Assert.Contains(card, game.Bob.Zones.Exile.GetCards());
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task ACounteredCounterspellCopyLeavesTheOriginalInPlace(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        await ScenarioKit.Cast(game, game.Bob, "Opt", "U");
        var opt = Assert.IsType<Spell>(game.Services.Stack.Top);
        var card = await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", opt);
        var counter = Assert.IsType<Spell>(game.Services.Stack.Top);
        await ScenarioKit.Cast(game, game.Bob, ScenarioKit.SpellCopier, "RR", counter);
        game.Script(game.Bob).QueueTargets([opt]);
        await ResolveTop(game);
        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.True(copy.IsCopy);
        var counters = game.Record<SpellCounteredEvent>();
        await ScenarioKit.Cast(game, game.Alice, Dissipate, "1UU", copy);
        await ResolveTop(game);
        Assert.Same(copy, Assert.Single(counters).CounteredSpell);
        Assert.Same(counter, game.Services.Stack.Top);
        Assert.Equal(ZoneType.Stack, card.Zone);
        Assert.Empty(game.Bob.Zones.Exile.GetCards());
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task TheGraveyardWatcherNeverSeesTheCounteredCard(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var watcher = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Bloodchief Ascension"));
        watcher.Counters.Add(CounterType.Quest, 3);
        game.Script(game.Alice).QueueYesNo(true);
        game.SetTurn(game.Bob);
        var bears = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand), "1G");
        var life = game.Players.Select(seat => seat.LifeTotal).ToArray();
        var moves = game.Record<CardMovedEvent>();
        await ScenarioKit.Cast(game, game.Alice, Dissipate, "1UU", bears);
        await game.ResolveAsync();
        var move = Assert.Single(moves, moved => ReferenceEquals(moved.Card, bears.Card));
        Assert.Equal((ZoneType.Stack, ZoneType.Exile), (move.FromZone, move.ToZone));
        Assert.Equal(life, game.Players.Select(seat => seat.LifeTotal).ToArray());

        var next = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand), "1G");
        await ScenarioKit.Cast(game, game.Alice, "Counterspell", "UU", next);
        await game.ResolveAsync();
        Assert.Equal(life[1] - 2, game.Bob.LifeTotal);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task CounteringTheCreatureDoesNotCounterItsCastTrigger(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Bob);
        var first = game.Place(game.Alice, "Island");
        var second = game.Place(game.Alice, "Forest");
        var titan = game.Place(game.Bob, "Ulamog, the Ceaseless Hunger", ZoneType.Hand);
        game.Script(game.Bob).QueueTargets([first, second]);
        game.AddMana(game.Bob, "10");
        Assert.True(await game.CastAsync(game.Bob, titan));
        await CounterAbilityGame.PutPending(game, game.Bob);
        var castTrigger = game.Services.Stack.Top;
        Assert.IsAssignableFrom<ITriggeredAbility>(castTrigger);
        var target = Assert.Single(game.Services.Stack.GetAll().OfType<Spell>());

        await ScenarioKit.Cast(game, game.Alice, "Deny Existence", "2U", target);
        await ResolveTop(game);
        Assert.Same(castTrigger, game.Services.Stack.Top);
        await game.ResolveAsync();
        Assert.All(new[] { titan, first, second }, card => Assert.Equal(ZoneType.Exile, card.Zone));
    }

    [Fact]
    public async Task AStolenSpellGoesToItsThirdSeatOwnersExile()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var owner = game.Players[2];
        game.SetTurn(game.Bob);
        game.Place(owner, "Forest", ZoneType.Library);
        var card = game.Place(owner, "Grizzly Bears", ZoneType.Library);
        var shinobi = (Permanent)game.Place(game.Bob, "Fallen Shinobi");
        game.Services.EventBus.Publish(new CombatDamageDealtEvent(shinobi, owner, 5));
        await game.ResolveAsync();
        var way = CastOptions.Candidates(game.Bob, game.Context(game.Bob)).Single(o => ReferenceEquals(o.Card, card));
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(card, [], AlternativeCost: way.Alternative)));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(game.Bob, spell.Controller);
        Assert.Same(owner, card.Owner);

        await ScenarioKit.Cast(game, game.Alice, "Deny the Divine", "2U", spell);
        await game.ResolveAsync();
        Assert.Contains(card, owner.Zones.Exile.GetCards());
        Assert.DoesNotContain(card, game.Bob.Zones.Exile.GetCards());
    }

    [Fact]
    public async Task TheOwnerOrdersTwoReplacementsOfTheExileMove()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var spell = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand), "U");
        game.Services.Replacements.Register(Redirect(spell.Card, ZoneType.Hand));
        game.Services.Replacements.Register(Redirect(spell.Card, ZoneType.Graveyard));
        game.Script(game.Bob).QueueReplacementOrder(1);

        var result = await Counter(game, spell);
        Assert.True(result.WasCountered);
        Assert.Null(result.ExiledObject);
        Assert.Equal(ZoneType.Graveyard, spell.Card.Zone);
        Assert.Single(game.Script(game.Bob).ReplacementOrdersAsked);
        Assert.Empty(game.Script(game.Alice).ReplacementOrdersAsked);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task OnlyTheExileMoveNamesAnObjectWhenTheCommanderReturnsToCommand(bool redirectToHand)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray(),
            Commanders: ["Azusa, Lost but Seeking"]);
        using var game = new TestGame(seat, seat, format: GameFormat.Commander);
        game.SetTurn(game.Bob);
        var commander = game.CommandersOf(game.Bob).Single();
        game.AddMana(game.Bob, "2G");
        var way = PlayPermissions.Casts(game.Bob, game.Players, game.Bob, 1).Single(cast => cast.Card == commander).Cost;
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(commander, [], AlternativeCost: way)));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        if (redirectToHand)
            game.Services.Replacements.Register(Redirect(commander, ZoneType.Hand));
        game.Script(game.Bob).QueueYesNo(true);
        var result = await Counter(game, spell);
        Assert.True(result.WasCountered);
        if (redirectToHand)
        {
            // CR 903.9b. The move to hand is replaced by the move to command.
            Assert.Equal(ZoneType.Command, commander.Zone);
            Assert.Null(result.ExiledObject);
            return;
        }
        var reference = Assert.IsType<ObjectRef>(result.ExiledObject);
        Assert.Same(commander, game.Game.TryGet(reference));

        // CR 704.6d, 903.9a. The owner makes this choice at the next state-based action check.
        game.CheckStateBasedActions();
        Assert.Equal(ZoneType.Command, commander.Zone);
        Assert.Null(game.Game.TryGet(reference));
    }

    [Fact]
    public async Task ForksKeepTheChosenStackEntryAndItsNewExileObject()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame(seed: 54);
        game.SetTurn(game.Bob);
        var spell = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand), "U");
        var card = Assert.IsAssignableFrom<Card>(spell.Card);
        var original = card.Ref;
        await ScenarioKit.Cast(game, game.Alice, Dissipate, "1UU", spell);
        var before = Fork(game.Game);
        Assert.True(before.State.IsComplete);
        var redirected = Fork(game.Game);
        var redirectedCard = Assert.IsAssignableFrom<Card>(redirected.Game.TryGet(original));
        redirected.Game.Services.Replacements.Register(Redirect(redirectedCard, ZoneType.Hand));
        using (redirected.Driver.Open())
            await redirected.Driver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Hand, redirectedCard.Zone);
        Assert.Empty(redirected.Game.Players[1].Zones.Exile.GetCards());

        using (before.Driver.Open())
            await before.Driver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Stack, card.Zone);
        var reference = Assert.IsAssignableFrom<Card>(Assert.Single(before.Game.Players[1].Zones.Exile.GetCards())).Ref;

        await game.ResolveAsync();
        Assert.Equal(card.Ref, reference);
        Assert.Null(before.Game.TryGet(original));
        var after = Fork(game.Game);
        Assert.True(after.State.IsComplete);
        Assert.Equal(ZoneType.Exile, after.Game.TryGet(reference)?.Zone);
    }

    [Fact]
    public async Task ACopyDuringTheReplacementCannotCommitTheLiveMove()
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var target = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand), "U");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var redirect = new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == target.Card && move.FromZone == ZoneType.Stack && move.ToZone == ZoneType.Exile,
            (move, _) => move with { ToZone = ZoneType.Hand },
            async (move, _, context) =>
            {
                started.TrySetResult();
                await resume.Task.WaitAsync(context.Ct);
                return move with { ToZone = ZoneType.Hand };
            }, oneShot: true);
        game.Services.Replacements.Register(redirect);
        await ScenarioKit.Cast(game, game.Alice, Dissipate, "1UU", target);
        var resolving = game.ResolveAsync();
        try
        {
            Assert.Same(started.Task, await Task.WhenAny(started.Task, resolving).WaitAsync(HangGuard.Bound));
            var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
            var fork = Fork(game.Game);
            using (fork.Driver.Open())
                await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
            Assert.Equal(ZoneType.Stack, target.Card.Zone);
        }
        finally
        {
            resume.TrySetResult();
            await resolving.WaitAsync(HangGuard.Bound);
        }
        Assert.Equal(ZoneType.Hand, target.Card.Zone);
        Assert.DoesNotContain(redirect, game.Services.Replacements.Registered<ZoneMoveIntent>());
    }

    private static SandboxGame Fork(Majik.Core.Game.Game source) => SandboxGame.From(source.Players, new GameRandom(54),
        _ => new ScriptedAgent { PlainAnswers = true }, source.Services.Stack, source.Services.TurnState, source.Services.Cards!);

    [Theory, InlineData(false), InlineData(true)]
    public async Task ARedirectOrALaterIncarnationDoesNotSupplyAnExiledObject(bool returnsToExile)
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Bob);
        var spell = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand), "U");
        if (returnsToExile)
            game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move is { FromZone: ZoneType.Stack, ToZone: ZoneType.Exile } && move.Card == spell.Card)
                {
                    game.Services.Zones.MoveCard(spell.Card, ZoneType.Exile, ZoneType.Hand, game.Bob);
                    game.Services.Zones.MoveCard(spell.Card, ZoneType.Hand, ZoneType.Exile, game.Bob);
                }
            });
        else
            game.Services.Replacements.Register(Redirect(spell.Card, ZoneType.Hand));

        var result = await Counter(game, spell);
        Assert.True(result.WasCountered);
        Assert.Null(result.ExiledObject);
        Assert.Equal(returnsToExile ? ZoneType.Exile : ZoneType.Hand, spell.Card.Zone);
    }

    [Fact]
    public async Task AFullStackOffersFiftyEntriesAndMovesOnlyTheChosenCard()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var spells = new List<Spell>();
        for (var i = 0; i < 50; i++)
            spells.Add(await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand), "U"));
        var chosen = spells[24];
        var others = game.Services.Stack.GetAll().Where(entry => entry != chosen).ToArray();
        await ScenarioKit.Cast(game, game.Alice, Dissipate, "1UU", chosen);
        Assert.Equal(50, game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates.Count);
        await ResolveTop(game);
        Assert.Equal(others, game.Services.Stack.GetAll());
        Assert.Same(chosen.Card, Assert.Single(game.Bob.Zones.Exile.GetCards()));
    }

    [Theory, InlineData(2, 3), InlineData(2, 4), InlineData(4, 3), InlineData(4, 4)]
    public async Task LiquifyUsesTheXAnnouncedForTheTargetSpell(int seats, int x)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, "Stonecoil Serpent", ZoneType.Hand);
        var spell = await ScenarioKit.CastForX(game, game.Bob, card, x, new string('C', x));
        var counter = game.Place(game.Alice, "Liquify", ZoneType.Hand);
        game.AddMana(game.Alice, "2U");
        Assert.Equal(x == 3, await game.CastAsync(game.Alice, counter, x == 3 ? [spell] : []));
        if (x == 3) await ResolveTop(game);
        Assert.Equal(x == 3 ? ZoneType.Exile : ZoneType.Stack, card.Zone);
    }

    private static LambdaReplacement<ZoneMoveIntent> Redirect(ICard card, ZoneType to) => new(
        (move, _) => move.Card == card && move.FromZone == ZoneType.Stack && move.ToZone == ZoneType.Exile,
        (move, _) => move with { ToZone = to }, tag: to.ToString());

    private static async Task<Majik.Core.Spells.CounterSpellResult> Counter(TestGame game, Spell target)
    {
        using var scope = game.Game.EnterScope();
        var rc = ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(game.Alice), [[target]]);
        return await new EffectDef.CounterSpell(0, ZoneType.Exile).ResolveCounter(new EffectContext(rc, null));
    }

    private static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
    }
}

[Trait("Category", "Guard")]
public sealed class CounterExileReaderTests
{
    private const string Clause = "If that spell is countered this way, exile it instead of putting it into its owner's graveyard.";

    [Fact]
    public void Dissipate_ReadsBothSentencesAsOneInstruction()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(CounterExileInAGameTests.Dissipate)!;
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number > 0);
        var family = FamilyRegistry.LineFamily(InstructionSpellFamily.FamilyName);
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        Assert.Equal("counter", InstructionSpellFamily.PartitionOf(reading));
        Assert.Equal(line.Text, family.TryRender(reading));
        Assert.Equal(new EffectDef.CounterSpell(0, ZoneType.Exile), family.DefineSpell(reading)?.Effect);
        Assert.Null(family.Read(card, "Counter target activated ability. " + Clause));
        Assert.Null(family.Read(card, "Counter target spell. " + Clause + " Draw a card."));
        Assert.Null(family.Read(card, "Counter target spell unless its controller pays {1}. " + Clause));
        Assert.Null(family.Read(card, "Counter target non-Faerie spell. " + Clause));
    }
}
