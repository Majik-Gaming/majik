using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 118.9 / 601.2b / 601.2h — every card with a printed alternative cost,
/// cast for it in a real game: not offered without what it takes, offered with
/// it, paid as the spell is cast with no mana, and resolved.
/// </summary>
[PlaysFamily(AlternativeCastPriceFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class AlternativeCastPriceInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    private static readonly WholeLineFamily Family = new AlternativeCastPriceFamily();

    public static bool Selects(CardEntity row) => PriceOf(row.Name) is not null;

    public static TheoryData<string> Cards() => Family.Cards();
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => new AlternativeCastPriceInAGameTests().PlaysThePrintedPrice(name));

    private static PrintedAlternativeCostSpec? PriceOf(string name) =>
        NamedCardFactory.DeclaredDefinitionOf(name)?.Faces[0].Abilities
            .OfType<AlternativeCastPriceDef>().SingleOrDefault()?.Price;

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task PlaysThePrintedPrice(string name)
    {
        foreach (var seats in new[] { 2, 4 }) await Play(name, seats);
    }

    internal static bool PlaysPrice(CardEntity card, PrintedLine line) => Selects(card) && Family.Read(card, line) is not null;

    internal static async Task Play(string name, int seats, bool playersGame = false)
    {
        var price = PriceOf(name)!;
        using var game = NewGame(seats, playersGame);
        Table.Count();
        var you = game.Alice;
        var turn = price.Turn == AlternativeCostTurn.NotYours ? game.Bob : you;
        game.SetTurn(turn);
        game.Place(game.Bob, "Grizzly Bears");
        var card = game.Place(you, name, ZoneType.Hand);
        var face = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0];
        if (face.Spell?.Targets.Any(target => target.Filter is Targeting.SpellSelector) == true)
            game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        game.Script(you).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
        // A counter that asks to be paid for: the opponent declines.
        game.Script(game.Bob).OtherDeclarativeYesNoAnswer = static _ => false;

        // What looks right and does not pay: the opponent's permanents, a card of
        // another colour.
        var takesAnyCard = price.Parts.Any(part => part.FromHand && part.Filter == new AlternativeCostFilter());
        foreach (var part in price.Parts)
        {
            if (!part.FromHand) game.Place(game.Bob, Material(part));
            else if (part.Filter.Color is { } color && !takesAnyCard)
                game.Place(you, color == ManaColor.Blue ? "Lightning Bolt" : "Opt", ZoneType.Hand);
        }
        if (price.ControlsSubtype is { } theirs) game.Place(game.Bob, theirs.ToString());
        if (price.Parts.Count > 0 || price.ControlsSubtype is not null) Assert.Empty(Offers(game, card));

        if (price.ControlsSubtype is { } yours) game.Place(you, yours.ToString());
        var paid = new List<(Card Card, ZoneType To)>();
        Card? named = null;
        foreach (var part in price.Parts)
        {
            for (var i = 0; i < part.Count; i++)
                paid.Add((game.Place(you, Material(part), part.FromHand ? ZoneType.Hand : ZoneType.Battlefield),
                    Destination(part.Action)));
        }
        // Each card that can be named is its own way to cast: two of them, and
        // the one named is the one exiled.
        if (price.NamedPart is { } part1) named = game.Place(you, Material(part1), ZoneType.Hand);

        if (price.Turn != AlternativeCostTurn.Any)
        {
            game.SetTurn(price.Turn == AlternativeCostTurn.NotYours ? you : game.Bob);
            Assert.Empty(Offers(game, card));
            game.SetTurn(turn);
        }

        var offers = Offers(game, card);
        var way = named is null ? Assert.Single(offers) : Assert.Single(offers, o => o.Label.Contains(named.Name, StringComparison.Ordinal)
            && ((PrintedAlternativeCost)o.Alternative!).NamedCard == named);
        if (named is not null)
        {
            Assert.Equal(2, offers.Length);
            paid = [(named, ZoneType.Exile)];
        }

        var moves = new List<CardMovedEvent>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(moves.Add);
        var life = you.LifeTotal;

        Assert.True(await game.ActAsync(you, Action(way)), string.Join(" ", game.Script(you).ActionsReversed));

        // CR 601.2h — all of it is paid before the spell resolves.
        Assert.Equal(life - price.Life, you.LifeTotal);
        foreach (var (given, to) in paid)
        {
            Assert.Equal(to, given.Zone);
            Assert.Contains(moves, move => ReferenceEquals(move.Card, given) && move.ToZone == to);
        }
        Assert.Equal(paid.Count, moves.Count(move => !ReferenceEquals(move.Card, card)));

        await game.ResolveAsync();

        Assert.NotEqual(ZoneType.Hand, card.Zone);
        Assert.NotEqual(ZoneType.Stack, card.Zone);
    }

    private static TestGame NewGame(int seats, bool playersGame)
    {
        var seat = new TestSeat(Deck: ["Island", "Swamp", "Forest", "Plains"]);
        var extra = seats == 4 ? seat : null;
        return new TestGame(seat, seat, extra, dave: extra, playersGame: playersGame);
    }

    private static CastOption[] Offers(TestGame game, Card card)
    {
        var context = game.Context();
        var dryRun = new OfferDryRun(context, game.Services.Effects);
        return [.. CastOptions.Candidates(game.Alice, context)
            .Where(way => ReferenceEquals(way.Card, card) && way.Alternative is PrintedAlternativeCost)
            .Select(dryRun.Offer).OfType<CastOption>()];
    }

    private static PriorityAction.CastSpell Action(CastOption option) =>
        new(option.Card, [], AlternativeCost: option.Alternative) { PermissionOfferId = option.Id };

    private static ZoneType Destination(AlternativeCostAction action) => action switch
    {
        AlternativeCostAction.ExileFromHand => ZoneType.Exile,
        AlternativeCostAction.ReturnToHand => ZoneType.Hand,
        _ => ZoneType.Graveyard,
    };

    /// <summary>A card of the kind the part names.</summary>
    private static string Material(AlternativeCostPart part)
    {
        var filter = part.Filter;
        if (filter.Subtypes.Count == 1) return filter.Subtypes[0].ToString();
        if (filter.Basic) return "Island";
        var creature = filter.Type == CardType.Creature;
        return filter.Color switch
        {
            ManaColor.White => creature ? "Savannah Lions" : "Healing Salve",
            ManaColor.Blue => creature ? "Merfolk of the Pearl Trident" : "Opt",
            ManaColor.Black => creature ? "Walking Corpse" : "Dark Ritual",
            ManaColor.Red => creature ? "Goblin Piker" : "Lightning Bolt",
            ManaColor.Green => creature ? "Llanowar Elves" : "Giant Growth",
            _ => creature ? "Grizzly Bears" : "Forest",
        };
    }

    [Theory]
    [InlineData("Flare of Denial", "Merfolk of the Pearl Trident")]
    [InlineData("Flare of Duplication", "Goblin Piker")]
    public void AToken_DoesNotPayForANontokenSacrifice(string name, string creature)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        var token = game.Place(game.Alice, creature);
        ((Permanent)token).MarkAsToken();

        Assert.Empty(Offers(game, card));

        game.Place(game.Alice, creature);
        Assert.Single(Offers(game, card));
    }

    [Theory]
    [InlineData("Snuff Out", 3, 0)]
    [InlineData("Snuff Out", 4, 1)]
    [InlineData("Force of Will", 1, 1)]
    public void TheLifeIsOffered_OnlyWhenThereIsThatMuch(string name, int life, int offers)
    {
        using var game = new TestGame(new TestSeat(Life: life));
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Alice, "Opt", ZoneType.Hand);
        game.Place(game.Alice, "Swamp");
        game.Place(game.Bob, "Grizzly Bears");
        game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));

        // CR 119.4 — life can be paid only up to the life total, all of it included.
        Assert.Equal(offers, Offers(game, card).Length);
    }

    [Theory]
    [InlineData("Daze", "Tropical Island", null)]
    [InlineData("Fireblast", "Taiga", "Mountain")]
    public async Task ANonbasicLandWithTheSubtype_Pays(string name, string land, string? other)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var given = new List<Card> { game.Place(game.Alice, land) };
        if (other is not null) given.Add(game.Place(game.Alice, other));
        game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        game.Script(game.Alice).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();

        Assert.True(await game.ActAsync(game.Alice, Action(Assert.Single(Offers(game, card)))));

        Assert.All(given, paid => Assert.NotEqual(ZoneType.Battlefield, paid.Zone));
    }

    [Theory]
    [InlineData("Daze", "Island", ZoneType.Hand)]
    [InlineData("Flare of Denial", "Merfolk of the Pearl Trident", ZoneType.Graveyard)]
    public async Task APermanentYouControlButDoNotOwn_Pays_AndGoesToItsOwner(string name, string permanent, ZoneType to)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var theirs = game.Place(game.Bob, permanent);
        theirs.ChangeController(game.Alice);
        game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        game.Script(game.Alice).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();

        Assert.True(await game.ActAsync(game.Alice, Action(Assert.Single(Offers(game, card)))));

        Assert.Equal(to, theirs.Zone);
        Assert.Contains(theirs, to == ZoneType.Hand ? game.Bob.Zones.Hand.GetCards() : game.Bob.Zones.Graveyard.GetCards());
    }

    /// <summary>"destroy target nonblack creature" (CR 115.1, 105.2b): a black
    /// creature, one of two colours too, is no target for it.</summary>
    [Fact]
    public void SnuffOut_HasNoTarget_AmongBlackCreatures()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Snuff Out", ZoneType.Hand);
        game.Place(game.Alice, "Swamp");
        game.Place(game.Bob, "Walking Corpse");
        game.Place(game.Bob, "Rakdos Cackler");

        Assert.Empty(Offers(game, card));

        game.Place(game.Bob, "Memnite");
        Assert.Single(Offers(game, card));
    }

    /// <summary>CR 707.10 — a copy of a spell was not cast: nothing is paid for it.</summary>
    [Fact]
    public async Task ACopyOfASpellPaidThisWay_PaysNothingAgain()
    {
        using var game = new TestGame();
        var force = game.Place(game.Alice, "Force of Will", ZoneType.Hand);
        var opt = game.Place(game.Alice, "Opt", ZoneType.Hand);
        var kept = game.Place(game.Alice, "Opt", ZoneType.Hand);
        var flare = game.Place(game.Alice, "Flare of Duplication", ZoneType.Hand);
        game.Place(game.Alice, "Goblin Piker");
        var theirs = game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        var script = game.Script(game.Alice);
        // The copy keeps its target, the spell the original counters.
        script.OtherTargets = _ => [theirs];

        script.QueueTargets([theirs]);
        var pitch = Offers(game, force).Single(o => ((PrintedAlternativeCost)o.Alternative!).NamedCard == opt);
        Assert.True(await game.ActAsync(game.Alice, Action(pitch)));
        script.QueueTargets([game.Services.Stack.Top!]);
        Assert.True(await game.ActAsync(game.Alice, Action(Assert.Single(Offers(game, flare)))));
        await game.ResolveAsync();

        Assert.Equal(19, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Exile, opt.Zone);
        Assert.Equal(ZoneType.Hand, kept.Zone);
    }
}
