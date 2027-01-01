using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Tokens;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Rule 401.4: cards an instruction puts on the bottom (or back on top) "in any order" are ordered by their player.
/// One row for each card, at two and four seats, in a real game: the order the player chooses is the library's order.
/// The guard <c>AnyOrderGuardTests</c> requires a row for every playable card that prints "in any order".
/// </summary>
[Trait("NotAGuard", "plays named cards")]
[OwnCardRows("each card asks for an order and the resulting library follows the answer")]
public sealed class AnyOrderInAGameTests
{
    public enum How { Enters, Cast, Activates, Charge, ReplacesDraw, TargetsSource, CastsAnother, SacrificesFood, HitsPlayer,
        CastKicked }

    /// <param name="Top">The cards on top of the library, top first.</param>
    /// <param name="Pick">The cards taken from the looked-at ones.</param>
    /// <param name="Ordered">How many cards the player is asked to order.</param>
    /// <param name="OnTop">The cards go back on top rather than on the bottom.</param>
    /// <param name="Drawn">How many of the ordered cards are subsequently drawn.</param>
    /// <param name="AcceptOptional">Whether the scripted seat accepts optional instructions.</param>
    /// <param name="DeclinePick">Decline the card so a two-card prefix still needs to be ordered.</param>
    public sealed record Row(How How, string[] Top, string[] Pick, int Ordered, bool OnTop = false,
        int Drawn = 0, bool AcceptOptional = true, bool DeclinePick = false);

    private static readonly string[] Five = ["Shock", "Forest", "Island", "Swamp", "Plains"];

    private static Dictionary<string, Row> EarlierRows() => new()
    {
        ["Abundance"] = new(How.ReplacesDraw, ["Shock", "Elvish Mystic", "Forest"], [], 2),
        ["Ancient Stirrings"] = new(How.Cast, ["Sol Ring", "Shock", "Forest", "Island", "Swamp"], ["Sol Ring"], 4),
        ["Anticipate"] = new(How.Cast, ["Shock", "Forest", "Island"], ["Shock"], 2),
        ["Architects of Will"] = new(How.Enters, ["Shock", "Forest", "Island"], [], 3, OnTop: true),
        ["Augur of Bolas"] = new(How.Enters, ["Shock", "Forest", "Island"], ["Shock"], 2),
        ["Blood Price"] = new(How.Cast, ["Shock", "Forest", "Island", "Swamp"], ["Shock", "Forest"], 2),
        ["Collected Company"] = new(How.Cast, ["Elvish Mystic", "Shock", "Forest", "Island", "Swamp", "Plains"],
            ["Elvish Mystic"], 5),
        ["Dig Through Time"] = new(How.Cast, ["Shock", "Forest", "Island", "Swamp", "Plains", "Opt", "Mountain"],
            ["Shock", "Forest"], 5),
        ["Dragonlord Ojutai"] = new(How.HitsPlayer, ["Swamp", "Shock", "Forest", "Island"], ["Shock"], 2),
        ["Experimental Augury"] = new(How.Cast, ["Shock", "Forest", "Island"], ["Shock"], 2),
        ["Glint-Nest Crane"] = new(How.Enters, ["Sol Ring", "Shock", "Forest", "Island"], ["Sol Ring"], 3),
        ["Goblin Charbelcher"] = new(How.Activates, ["Shock", "Elvish Mystic", "Forest"], [], 3),
        ["Goblin Ringleader"] = new(How.Enters, ["Goblin Piker", "Shock", "Forest", "Island"], [], 3),
        ["Halimar Depths"] = new(How.Enters, ["Shock", "Forest", "Island"], [], 3, OnTop: true),
        ["Impulse"] = new(How.Cast, ["Shock", "Forest", "Island", "Swamp"], ["Shock"], 3),
        ["Index"] = new(How.Cast, Five, [], 5, OnTop: true),
        ["Lone Revenant"] = new(How.HitsPlayer, ["Mountain", "Shock", "Forest", "Island", "Swamp"], ["Shock"], 3),
        ["Machinate"] = new(How.Cast, ["Shock", "Forest", "Island"], ["Shock"], 2),
        ["Nessian Game Warden"] = new(How.Enters, ["Grizzly Bears", "Shock", "Island"], ["Grizzly Bears"], 2),
        ["Omen"] = new(How.Cast, ["Shock", "Forest", "Island"], [], 3, OnTop: true, Drawn: 1, AcceptOptional: false),
        ["Peer Through Depths"] = new(How.Cast, Five, ["Shock"], 4),
        ["Ponder"] = new(How.Cast, ["Shock", "Forest", "Island"], [], 3, OnTop: true, Drawn: 1, AcceptOptional: false),
        ["Prophetic Bolt"] = new(How.Cast, ["Shock", "Forest", "Island", "Swamp"], ["Shock"], 3),
        ["Raven Familiar"] = new(How.Enters, ["Shock", "Forest", "Island"], ["Shock"], 2),
        ["Recross the Paths"] = new(How.Cast, ["Shock", "Elvish Mystic", "Forest"], [], 2),
        ["Stock Up"] = new(How.Cast, Five, ["Shock", "Forest"], 3),
        ["Tezzeret, Agent of Bolas"] = new(How.Activates, ["Sol Ring", "Shock", "Forest", "Island", "Swamp"], ["Sol Ring"], 4),
        ["Thieves' Fortune"] = new(How.Cast, ["Shock", "Forest", "Island", "Swamp"], ["Shock"], 3),
        ["Vineshaper Prodigy"] = new(How.CastKicked, ["Shock", "Forest", "Island"], ["Shock"], 2),
        ["Vivien, Champion of the Wilds"] = new(How.Charge, ["Shock", "Forest", "Island"], ["Shock"], 2),
        ["Worldly Counsel"] = new(How.Cast, ["Shock", "Forest", "Island"], ["Shock"], 2),
    };

    internal static readonly Dictionary<string, Row> Rows = AllRows();

    private static Dictionary<string, Row> AllRows()
    {
        var rows = EarlierRows();
        foreach (var card in EmbeddedCardRepository.Shared.SearchWithRules())
        {
            if (rows.ContainsKey(card.Name) || card.OracleText is not { } oracle
                || !oracle.Contains("in any order", StringComparison.Ordinal)) continue;
            foreach (var line in oracle.Split('\n'))
            {
                var look = TopTakeObserver.Match(line);
                if (!look.Success || look.Groups["order"].Value != "any order"
                    || TopTakeObserver.Witnesses(look.Value) is not [var pick, ..]) continue;
                var head = line[..look.Index];
                How? how = head switch
                {
                    "" => How.Cast,
                    _ when head.Contains("if you do", StringComparison.OrdinalIgnoreCase)
                        && head.StartsWith("Whenever you sacrifice a Food,", StringComparison.Ordinal) => How.SacrificesFood,
                    _ when head.Contains("spell that targets this", StringComparison.Ordinal) => How.TargetsSource,
                    _ when head.Contains("cast or copy an instant or sorcery spell", StringComparison.Ordinal) => How.CastsAnother,
                    _ when head.EndsWith("enters, ", StringComparison.Ordinal) => How.Enters,
                    _ when head.EndsWith(": ", StringComparison.Ordinal) => How.Activates,
                    _ => null,
                };
                if (how is not { } host) continue;
                var count = TopTakeObserver.Count(look);
                var top = new[] { pick }.Concat(Enumerable.Repeat("Forest", count - 1)).ToArray();
                rows.Add(card.Name, count == 2 ? new(host, top, [], count, DeclinePick: true) : new(host, top, [pick], count - 1));
                break;
            }
        }

        return rows;
    }

    internal static IReadOnlySet<string> PrivateTopOrderCards { get; } = EmbeddedCardRepository.Shared.SearchWithRules()
        .Where(card => card.OracleText?.Split('\n').Any(OrdersPrivateTop) == true)
        .Select(card => card.Name).ToHashSet(StringComparer.Ordinal);

    private static bool OrdersPrivateTop(string line)
    {
        var start = line.IndexOf("look at the top ", StringComparison.OrdinalIgnoreCase);
        return start >= 0 && TopOrderObserver.Reads(line[start..])
            && (line.Contains("put them back in any order", StringComparison.OrdinalIgnoreCase)
                || line.Contains("the rest on top of", StringComparison.OrdinalIgnoreCase)
                    && line.EndsWith("library in any order.", StringComparison.OrdinalIgnoreCase));
    }

    public static TheoryData<string, int> PrivateTopOrders()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in PrivateTopOrderCards.Except(Rows.Keys).Order(StringComparer.Ordinal))
        {
            data.Add(name, 2);
            data.Add(name, 4);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(PrivateTopOrders))]
    public async Task ThePrivateTopOrderIsAskedAndFollowsTheAnswer(string card, int seats)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(card)!.OracleText!.TrimEnd('.');
        if (TopOrderJoinedSpells.Reads(printed))
        {
            await TopOrderJoinedSpells.Play(card, printed, seats);
            return;
        }
        if (seats == 4) await WholeCards.WholeCards.PlayAtFourSeats(card);
        else await WholeCards.WholeCards.Play(card);
    }

    public static TheoryData<string, int> Cards()
    {
        var data = new TheoryData<string, int>();
        foreach (var card in Rows.Keys)
        {
            data.Add(card, 2);
            data.Add(card, 4);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task TheCardsAreOrderedByTheirPlayer(string card, int seats)
    {
        var row = Rows[card];
        using var game = Table(row.Top.Concat(Enumerable.Repeat("Mountain", 20)).ToArray(), seats);
        var script = game.Script(game.Alice);
        if (row.DeclinePick) script.QueueLibraryPick(_ => null);
        if (card == "Collected Company" || row.Pick.Length > 1)
            script.QueueChoice(found => found.OfType<ICard>().Where(card => row.Pick.Contains(card.Name)).ToArray());
        else
            foreach (var name in row.Pick)
                script.QueueLibraryPick(found => found.FirstOrDefault(c => c.Name == name));
        var below = game.Alice.Zones.Library.CardsView.Skip(row.Ordered).ToArray();
        List<ICard>? offered = null;
        // The order is the choice whose candidates are cards, more than one; a clash asks other things.
        Func<IReadOnlyList<object>, IReadOnlyList<object>> order = null!;
        order = cards =>
        {
            if (cards.Count < 2 || cards[0] is not ICard)
            {
                script.QueueChoice(order);
                return [.. cards.Take(1)];
            }
            offered = cards.Cast<ICard>().ToList();
            return [.. cards.Reverse()];
        };
        script.QueueChoice(order);

        await UseAsync(game, card, row.How, row.AcceptOptional);

        offered.Should().NotBeNull($"{card} asks its player to order the cards");
        offered.Should().HaveCount(row.Ordered);
        var chosen = offered!.AsEnumerable().Reverse().ToArray();
        var library = game.Alice.Zones.Library.CardsView;
        if (row.OnTop)
        {
            library.Should().Equal(chosen.Skip(row.Drawn).Concat(below), "the rest of the library follows the chosen order");
            if (row.Drawn > 0)
                game.Alice.Zones.Hand.CardsView.Should().Equal(chosen.Take(row.Drawn), "the draw follows the order");
        }
        else
        {
            library.TakeLast(row.Ordered).Should().Equal(chosen, "the bottom cards follow the chosen order");
        }
    }

    /// <summary>One card left to place: there is no order to choose.</summary>
    [Theory]
    [InlineData("Anticipate", new[] { "Shock", "Forest" })]
    [InlineData("Anticipate", new[] { "Shock" })]
    [InlineData("Stock Up", new[] { "Shock", "Forest", "Island" })]
    [InlineData("Goblin Ringleader", new[] { "Goblin Piker", "Shock" })]
    [InlineData("Collected Company", new[] { "Elvish Mystic", "Shock" })]
    [InlineData("Ancient Stirrings", new[] { "Sol Ring", "Shock" })]
    public async Task OneCardOrNoneLeft_AsksNoOrder(string card, string[] whole)
    {
        var row = Rows[card];
        using var game = Table(whole, 2);
        var script = game.Script(game.Alice);
        if (card == "Collected Company" || row.Pick.Length > 1 && whole.Length > row.Pick.Length)
            script.QueueChoice(found => found.OfType<ICard>().Where(card => row.Pick.Contains(card.Name)).ToArray());
        else
            foreach (var name in row.Pick)
                script.QueueLibraryPick(found => found.FirstOrDefault(c => c.Name == name));
        var asked = false;
        script.QueueChoice(cards => { asked = true; return cards; });

        await UseAsync(game, card, row.How);

        asked.Should().BeFalse();
        game.Alice.HasLost.Should().BeFalse("looking at more cards than there are draws nothing");
    }

    /// <summary>CR 608.2d: "you may reveal" can be declined; all of the cards are then ordered.</summary>
    [Theory]
    [InlineData("Ancient Stirrings")]
    [InlineData("Peer Through Depths")]
    public async Task TheMay_CanBeDeclined(string card)
    {
        var row = Rows[card];
        using var game = Table(row.Top.Concat(Enumerable.Repeat("Mountain", 20)).ToArray(), 2);
        var script = game.Script(game.Alice);
        script.QueueLibraryPick(_ => null);
        List<ICard>? offered = null;
        script.QueueChoice(cards => { offered = cards.Cast<ICard>().ToList(); return cards; });

        await UseAsync(game, card, row.How);

        offered.Should().HaveCount(5);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    /// <summary>A short library gives what it has, and what is left is still ordered.</summary>
    [Fact]
    public async Task AShortLibrary_OrdersWhatIsLeft()
    {
        using var game = Table(["Shock", "Forest", "Island"], 2);
        var script = game.Script(game.Alice);
        List<ICard>? offered = null;
        script.QueueChoice(cards => { offered = cards.Cast<ICard>().ToList(); return [.. cards.Reverse()]; });

        await UseAsync(game, "Collected Company", How.Cast);

        offered.Should().HaveCount(3);
        game.Alice.Zones.Library.GetCards().Should().Equal(offered!.AsEnumerable().Reverse());
    }

    /// <summary>The bot answers every question the card asks, and the resolution finishes.</summary>
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task TheBotAnswers(string card, int seats)
    {
        var row = Rows[card];
        using var game = Table(row.Top.Concat(Enumerable.Repeat("Mountain", 20)).ToArray(), seats);
        game.SetAgent(game.Alice, new HeuristicBotAgent());
        var before = game.Alice.Zones.Library.GetCards().Count();

        await UseAsync(game, card, row.How);

        game.Alice.Zones.Library.GetCards().Count().Should().BeLessThanOrEqualTo(before);
        game.Services.Stack.Count.Should().Be(0);
    }

    private static TestGame Table(string[] library, int seats)
    {
        var game = new TestGame(alice: new(Deck: library), bob: new(), carol: seats > 2 ? new() : null,
            dave: seats > 3 ? new() : null);
        foreach (var player in game.Players)
            game.AddMana(player, "{W}{W}{W}{W}{U}{U}{U}{U}{B}{B}{B}{B}{R}{R}{R}{R}{G}{G}{G}{G}{C}{C}{C}{C}{C}{C}{C}{C}");
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Plains");
        return game;
    }

    private static async Task UseAsync(TestGame game, string name, How how, bool acceptOptional = true)
    {
        var alice = game.Alice;
        var script = game.Script(alice);
        for (var i = 0; i < 10; i++) script.QueueYesNo(acceptOptional);
        script.OtherTargets = request =>
            [.. request.CandidatesIn(game.Context(alice)).Take(Math.Max(request.MinTargets, 1))];
        switch (how)
        {
            case How.Enters:
                if (name == "Nessian Game Warden")
                    for (var i = 0; i < 3; i++) game.Place(alice, "Forest");
                await game.EnterAsync(alice, name);
                break;
            case How.Cast:
                if (name == "Recross the Paths") game.Place(game.Bob, "Mountain", ZoneType.Library);
                if (name == "Machinate")
                    for (var i = 0; i < 3; i++) game.Place(alice, "Sol Ring");
                if (name == "Worldly Counsel")
                    foreach (var land in new[] { "Island", "Swamp" }) game.Place(alice, land);
                (await game.CastAsync(alice, game.Place(alice, name, ZoneType.Hand))).Should().BeTrue();
                break;
            case How.CastKicked:
                var kicked = game.Place(alice, name, ZoneType.Hand);
                game.AddMana(alice, "GGUU");
                (await game.ActAsync(alice, new PriorityAction.CastSpell(kicked, [],
                    AdditionalCosts: [PrintedCastCosts.Kicker(kicked)!]))).Should().BeTrue();
                break;
            case How.HitsPlayer:
                var attacker = (Permanent)game.Place(alice, name);
                attacker.ClearSummoningSickness();
                script.QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
                await game.RunTurnAsync(alice);
                return;
            case How.ReplacesDraw:
                await DrawReplacementInAGameTests.CastThenRevealForDraw(game, name);
                return;
            case How.TargetsSource:
                var target = game.Place(alice, name);
                await ScenarioKit.Cast(game, alice, "Giant Growth", "G", target);
                break;
            case How.CastsAnother:
                game.Place(alice, name);
                await ScenarioKit.Cast(game, alice, "Shock", "R", game.Bob);
                break;
            case How.SacrificesFood:
                game.Place(alice, name);
                var food = game.Place(alice, TokenFactory.CreateFood(alice), ZoneType.Battlefield);
                Assert.True(await game.ActivateAsync(alice, Assert.Single(food.Abilities.OfType<IActivatedAbility>())));
                break;
            default:
                var source = (Permanent)game.Place(alice, name);
                source.ClearSummoningSickness();
                var loyalty = source.Abilities.OfType<LoyaltyAbility>()
                    .FirstOrDefault(a => how == How.Charge ? a.LoyaltyChange < 0 : a.LoyaltyChange > 0);
                if (loyalty is not null)
                    (await game.ActAsync(alice, new PriorityAction.ActivateLoyaltyAbility(loyalty, []))).Should().BeTrue();
                else
                    (await game.ActivateAsync(alice, source.Abilities.OfType<IActivatedAbility>().First(a => a is not IManaAbility)))
                        .Should().BeTrue();
                break;
        }
        await game.ResolveAsync();
    }
}
