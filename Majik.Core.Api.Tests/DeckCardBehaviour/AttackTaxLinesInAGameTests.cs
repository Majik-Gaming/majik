using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using AttackerDeclaration = Majik.Core.Players.Agents.AttackerDeclaration;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// The printed attack taxes, each in a real game at two and four seats (CR 508.1d, 508.1g-h, 802.3a): Bob has the tax,
/// Alice attacks him. The card's other lines (flying, vigilance) are played too, and the bot attacks into each tax.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(AttackTaxFamily.FamilyName)]
public sealed class AttackTaxLinesInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new AttackTaxLinesInAGameTests().AttackingTheControllerCostsEachAttacker_PaidOnceAsATotal(name, 2));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    private const string Prison = "Ghostly Prison";
    private const string Propaganda = "Propaganda";
    private const string Sphere = "Sphere of Safety";
    private const string Restraint = "Collective Restraint";
    private const string Baird = "Baird, Steward of Argive";
    private const string Archon = "Archon of Absolution";
    private const string Muse = "Windborn Muse";

    // The generic mana for each attacker on the board of Tax(), worked out from that board and the printed line.
    private static readonly Dictionary<string, int> Amounts = new(StringComparer.Ordinal)
    {
        [Prison] = 2, [Propaganda] = 2, ["Elephant Grass"] = 2, [Sphere] = 2, [Restraint] = 2,
        [Baird] = 1, [Archon] = 1, [Muse] = 2,
    };

    private static readonly HashSet<string> ProtectsWalkers = new(StringComparer.Ordinal) { Sphere, Baird, Archon };

    public static TheoryData<string, int> EveryCardAtTwoAndFourSeats()
    {
        var data = new TheoryData<string, int>();
        foreach (var card in Amounts.Keys)
        {
            data.Add(card, 2);
            data.Add(card, 4);
        }
        return data;
    }

    [Fact]
    public void TheGamesPlayEveryCardTheFamilyClaims() => Assert.Equal(
        Amounts.Keys.Order(StringComparer.Ordinal),
        FamilyRegistry.LineFamily(AttackTaxFamily.FamilyName).PlayedCards().Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(EveryCardAtTwoAndFourSeats))]
    public async Task AttackingTheControllerCostsEachAttacker_PaidOnceAsATotal(string card, int seats)
    {
        foreach (var attackers in new[] { 1, 3 })
        {
            var total = Amounts[card] * attackers;
            // One land short: the whole declaration is refused and nothing is spent (CR 508.1h, 508.1j).
            using (var broke = Game(seats))
            {
                Tax(broke, broke.Bob, card);
                var bears = Bears(broke, broke.Alice, attackers);
                var lands = Lands(broke, broke.Alice, total - 1);
                var request = Request(broke, broke.Alice);
                Assert.Contains($"can't pay {{{total}}}", request.Check(Plan(broke.Bob, bears)), StringComparison.Ordinal);
                Assert.True(request.Repair(Plan(broke.Bob, bears)).Attackers.Count < attackers);
                Assert.All(lands, land => Assert.False(land.IsTapped));
            }

            using var game = Game(seats);
            Tax(game, game.Bob, card);
            var attacking = Bears(game, game.Alice, attackers);
            var paying = Lands(game, game.Alice, total);
            game.Script(game.Alice).QueueAttackers(Plan(game.Bob, attacking));
            game.Script(game.Alice).QueueYesNo(true);
            var declared = game.Record<CreatureAttacksEvent>();

            await game.RunTurnAsync(game.Alice);

            Assert.Equal(attackers, declared.Count);
            Assert.All(paying, land => Assert.True(land.IsTapped));
            Assert.Equal(20 - (2 * attackers), game.Bob.LifeTotal);
        }
    }

    [Theory]
    [MemberData(nameof(EveryCardAtTwoAndFourSeats))]
    public async Task ADeclinedTotalReversesTheAttack(string card, int seats)
    {
        using var game = Game(seats);
        Tax(game, game.Bob, card);
        var bears = Bears(game, game.Alice, 2);
        var lands = Lands(game, game.Alice, Amounts[card] * 2);
        game.Script(game.Alice).QueueAttackers(Plan(game.Bob, bears));
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueAttackers(CombatPlan.None);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.All(lands, land => Assert.False(land.IsTapped));
        Assert.All(bears, bear => Assert.False(bear.IsTapped));
    }

    // CR 508.1g, 310 — a planeswalker of the controller costs only where the words say so; a battle never does.
    [Theory]
    [MemberData(nameof(EveryCardAtTwoAndFourSeats))]
    public void APlaneswalkerOfTheControllerCostsOnlyWherePrinted(string card, int seats)
    {
        using var game = Game(seats);
        var tax = Tax(game, game.Bob, card);
        var walker = game.Place(game.Bob, new Planeswalker("Walker", "{3}", 4));
        var other = game.Place(game.Alice, new Planeswalker("Alice's Walker", "{3}", 4));
        var bear = Bears(game, game.Alice, 1)[0];
        var request = Request(game, game.Alice);

        Assert.Equal(ProtectsWalkers.Contains(card) ? Amounts[card] : 0, Cost(request, bear, walker));
        Assert.Equal(Amounts[card], Cost(request, bear, game.Bob));
        Assert.Equal(0, Cost(request, bear, other));
        if (seats > 2)
        {
            Assert.Equal(0, Cost(request, bear, game.Carol));
        }

        // CR 613.1f — a permanent without its abilities asks nothing; CR 400.7 — nor one that left.
        game.Services.Effects.Register(AbilityEffects.LoseAll(tax));
        Assert.Equal(0, Cost(request, bear, game.Bob));
        Assert.Equal(0, Cost(request, bear, walker));
    }

    // CR 109.5 — "you" is the controller now; CR 707.2 — a copy asks its own cost.
    [Theory]
    [MemberData(nameof(EveryCardAtTwoAndFourSeats))]
    public async Task TheTaxFollowsItsController_AndACopyAddsItsOwn(string card, int seats)
    {
        using var game = Game(seats);
        var tax = Tax(game, game.Bob, card);
        var bear = Bears(game, game.Alice, 1)[0];
        var request = Request(game, game.Alice);
        var one = Cost(request, bear, game.Bob);

        // CR 109.5 — a counted tax counts for the new controller, so they need something to count.
        game.Place(game.Alice, "Forest");
        game.Services.Effects.Register(ControlEffects.Gain(tax, game.Alice));
        Assert.Equal(0, Cost(request, bear, game.Bob));
        game.SetTurn(game.Bob);
        var bobs = Bears(game, game.Bob, 1)[0];
        Assert.True(Cost(Request(game, game.Bob), bobs, game.Alice) > 0);
        game.SetTurn(game.Alice);

        using var again = Game(seats);
        var original = Tax(again, again.Bob, card);
        var attacker = Bears(again, again.Alice, 1)[0];
        var context = Majik.Core.Abilities.ResolutionContext.For(
            again.Bob, again.Script(again.Bob), again.Context(again.Bob), chosenTargets: null);
        Assert.Single(await Majik.Core.Tokens.TokenFactory.CreateCopiesAsync(original, again.Bob, context));
        var two = Cost(Request(again, again.Alice), attacker, again.Bob);
        Assert.True(two >= 2 * one, $"{two} with a copy, {one} without");

        again.Leave(original, ZoneType.Exile);
        var copyAlone = Cost(Request(again, again.Alice), attacker, again.Bob);
        Assert.InRange(copyAlone, 1, two - 1);
    }

    // CR 604.1, 508.1h — the count is read as each attack is declared.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ACountedTaxFollowsItsCount(int seats)
    {
        using var game = Game(seats);
        Tax(game, game.Bob, Sphere);
        Tax(game, game.Bob, Restraint);
        var bear = Bears(game, game.Alice, 1)[0];
        var request = Request(game, game.Alice);
        // Sphere counts itself, Glorious Anthem and Collective Restraint; the domain is Forest and Island.
        Assert.Equal(3 + 2, Cost(request, bear, game.Bob));

        game.Place(game.Bob, "Mountain");
        game.Place(game.Bob, "Pacifism");
        Assert.Equal(4 + 3, Cost(request, bear, game.Bob));
    }

    // CR 508.1h — the taxes in force add up, and the total is one payment; CR 802.3a — each player's tax is only for
    // the creatures attacking that player.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SeveralTaxesAddUp_AndEachDefendingPlayerHasTheirOwn(int seats)
    {
        using var game = Game(seats);
        var prison = Tax(game, game.Bob, Prison);
        Tax(game, game.Bob, Baird);
        var carol = seats > 2 ? game.Carol : null;
        if (carol is not null) Tax(game, carol, Muse);
        var bears = Bears(game, game.Alice, 3);
        var request = Request(game, game.Alice);
        var plan = carol is null
            ? Plan(game.Bob, bears)
            : new CombatPlan([
                new AttackerDeclaration(bears[0], game.Bob),
                new AttackerDeclaration(bears[1], carol),
                new AttackerDeclaration(bears[2], game.Players[3]),
            ]);
        Assert.Equal(carol is null ? 9 : 3 + 2, request.CostOf(plan)!.TotalValue);

        // One leaves before the declaration: only the rest are asked.
        game.Leave(prison, ZoneType.Graveyard);
        Assert.Equal(carol is null ? 3 : 1 + 2, Request(game, game.Alice).CostOf(plan)!.TotalValue);

        var lands = Lands(game, game.Alice, 3);
        game.Script(game.Alice).QueueAttackers(plan);
        game.Script(game.Alice).QueueYesNo(true);
        await game.RunTurnAsync(game.Alice);
        Assert.All(lands, land => Assert.True(land.IsTapped));
        Assert.Equal(carol is null ? 14 : 18, game.Bob.LifeTotal);
    }

    // CR 508.1d — a requirement never forces a player to pay, and with other defenders it is still obeyed.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AMustAttackCreatureNeedNotPay(int seats)
    {
        using var game = Game(seats);
        Tax(game, game.Bob, Prison);
        var goblin = (Permanent)game.Place(game.Alice, "Crazed Goblin");
        var request = Request(game, game.Alice);

        if (seats == 2)
        {
            Assert.Equal(0, request.RequirementsToObey);
            Assert.Null(request.Check(CombatPlan.None));
        }
        else
        {
            Assert.NotNull(request.Check(CombatPlan.None));
            Assert.NotEqual((object)game.Bob, request.Repair(CombatPlan.None).Attackers.Single().DefendingPlayerOrPlaneswalker);
        }
        Assert.NotNull(request.Check(Plan(game.Bob, goblin)));
    }

    // CR 508.1d, 118.5 — a counted cost that is {0} is still a cost: no requirement demands the attack, and it may be made.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACostOfZeroIsStillACost_SoAMustAttackCreatureMayStayHome(int seats)
    {
        using var game = Game(seats);
        game.Place(game.Bob, Restraint); // no basic land type: X is 0
        var goblin = (Permanent)game.Place(game.Alice, "Crazed Goblin");
        var request = Request(game, game.Alice);

        Assert.Null(request.CostOf(Plan(game.Bob, goblin)));
        Assert.Equal(seats == 2 ? 0 : 1, request.RequirementsToObey);
        Assert.Equal(seats == 2, request.Check(CombatPlan.None) is null);
        if (seats > 2) return;

        // Declaring it is accepting the {0}: it attacks and nothing is asked.
        game.Script(game.Alice).QueueAttackers(Plan(game.Bob, goblin));
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(19, game.Bob.LifeTotal);
    }

    // CR 508.1d, 701.15b — a goaded creature goes where it obeys the most for free, and stays home when every attack costs.
    [Theory]
    [MemberData(nameof(EveryCardAtTwoAndFourSeats))]
    public void AGoadedCreatureIsNeverMadeToPay(string card, int seats)
    {
        using var game = Game(seats);
        Tax(game, game.Bob, card);
        var bear = Bears(game, game.Alice, 1)[0];
        Lands(game, game.Alice, 4);
        using (game.Game.EnterScope()) Assert.True(game.Game.Goad(seats == 2 ? game.Bob : game.Carol, bear));
        var request = Request(game, game.Alice);

        if (seats == 2)
        {
            Assert.Null(request.Check(CombatPlan.None));
            return;
        }
        Assert.NotNull(request.Check(CombatPlan.None));
        Assert.Null(request.Check(Plan(game.Players[3], bear)));
        Assert.Same(game.Players[3], request.Repair(CombatPlan.None).Attackers.Single().DefendingPlayerOrPlaneswalker);
    }

    // CR 508.1b, 508.1g — in the game: the card is cast, then one creature attacks its controller and one their planeswalker.
    [Theory]
    [MemberData(nameof(EveryCardAtTwoAndFourSeats))]
    public async Task CastFromHand_ItTaxesAnAttackOnThePlayerAndOnTheirPlaneswalkerAsPrinted(string card, int seats)
    {
        using var game = Game(seats);
        var tax = (Permanent)game.Place(game.Bob, card, ZoneType.Hand);
        foreach (var land in new[] { "Plains", "Plains", "Plains", "Island", "Island" }) game.Place(game.Bob, land);
        game.SetTurn(game.Bob);
        // Supply green without adding a third basic land type to the domain fixture.
        game.AddMana(game.Bob, "{G}");
        Assert.True(await game.CastAsync(game.Bob, tax));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, tax.Zone);

        var walker = game.Place(game.Bob, new Planeswalker("Walker", "{3}", 4));
        var bears = Bears(game, game.Alice, 2);
        var each = card == Sphere ? 1 : Amounts[card]; // alone, it is the one enchantment
        var total = ProtectsWalkers.Contains(card) ? each * 2 : each;
        Lands(game, game.Alice, total + 1);
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(bears[0], game.Bob), new AttackerDeclaration(bears[1], walker)]));
        game.Script(game.Alice).QueueYesNo(true);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(2, walker.Loyalty);
        Assert.Equal(total, game.Alice.Zones.Battlefield.CardsView.OfType<Land>().Count(land => land.IsTapped));
    }

    // CR 702.16 — Archon of Absolution's protection from white: not targeted and not blocked by white.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ArchonHasProtectionFromWhite(int seats)
    {
        using var game = Game(seats);
        var archon = Tax(game, game.Bob, Archon);
        game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Mountain");
        // The one creature on the battlefield is no legal target, so the white spell can't be cast (CR 601.2c).
        Assert.False(await game.CastAsync(game.Alice, game.Place(game.Alice, "Swords to Plowshares", ZoneType.Hand)));

        var white = (Permanent)game.Place(game.Alice, "Serra Angel");
        var green = (Permanent)game.Place(game.Alice, "Giant Spider");
        Assert.False(BlockLegality.CanBlock(white, archon, game.Services.Effects));
        Assert.True(BlockLegality.CanBlock(green, archon, game.Services.Effects));

        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, bolt, archon));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, archon.Zone);
    }

    // CR 508.4 — a creature put onto the battlefield attacking was never declared, so nothing is paid for it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CreaturesPutOntoTheBattlefieldAttackingCostNothing(int seats)
    {
        using var game = Game(seats);
        Tax(game, game.Bob, Prison);
        var hero = (Permanent)game.Place(game.Alice, "Hero of Bladehold");
        var lands = Lands(game, game.Alice, 2);
        game.Script(game.Alice).QueueAttackers(Plan(game.Bob, hero));
        game.Script(game.Alice).QueueYesNo(true);
        var tokens = () => game.Alice.Zones.Battlefield.CardsView.OfType<Creature>().Count(c => c.IsToken);

        await game.RunTurnAsync(game.Alice);

        Assert.All(lands, land => Assert.True(land.IsTapped));
        Assert.Equal(2, tokens());
        Assert.True(game.Bob.LifeTotal <= 20 - 3 - 2 - 2);
    }

    // CR 800.4a — the taxes of a player who left the game leave with them.
    [Theory]
    [InlineData(Prison)]
    [InlineData(Baird)]
    public void APlayerWhoLeftTaxesNothing(string card)
    {
        using var game = Game(4);
        Tax(game, game.Bob, card);
        var bear = Bears(game, game.Alice, 1)[0];
        var registry = game.Services.AttackRestrictions;
        Assert.True(registry.CostToAttack(bear, game.Bob) > 0);

        game.Game.Leave(game.Bob, LeaveReason.Conceded);

        Assert.Equal(0, registry.CostToAttack(bear, game.Bob));
        Assert.Empty(registry.Active);
    }

    // Lines 1 of Baird (vigilance) and of the two fliers, in a game.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BairdAttacksWithoutTapping(int seats)
    {
        using var game = Game(seats);
        var baird = Tax(game, game.Bob, Baird);
        game.Script(game.Bob).QueueAttackers(Plan(game.Alice, baird));

        await game.RunTurnAsync(game.Bob);

        Assert.False(baird.IsTapped);
        Assert.True(game.Alice.LifeTotal < 20);
    }

    [Theory]
    [InlineData(Archon, 2)]
    [InlineData(Archon, 4)]
    [InlineData(Muse, 2)]
    [InlineData(Muse, 4)]
    public void AFlierIsNotBlockedByACreatureWithoutReachOrFlying(string card, int seats)
    {
        using var game = Game(seats);
        var flier = Tax(game, game.Bob, card);
        var bear = Bears(game, game.Alice, 1)[0];

        Assert.False(BlockLegality.CanBlock(bear, flier, game.Services.Effects));
    }

    [Theory]
    [MemberData(nameof(EveryCardAtTwoAndFourSeats))]
    public async Task TheBotAttackingIntoTheTaxPaysForWhatItDeclares(string card, int seats)
    {
        using var game = Game(seats);
        Tax(game, game.Bob, card);
        game.Bob.SetLifeTotal(4);
        var bears = Bears(game, game.Alice, 3);
        var lands = Lands(game, game.Alice, Amounts[card] * 2);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1)));
        var declared = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        var paid = declared.Count(e => ReferenceEquals(e.DefendingPlayerOrPlaneswalker, game.Bob)) * Amounts[card];
        // The bot also plays the land it drew, so the tapped lands are counted over all of them.
        Assert.Equal(paid, game.Alice.Zones.Battlefield.CardsView.OfType<Land>().Count(land => land.IsTapped));
        if (seats == 2) Assert.True(declared.Count > 0, "two attackers are lethal and affordable");
    }

    // CR 508.1h — a forked game and its fork ask the same total of their own objects.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void AForkAsksItsOwnTax(int seats)
    {
        using var game = Game(seats);
        var prison = Tax(game, game.Bob, Prison);
        var bear = Bears(game, game.Alice, 1)[0];

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var forked = fork.State.CardMap[prison.InstanceId];
        var forkedBear = (Permanent)fork.State.CardMap[bear.InstanceId];
        var forkedBob = fork.Game.Players[1];
        var costs = fork.Game.Services.AttackRestrictions;
        Assert.Equal(2, costs.CostToAttack(forkedBear, forkedBob));

        fork.Game.Services.Zones.MoveCard(forked, ZoneType.Battlefield, ZoneType.Exile);

        Assert.Equal(0, costs.CostToAttack(forkedBear, forkedBob));
        Assert.Equal(2, game.Services.AttackRestrictions.CostToAttack(bear, game.Bob));
    }

    // CR 508.1g-h — a game saved while the cost is being asked replays to the same attack.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASaveWithTheCostPendingReplaysToTheSameAttack(int seats)
    {
        var table = Position();
        using var live = table.Facade;
        GameSnapshot? asked = null;
        table.Observe = prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand))) asked ??= live.SaveSnapshot();
        };
        await table.RunAsync(_ => null);
        Assert.Empty(table.Problems);
        Assert.Equal(18, table.Bob.LifeTotal);

        var prompts = Channel.CreateUnbounded<PromptDto>();
        var input = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(asked)))!;
        using var replay = await GameFacade.FromSnapshot(input, () => Position().Facade,
            host => host.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var pending = await Next();
        while (prompts.Reader.TryRead(out var later)) pending = later;
        Assert.Contains(nameof(ChooseYesNoCommand), pending.ExpectedKinds);
        await replay.SubmitAsync(new ChooseYesNoCommand(true) { PlayerId = pending.PlayerId }).WaitAsync(HangGuard.Bound);
        pending = await Next();
        if (pending.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
        {
            await replay.SubmitAsync(new ChooseManaCommand([]) { PlayerId = pending.PlayerId }).WaitAsync(HangGuard.Bound);
            await Next();
        }

        var bears = Assert.Single(replay.Alice.Zones.Battlefield.CardsView.OfType<Creature>(), c => c.Name == "Grizzly Bears");
        Assert.True(bears.IsTapped);
        Assert.Equal(2, replay.Alice.Zones.Battlefield.CardsView.OfType<Land>().Count(land => land.IsTapped));

        Task<PromptDto> Next() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        LiveTable Position()
        {
            var bob = new Seat(Battlefield: [Prison]);
            var alice = new Seat(Battlefield: ["Grizzly Bears", "Wastes", "Wastes"]);
            var position = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
            position.KeepOpeningHands = true;
            position.AttackAnswer = prompt => prompt.PlayerId == position.Facade.Alice.Id && position.Bob.LifeTotal == 20
                ? new DeclareAttackersCommand([new AttackerDeclarationDto(
                    position.In(position.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId, position.Bob.Id)])
                : null;
            return position;
        }
    }

    // ── The board ────────────────────────────────────────────────────────

    private static TestGame Game(int seats)
    {
        TestSeat Seat() => new(Deck: ScenarioKit.Library);
        return seats == 2 ? new TestGame(Seat(), Seat()) : new TestGame(Seat(), Seat(), Seat(), dave: Seat());
    }

    // The tax under its player, with what its count counts.
    private static Permanent Tax(TestGame game, Player owner, string card)
    {
        var tax = (Permanent)game.Place(owner, card);
        if (card == Sphere) game.Place(owner, "Glorious Anthem");
        if (card == Restraint)
        {
            game.Place(owner, "Forest");
            game.Place(owner, "Island");
        }
        return tax;
    }

    private static Permanent[] Bears(TestGame game, Player owner, int count) =>
        [.. Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(owner, "Grizzly Bears"))];

    private static Permanent[] Lands(TestGame game, Player owner, int count) =>
        [.. Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(owner, "Wastes"))];

    private static CombatPlan Plan(object defender, params Permanent[] attackers) =>
        new([.. attackers.Select(a => new AttackerDeclaration(a, defender))]);

    private static AttackRequest Request(TestGame game, Player active) => new(active,
        CombatDeclarationRules.EligibleAttackers(active, game.Players, game.Services.Effects), game.Players,
        game.Services.Effects, game.Services.AttackRestrictions);

    private static int Cost(AttackRequest request, Permanent attacker, object defender) =>
        request.CostOf(Plan(defender, attacker))?.TotalValue ?? 0;
}
