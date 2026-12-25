using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families.TriggeredEffects;

/// <summary>What the rules make of a graveyard return at the edges: owners, zones that changed, replaced moves, Auras, the
/// mana value of {X}, cards with a second face (CR 108.3, 202.3e, 303.4f, 400.7, 608.2b, 614.6, 712.6a).</summary>
[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("which cards the return offers and what the rules make of the one that moves, not the card's lines")]
public sealed class GraveyardReturnAdversarialTests
{
    private static TestGame NewGame(bool fourSeats)
    {
        var library = new TestSeat(Deck: Enumerable.Repeat("Island", 20).ToArray());
        return new TestGame(alice: library, bob: library, carol: fourSeats ? library : null,
            dave: fourSeats ? library : null, playersGame: true);
    }

    private static Card Dead(TestGame game, Player player, string name) => game.Place(player, name, ZoneType.Graveyard);

    private static string[] Offered(TestGame game, Player you) =>
        [.. Assert.Single(game.Script(you).TargetRequestsSeen, request => request.Description.Contains("graveyard", StringComparison.Ordinal))
            .LegalCandidates.Cast<Card>().Select(card => card.Name).Order(StringComparer.Ordinal)];

    private static async Task Upkeep(TestGame game, Player you)
    {
        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.Upkeep);
    }

    private static async Task Murder(TestGame game, Player you, Card victim)
    {
        game.SetTurn(you);
        var murder = game.Place(you, "Murder", ZoneType.Hand);
        game.AddMana(you, "{1}{B}{B}");
        Assert.True(await game.CastAsync(you, murder, victim));
        await game.ResolveAsync();
    }

    // CR 108.3, 404.2, 603.3a: the card goes to its owner's graveyard; "your graveyard" is its controller's.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStolenMyrRetrieverReturnsACardOfItsControllers(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var (you, owner) = (game.Alice, fourSeats ? game.Players[3] : game.Bob);
        var myr = (Permanent)Dead(game, owner, "Myr Retriever");
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(myr, ZoneType.Graveyard, ZoneType.Battlefield, you);
        Assert.Same(you, myr.Controller);
        var mine = Dead(game, you, "Mind Stone");
        var theirs = Dead(game, owner, "Sol Ring");
        game.Script(you).OtherTargets = request => [request.LegalCandidates[0]];

        await Murder(game, you, myr);

        Assert.Equal(["Mind Stone"], Offered(game, you));
        Assert.Equal((ZoneType.Hand, ZoneType.Graveyard, ZoneType.Graveyard), (mine.Zone, theirs.Zone, myr.Zone));
        Assert.Same(owner, myr.Owner);
    }

    // CR 202.3e: {X} is 0 anywhere but on the stack. CR 712.6a: in a graveyard a card has only its front face.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SunTitanOffersPermanentCardsOfManaValueThreeOrLess(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        foreach (var name in new[] { "Walking Ballista", "Forest", "Hill Giant", "Pacifism", "Lightning Bolt", "Divination",
                     "Bala Ged Recovery // Bala Ged Sanctuary", "Jace Beleren", "Mind Stone" })
            Dead(game, you, name);
        Dead(game, game.Bob, "Grizzly Bears");
        game.Script(you).OtherTargets = request => [request.LegalCandidates.Cast<Card>().Single(card => card.Name == "Forest")];
        game.Script(you).QueueYesNo(true);

        await game.EnterAsync(you, "Sun Titan");
        await game.ResolveAsync();

        Assert.Equal(["Forest", "Jace Beleren", "Mind Stone", "Pacifism", "Walking Ballista"], Offered(game, you));
        Assert.Contains(you.Zones.Battlefield.GetCards(), card => card.Name == "Forest");
    }

    // CR 508.3a: "enters or attacks" also triggers in a declaration.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SunTitanReturnsACardWhenItAttacks(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var titan = (Permanent)game.Place(you, "Sun Titan");
        var bears = Dead(game, you, "Grizzly Bears");
        var angel = Dead(game, you, "Serra Angel");
        game.Script(you).QueueAttackers(new CombatPlan([new(titan, game.Bob)]));
        game.Script(you).QueueTargets([bears]);
        game.Script(you).QueueYesNo(true);

        await game.RunTurnAsync(you);

        Assert.Equal((ZoneType.Battlefield, ZoneType.Graveyard), (bears.Zone, angel.Zone));
        Assert.Equal(["Grizzly Bears"], Offered(game, you));
    }

    // CR 603.5: the target is chosen, then the player says no.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task YouMayDecline(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var bears = Dead(game, game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Reya Dawnbringer");
        game.Script(game.Alice).QueueTargets([bears]);
        game.Script(game.Alice).QueueYesNo(false);

        await Upkeep(game, game.Alice);

        Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(ZoneType.Graveyard, bears.Zone);
    }

    // CR 303.4f: the Aura was not cast, so its controller chooses what it enchants; CR 303.4g: with nothing, it stays.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task AReturnedAuraIsAttachedOrStays(bool fourSeats, bool aCreature)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var pacifism = (Permanent)Dead(game, you, "Pacifism");
        var archon = game.Place(you, "Archon of Falling Stars");
        var theirs = aCreature ? (Permanent)game.Place(game.Bob, "Grizzly Bears") : null;
        game.Script(you).QueueYesNo(true);
        game.Script(you).OtherTargets = request => [request.LegalCandidates[0]];

        await Murder(game, you, archon);

        Assert.Equal(aCreature ? ZoneType.Battlefield : ZoneType.Graveyard, pacifism.Zone);
        if (theirs is not null) Assert.Same(theirs, pacifism.AttachedTo);
    }

    // CR 614.6: Rest in Peace exiles it instead, so it never died (CR 700.4) and nothing triggers.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnderRestInPeaceNothingDiesAndNothingReturns(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var myr = game.Place(game.Alice, "Myr Retriever");
        game.Place(game.Bob, "Rest in Peace");
        var stone = Dead(game, game.Alice, "Mind Stone");

        await Murder(game, game.Alice, myr);

        Assert.Equal((ZoneType.Exile, ZoneType.Graveyard), (myr.Zone, stone.Zone));
    }

    // CR 101.2, 614.17: the card stays where it is.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnderGrafdiggersCageACreatureCardStays(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var bears = Dead(game, game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Reya Dawnbringer");
        game.Place(game.Bob, "Grafdigger's Cage");
        game.Script(game.Alice).QueueTargets([bears]);
        game.Script(game.Alice).QueueYesNo(true);

        await Upkeep(game, game.Alice);

        Assert.Equal(ZoneType.Graveyard, bears.Zone);
    }

    // CR 115.1, 608.2b, 400.7: none, one or two; one that left and came back is another object and stays.
    [Theory]
    [InlineData(false, 0, false)]
    [InlineData(true, 1, false)]
    [InlineData(false, 2, false)]
    [InlineData(true, 2, true)]
    public async Task BalothNullReturnsTheCardsStillThere(bool fourSeats, int picks, bool oneMoves)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        Card[] dead = [Dead(game, you, "Grizzly Bears"), Dead(game, you, "Hill Giant"), Dead(game, you, "Walking Corpse")];
        game.Script(you).QueueTargets([.. dead.Take(picks)]);
        game.SetTurn(you);
        await game.EnterAsync(you, "Baloth Null");
        using (game.Game.EnterScope())
        {
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(you,
                game.Players.ToDictionary(player => player, player => (Core.Players.Agents.IPlayerAgent)game.Script(player)), game.Context());
            if (oneMoves)
            {
                game.Services.Zones.MoveCard(dead[0], ZoneType.Graveyard, ZoneType.Exile);
                game.Services.Zones.MoveCard(dead[0], ZoneType.Exile, ZoneType.Graveyard);
            }
        }
        await game.ResolveAsync();

        var back = dead.Take(picks).Skip(oneMoves ? 1 : 0).ToHashSet();
        Assert.All(dead, card => Assert.Equal(back.Contains(card) ? ZoneType.Hand : ZoneType.Graveyard, card.Zone));
    }

    // CR 603.3d: every graveyard is empty, or has only cards the words do not name.
    [Theory]
    [InlineData("Sun Titan", false)]
    [InlineData("Sharuum the Hegemon", true)]
    [InlineData("Elvish Regrower", false)]
    [InlineData("Baloth Null", true)]
    [InlineData("Tombstone, Career Criminal", true)]
    public async Task WithNothingToReturnTheCardJustEnters(string name, bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        Dead(game, game.Alice, "Lightning Bolt");
        // CR 115.6: "up to two" is asked, and may be none.
        game.Script(game.Alice).OtherTargets = _ => [];

        var card = await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Battlefield, 0), (card.Zone, game.Services.Stack.Count));
        Assert.Single(game.Alice.Zones.Graveyard.GetCards());
    }

    // CR 603.6a, 109.5: each opponent's creature, not yours.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 1)]
    [InlineData(0, 0)]
    public async Task GlissaSeesOnlyOpponentsCreaturesDie(int seat, int times)
    {
        using var game = NewGame(true);
        var you = game.Alice;
        game.Place(you, "Glissa, the Traitor");
        var stone = Dead(game, you, "Mind Stone");
        var victim = game.Place(game.Players[seat], "Grizzly Bears");
        game.Script(you).OtherTargets = request => [request.LegalCandidates[0]];
        game.Script(you).QueueYesNo(true);

        await Murder(game, you, victim);

        Assert.Equal(times == 1 ? ZoneType.Hand : ZoneType.Graveyard, stone.Zone);
    }

    // CR 603.2, 601.2i: the historic spell itself sets it off, before it resolves; a plain creature spell does not.
    [Theory]
    [InlineData("Mind Stone", "{2}", true)]
    [InlineData("Grizzly Bears", "{1}{G}", false)]
    public async Task TesharTriggersOnAHistoricSpell(string spell, string mana, bool returns)
    {
        using var game = NewGame(true);
        var you = game.Alice;
        game.Place(you, "Teshar, Ancestor's Apostle");
        var elves = Dead(game, you, "Llanowar Elves");
        game.SetTurn(you);
        game.AddMana(you, mana);
        game.Script(you).OtherTargets = request => [request.LegalCandidates[0]];

        Assert.True(await game.CastAsync(you, game.Place(you, spell, ZoneType.Hand)));
        await game.ResolveAsync();

        Assert.Equal(returns ? ZoneType.Battlefield : ZoneType.Graveyard, elves.Zone);
    }
}
