using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The ten filter lands ("{T}: Add {C}." and "{A/B}, {T}: Add {A}{A}, {A}{B}, or {B}{B}.") and the ten lands that
/// enter tapped, tap for two colours and pay to surveil 1, built from their definitions and played by name at two and
/// four seats (CR 605.1a, 107.4e, 614.1c, 701.25).
/// </summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("each land's every mana combination, payment by player and bot, a "
    + "cancelled payment, surveil with an empty and a one-card library and save and replay, which WholeCards does not ask")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class GeneratedFilterAndSurveilLandsInAGameTests
{
    private static readonly (string Name, string A, string B)[] Filters =
    [
        ("Mystic Gate", "W", "U"), ("Sunken Ruins", "U", "B"), ("Graven Cairns", "B", "R"),
        ("Fire-Lit Thicket", "R", "G"), ("Wooded Bastion", "G", "W"), ("Cascade Bluffs", "U", "R"),
        ("Twilight Mire", "B", "G"), ("Fetid Heath", "W", "B"), ("Rugged Prairie", "R", "W"),
        ("Flooded Grove", "G", "U"),
    ];

    private static readonly (string Name, string A, string B, string Cost)[] Surveils =
    [
        ("Fields of Strife", "R", "W", "{2}{R}{W}"), ("Forum of Amity", "W", "B", "{2}{W}{B}"),
        ("Ominous Asylum", "B", "R", "{4}"), ("Paradox Gardens", "G", "U", "{2}{G}{U}"),
        ("Savage Mansion", "R", "G", "{4}"), ("Sinister Hideout", "U", "B", "{4}"),
        ("Spectacle Summit", "U", "R", "{2}{U}{R}"), ("Suburban Sanctuary", "G", "W", "{4}"),
        ("Titan's Grave", "B", "G", "{2}{B}{G}"), ("University Campus", "W", "U", "{4}"),
    ];

    // A creature that costs two of the colour (CR 202.1).
    private static readonly Dictionary<string, string> TwoOf = new(StringComparer.Ordinal)
    {
        ["W"] = "White Knight", ["U"] = "Lord of Atlantis", ["B"] = "Black Knight", ["R"] = "Kargan Dragonlord",
        ["G"] = "Kalonian Tusker",
    };

    private static readonly Dictionary<string, string> Basic = new(StringComparer.Ordinal)
    {
        ["W"] = "Plains", ["U"] = "Island", ["B"] = "Swamp", ["R"] = "Mountain", ["G"] = "Forest",
    };

    private static readonly string[] AllColours = ["W", "U", "B", "R", "G", "C"];

    public static TheoryData<string, int> EveryLandAtSeats()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in Filters.Select(f => f.Name).Concat(Surveils.Select(s => s.Name)))
        {
            data.Add(name, 2);
            data.Add(name, 4);
        }

        return data;
    }

    public static TheoryData<string, int> FiltersAtSeats() => AtSeats(Filters.Select(f => f.Name));

    public static TheoryData<string, int> SurveilsAtSeats() => AtSeats(Surveils.Select(s => s.Name));

    public static TheoryData<string> FilterNames() => new(Filters.Select(f => f.Name));

    public static TheoryData<string> SurveilNames() => new(Surveils.Select(s => s.Name));

    private static TheoryData<string, int> AtSeats(IEnumerable<string> names)
    {
        var data = new TheoryData<string, int>();
        foreach (var name in names)
        {
            data.Add(name, 2);
            data.Add(name, 4);
        }

        return data;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheNamedDeckGate_AdmitsAllTwenty(int seats) =>
        CardPlayability.RefusedIn(
            [.. Filters.Select(f => f.Name), .. Surveils.Select(s => s.Name)], EmbeddedCardRepository.Shared, seats)
            .Should().BeEmpty();

    /// <summary>CR 205.4a, 305.6 — a nonbasic land with no land type and no mana cost, so a search for a basic land or
    /// for a basic land type never finds it.</summary>
    [Theory]
    [MemberData(nameof(EveryLandAtSeats))]
    public void EachIsANonbasicLandWithNoLandType(string name, int seats)
    {
        using var game = Seats(seats);
        var card = (Permanent)game.Place(game.Alice, name);

        card.Name.Should().Be(name);
        card.HasType(CardType.Land).Should().BeTrue();
        card.HasType(CardType.Creature).Should().BeFalse();
        card.HasSupertype(CardSupertype.Basic).Should().BeFalse();
        card.HasSupertype(CardSupertype.Legendary).Should().BeFalse();
        card.Subtypes.Should().BeEmpty();
        card.ManaCost.Should().BeEmpty();
        card.Owner.Should().BeSameAs(game.Alice);
        card.Controller.Should().BeSameAs(game.Alice);
        card.Abilities.OfType<ITriggeredAbility>().Should().BeEmpty();
        var filter = Filters.Any(f => f.Name == name);
        card.Abilities.OfType<ManaAbility>().Should().HaveCount(filter ? 4 : 2);
        card.Abilities.OfType<ActivatedAbility>().Should().HaveCount(filter ? 0 : 1);
    }

    /// <summary>A filter land enters untapped; {C} costs nothing, and every combination is paid with one mana of either
    /// colour of the hybrid symbol and with no other (CR 605.1a, 107.4e).</summary>
    [Theory]
    [MemberData(nameof(FiltersAtSeats))]
    public async Task EveryCombination_IsPaidWithEitherColour_AndNoOther(string name, int seats)
    {
        var (_, a, b) = Filters.Single(f => f.Name == name);
        using (var game = Seats(seats))
        {
            var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card))).Should().BeTrue();
            card.IsTapped.Should().BeFalse();
            (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(card, Mana(card, "C"))))
                .Should().BeTrue();
            game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("C")));
            card.IsTapped.Should().BeTrue();
        }

        foreach (var output in new[] { a + a, a + b, b + b })
        {
            foreach (var paidWith in new[] { a, b })
            {
                using var game = Seats(seats);
                var card = (Permanent)game.Place(game.Alice, name);
                game.AddMana(game.Alice, paidWith);
                (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(card, Mana(card, output))))
                    .Should().BeTrue($"{output} paid with {paidWith}");
                game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(output)));
                card.IsTapped.Should().BeTrue();
                game.Players.Where(p => p != game.Alice).Should().OnlyContain(p => p.ManaPool.IsEmpty);
            }

            foreach (var wrong in AllColours.Except([a, b]))
            {
                using var game = Seats(seats);
                var card = (Permanent)game.Place(game.Alice, name);
                game.AddMana(game.Alice, wrong);
                await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(card, Mana(card, output)));
                game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(wrong)), $"{wrong} pays nothing");
                card.IsTapped.Should().BeFalse();
            }
        }
    }

    /// <summary>A surveil land enters tapped; untapped, each of its two colours is added once (CR 614.1c, 605.1a).</summary>
    [Theory]
    [MemberData(nameof(SurveilsAtSeats))]
    public async Task ASurveilLand_EntersTapped_AndTapsForEitherColour(string name, int seats)
    {
        var (_, a, b, _) = Surveils.Single(s => s.Name == name);
        using var game = Seats(seats);
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card))).Should().BeTrue();
        card.IsTapped.Should().BeTrue();
        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(card, Mana(card, a)));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("{T} cannot be paid by a tapped permanent (CR 107.5)");

        foreach (var colour in new[] { a, b })
        {
            card.Untap();
            (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(card, Mana(card, colour))))
                .Should().BeTrue();
        }

        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(a + b)));
    }

    /// <summary>CR 701.25 — with an empty library nothing is looked at and nobody loses; with one card it is looked at
    /// and stays or goes.</summary>
    [Theory]
    [MemberData(nameof(SurveilsAtSeats))]
    public async Task Surveil_WithAnEmptyLibrary_AndWithOneCard(string name, int seats)
    {
        var cost = Surveils.Single(s => s.Name == name).Cost;
        foreach (var (library, bin) in new[] { (0, false), (1, false), (1, true) })
        {
            using var game = Seats(seats);
            var card = (Permanent)game.Place(game.Alice, name);
            var top = library == 0 ? null : game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
            if (top is not null)
                game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision(bin ? [top] : [], bin ? [] : [top]));
            game.AddMana(game.Alice, cost.Replace("{2}", "{C}{C}").Replace("{4}", "{C}{C}{C}{C}"));

            var ability = card.Abilities.OfType<ActivatedAbility>().Single();
            (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
            await game.ResolveAsync();

            card.IsTapped.Should().BeTrue();
            game.Alice.ManaPool.IsEmpty.Should().BeTrue();
            game.Alice.HasLost.Should().BeFalse("surveil never draws");
            game.Alice.Zones.Graveyard.GetCards().Should().HaveCount(bin ? 1 : 0);
            game.Alice.Zones.Library.GetCards().Should().HaveCount(library == 1 && !bin ? 1 : 0);
            if (top is not null) top.Zone.Should().Be(bin ? ZoneType.Graveyard : ZoneType.Library);
        }
    }

    /// <summary>The player's auto-payment uses the filter land among other lands: it pays two of one colour out of the
    /// basic's one mana, taps exactly what it needs and floats nothing (CR 601.2g).</summary>
    [Theory]
    [MemberData(nameof(FiltersAtSeats))]
    public async Task AutoPayment_FeedsTheFilterFromABasic_AndOverpaysNothing(string name, int seats)
    {
        var (_, a, b) = Filters.Single(f => f.Name == name);
        var creature = TwoOf[b];
        var t = Table(seats, new Seat(Hand: [creature], Battlefield: [name, Basic[a], "Wastes"]));
        var card = t.In(t.Alice, ZoneType.Hand, creature);
        var filter = (Permanent)t.In(t.Alice, ZoneType.Battlefield, name);
        var basic = (Permanent)t.In(t.Alice, ZoneType.Battlefield, Basic[a]);
        var wastes = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Wastes");

        await t.RunAsync(t.InMain(() => LiveTable.Cast(card)), maxTurns: 1);

        t.Problems.Should().BeEmpty();
        card.Zone.Should().Be(ZoneType.Battlefield);
        filter.IsTapped.Should().BeTrue();
        basic.IsTapped.Should().BeTrue();
        wastes.IsTapped.Should().BeFalse("nothing is overpaid");
        t.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    /// <summary>With no mana to pay its hybrid cost the filter's two mana are not offered: the payment search ends.</summary>
    [Theory]
    [MemberData(nameof(FiltersAtSeats))]
    public async Task AFilterAlone_DoesNotOfferASpellThatNeedsItsTwoMana(string name, int seats)
    {
        var (_, _, b) = Filters.Single(f => f.Name == name);
        var t = Table(seats, new Seat(Hand: [TwoOf[b]], Battlefield: [name, "Wastes"]));
        var card = t.In(t.Alice, ZoneType.Hand, TwoOf[b]);
        bool? offered = null;
        var sent = false;

        await t.RunAsync(p =>
        {
            if (!sent && t.AliceTurn && t.IsMain && t.StackCount == 0)
            {
                sent = true;
                offered = p.LegalActions?.CastableCardIds.Contains(card.InstanceId);
            }

            return null;
        }, maxTurns: 1);

        offered.Should().BeFalse("a Wastes' {C} pays no hybrid symbol (CR 107.4e)");
        card.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>The client's bot (<c>BotSeat</c>) pays through the filter the same way, and its priority round ends.</summary>
    [Theory]
    [MemberData(nameof(FiltersAtSeats))]
    public async Task TheBot_CastsThroughTheFilter(string name, int seats)
    {
        var (_, a, b) = Filters.Single(f => f.Name == name);
        using var game = Seats(seats);
        var filter = (Permanent)game.Place(game.Alice, name);
        var basic = (Permanent)game.Place(game.Alice, Basic[a]);
        var creature = game.Place(game.Alice, TwoOf[b], ZoneType.Hand);
        game.SetAgent(game.Alice, Majik.Bot.BotSeat.Create(game.Alice, "Burn", 7));

        game.SetTurn(game.Alice);
        await game.ResolveAsync();

        creature.Zone.Should().Be(ZoneType.Battlefield);
        filter.IsTapped.Should().BeTrue();
        basic.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 106.4, 106.6 — mana restricted to a creature spell pays no filter land's cost.</summary>
    [Theory]
    [MemberData(nameof(FiltersAtSeats))]
    public async Task RestrictedMana_DoesNotPayTheFiltersCost(string name, int seats)
    {
        var (_, a, _) = Filters.Single(f => f.Name == name);
        var t = Table(seats, new Seat(Hand: [], Battlefield: ["Cavern of Souls", name]));
        var cavern = t.In(t.Alice, ZoneType.Battlefield, "Cavern of Souls");
        var filter = (Permanent)t.In(t.Alice, ZoneType.Battlefield, name);
        var stage = 0;
        var floating = -1;

        await t.RunAsync(p =>
        {
            if (!t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            if (stage == 0) { stage = 1; return new ActivateManaAbilityCommand(cavern.InstanceId, a); }
            if (stage == 1)
            {
                stage = 2;
                floating = t.Alice.ManaPool.Total;
                return new ActivateManaAbilityCommand(filter.InstanceId, a);
            }

            return null;
        }, maxTurns: 1);

        floating.Should().Be(1, "Cavern's creature-only mana floats");
        filter.IsTapped.Should().BeFalse("its hybrid cost cannot be paid with restricted mana");
    }

    /// <summary>CR 734.1 — a payment that names the filter without what feeds it is refused, and cancelling the cast
    /// leaves both lands untapped, the pool empty and the spell in hand.</summary>
    [Theory]
    [MemberData(nameof(FiltersAtSeats))]
    public async Task ARefusedPayment_ThenACancel_TapsNothing(string name, int seats)
    {
        var (_, a, b) = Filters.Single(f => f.Name == name);
        var t = Table(seats, new Seat(Hand: [TwoOf[b]], Battlefield: [name, Basic[a]]));
        var card = t.In(t.Alice, ZoneType.Hand, TwoOf[b]);
        var filter = (Permanent)t.In(t.Alice, ZoneType.Battlefield, name);
        var basic = (Permanent)t.In(t.Alice, ZoneType.Battlefield, Basic[a]);
        t.ManaAnswer = _ => new ChooseManaCommand(new[] { filter.InstanceId });
        t.ManaAnswerAfterRefusal = _ => new CancelCastCommand();

        await t.RunAsync(t.InMain(() => LiveTable.Cast(card)), maxTurns: 1);

        t.Problems.Should().Contain(p => p.StartsWith("ChooseManaCommand rejected"));
        card.Zone.Should().Be(ZoneType.Hand);
        filter.IsTapped.Should().BeFalse();
        basic.IsTapped.Should().BeFalse();
        t.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    /// <summary>CR 401.2 — the bot's answer to a surveil does not depend on the cards under the one it looks at.</summary>
    [Theory]
    [MemberData(nameof(SurveilsAtSeats))]
    public async Task TheBotsSurveilAnswer_DoesNotReadTheCardsUnderneath(string name, int seats)
    {
        var cost = Surveils.Single(s => s.Name == name).Cost;
        var answers = new List<ZoneType>();
        foreach (var under in new[] { "Island", "Lightning Bolt" })
        {
            using var game = Seats(seats);
            var card = (Permanent)game.Place(game.Alice, name);
            game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
            game.Place(game.Alice, under, ZoneType.Library);
            var top = game.Alice.Zones.Library.GetCards().First();
            var seen = top.Name;
            game.AddMana(game.Alice, cost.Replace("{2}", "{C}{C}").Replace("{4}", "{C}{C}{C}{C}"));
            (await game.ActivateAsync(game.Alice, card.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
            game.SetAgent(game.Alice, Majik.Bot.BotSeat.Create(game.Alice, "Burn", 7));
            await game.ResolveAsync();
            answers.Add(top.Zone);
            game.Alice.HasLost.Should().BeFalse(seen);
        }

        answers.Distinct().Should().ContainSingle();
    }

    /// <summary>A fork taken before the activation pays and surveils on its own copy and leaves the game it was taken
    /// from. A card ability already on the stack cannot be copied yet (majik#5533), for any card.</summary>
    [Theory]
    [MemberData(nameof(SurveilNames))]
    public async Task AFork_ActivatesOnItsOwnCopy_AndLeavesTheParentUnchanged(string name)
    {
        var cost = Surveils.Single(s => s.Name == name).Cost;
        using var live = new TestGame();
        var card = (Permanent)live.Place(live.Alice, name);
        var top = live.Place(live.Alice, "Grizzly Bears", ZoneType.Library);
        live.AddMana(live.Alice, cost.Replace("{2}", "{C}{C}").Replace("{4}", "{C}{C}{C}{C}"));

        var agents = new Dictionary<string, ScriptedAgent>(StringComparer.Ordinal);
        var fork = SandboxGame.From(live.Game.Players, new GameRandom(101),
            player => agents[player.Name] = new ScriptedAgent { PlainAnswers = true },
            live.Game.Services.Stack, live.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        var alice = fork.State.Players[0];
        var copy = (Permanent)fork.State.CardMap[card.InstanceId];
        var copiedTop = fork.State.CardMap[top.InstanceId];
        agents[alice.Name].QueueSurveilDecision(new SurveilAction.SurveilDecision([copiedTop], []));
        using (fork.Driver.Open())
        {
            var ability = copy.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Subject;
            (await fork.Driver.ActAsync(alice, new PriorityAction.ActivateAbility(ability, []))).Should().BeTrue();
            await fork.Driver.PriorityRoundAsync();
        }

        copy.IsTapped.Should().BeTrue();
        alice.ManaPool.IsEmpty.Should().BeTrue();
        copiedTop.Zone.Should().Be(ZoneType.Graveyard);
        card.IsTapped.Should().BeFalse();
        top.Zone.Should().Be(ZoneType.Library);
        live.Alice.ManaPool.Total.Should().Be(4);
        live.Game.Services.Stack.GetAll().Should().BeEmpty();
    }

    /// <summary>A game with the land played survives a save and replay.</summary>
    [Theory]
    [MemberData(nameof(FilterNames))]
    [MemberData(nameof(SurveilNames))]
    public async Task PlayingIt_SurvivesSaveAndReplay(string name)
    {
        const int seed = 6614;
        GameFacade Position() => LiveTable.Create(new Seat(Hand: [name]), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var card = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == name);
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            var played = false;
            while (!played)
            {
                GameCommand command = prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.PlayableLandIds.Contains(card.InstanceId) == true
                    ? new PlayLandCommand(card.InstanceId)
                    : SnapshotReplayTests.NextCommand(live, prompt);
                played = command is PlayLandCommand { } land && land.LandInstanceId == card.InstanceId;
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(prompts.Reader);
            }

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);

            replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == name)
                .IsTapped.Should().Be(((Permanent)card).IsTapped);
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
                .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }

    /// <summary>CR 707.2, 707.5 — a token copy has the same lines, and the surveil land's copy enters tapped.</summary>
    [Theory]
    [MemberData(nameof(SurveilNames))]
    public void ATokenCopy_OfASurveilLand_EntersTapped(string name)
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, name);
        using var scope = game.Game.EnterScope();
        var token = TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones).Should().ContainSingle().Subject;

        token.IsTapped.Should().BeTrue();
        token.Abilities.OfType<ActivatedAbility>().Should().ContainSingle();
        token.Abilities.OfType<ManaAbility>().Should().HaveCount(2);
    }

    private static LiveTable Table(int seats, Seat alice) =>
        seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());

    private static TestGame Seats(int seats) =>
        seats == 2 ? new TestGame() : new TestGame(carol: new TestSeat(), dave: new TestSeat());

    private static ManaAbility Mana(ICard card, string mana) =>
        card.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == ManaCost.Parse(mana));
}
