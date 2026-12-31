using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Services;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Spells;
using Majik.Core.Zones;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Discard a card. If you do, draw two cards." (CR 608.2c, 701.9a) as the one paragraph of an instant or sorcery, the
/// inset of an adventurer card among them: every card that prints it is cast in a real game. The discard is mandatory,
/// the caster chooses it, and the cards are drawn only if a card was discarded.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(FamilyName)]
public sealed class DiscardThenDrawSpellInAGameTests
{
    private const string FamilyName = "discard-then-draw-spell";
    private const string Card = "Stormshriek Feral // Flush Out";
    private const string Temper = "Fiery Temper";
    private const string Buccaneer = "Glint-Horn Buccaneer";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new DiscardThenDrawSpellInAGameTests().EveryCard_ItsCasterChoosesTheDiscard_ThenDrawsTwo(name));

    [Fact]
    public void TheGamesPlayTheCardsOfTheirFrame() => Family.PlayedCards().Should().BeEquivalentTo([Card, "Witch's Mark"]);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_ItsCasterChoosesTheDiscard_ThenDrawsTwo(string name)
    {
        if (name == "Witch's Mark")
        {
            await RoleAndIncubateInstructionInAGameTests.PlaySpell(name, Table.MinimumSeats);
            await RoleAndIncubateInstructionInAGameTests.PlaySpell(name, Table.MinimumSeats, decline: true);
            return;
        }
        using var game = NewGame(Table.MinimumSeats);
        var card = Held(game, game.Alice, name);
        var kept = Held(game, game.Alice, "Memnite");
        var chosen = Held(game, game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueFromHand(chosen);
        var discards = game.Record<DiscardedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        var library = game.Alice.Zones.Library.Count;

        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();

        discards.Should().ContainSingle().Which.Should().Match<DiscardedEvent>(e => e.Card == chosen && !e.WasCost);
        chosen.Zone.Should().Be(ZoneType.Graveyard);
        kept.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Hand.Count.Should().Be(3, "Memnite and the two cards drawn");
        game.Alice.Zones.Library.Count.Should().Be(library - 2 + 1, "two drawn, and the Omen shuffled in (CR 721.3d)");
        card.Zone.Should().Be(ZoneType.Library);
        card.Name.Should().Be("Stormshriek Feral", "the front's characteristics again (CR 721.4)");
        shuffles.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public async Task TheOnlyOtherCard_IsDiscardedUnasked()
    {
        using var game = NewGame();
        var card = Held(game, game.Alice, Card);
        var only = Held(game, game.Alice, "Memnite");

        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();

        only.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.Count.Should().Be(2);
    }

    [Fact]
    public async Task WithAnEmptyHand_NothingIsDiscarded_AndNothingDrawn()
    {
        using var game = NewGame();
        var card = Held(game, game.Alice, Card);
        var discards = game.Record<DiscardedEvent>();
        var library = game.Alice.Zones.Library.Count;

        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();

        discards.Should().BeEmpty();
        game.Alice.Zones.Hand.Count.Should().Be(0, "\"If you do\": no card was discarded (CR 608.2c)");
        game.Alice.Zones.Library.Count.Should().Be(library + 1, "the spell resolved: the Omen is shuffled in");
    }

    // CR 701.9c, 614.6: the card was discarded wherever it went.
    [Fact]
    public async Task ADiscardRedirectedByAReplacement_StillDraws()
    {
        using var game = NewGame();
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        game.SetTurn(game.Alice);
        var card = Held(game, game.Alice, Card);
        var discarded = Held(game, game.Alice, "Memnite");

        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();

        discarded.Zone.Should().Be(ZoneType.Exile);
        game.Alice.Zones.Hand.Count.Should().Be(2);
        card.Zone.Should().Be(ZoneType.Library, "a card bound for the library is not bound for a graveyard");
    }

    // CR 702.35a: madness discards into exile.
    [Fact]
    public async Task AMadnessCardDiscarded_StillCounts()
    {
        using var game = NewGame();
        var card = Held(game, game.Alice, Card);
        var temper = Held(game, game.Alice, Temper);
        game.Script(game.Alice).QueueYesNo(false);

        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();

        temper.Zone.Should().NotBe(ZoneType.Hand);
        game.Alice.Zones.Hand.Count.Should().Be(2);
    }

    // CR 603.3: what the discard triggers waits until the spell has finished resolving.
    [Fact]
    public async Task ADiscardTrigger_ResolvesAfterTheSpellHasFinished()
    {
        using var game = NewGame();
        game.Place(game.Alice, Buccaneer);
        var card = Held(game, game.Alice, Card);
        Held(game, game.Alice, "Memnite");
        var seen = new List<(int Hand, ZoneType Omen)>();
        game.Services.EventBus.Subscribe<LifeChangedEvent>(e =>
        {
            if (e.Player == game.Bob) seen.Add((game.Alice.Zones.Hand.Count, card.Zone));
        });

        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();

        seen.Should().Equal((2, ZoneType.Library));
    }

    [Fact]
    public async Task AtFourSeats_OnlyTheCasterDiscardsAndDraws()
    {
        using var game = NewGame(seats: 4);
        var card = Held(game, game.Alice, Card);
        Held(game, game.Alice, "Memnite");
        var others = game.Players.Skip(1).Select(p => Held(game, p, "Memnite")).ToList();
        var discards = game.Record<DiscardedEvent>();

        await CastInset(game, game.Alice, card);
        await game.ResolveAsync();

        discards.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        others.Should().OnlyContain(c => c.Zone == ZoneType.Hand);
        game.Players.Skip(1).Should().OnlyContain(p => p.Zones.Hand.Count == 1);
    }

    // CR 707.10, 109.5: "you" of a copy is its controller, and the copy moves no card.
    [Fact]
    public async Task ACopy_DiscardsAndDrawsForItsOwnController()
    {
        using var game = NewGame(seats: 3);
        var card = Held(game, game.Alice, Card);
        var mine = Held(game, game.Alice, "Memnite");
        var theirs = Held(game, game.Carol, "Memnite");
        var shuffles = game.Record<LibraryShuffledEvent>();

        await CastInset(game, game.Alice, card);
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, (Spell)game.Services.Stack.Top!, game.Carol);
        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        mine.Zone.Should().Be(ZoneType.Graveyard);
        game.Carol.Zones.Hand.Count.Should().Be(2);
        game.Alice.Zones.Hand.Count.Should().Be(2);
        card.Zone.Should().Be(ZoneType.Library);
        shuffles.Should().ContainSingle();
    }

    // CR 109.5, 400.3: the caster discards and draws; the card goes to its owner's library.
    [Fact]
    public async Task CastByAnotherPlayer_TheyDiscardAndDraw_AndItsOwnerKeepsTheCard()
    {
        using var game = NewGame();
        var card = Held(game, game.Alice, Card, ZoneType.Exile);
        var theirs = Held(game, game.Bob, "Memnite");
        var effect = Majik.Core.Abilities.Effect.WithContext("cast the inset", async resolution =>
            await resolution.Game!.CastWhileResolving!(game.Bob, card, Majik.Core.Game.EffectCast.WithoutPaying(3), resolution.Ct));
        game.PushSpell(game.Bob, game.Game.CreateCard(game.Bob, "Lightning Bolt"), effect);

        await game.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.Zones.Hand.Count.Should().Be(2);
        game.Alice.Zones.Library.GetCards().Should().Contain(card);
        game.Bob.Zones.Library.GetCards().Should().NotContain(card);
    }

    // CR 701.6a: a countered Omen does nothing and goes to the graveyard.
    [Fact]
    public async Task Countered_NothingIsDiscarded_AndTheCardGoesToTheGraveyard()
    {
        using var game = NewGame();
        var card = Held(game, game.Alice, Card);
        var held = Held(game, game.Alice, "Memnite");
        var counter = Held(game, game.Bob, "Counterspell");
        game.AddMana(game.Bob, "UU");

        await CastInset(game, game.Alice, card);
        (await game.CastAsync(game.Bob, counter, game.Services.Stack.Top!)).Should().BeTrue();
        await game.ResolveAsync();

        held.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Hand.Count.Should().Be(1);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>CR 800.4a: the player leaves while choosing: nothing is discarded or drawn and the others play on.</summary>
    [Fact]
    public async Task AConcessionAtTheChoice_DiscardsNothing_AndTheGameGoesOn()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Card, "Memnite", "Grizzly Bears"], Battlefield: ["Mountain", "Mountain"],
                Library: ["Plains", "Plains", "Plains", "Plains"]),
            new Seat(Library: ["Plains", "Plains", "Plains"]),
            new Seat(Library: ["Plains", "Plains", "Plains"]));
        using var facade = table.Facade;
        var card = table.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Stormshriek Feral");
        var discards = 0;
        facade.EventBus.Subscribe<DiscardedEvent>(_ => discards++);
        Task? conceded = null;
        table.CancelPrompt = prompt =>
        {
            if (conceded is not null || !DiscardChoiceInAGameTests.IsDiscardQuestion(prompt)) return false;
            conceded = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(prompt => card.Zone == ZoneType.Hand
                && prompt.LegalActions?.CastOptions?.SingleOrDefault(o => o.CardInstanceId == card.InstanceId
                    && o.Kind == CastOptions.AdventureKind) is { } option
            ? new CastSpellCommand(card.InstanceId, [], null, null, option.Id)
            : null, maxTurns: 2).WaitAsync(HangGuard.Bound);

        conceded.Should().NotBeNull("Alice was asked what to discard");
        await conceded!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        table.Alice.HasLost.Should().BeTrue();
        discards.Should().Be(0);
        table.BobHadATurn.Should().BeTrue();
    }

    private static TestGame NewGame(int seats = 2)
    {
        Table.Count();
        var seat = new TestSeat(Deck: ["Plains", "Plains", "Plains", "Plains", "Plains", "Plains"]);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static Card Held(TestGame game, Player player, string name, ZoneType zone = ZoneType.Hand) =>
        (Card)game.Place(player, name, zone);

    private static async Task CastInset(TestGame game, Player player, Card card)
    {
        CastOption option;
        using (game.Game.EnterScope())
            option = CastOptions.Candidates(player, game.Context(player))
                .Single(o => o.Card == card && o.Alternative is AdventureAlternativeCost);
        game.AddMana(player, "1R");
        (await game.ActAsync(player, new PriorityAction.CastSpell(card, [], AlternativeCost: option.Alternative)))
            .Should().BeTrue("the inset is cast");
    }
}
