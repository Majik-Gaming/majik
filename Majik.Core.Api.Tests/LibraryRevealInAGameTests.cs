using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.Core.Api.Tests.WholeCards;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Rules 701.20a, 701.23b, 701.23d: a card a player takes from their library because the text says "reveal" is shown
/// to every player while it is still in the library, and the player chooses it. One row for each card, at two and at
/// four seats, in a real game.
/// </summary>
[Trait("NotAGuard", "plays named cards; the pool is only asked whether the refused ones are playable")]
[OwnCardRows("a card taken from the library is revealed while it is still there")]
public sealed class LibraryRevealInAGameTests
{
    private const string Mana = "{W}{W}{W}{W}{U}{U}{U}{U}{B}{B}{B}{B}{R}{R}{R}{R}{G}{G}{G}{G}{C}{C}{C}{C}{C}{C}{C}{C}";

    public enum How { Enters, Cast, CommanderCast, Activates, Cycles, Dies, SecondChapter, CastsBig, IsCastAt, Attacks, ReplacesDraw, SacrificesFood, Untaps, Upkeep, EnchantedCreatureDies }

    // How the card is used, the cards put on top of its player's library, the cards it must reveal and where they go.
    public sealed record Row(How How, string[] Top, string[] Reveals, ZoneType To, string[]? Moved = null);

    private static Row Search(How how, params string[] found) => new(how, found, found, ZoneType.Hand);

    private static readonly Dictionary<string, Row> Rows = new()
    {
        ["Asmoranomardicadaistinaculdacar"] = Search(How.Enters, "The Underworld Cookbook"),
        ["Astrid Peth"] = new(How.SacrificesFood, ["Forest"], ["Forest"], ZoneType.Hand),
        ["Borderland Ranger"] = Search(How.Enters, "Forest"),
        ["Bushwhack"] = Search(How.Cast, "Forest"),
        ["Dimir House Guard"] = Search(How.Cycles, "Hill Giant"),
        ["Eladamri's Call"] = Search(How.Cast, "Grizzly Bears"),
        ["Fabricate"] = Search(How.Cast, "Sol Ring"),
        ["Fauna Shaman"] = Search(How.Activates, "Grizzly Bears"),
        ["Goblin Matron"] = Search(How.Enters, "Goblin Piker"),
        ["Heliod's Pilgrim"] = Search(How.Enters, "Pacifism"),
        // Its second line draws a card first, off the top.
        ["Horizon Spellbomb"] = new(How.Activates, ["Shock", "Forest"], ["Forest"], ZoneType.Hand),
        ["Imperial Recruiter"] = Search(How.Enters, "Grizzly Bears"),
        ["Infectious Bloodlust"] = Search(How.EnchantedCreatureDies, "Infectious Bloodlust"),
        ["Inventors' Fair"] = Search(How.Activates, "Sol Ring"),
        ["Janice Rand, Essential Aide"] = new(How.CommanderCast, ["Grizzly Bears", "Forest", "Island"],
            ["Grizzly Bears", "Forest"], ZoneType.Battlefield, ["Forest"]),
        // Draw the Shock on the way to combat. The Warmonger reaches the sixth card, with another Dragon just past it.
        ["Kolaghan Warmonger"] = new(How.Attacks, ["Shock", "Forest", "Island", "Mountain", "Swamp", "Grizzly Bears",
            "Shivan Dragon", "Dragon Whelp"], ["Shivan Dragon"], ZoneType.Hand),
        ["Krosan Tusker"] = Search(How.Cycles, "Forest"),
        ["Land Tax"] = Search(How.Upkeep, "Forest", "Plains", "Island"),
        ["Pain Seer"] = Search(How.Untaps, "Grizzly Bears"),
        ["Pilgrim's Eye"] = Search(How.Enters, "Forest"),
        ["Radioactive Spider"] = Search(How.Activates, "Masked Meower"),
        ["Ranger of Eos"] = Search(How.Enters, "Elvish Mystic", "Llanowar Elves"),
        ["Ranger-Captain of Eos"] = Search(How.Enters, "Elvish Mystic"),
        ["Recruiter of the Guard"] = Search(How.Enters, "Elvish Mystic"),
        ["Spinewoods Armadillo"] = Search(How.Cycles, "Forest"),
        ["Steelshaper Apprentice"] = Search(How.Activates, "Bonesplitter"),
        ["Steelshaper's Gift"] = Search(How.Cast, "Bonesplitter"),
        ["Stoneforge Mystic"] = Search(How.Enters, "Bonesplitter"),
        ["Summoner's Pact"] = Search(How.Cast, "Grizzly Bears"),
        ["Thalia's Lancers"] = Search(How.Enters, "Isamaru, Hound of Konda"),
        ["Tribute Mage"] = Search(How.Enters, "Mind Stone"),
        ["Trinket Mage"] = Search(How.Enters, "Sol Ring"),
        ["Vibrance"] = Search(How.Cast, "Forest"),
        ["Yavimaya Elder"] = Search(How.Dies, "Forest", "Plains"),
        ["Brightglass Gearhulk"] = Search(How.Enters, "Sol Ring", "Elvish Mystic"),
        ["Boggart Harbinger"] = new(How.Enters, ["Goblin Piker"], ["Goblin Piker"], ZoneType.Library),
        ["Conduit of Ruin"] = new(How.Cast, ["Ulamog's Crusher"], ["Ulamog's Crusher"], ZoneType.Library),
        ["Loyal Tutor"] = new(How.Cast, ["Jace Beleren"], ["Jace Beleren"], ZoneType.Library),
        ["Sterling Grove"] = new(How.Activates, ["Pacifism"], ["Pacifism"], ZoneType.Library),
        ["Augur of Bolas"] = Search(How.Enters, "Lightning Bolt"),
        ["Peer Through Depths"] = Search(How.Cast, "Lightning Bolt"),
        ["Glint-Nest Crane"] = Search(How.Enters, "Sol Ring"),
        // X counts Forests, and no scripted table has one.
        ["Nessian Game Warden"] = Search(How.Enters, "Grizzly Bears"),
        ["Lupinflower Village"] = Search(How.Activates, "Suntail Hawk"),
        ["Monumental Henge"] = Search(How.Activates, "Isamaru, Hound of Konda"),
        ["Recruitment Officer"] = Search(How.Activates, "Grizzly Bears"),
        ["Thundertrap Trainer"] = Search(How.Enters, "Lightning Bolt"),
        ["Vivien Reid"] = Search(How.Activates, "Grizzly Bears"),
        ["Pieces of the Puzzle"] = new(How.Cast, ["Lightning Bolt", "Shock", "Forest", "Island", "Swamp"],
            ["Lightning Bolt", "Shock", "Forest", "Island", "Swamp"], ZoneType.Graveyard, ["Forest", "Island", "Swamp"]),
        ["Atraxa, Grand Unifier"] = new(How.Enters, TenForests, TenForests, ZoneType.Hand, ["Forest"]),
        ["Abundance"] = new(How.ReplacesDraw, ["Grizzly Bears", "Forest"], ["Grizzly Bears", "Forest"], ZoneType.Hand, ["Forest"]),
        ["Abundant Harvest"] = new(How.Cast, ["Grizzly Bears", "Forest"], ["Grizzly Bears", "Forest"], ZoneType.Hand, ["Forest"]),
        ["Pavel Chekov, First Posting"] = new(How.ReplacesDraw, ["Grizzly Bears", "Forest"], ["Grizzly Bears", "Forest"], ZoneType.Hand, ["Forest"]),
        ["Wrenn and Seven"] = new(How.Activates, ["Forest", "Shock", "Island", "Swamp"], ["Forest", "Shock", "Island", "Swamp"],
            ZoneType.Hand, ["Forest", "Island", "Swamp"]),
        ["Goblin Charbelcher"] = new(How.Activates, ["Shock", "Forest"], ["Shock", "Forest"], ZoneType.Library, []),
        ["Recross the Paths"] = new(How.Cast, ["Shock", "Forest"], ["Shock", "Forest"], ZoneType.Battlefield, ["Forest"]),
        ["Orb of Dragonkind"] = Search(How.Activates, "Shivan Dragon"),
        ["Narset, Parter of Veils"] = Search(How.Activates, "Lightning Bolt"),
        ["Tezzeret, Agent of Bolas"] = Search(How.Activates, "Sol Ring"),
        ["Scrying Sheets"] = Search(How.Activates, "Snow-Covered Forest"),
        ["Sanctum of Ugin"] = Search(How.CastsBig, "Ulamog's Crusher"),
        ["The Huntsman's Redemption"] = Search(How.SecondChapter, "Grizzly Bears"),
        ["Gifts Ungiven"] = new(How.Cast, ["Shock", "Forest"], ["Shock", "Forest"], ZoneType.Graveyard),
        ["Genesis Wave"] = new(How.Cast, ["Grizzly Bears"], ["Grizzly Bears"], ZoneType.Battlefield),
        ["Indomitable Creativity"] = new(How.Cast, ["Ornithopter"], ["Ornithopter"], ZoneType.Battlefield),
        ["Counterbalance"] = new(How.IsCastAt, ["Shock"], ["Shock"], ZoneType.Library),
    };

    internal static bool Proves(string card) => Rows.ContainsKey(card)
        || Families.QualifiedSearchInAGameTests.ProvesLibraryReveal(card)
        || Families.TopTakeObserver.ProvesLibraryReveal(card)
        || Families.LookAssignmentsObserver.ProvesLibraryReveal(card);

    private static string[] TenForests => Enumerable.Repeat("Forest", 10).ToArray();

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
    public async Task ACardTakenFromTheLibrary_IsRevealedFirst(string card, int seats)
    {
        var row = Rows[card];
        using var game = Table(row.Top, seats, card == "Vibrance" ? "{G}{G}{G}{G}{G}{G}{G}{G}" : Mana,
            commander: row.How == How.CommanderCast ? card : null);
        foreach (var name in row.Reveals)
            game.Script(game.Alice).QueueLibraryPick(found => found.FirstOrDefault(c => c.Name == name));
        var shown = new List<(ICard Card, ZoneType At)>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(e =>
        {
            if (e.From == ZoneType.Library && e.Viewers is null) shown.Add((e.Card, e.Card.Zone));
        });

        await UseAsync(game, card, row.How);

        shown.Select(s => s.Card.Name).Should().Contain(row.Reveals, "the selected cards are shown to everyone");
        shown.Should().OnlyContain(s => s.At == ZoneType.Library, "a card is revealed while it is still in the library");
        if (row.How == How.Attacks)
        {
            var look = Assert.Single(game.Script(game.Alice).LibraryPicksSeen);
            Assert.Equal(row.Reveals, look.Candidates.Select(c => c.Name));
            Assert.Equal(row.Reveals, shown.Select(s => s.Card.Name));
        }
        foreach (var name in (row.Moved ?? row.Reveals).Distinct())
            game.Alice.Zones.GetZone(row.To).GetCards().Should().Contain(c => c.Name == name, $"{card} moves {name}");
    }

    /// <summary>Rule 701.23b: a player searching for a card with a stated quality may find nothing.</summary>
    [Theory]
    [InlineData("Heliod's Pilgrim")]
    [InlineData("Ranger-Captain of Eos")]
    [InlineData("Stoneforge Mystic")]
    [InlineData("Thalia's Lancers")]
    [InlineData("Tribute Mage")]
    [InlineData("Trinket Mage")]
    [InlineData("Goblin Matron")]
    [InlineData("Land Tax")]
    public async Task ASearch_ThatFindsNothing_RevealsNothing_AndAsks(string card)
    {
        var row = Rows[card];
        using var game = Table(row.Top, 2, Mana);
        game.Script(game.Alice).QueueLibraryPick(_ => null);
        var shown = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();

        await UseAsync(game, card, row.How);

        game.Script(game.Alice).LibraryPicksSeen.Should().NotBeEmpty("the player is asked");
        shown.Should().BeEmpty();
        game.Alice.Zones.Library.GetCards().Should().Contain(c => c.Name == row.Top[0]);
        // CR 701.23b, 701.24a: the search happened, so the library is shuffled all the same.
        shuffles.Should().ContainSingle();
    }

    /// <summary>Wrong beyond the reveal, so no deck may play them until the rest is built.</summary>
    [Theory]
    [InlineData("Karn, Scion of Urza")]
    [InlineData("Knight-Errant of Eos")]
    [InlineData("Lonis, Cryptozoologist")]
    public void ACardStillWrong_IsNotPlayable(string card) =>
        EmbeddedCardRepository.Shared.SearchWithRules(q: card, limit: 5)
            .Should().NotContain(row => row.Name == card);

    private static TestGame Table(string[] top, int seats, string mana, string? commander = null)
    {
        var library = top.Concat(Enumerable.Repeat("Mountain", 20)).ToArray();
        var format = commander is null ? GameFormat.Modern : GameFormat.Commander;
        var opponent = new TestSeat(Commanders: commander is null ? null : ["Isamaru, Hound of Konda"]);
        var game = new TestGame(alice: new(Deck: library, Commanders: commander is null ? null : [commander]),
            bob: opponent, carol: seats > 2 ? opponent : null, dave: seats > 3 ? opponent : null, format: format);
        // Vibrance's search needs {G}{G} spent on it.
        foreach (var player in game.Players) game.AddMana(player, mana);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Plains");
        return game;
    }

    private static async Task UseAsync(TestGame game, string name, How how)
    {
        var alice = game.Alice;
        var script = game.Script(alice);
        for (var i = 0; i < 20; i++) script.QueueYesNo(true);
        script.OtherMode = 0;
        script.OtherTargets = request =>
            [.. request.CandidatesIn(game.Context(alice)).Take(Math.Max(request.MinTargets, 1))];
        switch (how)
        {
            case How.Enters:
                if (name == "Nessian Game Warden") game.Place(alice, "Forest");
                await game.EnterAsync(alice, name);
                break;
            case How.Cast:
                if (name == "Recross the Paths") game.Place(game.Bob, "Mountain", ZoneType.Library);
                object[] targets = name == "Indomitable Creativity" ? [game.Place(alice, "Sol Ring")] : [];
                if (name is "Genesis Wave" or "Indomitable Creativity") script.QueueX(targets.Length == 0 ? 3 : 1);
                (await game.CastAsync(alice, game.Place(alice, name, ZoneType.Hand), targets)).Should().BeTrue();
                break;
            case How.CommanderCast:
                (await game.CastAsync(alice, Assert.Single(game.CommandersOf(alice)))).Should().BeTrue();
                break;
            case How.Activates:
                // {S} is paid with mana from a snow source (Rule 107.4h).
                if (name == "Scrying Sheets") game.Place(alice, "Snow-Covered Island");
                var source = game.Place(alice, name);
                (source as Permanent)?.ClearSummoningSickness();
                if (name == "Fauna Shaman") game.Place(alice, "Grizzly Bears", ZoneType.Hand);
                if (name == "Inventors' Fair")
                    for (var i = 0; i < 3; i++) game.Place(alice, "Ornithopter");
                var loyalty = source.Abilities.OfType<LoyaltyAbility>().OrderByDescending(a => a.LoyaltyChange > 0).FirstOrDefault();
                if (loyalty is { } plus)
                    (await game.ActAsync(alice, new PriorityAction.ActivateLoyaltyAbility(plus, []))).Should().BeTrue();
                else
                    (await game.ActivateAsync(alice, source.Abilities.OfType<IActivatedAbility>().First(a => a is not IManaAbility)))
                        .Should().BeTrue();
                break;
            case How.Untaps:
                var seer = (Permanent)game.Place(alice, name);
                using (game.Game.EnterScope())
                {
                    Fx.Tap(seer, alice).Should().BeTrue();
                    Fx.Untap(seer).Should().BeTrue();
                }

                break;
            case How.SecondChapter:
                script.QueueFromBattlefield(found => found[0]);
                var saga = (Permanent)await game.EnterAsync(alice, name);
                await game.ResolveAsync();
                await saga.SagaState!.PutLoreAndResolveAsync();
                break;
            case How.CastsBig:
                await game.EnterAsync(alice, name);
                (await game.CastAsync(alice, game.Place(alice, "Ulamog's Crusher", ZoneType.Hand))).Should().BeTrue();
                break;
            case How.IsCastAt:
                await game.EnterAsync(alice, name);
                (await game.CastAsync(game.Bob, game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand), alice)).Should().BeTrue();
                break;
            case How.Cycles:
                var held = game.Place(alice, name, ZoneType.Hand);
                (await game.ActivateAsync(alice, held.Abilities.OfType<ActivatedAbility>()
                    .Single(a => ActivationZone.WorksFrom(a, ZoneType.Hand))))
                    .Should().BeTrue();
                break;
            case How.Upkeep:
                // Its trigger asks for an opponent with more lands than the one Plains (CR 603.4).
                game.Place(alice, name);
                game.Place(game.Bob, "Mountain");
                game.Place(game.Bob, "Mountain");
                game.SetTurn(alice, StepStateType.Untap, 2);
                await game.BeginStepAsync(StepStateType.Upkeep);
                break;
            case How.EnchantedCreatureDies:
                var host = game.Place(game.Bob, "Grizzly Bears");
                var aura = game.Place(alice, name, ZoneType.Hand);
                (await game.CastAsync(alice, aura, host)).Should().BeTrue();
                await game.ResolveAsync();
                aura.Zone.Should().Be(ZoneType.Battlefield);
                game.Leave(host, ZoneType.Graveyard);
                break;
            case How.Dies:
                game.Leave(game.Place(alice, name), ZoneType.Graveyard);
                break;
            case How.Attacks:
                var attacker = (Permanent)game.Place(alice, name);
                attacker.ClearSummoningSickness();
                script.QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
                await game.RunTurnAsync(alice);
                break;
            case How.ReplacesDraw:
                await DrawReplacementInAGameTests.CastThenRevealForDraw(game, name);
                return;
            case How.SacrificesFood:
                await game.EnterAsync(alice, name);
                await game.ResolveAsync();
                var food = Assert.Single(alice.Zones.Battlefield.GetCards().OfType<Permanent>(),
                    permanent => permanent.Subtypes.Contains(CardSubtype.Food));
                (await game.ActivateAsync(alice, Assert.Single(food.Abilities.OfType<IActivatedAbility>()))).Should().BeTrue();
                break;
        }
        await game.ResolveAsync();
    }
}
