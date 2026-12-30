using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Services;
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
    internal const string BatchedReturn = " are returned to hand, draw a card.";
    internal const string Once = " This ability triggers only once each turn.";

    /// <summary>CR 400.7e, 603.10a, 704.5m: an unattached Aura goes to the graveyard before its own return.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAuraReturnsAfterItsEnchantedCreatureDies(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var creature = game.Place(you, "Grizzly Bears");
        game.Place(you, "Forest");
        game.Place(game.Bob, "Propaganda");
        var aura = game.Place(you, "Rancor", ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "{G}");
        Assert.True(await game.CastAsync(you, aura, creature));
        Assert.Same(creature, Assert.Single(Assert.Single(game.Script(you).TargetRequestsSeen).LegalCandidates));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, aura.Zone);

        await Cast(game, you, "Pyroclasm", "{1}{R}");

        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        Assert.Contains(aura, you.Zones.Hand.GetCards());
        Assert.True(DefinitionGenerator.CanGenerateReplacing(EmbeddedCardRepository.Shared.GetByName("Rancor")!));
    }

    [Fact]
    public async Task TwoAurasLeavingTogetherResolveInReverseTurnOrder()
    {
        using var game = NewGame(fourSeats: true);
        var alice = game.Alice;
        var bob = game.Bob;
        var host = (Permanent)game.Place(alice, "Grizzly Bears");
        var first = (Permanent)game.Place(alice, "Rancor");
        var second = (Permanent)game.Place(bob, "Rancor");
        game.SetTurn(alice);
        using (game.Game.EnterScope())
        {
            first.AttachTo(host);
            second.AttachTo(host);
        }
        var moves = game.Record<Majik.Core.Events.CardMovedEvent>();
        game.Leave(host, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(new[] { second, first }, moves.Where(move =>
            move.FromZone == ZoneType.Graveyard && move.ToZone == ZoneType.Hand).Select(move => move.Card));
        Assert.Contains(first, alice.Zones.Hand.GetCards());
        Assert.Contains(second, bob.Zones.Hand.GetCards());
    }

    internal static async Task PlayAura(TestGame game, Player you, Permanent host, Permanent aura,
        bool replace = false, bool changeObject = false)
    {
        var owner = aura.Owner!;
        if (!ReferenceEquals(aura.AttachedTo, host))
            using (game.Game.EnterScope()) aura.AttachTo(host);
        if (replace) await ScenarioKit.PutReplacement(game, game.Players.First(seat => seat != you), "Rest in Peace");
        var controllers = new List<Player>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (ReferenceEquals(e.Ability.Source, aura)) controllers.Add(e.Ability.Controller);
        });
        if (changeObject)
            game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
            {
                if (e.StackObject is not ITriggeredAbility { Source: var source } || source != aura) return;
                game.Services.Zones.MoveCard(aura, ZoneType.Graveyard, ZoneType.Exile);
                game.Services.Zones.MoveCard(aura, ZoneType.Exile, ZoneType.Graveyard);
            });
        game.Leave(host, ZoneType.Graveyard);
        await game.ResolveAsync();

        if (replace)
        {
            Assert.Empty(controllers);
            Assert.Equal(ZoneType.Exile, aura.Zone);
            return;
        }
        Assert.Same(you, Assert.Single(controllers));
        if (aura.IsToken || changeObject) Assert.DoesNotContain(aura, owner.Zones.Hand.GetCards());
        else Assert.Contains(aura, owner.Zones.Hand.GetCards());
        if (changeObject) Assert.Contains(aura, owner.Zones.Graveyard.GetCards());
    }

    internal static async Task PlayReturnDraw(TestGame game, Player you, Permanent source, bool limited, bool sourceLeaves)
    {
        var land = game.Place(you, "Plains");
        var secondLand = game.Place(you, "Forest");
        var creature = (Permanent)game.Place(you, "Walking Corpse");
        var next = (Permanent)game.Place(you, "Island");
        var library = you.Zones.Library.CardsView.Count;
        game.Leave(creature, ZoneType.Hand);
        await game.ResolveAsync();
        Assert.Equal(library, you.Zones.Library.CardsView.Count);
        using (game.Game.EnterScope())
        {
            await game.Services.Zones.MoveCardsToAsync([new ZoneMove(land, ZoneType.Hand), new ZoneMove(secondLand, ZoneType.Hand)],
                ResolutionContext.For(you, null, null, chosenTargets: null));
        }
        Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>(),
            firing => ReferenceEquals(firing.Source, source));
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(library - 1, you.Zones.Library.CardsView.Count);
        game.Leave(next, ZoneType.Hand);
        await game.ResolveAsync();
        Assert.Equal(library - (limited || sourceLeaves ? 1 : 2), you.Zones.Library.CardsView.Count);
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
