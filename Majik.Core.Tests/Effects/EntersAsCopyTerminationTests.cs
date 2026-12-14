using System.Runtime.CompilerServices;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Tests.Helpers;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// #5825 — a clone that copied nothing has its "enter as a copy" ability among its copiable
/// values (CR 707.2), so whatever copies it carries the line. The carried copy of an
/// entrant's own ability is the same ability for the same event and has had its one
/// opportunity (CR 614.5); another clone's ability has not (CR 614.12).
///
/// <para>Every game here bounds the bus by count as well as by time, so a loop fails at once
/// instead of running until the machine's memory is gone.</para>
/// </summary>
public sealed class EntersAsCopyTerminationTests
{
    private static Task<T> Bounded<T>(Func<Task<T>> act) => Task.Run(act).WaitAsync(HangGuard.Bound);

    private static Task Bounded(Func<Task> act) => Task.Run(act).WaitAsync(HangGuard.Bound);

    private static string NameOf(TestGame game, ICard card) => game.Services.Effects.Compute((Permanent)card).Name;

    // The plan's T1.
    [Fact]
    public async Task ASecondCopyEnchantment_CopiesThePrintedOne_AndIsAskedOnce()
    {
        using var game = new TestGame();
        CopyEntryGame.BoundEntrySteps(game);
        var first = game.Place(game.Alice, "Copy Enchantment");
        var asks = CopyEntryGame.Asks(game, game.Bob);

        var second = await Bounded(() => game.EnterAsync(game.Bob, "Copy Enchantment"));

        asks.Should().ContainSingle().Which.Should().Equal(first);
        NameOf(game, second).Should().Be("Copy Enchantment");
        game.Services.Effects.Compute((Permanent)second).Types.Should().Equal(CardType.Enchantment);
        CopyEntryGame.CopyEffectsOn(game, second).Should().Be(1);
    }

    // T2 — the two paths that have no context to await through.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASecondCopyEnchantment_EnteringWithNoContext_IsACopyOfThePrintedOne(bool directAdd)
    {
        using var game = new TestGame();
        CopyEntryGame.BoundEntrySteps(game);
        game.Place(game.Alice, "Copy Enchantment");
        var asks = CopyEntryGame.Asks(game, game.Bob);
        var second = (Permanent)game.Game.CreateCard(game.Bob, "Copy Enchantment");

        await Bounded(() =>
        {
            if (!directAdd) game.Enter(game.Bob, second);
            else
            {
                using var scope = game.Game.EnterScope();
                game.Services.Replacements.ApplyWithoutChoices(
                    new ZoneMoveIntent(second, ZoneType.Hand, ZoneType.Battlefield, game.Bob));
            }
            return Task.CompletedTask;
        });

        asks.Count.Should().BeLessThanOrEqualTo(1);
        CopyEntryGame.CopyEffectsOn(game, second).Should().Be(1);
    }

    // T3 — the artifact clones and the creature clones.
    [Theory]
    // Copy Artifact as printed is an enchantment: only the Lattice makes it an artifact.
    [InlineData("Copy Artifact", "Mycosynth Lattice")]
    [InlineData("Sculpting Steel", null)]
    [InlineData("Clone", "Glorious Anthem")]
    [InlineData("Mirror Image", "Glorious Anthem")]
    public async Task ASecondClone_CopiesThePrintedOne_AndIsAskedOnce(string clone, string? board)
    {
        using var game = new TestGame();
        CopyEntryGame.BoundEntrySteps(game);
        if (board is not null) game.Place(game.Bob, board);
        var first = game.Place(game.Bob, clone);
        var asks = CopyEntryGame.Asks(game, game.Bob, (offered, _) => offered.Single(c => ReferenceEquals(c, first)));

        var second = await Bounded(() => game.EnterAsync(game.Bob, clone));

        asks.Should().ContainSingle();
        NameOf(game, second).Should().Be(clone);
        CopyEntryGame.CopyEffectsOn(game, second).Should().Be(1);
    }

    [Fact]
    public async Task ASecondSparkDouble_HasOneCounter_AndIsNotLegendary()
    {
        using var game = new TestGame();
        CopyEntryGame.BoundEntrySteps(game);
        game.Place(game.Bob, "Glorious Anthem");
        var first = game.Place(game.Bob, "Spark Double");
        var asks = CopyEntryGame.Asks(game, game.Bob);

        var second = (Permanent)await Bounded(() => game.EnterAsync(game.Bob, "Spark Double"));

        asks.Should().ContainSingle().Which.Should().Equal(first);
        second.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        second.GetEffectiveSupertypes().Should().NotContain(CardSupertype.Legendary);
        var body = (Creature)second;
        (body.Power, body.Toughness).Should().Be((2, 2), "0/0, one counter and the anthem");
    }

    [Fact]
    public async Task ASecondPhantasmalImage_IsAnIllusion_AndIsSacrificedByOneTriggerWhenTargeted()
    {
        using var game = new TestGame();
        CopyEntryGame.BoundEntrySteps(game);
        game.Place(game.Bob, "Glorious Anthem");
        game.Place(game.Bob, "Phantasmal Image");
        var asks = CopyEntryGame.Asks(game, game.Bob);
        var second = (Permanent)await Bounded(() => game.EnterAsync(game.Bob, "Phantasmal Image"));

        asks.Should().ContainSingle();
        game.Services.Effects.Compute(second).Subtypes.Should().Contain(CardSubtype.Illusion);

        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        var triggered = game.Record<TriggeredAbilityTriggeredEvent>();
        (await Bounded(() => game.CastAsync(game.Alice, shock, second))).Should().BeTrue();
        await Bounded(game.ResolveAsync);

        second.Zone.Should().Be(ZoneType.Graveyard);
        triggered.Where(e => ReferenceEquals(e.Ability.Source, second)).Should().ContainSingle();
    }

    // T5 — a chain: C copies the copy, or the original.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACloneOfACloneOfAPrintedClone_IsAskedOnce(bool takesTheCopy)
    {
        using var game = new TestGame();
        CopyEntryGame.BoundEntrySteps(game);
        game.Place(game.Alice, "Glorious Anthem");
        ICard a = game.Place(game.Alice, "Clone");
        ICard? b = null;
        var asks = CopyEntryGame.Asks(game, game.Alice,
            (offered, n) => offered.Single(c => ReferenceEquals(c, n == 1 && takesTheCopy ? b : a)));

        b = await Bounded(() => game.EnterAsync(game.Alice, "Clone"));
        var third = await Bounded(() => game.EnterAsync(game.Alice, "Clone"));

        asks.Should().HaveCount(2, "once for B and once for C");
        asks[1].Should().BeEquivalentTo(new[] { a, b });
        NameOf(game, third).Should().Be("Clone");
        CopyEntryGame.CopyEffectsOn(game, third).Should().Be(1);
    }

    // T6 — the open rules question (CR 614.12): Clone's line, carried to a Phantasmal
    // Image that copied a printed Clone, is offered once.
    [Theory]
    [InlineData("Hill Giant")]
    [InlineData("Clone")]
    public async Task APhantasmalImageCopyingAPrintedClone_IsOfferedClonesLineOnce(string then)
    {
        using var game = new TestGame();
        CopyEntryGame.BoundEntrySteps(game);
        game.Place(game.Alice, "Glorious Anthem");
        ICard clone = game.Place(game.Alice, "Clone");
        game.Place(game.Alice, "Hill Giant");
        var asks = CopyEntryGame.Asks(game, game.Alice,
            (offered, n) => n == 0 ? clone : offered.Single(c => c.Name == then));

        var image = await Bounded(() => game.EnterAsync(game.Alice, "Phantasmal Image"));

        asks.Should().HaveCount(2, "Phantasmal Image's line, then Clone's");
        NameOf(game, image).Should().Be(then);
    }

    // T7 — a regression guard: a clone of a clone that did copy something.
    [Fact]
    public async Task ACloneOfACloneThatCopiedACreature_IsThatCreature()
    {
        using var game = new TestGame();
        CopyEntryGame.BoundEntrySteps(game);
        ICard giant = game.Place(game.Alice, "Hill Giant");
        ICard? b = null;
        var asks = CopyEntryGame.Asks(game, game.Alice,
            (offered, n) => offered.Single(c => ReferenceEquals(c, n == 0 ? giant : b)));

        b = await Bounded(() => game.EnterAsync(game.Alice, "Clone"));
        var third = await Bounded(() => game.EnterAsync(game.Alice, "Clone"));

        asks.Should().HaveCount(2);
        NameOf(game, third).Should().Be("Hill Giant");
        var body = (Creature)third;
        (body.Power, body.Toughness).Should().Be((3, 3));
    }

    // T8 — a token that is a copy of a printed Clone has the line once.
    [Fact]
    public async Task ATokenCopyOfAPrintedClone_IsAskedOnceAsItEnters()
    {
        using var game = new TestGame();
        CopyEntryGame.BoundEntrySteps(game);
        game.Place(game.Alice, "Glorious Anthem");
        var clone = game.Place(game.Alice, "Clone");
        var counterpart = game.Place(game.Alice, "Cackling Counterpart", ZoneType.Hand);
        game.AddMana(game.Alice, "1UU");
        var asks = CopyEntryGame.Asks(game, game.Alice);

        (await Bounded(() => game.CastAsync(game.Alice, counterpart, clone))).Should().BeTrue();
        await Bounded(game.ResolveAsync);

        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsToken);
        asks.Should().ContainSingle();
        NameOf(game, token).Should().Be("Clone");
    }

    // T12 — every kind of answer a seat can give, the bot's own policy among them.
    public static TheoryData<string, string> Policies()
    {
        var data = new TheoryData<string, string>();
        foreach (var board in new[] { "Copy Enchantment", "Clone", "chain" })
            foreach (var policy in new[] { "bot", "last", "decline", "random" })
                data.Add(board, policy);
        return data;
    }

    [Theory]
    [MemberData(nameof(Policies))]
    public async Task EveryAnswerASeatCanGive_Returns(string board, string policy)
    {
        using var game = new TestGame();
        CopyEntryGame.BoundEntrySteps(game);
        var clone = board == "chain" ? "Clone" : board;
        if (clone == "Clone") game.Place(game.Bob, "Glorious Anthem");
        game.Place(game.Bob, clone);
        var random = new System.Random(5825);
        List<IReadOnlyList<ICard>>? asks = null;
        if (policy == "bot") game.SetAgent(game.Bob, new HeuristicBotAgent());
        else
            asks = CopyEntryGame.Asks(game, game.Bob, (offered, _) => policy switch
            {
                "last" => offered[^1],
                "decline" => null,
                _ => offered[random.Next(offered.Count)],
            });

        var entrants = new List<ICard>();
        for (var i = 0; i < (board == "chain" ? 2 : 1); i++)
            entrants.Add(await Bounded(() => game.EnterAsync(game.Bob, clone)));

        foreach (var entrant in entrants)
            CopyEntryGame.CopyEffectsOn(game, entrant).Should().Be(policy == "decline" ? 0 : 1);
        if (asks is not null) asks.Count.Should().Be(entrants.Count, "one distinct clone ability: one ask each");
    }

    // T13 — the general guard: a replacement that comes back under a new identity each time.
    [Theory]
    [InlineData("Apply")]
    [InlineData("ApplyWithoutChoices")]
    [InlineData("ApplyAsync")]
    public async Task AReplacementThatComesBackAsANewObject_EndsInAnError(string path)
    {
        using var game = new TestGame();
        var bus = game.Services.Replacements;
        bus.Register(new Reborn(bus, new StrongBox<int>()));
        var card = (Card)game.Game.CreateCard(game.Bob, "Grizzly Bears");
        var move = new ZoneMoveIntent(card, ZoneType.Hand, ZoneType.Battlefield, game.Bob);

        var act = () => Bounded(async () =>
        {
            using var scope = game.Game.EnterScope();
            if (path == "Apply") bus.Apply(move);
            else if (path == "ApplyWithoutChoices") bus.ApplyWithoutChoices(move);
            else await bus.ApplyAsync(move, ResolutionContext.For(game.Bob, null, null, chosenTargets: null));
        });

        (await act.Should().ThrowAsync<ReplacementLoopException>()).WithMessage($"*{nameof(Reborn)}*");
    }

    private sealed class Reborn(ReplacementBus bus, StrongBox<int> made) : IReplacementEffect<ZoneMoveIntent>
    {
        public bool OneShot => false;
        public object? Tag => this;

        public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
            intent.ToZone == ZoneType.Battlefield;

        public ZoneMoveIntent? Replace(ZoneMoveIntent intent, IReadOnlyList<object> history)
        {
            // Without the bus's own bound the test still ends, with the wrong exception.
            if (++made.Value > 5000) throw new NotSupportedException("the bus never stopped");
            bus.Register(new Reborn(bus, made));
            return intent;
        }
    }

    // T14 — a replacement that changes what the entrant is a copy of must say which ability it is.
    [Fact]
    public void ACopyChangingReplacementWithNoAbilityIdentity_IsRefused()
    {
        using var game = new TestGame();
        var entrant = (Permanent)game.Game.CreateCard(game.Alice, "Grizzly Bears");
        var source = (Permanent)game.Place(game.Alice, "Hill Giant");
        var bus = game.Services.Replacements;
        bus.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, entrant),
            (move, _) =>
            {
                entrant.ActiveEffects = game.Services.Effects;
                CopyEffects.RegisterCopy(entrant.ActiveEffects, entrant, source,
                    tracking: ObjectTracking.NextBattlefieldObject);
                return move;
            },
            step: ReplacementStep.EnterAsCopy));

        var apply = () => bus.Apply(new ZoneMoveIntent(entrant, ZoneType.Hand, ZoneType.Battlefield, game.Alice));

        apply.Should().Throw<InvalidOperationException>().WithMessage("*CopyEntryAbility*614.5*");
    }

    // T15 — the report itself: the bot holds a second Copy Enchantment while one that copied
    // nothing is on its side.
    [Fact]
    public async Task ABotGameWithAPrintedCopyEnchantment_GoesOn()
    {
        string[] library = [.. Enumerable.Repeat("Island", 20), "Seal of Fire", "Seal of Fire"];
        using var game = new TestGame(alice: new(Deck: library), bob: new(Deck: library));
        CopyEntryGame.BoundEntrySteps(game);
        foreach (var seat in game.Players) game.SetAgent(seat, new HeuristicBotAgent());
        game.Place(game.Bob, "Copy Enchantment");
        for (var i = 0; i < 2; i++) game.Place(game.Bob, "Copy Enchantment", ZoneType.Hand);
        for (var i = 0; i < 6; i++) game.Place(game.Bob, "Island");

        await Bounded(() => game.PlayOnAsync(game.Bob, turn: 2, lastTurn: 5));

        var copies = game.Bob.Zones.Battlefield.GetCards().Where(c => NameOf(game, c) == "Copy Enchantment").ToList();
        copies.Should().HaveCount(3, "the bot cast both, and each entered as a copy of the printed one");
    }

    // T16 — Superior Spider-Man's own replacement has the same identity rule.
    [Fact]
    public async Task SuperiorSpiderManCopyingASuperiorSpiderManInAGraveyard_CopiesOnce()
    {
        using var game = new TestGame();
        CopyEntryGame.BoundEntrySteps(game);
        var dead = game.Place(game.Alice, "Superior Spider-Man", ZoneType.Graveyard);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);

        var entered = (Permanent)await Bounded(() => game.EnterAsync(game.Alice, "Superior Spider-Man"));

        dead.Zone.Should().Be(ZoneType.Exile);
        bears.Zone.Should().Be(ZoneType.Graveyard, "the line it copied is the one it has already applied");
        NameOf(game, entered).Should().Be("Superior Spider-Man");
        var body = (Creature)entered;
        (body.Power, body.Toughness).Should().Be((4, 4));
        CopyEntryGame.CopyEffectsOn(game, entered).Should().Be(1);
    }
}
