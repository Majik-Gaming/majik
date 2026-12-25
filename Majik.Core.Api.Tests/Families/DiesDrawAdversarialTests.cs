using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5972, the adversarial games of the plan and of the design check of 2026-12-15, for "When this creature dies, draw a card."
/// The generated cards draw one (Purple-Crystal Crab and Spore Crawler) or two (Youthful Scholar).
/// The fork cases are
/// <see cref="DiesTriggerForkTests"/>, the per-card scenarios <see cref="DiesDrawProofTests"/>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class DiesDrawAdversarialTests(ITestOutputHelper output)
{
    private const string Crab = "Purple-Crystal Crab";
    private const string Crawler = "Spore Crawler";
    private const string Scholar = "Youthful Scholar";

    private static string[] Top(int cards) => [.. ScenarioKit.Library.Take(cards)];

    private static string[] Hand(Player player) => [.. player.Zones.Hand.GetCards().Select(c => c.Name)];

    private static void Move(TestGame game, ICard card, ZoneType from, ZoneType to, Player? controller = null)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, from, to, controller);
    }

    private static Task Destroy(TestGame game, Player by, Permanent victim) =>
        Resolve(game, by, "Destroy", resolution => Fx.MoveToGraveyardAsync(victim, ZoneMoveReason.Destroy, resolution).AsTask());

    private static async Task Resolve(TestGame game, Player by, string name, Func<ResolutionContext, Task> effect)
    {
        game.PushSpell(by, game.Game.CreateCard(by, "Shock"), new Effect(name, async resolution => await effect(resolution)));
        await game.ResolveAsync();
    }

    // ── What is not a death (CR 603.6c, 700.4) ──────────────────────────

    [Theory]
    [InlineData(Crab, 1)]
    [InlineData(Crawler, 1)]
    [InlineData(Scholar, 2)]
    public async Task OnlyTheCreatureDyingTriggers_NotEntryBounceExileDiscardOrAnotherCreature(string name, int cards)
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        var subject = (Permanent)game.Place(game.Alice, name);
        var triggers = game.Services.Triggers;

        await game.EnterAsync(game.Alice, name);
        triggers.PendingCount.Should().Be(0, "entering is not dying");
        var other = Place(game, name);
        Move(game, other, ZoneType.Battlefield, ZoneType.Hand);
        triggers.PendingCount.Should().Be(0, "bounced, not dead");
        Move(game, Place(game, name), ZoneType.Battlefield, ZoneType.Exile);
        triggers.PendingCount.Should().Be(0, "exiled, not dead");
        var held = game.Place(game.Alice, name, ZoneType.Hand);
        Move(game, held, ZoneType.Hand, ZoneType.Graveyard);
        triggers.PendingCount.Should().Be(0, "discarded from hand, not from the battlefield");
        DiesDrawProof.Kill(game, (Permanent)game.Place(game.Bob, "Grizzly Bears"));
        triggers.PendingCount.Should().Be(0, "this is not that creature");
        await game.ResolveAsync();
        Hand(game.Alice).Should().Contain(name, "the bounced card is in hand").And.HaveCount(1);

        DiesDrawProof.Kill(game, subject);
        triggers.PendingCount.Should().Be(1, "one trigger for the creature that died (CR 603.6c)");
        await game.ResolveAsync();
        Hand(game.Alice).Should().Contain(Top(cards));
        game.Alice.Zones.Hand.Count.Should().Be(1 + cards);

        Permanent Place(TestGame g, string card) => (Permanent)g.Place(g.Alice, card);
    }

    public static TheoryData<string, string, int> Causes()
    {
        var data = new TheoryData<string, string, int>();
        foreach (var (name, cards) in new[] { (Crab, 1), (Crawler, 1), (Scholar, 2) })
        foreach (var cause in new[] { "destroy", "sacrifice", "zero toughness" })
            data.Add(name, cause, cards);
        return data;
    }

    [Theory]
    [MemberData(nameof(Causes))]
    public async Task DestroySacrificeAndZeroToughness_EachMakeOneTrigger_ResolvedOnce(string name, string cause, int cards)
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        var subject = (Permanent)game.Place(game.Alice, name);
        var added = game.Record<StackObjectAddedEvent>();
        var drawn = game.Record<CardDrawnEvent>();

        switch (cause)
        {
            case "destroy":
                await Destroy(game, game.Bob, subject);
                break;
            case "sacrifice":
                await Resolve(game, game.Alice, "Sacrifice", resolution =>
                    Fx.MoveToGraveyardAsync([subject], ZoneMoveReason.Sacrifice, resolution).AsTask());
                break;
            default:
                using (game.Game.EnterScope()) CountersService.Add(subject, CounterType.MinusOneMinusOne, 9);
                await game.ResolveAsync();
                break;
        }

        subject.Zone.Should().Be(ZoneType.Graveyard);
        added.Select(e => e.StackObject).OfType<ITriggeredAbility>().Should().ContainSingle($"{cause} is one death").Which.Source.Should().BeSameAs(subject);
        drawn.Should().HaveCount(cards).And.OnlyContain(e => e.Player == game.Alice);
        Hand(game.Alice).Should().Equal(Top(cards));
    }

    // CR 704.5b, 121.4: a draw from an empty library loses at the next state-based check.
    [Fact]
    public async Task AnEmptyLibrary_LosesTheGame_AtTheNextStateBasedCheck()
    {
        using var game = new TestGame(new TestSeat(), new TestSeat(Deck: ScenarioKit.Library));
        var subject = (Permanent)game.Place(game.Alice, Crab);

        DiesDrawProof.Kill(game, subject);
        game.Alice.HasLost.Should().BeFalse("the draw has not been attempted yet");
        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeTrue("a draw from an empty library loses (CR 704.5b)");
        game.Bob.HasLost.Should().BeFalse();
    }

    [Fact]
    public async Task TheTwoCardDraw_RespectsTheLimitOnActualDraws()
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        game.Place(game.Bob, "Narset, Parter of Veils");
        DiesDrawProof.Kill(game, (Permanent)game.Place(game.Alice, Scholar));
        await game.ResolveAsync();
        Hand(game.Alice).Should().Equal(Top(1));
        game.Alice.CardsDrawnThisTurn.Should().Be(1);
    }

    // CR 712, 603.10a. Only the face up immediately before leaving can trigger.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBackFaceAbility_TriggersOnlyIfTransformedAtDeath(bool transform)
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        var front = CardDefinition.Creature("Front", "{1}", 1, 1).Build().Faces[0];
        var back = CardDefinition.Creature("Back", "", 2, 2)
            .WithAbility(DiesDrawProof.WithTrigger(new TriggerDef.DiesSelf(), 1)).Build().Faces[0];
        var definition = new CardDefinition("Front // Back", Layout.Transform, Seq.Of(front, back));
        var card = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
        if (transform)
        {
            using var scope = game.Game.EnterScope();
            Transforming.Transform(ResolutionContext.For(game.Alice, null, game.Context(), null), card).Should().BeTrue();
        }
        card.Name.Should().Be(transform ? "Back" : "Front");
        DiesDrawProof.Kill(game, card);
        game.Services.Triggers.PendingCount.Should().Be(transform ? 1 : 0);
        await game.ResolveAsync();
        Hand(game.Alice).Should().Equal(Top(transform ? 1 : 0));
    }

    // ── Controller and last-known information (CR 109.5, 400.7, 603.3a, 603.10a) ──

    [Theory]
    [InlineData(Crab, 1)]
    [InlineData(Crawler, 1)]
    [InlineData(Scholar, 2)]
    public async Task ACardOwnedByOneAndControlledByAnother_GoesToItsOwnersGraveyard_AndDrawsForItsController(string name, int cards)
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        var subject = ScenarioKit.Steal(game, game.Alice, game.Bob, name);
        subject.Controller.Should().BeSameAs(game.Bob);

        DiesDrawProof.Kill(game, subject);
        await game.ResolveAsync();

        game.Alice.Zones.Graveyard.GetCards().Should().Contain(subject, "a card goes to its owner's graveyard (CR 400.3)");
        Hand(game.Bob).Should().Equal(Top(cards));
        Hand(game.Alice).Should().BeEmpty();
        Hand(game.Carol).Should().BeEmpty();
    }

    [Theory]
    [InlineData(Crab)]
    [InlineData(Crawler)]
    public async Task ItReturnsUnderItsOwner_AndDiesAgain_BothFiringsResolve_EachForItsOwnController(string name)
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        var subject = ScenarioKit.Steal(game, game.Alice, game.Bob, name);

        DiesDrawProof.Kill(game, subject);
        Move(game, subject, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
        DiesDrawProof.Kill(game, subject);
        game.Services.Triggers.PendingCount.Should().Be(2, "two deaths of two objects (CR 400.7)");
        await game.ResolveAsync();

        Hand(game.Bob).Should().Equal(Top(1), "the first death was under Bob's control");
        Hand(game.Alice).Should().Equal(Top(1), "the second death was under Alice's");
        Hand(game.Carol).Should().BeEmpty();
    }

    // CR 613.1f, 603.10a: an ability a creature has lost is not looked back at as it dies.
    [Theory]
    [InlineData(Crab)]
    [InlineData(Crawler)]
    public async Task AbilitiesLostJustBeforeTheDeath_MeanNoTrigger(string name)
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        var dressDown = game.Place(game.Bob, "Dress Down");
        var stripped = (Permanent)game.Place(game.Alice, name);
        ((Creature)stripped).Abilities.Should().BeEmpty("Dress Down removes every ability");

        DiesDrawProof.Kill(game, stripped);
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();
        Hand(game.Alice).Should().BeEmpty();

        game.Leave(dressDown, ZoneType.Graveyard);
        var intact = (Permanent)game.Place(game.Alice, name);
        DiesDrawProof.Kill(game, intact);
        await game.ResolveAsync();
        Hand(game.Alice).Should().Equal(Top(1), "without the effect it triggers as before");
    }

    // CR 708.2: face down it has no abilities of its card, so nothing triggers when it dies.
    [Fact]
    public async Task AFaceDownCreature_DiesWithoutTheCardsTrigger()
    {
        using var game = new TestGame(new TestSeat(Deck: [Crawler, .. ScenarioKit.Library]), new TestSeat(Deck: ScenarioKit.Library));
        await game.EnterAsync(game.Alice, "Cryptic Coat");
        await game.ResolveAsync();
        var faceDown = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsFaceDown);
        var before = game.Alice.Zones.Hand.Count;

        DiesDrawProof.Kill(game, faceDown);
        game.Services.Triggers.PendingCount.Should().Be(0);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(before, "a face-down creature has no abilities (CR 708.2)");
    }

    // ── Simultaneous deaths and three seats (CR 101.4, 603.2c, 603.3b, 603.10a, 800.4a) ──

    private static (Permanent[] Sources, Permanent Vanilla) Fill(TestGame game)
    {
        var sources = new[]
        {
            (Permanent)game.Place(game.Alice, Crab), (Permanent)game.Place(game.Alice, Crawler),
            (Permanent)game.Place(game.Bob, Crab), (Permanent)game.Place(game.Carol, Scholar),
        };
        return (sources, (Permanent)game.Place(game.Carol, "Grizzly Bears"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FourDieTogether_OneTriggerEach_ControllersOrderTheirOwn_APNAPStacksThem_ReverseResolves(bool reverseInput)
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        var (sources, vanilla) = Fill(game);
        var added = game.Record<StackObjectAddedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        var all = reverseInput ? [vanilla, .. sources.Reverse()] : new[] { vanilla }.Concat(sources).ToArray();

        DiesDrawProof.Kill(game, all);
        var queued = game.Services.Triggers.QueuedSince(0);
        queued.Should().HaveCount(4, "one for each source, none for the vanilla creature (CR 603.2c)");
        var aliceOrder = queued.Where(t => t.Source is Permanent p && p.Controller == game.Alice).Reverse().ToArray();
        game.Script(game.Alice).QueueTriggerOrder(aliceOrder);
        await game.ResolveAsync();

        var stacked = added.Select(e => e.StackObject).OfType<ITriggeredAbility>().ToList();
        stacked.Select(t => t.Controller).Should().Equal([game.Alice, game.Alice, game.Bob, game.Carol], "the active player's go on first (CR 101.4)");
        stacked.Take(2).Select(t => t.Source).Should().Equal(aliceOrder.Select(t => t.Source), "each controller orders their own (CR 603.3b)");
        drawn.Select(e => e.Player).Should().Equal([game.Carol, game.Carol, game.Bob, game.Alice, game.Alice], "the last put on resolves first; Carol's draws two");
        Hand(game.Carol).Should().Equal(Top(2));
        Hand(game.Bob).Should().Equal(Top(1));
        Hand(game.Alice).Should().Equal(Top(2));
    }

    [Fact]
    public async Task OnlyTheNonactivePlayersCreatureDying_ChangesNobodyElse()
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        var (sources, _) = Fill(game);
        var before = Snapshot.Of(game);

        DiesDrawProof.Kill(game, sources[3]);
        await game.ResolveAsync();

        var after = Snapshot.Of(game);
        after[2].Hand.Should().Equal(Top(2));
        ScenarioKit.Unchanged(before, after, 0, 1);
    }

    [Fact]
    public async Task APlayerWhoConcedesWithTheirDrawPending_TakesOnlyTheirDraw()
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        var (sources, vanilla) = Fill(game);
        DiesDrawProof.Kill(game, [.. sources, vanilla]);

        var concession = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        game.Game.Departures.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Bob);
        Hand(game.Alice).Should().Equal(Top(2), "Alice's two triggers still resolve");
        Hand(game.Carol).Should().Equal(Top(2));
        game.Services.Stack.GetAll().Should().BeEmpty();
        game.Game.Standing.Winner.Should().BeNull("two seats are still playing");
    }

    // ── Copies (CR 707.2, 111.7, 704.5d) ────────────────────────────────

    private static Permanent TokenCopy(TestGame game, Permanent original, Player by)
    {
        using var scope = game.Game.EnterScope();
        return TokenFactory.CreateCopies(original, by, 1, game.Services.Zones).Single();
    }

    [Theory]
    [InlineData(Crab, 1)]
    [InlineData(Crawler, 1)]
    [InlineData(Scholar, 2)]
    public async Task ATokenCopyDyingAlone_DrawsForItsController_EvenThoughNoTokenRemains(string name, int cards)
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        var original = (Permanent)game.Place(game.Alice, name);
        var token = TokenCopy(game, original, game.Bob);
        var moved = game.Record<CardMovedEvent>();

        DiesDrawProof.Kill(game, token);
        await game.ResolveAsync();

        moved.Should().Contain(e => ReferenceEquals(e.DepartedCard, token) && e.ToZone == ZoneType.Graveyard, "it was put into a graveyard (CR 111.7)");
        game.Players.SelectMany(p => p.Zones.Graveyard.GetCards()).Should().NotContain(token, "a token in a graveyard ceases to exist (CR 704.5d)");
        Hand(game.Bob).Should().Equal(Top(cards), "a copy of a two-card trigger draws two");
        Hand(game.Alice).Should().BeEmpty();
        original.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(Crab, 1)]
    [InlineData(Crawler, 1)]
    [InlineData(Scholar, 2)]
    public async Task AnOriginalAndItsCopy_DyingTogether_DrawOnceEachForTheirOwnControllers(string name, int cards)
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        var original = (Permanent)game.Place(game.Alice, name);
        var token = TokenCopy(game, original, game.Bob);

        DiesDrawProof.Kill(game, original, token);
        game.Services.Triggers.PendingCount.Should().Be(2);
        await game.ResolveAsync();

        Hand(game.Alice).Should().Equal(Top(cards));
        Hand(game.Bob).Should().Equal(Top(cards));
        Hand(game.Carol).Should().BeEmpty();
    }

    // ── Replacements (CR 614.6, 616.1) ──────────────────────────────────

    [Theory]
    [InlineData(Crab)]
    [InlineData(Crawler)]
    [InlineData(Scholar)]
    public async Task RestInPeace_ExilesACardATokenAndABatch_AndNothingTriggers(string name)
    {
        using var scene = new Scene(seats: 3);
        var game = scene.Game;
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var original = (Permanent)game.Place(game.Alice, name);
        var token = TokenCopy(game, original, game.Alice);
        var third = (Permanent)game.Place(game.Carol, name);
        var added = game.Record<StackObjectAddedEvent>();

        DiesDrawProof.Kill(game, original, token, third);
        game.Services.Triggers.PendingCount.Should().Be(0, "exiled instead of dying (CR 614.6, 700.4)");
        await game.ResolveAsync();

        original.Zone.Should().Be(ZoneType.Exile);
        third.Zone.Should().Be(ZoneType.Exile);
        added.Should().BeEmpty();
        game.Players.Select(p => p.Zones.Hand.Count).Should().OnlyContain(n => n == 0);
    }

    // ── Scale: the work of a batch is its deaths (performance bound) ─────

    [Theory]
    [InlineData(1, false)]
    [InlineData(10, false)]
    [InlineData(50, false)]
    [InlineData(1, true)]
    [InlineData(10, true)]
    [InlineData(50, true)]
    public async Task ManySimultaneousDeaths_MakeExactlyOneTriggerEach_OrNoneUnderRestInPeace(int deaths, bool restInPeace)
    {
        var library = Enumerable.Repeat("Forest", 60).ToArray();
        using var game = new TestGame(new TestSeat(Deck: library), new TestSeat(Deck: library));
        if (restInPeace) await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var creatures = Enumerable.Range(0, deaths).Select(_ => (Permanent)game.Place(game.Alice, Crab)).ToArray();
        var bytes = GC.GetAllocatedBytesForCurrentThread();

        DiesDrawProof.Kill(game, creatures);
        var firings = game.Services.Triggers.PendingCount;
        await game.ResolveAsync();

        output.WriteLine($"{deaths} deaths, Rest in Peace {restInPeace}: {GC.GetAllocatedBytesForCurrentThread() - bytes} bytes");
        firings.Should().Be(restInPeace ? 0 : deaths);
        game.Alice.Zones.Hand.Count.Should().Be(restInPeace ? 0 : deaths);
    }

    // ── Save and replay (CR 603.3, 734.1) ───────────────────────────────

    /// <summary>The trigger is on the stack in a live game; the game is saved there and loaded; both resolve it the same way.
    /// Save and replay rebuild the game from its commands, so the trigger is the one the cards build.</summary>
    [Theory]
    [InlineData(Crab, 1)]
    [InlineData(Crawler, 1)]
    [InlineData(Scholar, 2)]
    public async Task ADiesTriggerOnTheStack_SurvivesSaveAndReplay(string name, int cards)
    {
        const int seed = 5972;
        const string Sweeper = "Day of Judgment";
        GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Sweeper], Battlefield: ["Plains", "Plains", "Plains", "Plains", name]), new Seat(), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var sweeper = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == Sweeper);
        var creature = live.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == name);
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            while (live.LiveStack.Top is not ITriggeredAbility)
                prompt = await Answer(live, prompts.Reader, prompt, SetupCommand(prompt));
            ((ITriggeredAbility)live.LiveStack.Top!).Source.Should().BeSameAs(creature);
            var handBefore = live.Alice.Zones.Hand.Count;
            creature.Zone.Should().Be(ZoneType.Graveyard);

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var restored = replay.LiveStack.Top.Should().BeAssignableTo<ITriggeredAbility>().Which;
            restored.Controller.Should().BeSameAs(replay.Alice);
            ((ICard)restored.Source!).InstanceId.Should().Be(creature.InstanceId);
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount, includeStackIdentity: true)
                .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount, includeStackIdentity: true));
            replay.Alice.Zones.Hand.Count.Should().Be(handBefore, "nothing is drawn until the trigger resolves");
            var replayPrompt = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;

            var actual = await Finish(live, prompts.Reader, prompt, handBefore + cards);
            (await Finish(replay, replayPrompts.Reader, replayPrompt, handBefore + cards)).Should().Be(actual);
        }
        finally
        {
            await stop.CancelAsync();
        }

        GameCommand SetupCommand(PromptDto prompt)
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) return new ChooseManaCommand([]);
            if (prompt.PlayerId == live.Alice.Id && prompt.LegalActions is { } legal && legal.CastableCardIds.Contains(sweeper.InstanceId))
                return LiveTable.Cast(sweeper);
            return SnapshotReplayTests.NextCommand(live, prompt);
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) => reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Read(reader);
        }

        static async Task<string> Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt, int hand)
        {
            while (facade.LiveStack.Count != 0) prompt = await Answer(facade, reader, prompt, new PassPriorityCommand());
            facade.Alice.Zones.Hand.Count.Should().Be(hand);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        }
    }
}
