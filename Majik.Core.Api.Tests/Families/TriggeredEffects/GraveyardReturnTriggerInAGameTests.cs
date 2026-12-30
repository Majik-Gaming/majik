using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families.TriggeredEffects;

/// <summary>
/// The printed cards behind the graveyard return of a trigger, at two and four seats: what is targeted, what moves,
/// and what an illegal or missing target does (CR 603.3d, 603.10a, 608.2b).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class GraveyardReturnTriggerInAGameTests
{
    /// <summary>CR 400.7e, 603.10a, 704.5m: an unattached Aura goes to the graveyard before its own return.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAuraReturnsAfterItsEnchantedCreatureDies(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var creature = game.Place(you, "Grizzly Bears");
        var aura = game.Place(you, "Rancor", ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "{G}");
        Assert.True(await game.CastAsync(you, aura, creature));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, aura.Zone);

        await Cast(game, you, "Pyroclasm", "{1}{R}");

        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        Assert.Contains(aura, you.Zones.Hand.GetCards());
        Assert.True(DefinitionGenerator.CanGenerateReplacing(EmbeddedCardRepository.Shared.GetByName("Rancor")!));
    }

    /// <summary>CR 400.7, 603.10a: two that die together each return the other, never themselves.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoMyrRetrieversThatDieTogetherReturnEachOther(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var first = game.Place(you, "Myr Retriever");
        var second = game.Place(you, "Myr Retriever");
        var offered = new List<IReadOnlyList<object>>();
        game.Script(you).OtherTargets = request =>
        {
            offered.Add(request.LegalCandidates);
            return [request.LegalCandidates[0]];
        };

        await Cast(game, you, "Pyroclasm", "{1}{R}");

        Assert.Equal(2, offered.Count);
        var sets = offered.Select(set => Assert.Single(set)).ToList();
        Assert.Contains(first, sets);
        Assert.Contains(second, sets);
        Assert.Equal((ZoneType.Hand, ZoneType.Hand), (first.Zone, second.Zone));
    }

    /// <summary>CR 603.3d: with no legal target the ability is not put on the stack.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALoneMyrRetrieverHasNothingToReturn(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var myr = game.Place(game.Alice, "Myr Retriever");

        await Cast(game, game.Alice, "Pyroclasm", "{1}{R}");

        Assert.Equal(ZoneType.Graveyard, myr.Zone);
        Assert.Equal(0, game.Services.Stack.Count);
    }

    /// <summary>CR 608.2b: a target that left the graveyard in response is illegal, and stays where it went.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATargetThatLeftTheGraveyardIsNotReturned(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var bolt = game.Place(you, "Lightning Bolt", ZoneType.Graveyard);
        game.Script(you).QueueTargets([bolt]);
        game.SetTurn(you);
        await game.EnterAsync(you, "Archaeomancer");
        using (game.Game.EnterScope())
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(you,
                game.Players.ToDictionary(player => player, player => (Core.Players.Agents.IPlayerAgent)game.Script(player)),
                game.Context());
        Assert.Equal(1, game.Services.Stack.Count);

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardAsync(bolt, ZoneType.Graveyard, ZoneType.Exile,
                Core.Abilities.ResolutionContext.For(you, null, null, chosenTargets: null));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, bolt.Zone);
    }

    /// <summary>CR 401.7: "on top of your library" is the next card drawn.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACardPutOnTopOfTheLibraryIsTheTopCard(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        game.Place(you, "Aphetto Vulture");
        var corpse = game.Place(you, "Walking Corpse", ZoneType.Graveyard);
        game.Script(you).QueueTargets([corpse]);
        game.Script(you).QueueYesNo(true);

        await Cast(game, you, "Pyroclasm", "{1}{R}");

        Assert.Same(corpse, you.Zones.Library.GetCards().First());
    }

    private static async Task Cast(TestGame game, Player you, string spell, string mana)
    {
        game.SetTurn(you);
        var card = game.Place(you, spell, ZoneType.Hand);
        game.AddMana(you, mana);
        Assert.True(await game.CastAsync(you, card));
        await game.ResolveAsync();
    }

    // The game has two seats or four.
    private static TestGame NewGame(bool fourSeats)
    {
        var library = new TestSeat(Deck: Enumerable.Repeat("Island", 20).ToArray());
        return new TestGame(alice: library, bob: library, carol: fourSeats ? library : null,
            dave: fourSeats ? library : null, playersGame: true);
    }
}
