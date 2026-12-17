using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// majik#6489 step A — the seven lands whose only unbuilt line was "This land enters tapped unless a player has 13 or
/// less life." (CR 614.1d, 614.12), played by name: the deck gate, their other printed lines, and the cases where the
/// moment of the check, the seats still playing or another replacement could give the wrong answer.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class GeneratedLifeEntryLandsInAGameTests(ITestOutputHelper output)
{
    private const string Campground = "Abandoned Campground";

    private static readonly (string Name, string First, string Second)[] Lands =
    [
        (Campground, "W", "U"),
        ("Bleeding Woods", "R", "G"),
        ("Etched Cornfield", "G", "W"),
        ("Lakeside Shack", "G", "U"),
        ("Murky Sewer", "U", "B"),
        ("Neglected Manor", "W", "B"),
        ("Raucous Carnival", "R", "W"),
    ];

    public static TheoryData<string> Names() => new(Lands.Select(l => l.Name));

    public static TheoryData<string, string> Colours()
    {
        var data = new TheoryData<string, string>();
        foreach (var (name, first, second) in Lands)
        {
            data.Add(name, first);
            data.Add(name, second);
        }

        return data;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheNamedDeckGate_AdmitsAllSeven(int seats) =>
        CardPlayability.RefusedIn(Lands.Select(l => l.Name).ToArray(), EmbeddedCardRepository.Shared, seats)
            .Should().BeEmpty();

    [Theory]
    [MemberData(nameof(Names))]
    public void EachIsALandWithNoCostAndNoSubtype_AndHasOneEntryReplacement(string name)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, name);

        card.Should().BeAssignableTo<Majik.Core.Cards.Land>();
        card.ManaCost.Should().BeEmpty();
        card.Subtypes.Should().BeEmpty();
        card.Abilities.OfType<ManaAbility>().Should().HaveCount(2);
        game.Services.Replacements.Registered<ZoneMoveIntent>()
            .Should().ContainSingle(r => ReferenceEquals(r.EntryAbilitySource, card))
            .Which.Tag.Should().BeOfType<ConditionalEntersTappedReplacement>()
            .Which.Condition.Should().Be(new APlayerHasLifeAtMost(13));
    }

    /// <summary>CR 605.1a, 106.4 — tapped it pays nothing; untapped, each printed colour once, and nothing else.</summary>
    [Theory]
    [MemberData(nameof(Colours))]
    public async Task EachPrintedColour_IsOneManaOfIt_AndTappedItPaysNothing(string name, string colour)
    {
        using var game = new TestGame();
        var tapped = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(tapped))).Should().BeTrue();
        tapped.IsTapped.Should().BeTrue();
        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(tapped, Tap(tapped, colour)));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("{T} cannot be paid by a tapped permanent (CR 107.5)");

        tapped.Untap();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(tapped, Tap(tapped, colour)))).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(colour)));

        game.Bob.LoseLife(7);
        var untapped = (Permanent)game.Enter(game.Alice, name);
        untapped.IsTapped.Should().BeFalse();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(untapped, Tap(untapped, colour)))).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(colour + colour)));
        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 13);
    }

    /// <summary>CR 614.12 — the check is the game's state as it enters, not as it was built.</summary>
    [Fact]
    public void LifeThatFallsBetweenTheBuildAndTheMove_IsTheLifeAsked()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Campground, ZoneType.Hand);
        game.Bob.LoseLife(7);

        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice);

        card.IsTapped.Should().BeFalse();
    }

    /// <summary>CR 614.1d — it looks once: life that changes later taps and untaps nothing.</summary>
    [Fact]
    public void LifeThatChangesAfterItArrived_ChangesNothing()
    {
        using var game = new TestGame();
        var tapped = (Permanent)game.Enter(game.Alice, Campground);
        game.Bob.LoseLife(7);
        game.CheckStateBasedActions();
        tapped.IsTapped.Should().BeTrue();

        var untapped = (Permanent)game.Enter(game.Alice, Campground);
        game.Bob.GainLife(7);
        game.CheckStateBasedActions();
        untapped.IsTapped.Should().BeFalse();
    }

    /// <summary>CR 400.7 — the same card back on the battlefield is a new permanent and is judged again.</summary>
    [Fact]
    public void ABlinkAcrossTheNumber_IsJudgedForTheNewPermanent()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Enter(game.Alice, Campground);
        card.IsTapped.Should().BeTrue();

        game.Bob.LoseLife(7);
        Blink(game, card);
        card.IsTapped.Should().BeFalse();

        game.Bob.GainLife(1);
        Blink(game, card);
        card.IsTapped.Should().BeTrue();
    }

    private static void Blink(TestGame game, Permanent card)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile);
        game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
    }

    /// <summary>CR 102.1, 800.4a — a player who has left is no player: their 13 life counts no longer.</summary>
    [Theory]
    [InlineData(LeaveReason.Conceded)]
    [InlineData(LeaveReason.Lost)]
    public void APlayerWhoLeft_CountsNoLonger(LeaveReason reason)
    {
        using var game = new TestGame(carol: new TestSeat());
        game.Carol.LoseLife(7);
        ((Permanent)game.Enter(game.Alice, Campground)).IsTapped.Should().BeFalse("Carol is neither controller nor active");

        game.Game.Leave(game.Carol, reason);

        ((Permanent)game.Enter(game.Alice, Campground)).IsTapped.Should().BeTrue();
        game.Alice.LoseLife(7);
        ((Permanent)game.Enter(game.Alice, Campground)).IsTapped.Should().BeFalse("the remaining seats are still asked");
    }

    /// <summary>CR 104.3a, 614.12 — the one player at 13 concedes while another land entering at the same time asks
    /// what it copies. The concession is taken up before the event, and the land is judged by who is playing then.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConcessionWhileAnEntryChoiceWaits_IsSeenAsTheLandEnters(bool concedes)
    {
        using var game = new TestGame(carol: new TestSeat());
        game.Carol.LoseLife(7);
        var forest = game.Place(game.Bob, "Forest");
        var vesuva = (Permanent)game.Place(game.Alice, "Vesuva", ZoneType.Hand);
        var land = (Permanent)game.Place(game.Alice, Campground, ZoneType.Hand);
        Task? concession = null;
        var asked = 0;
        game.Script(game.Alice).QueueFromPile(_ =>
        {
            asked++;
            if (concedes) concession = game.Game.ConcedeWhenNextChecked(game.Carol);
            return (ICard)forest;
        });
        var context = new ResolutionContext(game.Alice, null, game.Context(game.Alice), []);

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync(
                [new(vesuva, ZoneType.Battlefield), new(land, ZoneType.Battlefield)], context);
        if (concession is not null) await concession.WaitAsync(HangGuard.Bound);

        asked.Should().BePositive("the choice the concession waits on was asked");
        game.Carol.IsInGame.Should().Be(!concedes);
        land.Zone.Should().Be(ZoneType.Battlefield);
        land.IsTapped.Should().Be(concedes);
    }

    /// <summary>CR 614.12 — lands entering together are each judged once, whoever controls them.</summary>
    [Theory]
    [InlineData(14, true)]
    [InlineData(13, false)]
    public void LandsEnteringTogether_AreEachJudgedOnce(int carols, bool tapped)
    {
        using var game = new TestGame(carol: new TestSeat());
        game.Carol.LoseLife(20 - carols);
        var lands = new[] { game.Alice, game.Bob, game.Carol }
            .Select(p => (Permanent)game.Place(p, Campground, ZoneType.Hand)).ToArray();
        var moved = game.Record<CardMovedEvent>();

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([.. lands.Select(l => new Majik.Core.Services.ZoneMove(l, ZoneType.Battlefield))]);

        moved.Where(e => e.ToZone == ZoneType.Battlefield).Should().HaveCount(3);
        lands.Should().OnlyContain(l => l.Zone == ZoneType.Battlefield && l.IsTapped == tapped);
    }

    /// <summary>CR 616.1 — another effect's "enters tapped" stays when the land's own condition holds.</summary>
    [Fact]
    public async Task AnotherEffectThatTapsIt_StaysWhenTheConditionHolds()
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Bob, "Thalia, Heretic Cathar");
        game.Bob.LoseLife(7);

        var card = (Permanent)await game.EnterAsync(game.Alice, Campground);

        card.IsTapped.Should().BeTrue();
        ((Permanent)await game.EnterAsync(game.Bob, Campground)).IsTapped.Should().BeFalse("Thalia taps opponents' lands only");
    }

    /// <summary>CR 616.1e–f — choose which instruction wins only when both would apply.</summary>
    [Theory]
    [InlineData(14, 0, false)]
    [InlineData(14, 1, true)]
    [InlineData(13, 0, false)]
    public async Task Spelunking_TheControllerChoosesTheOrder(int life, int order, bool tapped)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Spelunking");
        game.Bob.LoseLife(20 - life);
        var script = game.Script(game.Alice);
        script.QueueReplacementOrder(order);

        var land = (Permanent)await game.EnterAsync(game.Alice, Campground);

        land.IsTapped.Should().Be(tapped);
        script.ReplacementOrdersAsked.Should().HaveCount(life > 13 ? 1 : 0);
    }

    /// <summary>CR 616.1f — another replacement changes life in the same entry. An exception that
    /// held at first does not use up the land's opportunity to enter tapped.</summary>
    [Fact]
    public async Task LifeRisingDuringEntry_MakesTheTapApplicable()
    {
        using var game = new TestGame();
        game.Bob.LoseLife(7);
        var land = (Permanent)game.Place(game.Alice, Campground, ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, land) && move.ToZone == ZoneType.Battlefield,
            (move, _) => move,
            (move, _, _) =>
            {
                game.Bob.GainLife(1);
                return ValueTask.FromResult<ZoneMoveIntent?>(move);
            }, tag: "Gain life"));

        await game.EnterAsync(game.Alice, land);

        game.Bob.LifeTotal.Should().Be(14);
        land.IsTapped.Should().BeTrue();
        game.Script(game.Alice).ReplacementOrdersAsked.Should().BeEmpty();
    }

    /// <summary>CR 614.6 — a move replaced by one to another zone never enters, so nothing is tapped.</summary>
    [Fact]
    public async Task AMoveReplacedByExile_NeverEnters()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Campground, ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }, tag: "Exile instead"));
        game.Script(game.Alice).QueueReplacementOrder(1);
        var moved = game.Record<CardMovedEvent>();

        await game.EnterAsync(game.Alice, card);

        card.Zone.Should().Be(ZoneType.Exile);
        card.IsTapped.Should().BeFalse();
        moved.Should().ContainSingle().Which.ToZone.Should().Be(ZoneType.Exile);
    }

    /// <summary>CR 616.1, 707.2 — Vesuva's copy enters tapped by Vesuva's own words, whatever the copied condition says.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(13)]
    public async Task VesuvasCopy_EntersTapped_EvenWhenTheConditionHolds(int life)
    {
        using var game = new TestGame();
        game.Bob.LoseLife(20 - life);
        var original = game.Place(game.Bob, Campground);
        var copy = (Permanent)game.Place(game.Alice, "Vesuva", ZoneType.Hand);
        game.Script(game.Alice).QueueFromBattlefield(original);
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(copy))).Should().BeTrue();

        game.Services.Effects.Compute(copy).Name.Should().Be(Campground);
        copy.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 707.2, 614.12 — a token copy of the land has its condition and is judged as it enters.</summary>
    [Theory]
    [InlineData(20, true)]
    [InlineData(13, false)]
    public void ATokenCopy_IsJudgedAsItEnters(int life, bool tapped)
    {
        using var game = new TestGame();
        game.Bob.LoseLife(20 - life);
        var original = (Permanent)game.Place(game.Bob, Campground);

        using var scope = game.Game.EnterScope();
        var tokens = TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones);

        tokens.Should().ContainSingle().Which.IsTapped.Should().Be(tapped);
        original.IsTapped.Should().BeFalse("it was there already");
    }

    /// <summary>CR 616.1 — a fork and a fork of the fork each judge by their own life totals, and change nothing of
    /// the game they were taken from.</summary>
    [Fact]
    public async Task ForkedGames_JudgeByTheirOwnLifeTotals()
    {
        using var live = new TestGame(carol: new TestSeat());
        var card = (Permanent)live.Place(live.Alice, Campground, ZoneType.Hand);

        var parent = Fork(live.Game);
        var child = Fork(parent.Game);
        child.State.Players[2].LoseLife(7);
        using (child.Driver.Open())
            child.Game.Services.Zones.MoveCard(child.State.CardMap[card.InstanceId], ZoneType.Hand, ZoneType.Battlefield,
                child.State.Players[0]);
        ((Permanent)child.State.CardMap[card.InstanceId]).IsTapped.Should().BeFalse();
        parent.State.CardMap[card.InstanceId].Zone.Should().Be(ZoneType.Hand);
        parent.State.Players[2].LifeTotal.Should().Be(20);

        using (parent.Driver.Open())
            parent.Game.Services.Zones.MoveCard(parent.State.CardMap[card.InstanceId], ZoneType.Hand, ZoneType.Battlefield,
                parent.State.Players[0]);
        ((Permanent)parent.State.CardMap[card.InstanceId]).IsTapped.Should().BeTrue();

        card.Zone.Should().Be(ZoneType.Hand);
        await live.EnterAsync(live.Alice, "Wastes");
        live.Game.Services.Replacements.Registered<ZoneMoveIntent>()
            .Count(r => ReferenceEquals(r.EntryAbilitySource, card)).Should().Be(1);
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(101), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    /// <summary>The plan's bound: one look at each seat at most for each land that enters, with no prompt, no stack
    /// object and no tap event. 1, 10 and 100 lands at two and five seats, with nobody and only the last seat at 13.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void ManyEntries_AskNothingAndUseNoStack(int seats)
    {
        foreach (var count in new[] { 1, 10, 100 })
        foreach (var qualifies in new[] { false, true })
        {
            using var game = Seats(seats);
            if (qualifies) game.Players[^1].LoseLife(7);
            var lands = Enumerable.Range(0, count)
                .Select(_ => (Permanent)game.Place(game.Alice, Campground, ZoneType.Hand)).ToArray();
            var moved = game.Record<CardMovedEvent>();
            var tappedEvents = game.Record<PermanentTappedEvent>();
            var stacked = game.Record<StackObjectAddedEvent>();

            using (game.Game.EnterScope())
                foreach (var land in lands)
                    game.Services.Zones.MoveCard(land, ZoneType.Hand, ZoneType.Battlefield, game.Alice);

            moved.Should().HaveCount(count);
            tappedEvents.Should().BeEmpty();
            stacked.Should().BeEmpty();
            lands.Should().OnlyContain(l => l.IsTapped != qualifies);
            output.WriteLine($"{seats} seats, {count} entries, qualifies={qualifies}: {moved.Count} moves, 0 prompts");
        }
    }

    /// <summary>The check reads each seat in place: asked with only the last of five qualifying, it allocates
    /// nothing.</summary>
    [Fact]
    public void TheCheckItself_AllocatesNothing()
    {
        using var game = Seats(5);
        game.Players[^1].LoseLife(7);
        var card = (Permanent)game.Place(game.Alice, Campground, ZoneType.Hand);
        var replacement = game.Services.Replacements.Registered<ZoneMoveIntent>()
            .Single(r => ReferenceEquals(r.EntryAbilitySource, card));
        var move = new ZoneMoveIntent(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        var unchanged = 0;

        var bytes = AllocationMeasurement.MinimumBytes(() =>
        {
            for (var i = 0; i < 1_000; i++)
                if (ReferenceEquals(replacement.Preview(move, []), move)) unchanged++;
        });

        unchanged.Should().Be(6_000);
        bytes.Should().Be(0);
    }

    private static TestGame Seats(int seats) => seats == 2
        ? new TestGame()
        : new TestGame(carol: new TestSeat(), dave: new TestSeat(), erin: new TestSeat());

    private static ManaAbility Tap(ICard card, string mana) =>
        card.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == ManaCost.Parse(mana));
}
