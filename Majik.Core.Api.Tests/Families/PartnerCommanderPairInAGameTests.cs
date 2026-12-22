using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.IndependentReprove;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A deck with two commanders under partner (CR 702.124a-h), in deck checks and games. The family adds no rule of its
/// own: these hold the rules the line turns on, for the cards it releases, Kodama of the East Tree among them.
/// </summary>
[Trait("Category", "Guard")]
[Collection(FuzzCollection.Name)] // serial: full games through the facade
public sealed class PartnerCommanderPairInAGameTests
{
    private const string Rograkh = "Rograkh, Son of Rohgahh";   // {0}, red 0/1
    private const string BruseTarl = "Bruse Tarl, Boorish Herder"; // {2}{R}{W}
    private const string Kodama = "Kodama of the East Tree";    // {4}{G}{G}
    private const string Thrasios = "Thrasios, Triton Hero";    // {G}{U} 1/3
    private const string Isamaru = "Isamaru, Hound of Konda";

    private static readonly ICardRepository Cards = EmbeddedCardRepository.Shared;

    private static DeckListEntry Commander(string name, int count = 1) => new(name, count, IsCommander: true);

    private static IReadOnlyList<DeckProblem> Check(params DeckListEntry[] deck) =>
        DeckValidator.Check(deck, [], GameFormat.Commander, Cards);

    // ── The deck ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(Rograkh, BruseTarl, "Mountain")]
    [InlineData(Kodama, Thrasios, "Forest")]
    public void TwoCardsWithPartner_MayBeTheCommanders(string first, string second, string land) =>
        Check(Commander(first), Commander(second), new(land, 98)).Should().BeEmpty("CR 702.124h");

    [Theory]
    [InlineData(Rograkh, Isamaru)]               // a plain legend
    [InlineData(Rograkh, "Evie Frye")]           // partner with: another ability (CR 702.124f)
    [InlineData(Kodama, "Raised by Giants")]     // a Background needs "choose a Background"
    public void APartnerCard_PairsWithNoOtherKindOfCommander(string first, string second) =>
        Check(Commander(first), Commander(second), new("Wastes", 98)).Should()
            .Contain(problem => problem.Kind == DeckProblemKind.PartnerPair);

    [Fact]
    public void TwoCopiesOfOnePartnerCard_AreRefused() =>
        Check(Commander(Rograkh, 2), new("Mountain", 98)).Should().NotBeEmpty("CR 903.5b");

    [Fact]
    public void TheDecksIdentity_IsBothCommanders_AndItHas100CardsWithThem()
    {
        // CR 903.4 — red from Rograkh, red and white from Bruse Tarl.
        Check(Commander(Rograkh), Commander(BruseTarl), new("Mountain", 96), new("Plains", 1), new("Savannah Lions", 1))
            .Should().BeEmpty("a white card is inside the combined identity");
        Check(Commander(Rograkh), Commander(BruseTarl), new("Mountain", 97), new("Llanowar Elves", 1))
            .Should().ContainSingle().Which.Kind.Should().Be(DeckProblemKind.ColorIdentity);
        // CR 903.5a, 702.124b — the two commanders are two of the 100.
        Check(Commander(Rograkh), Commander(BruseTarl), new("Mountain", 99))
            .Should().ContainSingle().Which.Kind.Should().Be(DeckProblemKind.DeckSize);
    }

    // ── A four-seat game through the wire ───────────────────────────────

    [Fact]
    public async Task AtFourSeats_BothStartInTheCommandZone_AndBothAreCast()
    {
        using var table = WireTable.Commander(
            new WireSeat(Rograkh, SecondCommander: BruseTarl, Battlefield: ["Mountain", "Mountain", "Plains", "Plains"]),
            new WireSeat(Isamaru), new WireSeat(Isamaru), new WireSeat(Isamaru));
        var pair = table.State(0).Players[0].Commanders!.ToDictionary(c => c.Name, c => c.CardId);
        pair.Keys.Should().BeEquivalentTo([Rograkh, BruseTarl]);
        table.State(0).Players[0].Command!.Cards.Should().HaveCount(2, "CR 903.6");
        table.PreferTargets.Add(pair[Rograkh]);
        table.Act = (seat, prompt) =>
        {
            if (seat != 0 || table.State(seat).Stack.Count > 0) return null;
            var option = prompt.LegalActions!.CastOptions?.FirstOrDefault(o => pair.ContainsValue(o.CardInstanceId));
            return option is null ? null
                : new CastSpellCommand(option.CardInstanceId, Array.Empty<Guid>(), null, null, option.Id);
        };
        table.Attack = (_, _) => [];

        await table.RunAsync(maxTurns: 1);

        table.Problems.Should().BeEmpty();
        var owner = table.State(0).Players[0];
        owner.Battlefield.Cards.Select(c => c.InstanceId).Should().Contain(pair.Values);
        owner.Commanders!.Should().OnlyContain(c => c.CastsFromCommandZone == 1 && c.CommandZoneCastTax == "{2}",
            "CR 903.8: each commander has its own tax");
    }

    // ── Kodama beside a partner ─────────────────────────────────────────

    // CR 702.124a, 305.4 — both commanders are cast from the command zone; the partner's entry triggers Kodama, whose
    // bound is the partner's mana value (0), so only the land card in hand may be put, and that put is no new trigger.
    [Fact]
    public async Task KodamaAsOneOfTwoCommanders_PutsACardFromHandWhenThePartnerEnters()
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Commanders: [Kodama, Rograkh]), bob: new(Commanders: [Isamaru]));
        var you = game.Alice;
        game.SetTurn(you);
        var pair = game.CommandersOf(you);
        var forest = game.Place(you, "Forest", ZoneType.Hand);
        var mountain = game.Place(you, "Mountain", ZoneType.Hand);
        var bears = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var offers = new List<IReadOnlyList<ICard>>();
        game.Script(you).QueueFromHand(options =>
        {
            offers.Add(options.ToArray());
            return forest;
        });
        // Asked only if the Forest's own entry triggered Kodama again: the Mountain would then be offered.
        game.Script(you).QueueFromHand(options =>
        {
            offers.Add(options.ToArray());
            return null;
        });

        game.AddMana(you, "GGCCCC");
        (await game.CastAsync(you, pair[0])).Should().BeTrue();
        await game.ResolveAsync();
        offers.Should().BeEmpty("Kodama's own entry does not trigger it");

        (await game.CastAsync(you, pair[1])).Should().BeTrue();
        await game.ResolveAsync();

        offers.Should().ContainSingle().Which.Should().BeEquivalentTo([forest, mountain]);
        forest.Zone.Should().Be(ZoneType.Battlefield);
        mountain.Zone.Should().Be(ZoneType.Hand);
        bears.Zone.Should().Be(ZoneType.Hand);
        pair.Should().OnlyContain(c => c.Zone == ZoneType.Battlefield);
        game.Game.Commanders.Of(you).Should().HaveCount(2, "CR 903.3");
        game.Game.Commanders.CastsFromCommandZone(pair[1].InstanceId, you.Id).Should().Be(1);
    }

    // ── Commander damage ────────────────────────────────────────────────

    // CR 903.10a, 704.6c — 20 from one and 20 from the other lose nothing; the 21st from one does.
    [Fact]
    public async Task CombatDamage_IsCountedForEachCommander()
    {
        var library = Enumerable.Repeat("Mountain", 10).ToArray();
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Deck: library, Commanders: [Rograkh, Thrasios]),
            bob: new(Deck: library, Life: 100, Commanders: [Isamaru]),
            carol: new(Deck: library, Commanders: [Isamaru]));
        var pair = game.CommandersOf(game.Alice);
        var rograkh = (Permanent)game.Place(game.Alice, pair[0]);
        var thrasios = (Permanent)game.Place(game.Alice, pair[1]);

        async Task Attack(Permanent attacker, int power, int turn)
        {
            using (game.Game.EnterScope())
                CountersService.Add(attacker, CounterType.PlusOnePlusOne, power - ((Creature)attacker).Power, byEffect: false);
            attacker.ClearSummoningSickness();
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
            await game.RunTurnAsync(game.Alice, turn);
        }

        await Attack(rograkh, 20, 2);
        await Attack(thrasios, 20, 5);
        game.CheckStateBasedActions();

        game.Game.Commanders.CombatDamageDealt(pair[0].InstanceId, game.Bob.Id).Should().Be(20);
        game.Game.Commanders.CombatDamageDealt(pair[1].InstanceId, game.Bob.Id).Should().Be(20);
        game.Bob.HasLost.Should().BeFalse("neither commander has dealt 21");

        // One more from the first, which keeps its counters: its count is 41.
        await Attack(rograkh, 20, 8);
        game.CheckStateBasedActions();
        game.Bob.HasLost.Should().BeTrue("CR 704.6c");
        game.Carol.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData(20, false)]
    [InlineData(21, true)]
    public async Task TwentyOneFromOne_BesideTwentyFromTheOther_Loses(int fromTheSecond, bool loses)
    {
        var library = Enumerable.Repeat("Mountain", 10).ToArray();
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Deck: library, Commanders: [Rograkh, Thrasios]),
            bob: new(Deck: library, Life: 100, Commanders: [Isamaru]));
        var pair = game.CommandersOf(game.Alice);
        foreach (var (card, power, turn) in new[] { (pair[0], 20, 2), (pair[1], fromTheSecond, 4) })
        {
            var attacker = (Permanent)game.Place(game.Alice, card);
            using (game.Game.EnterScope())
                CountersService.Add(attacker, CounterType.PlusOnePlusOne, power - ((Creature)attacker).Power, byEffect: false);
            attacker.ClearSummoningSickness();
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
            await game.RunTurnAsync(game.Alice, turn);
        }

        game.CheckStateBasedActions();
        game.Bob.HasLost.Should().Be(loses, "CR 903.10a");
    }

    // ── Outside the pair, Partner is blank ──────────────────────────────

    [Theory]
    [InlineData(Kodama, "Forest")]
    [InlineData(Rograkh, "Mountain")]
    public void APartnerCard_MayBeALoneCommander(string name, string land) =>
        Check(Commander(name), new(land, 99)).Should().BeEmpty("CR 702.124a: partner is permission, not a requirement");

    [Fact]
    public async Task APartnerCard_InTheMainDeck_IsAnOrdinaryCard()
    {
        Check(Commander(Thrasios), new(Kodama, 1), new("Forest", 98)).Should().BeEmpty();
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Commanders: [Thrasios]), bob: new(Commanders: [Isamaru]));
        game.SetTurn(game.Alice);
        var card = game.Place(game.Alice, Rograkh, ZoneType.Hand);

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        game.Game.Commanders.Of(game.Alice).Should().ContainSingle().Which.Card.Should().NotBe(card.InstanceId);
        game.Game.Commanders.CastsFromCommandZone(card.InstanceId, game.Alice.Id).Should().Be(0);
    }

    [Fact]
    public async Task APartnerCard_AsALoneCommander_IsCastFromTheCommandZone()
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Commanders: [Rograkh]), bob: new(Commanders: [Isamaru]));
        game.SetTurn(game.Alice);
        var commander = game.CommandersOf(game.Alice).Single();
        (await game.CastAsync(game.Alice, commander)).Should().BeTrue();
        await game.ResolveAsync();

        commander.Zone.Should().Be(ZoneType.Battlefield);
        game.Game.Commanders.Of(game.Alice).Should().ContainSingle();
        game.Game.Commanders.CastsFromCommandZone(commander.InstanceId, game.Alice.Id).Should().Be(1);
    }

    // CR 903.3 — the designation is the card's: losing the ability in play changes neither it nor the tax.
    [Fact]
    public async Task LosingTheAbility_ChangesNeitherWhoIsACommanderNorTheTax()
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Commanders: [Rograkh, Thrasios]), bob: new(Commanders: [Isamaru]));
        game.SetTurn(game.Alice);
        var rograkh = game.CommandersOf(game.Alice)[0];
        (await game.CastAsync(game.Alice, rograkh)).Should().BeTrue();
        await game.ResolveAsync();

        rograkh.RemoveAbility(rograkh.Abilities.OfType<KeywordAbility>().Single(k => k.Keyword == "Partner"));
        game.Services.Zones.MoveCard(rograkh, ZoneType.Battlefield, ZoneType.Command);
        game.SetTurn(game.Alice, turn: 3);
        game.AddMana(game.Alice, "1");
        (await game.CastAsync(game.Alice, rograkh)).Should().BeFalse("the tax is {2}");
        game.AddMana(game.Alice, "1");
        (await game.CastAsync(game.Alice, rograkh)).Should().BeTrue();

        game.Game.Commanders.Of(game.Alice).Should().HaveCount(2);
        game.Game.Commanders.CastsFromCommandZone(rograkh.InstanceId, game.Alice.Id).Should().Be(2);
    }

    // ── Save, replay and leaving ────────────────────────────────────────

    private static GameFacade ThreeSeats()
    {
        ICard Shell(string name) => DeckCardShellBuilder.Build(Cards.GetByName(name)!);
        SeatSetup Seat(int number, params string[] commanders)
        {
            ICard[] leaders = [.. commanders.Select(Shell)];
            return new SeatSetup($"Seat {number}", [.. leaders, .. Enumerable.Range(0, 100 - leaders.Length).Select(_ => Shell("Mountain"))])
            {
                Commanders = leaders,
            };
        }
        return GameFacade.Create(new GameSetup(
            [Seat(1, Rograkh, BruseTarl), Seat(2, Isamaru), Seat(3, Isamaru)],
            Cards, new GameOptions { Format = GameFormat.Commander }));
    }

    private static string Position(GameFacade table) =>
        Regex.Replace(StateFingerprint.Of(table.Seats, table.LiveStack, table.Triggers.PendingCount), "#[a-f0-9]{6}", "")
        + string.Join('|', table.Seats.SelectMany(seat => table.Game.Commanders.Of(seat)
            .Select(c => $"{seat.Name}:{table.Game.Commanders.CastsFromCommandZone(c.Card, seat.Id)}")));

    [Fact]
    public async Task APairsGame_ReplaysToTheSamePosition_AndBothCommandersLeaveWithTheirOwner()
    {
        using var table = ThreeSeats();
        var owner = table.Seats[0];
        var pair = owner.Zones.Command.GetCards().Cast<Card>().ToList();
        var rograkh = pair.Single(c => c.Name == Rograkh);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = table.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        using var timeout = new CancellationTokenSource(HangGuard.Bound);
        await table.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 3, rng: new GameRandom(5), ct: timeout.Token);
        while (rograkh.Zone != ZoneType.Battlefield || table.LiveStack.Count > 0)
        {
            var prompt = await prompts.Reader.ReadAsync(timeout.Token);
            GameCommand answer = new PassPriorityCommand();
            if (prompt.ExpectedKinds.Contains(nameof(MulliganCommand))) answer = new MulliganCommand(Keep: true);
            else if (prompt.LegalActions?.CastOptions?.FirstOrDefault(o => o.CardInstanceId == rograkh.InstanceId) is { } option
                && prompt.PlayerId == owner.Id)
                answer = new CastSpellCommand(rograkh.InstanceId, Array.Empty<Guid>(), null, null, option.Id);
            await table.SubmitAsync(answer with { PlayerId = prompt.PlayerId }, timeout.Token);
            if (rograkh.Zone == ZoneType.Battlefield) await prompts.Reader.WaitToReadAsync(timeout.Token);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(table.SaveSnapshot()))!;
        using var copy = await GameFacade.FromSnapshot(saved, ThreeSeats).WaitAsync(HangGuard.Bound);
        Position(copy).Should().Be(Position(table));
        table.Game.Commanders.CastsFromCommandZone(rograkh.InstanceId, owner.Id).Should().Be(1);

        foreach (var game in new[] { table, copy })
        {
            var leaver = game.Seats[0];
            var leaving = game.Game.Commanders.Of(leaver).Select(c => c.Card).ToHashSet();
            var cards = new[] { ZoneType.Battlefield, ZoneType.Command }
                .SelectMany(zone => leaver.Zones.GetZone(zone).GetCards()).Cast<Card>()
                .Where(c => leaving.Contains(c.InstanceId)).ToList();
            cards.Should().HaveCount(2);
            await game.ConcedeAsync(leaver.Id).WaitAsync(HangGuard.Bound);
            cards.Should().OnlyContain(c => c.HasLeftTheGame, "CR 800.4a");
        }
    }
}
