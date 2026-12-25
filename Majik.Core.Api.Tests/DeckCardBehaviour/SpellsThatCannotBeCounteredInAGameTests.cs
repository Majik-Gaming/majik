using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>What "[type] spells you control can't be countered" (CR 101.2, 604.1) stops and what it doesn't: the rest
/// of a counterspell, a spell with no legal target, a spell returned to hand, ward, copies and a face-down source.
/// When the source comes and goes is <see cref="DestinySpinnerCounterInAGameTests"/>.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class SpellsThatCannotBeCounteredInAGameTests
{
    private const string Source = "Destiny Spinner";

    // CR 608.2c, 701.6a: the counter does nothing, and the instruction after it still happens.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheRestOfACounterspellStillHappens(bool fourSeats)
    {
        using var game = AtSeats(fourSeats);
        var opponent = game.Players.Last();
        game.Place(game.Alice, Source);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var exclude = game.Place(opponent, "Exclude", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        var spell = await Cast(game, game.Alice, bears, "1G");
        await Cast(game, opponent, exclude, "2U", spell);

        await game.ResolveAsync();

        countered.Should().BeEmpty();
        bears.Zone.Should().Be(ZoneType.Battlefield);
        exclude.Zone.Should().Be(ZoneType.Graveyard);
        opponent.Zones.Hand.GetCards().Should().ContainSingle("Exclude's \"Draw a card.\"");
    }

    // CR 608.2b: a spell with no legal target doesn't resolve. Nothing countered it, so the protection is no help.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProtectedSpellWithNoLegalTargetLeavesTheStack(bool fourSeats)
    {
        using var game = AtSeats(fourSeats);
        var opponent = game.Players.Last();
        game.Place(game.Alice, Source);
        var bears = game.Place(opponent, "Grizzly Bears");
        var pacifism = game.Place(game.Alice, "Pacifism", ZoneType.Hand);
        var spell = await Cast(game, game.Alice, pacifism, "1W", bears);
        CounterRules.CanBeCountered(spell).Should().BeFalse("it is an enchantment spell");
        await Cast(game, opponent, game.Place(opponent, "Unsummon", ZoneType.Hand), "U", bears);

        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Hand);
        pacifism.Zone.Should().Be(ZoneType.Graveyard);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    // CR 701.6a: returning a spell to its owner's hand is not countering it (Venser, Shaper Savant).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProtectedSpellCanBeReturnedToHand(bool fourSeats)
    {
        using var game = AtSeats(fourSeats);
        var opponent = game.Players.Last();
        game.Place(game.Alice, Source);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        var spell = await Cast(game, game.Alice, bears, "1G");
        await Cast(game, opponent, game.Place(opponent, "Venser, Shaper Savant", ZoneType.Hand), "2UU");
        game.Script(opponent).QueueTargets([spell]);

        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Hand);
        countered.Should().BeEmpty();
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    // CR 702.21a, 118.12: ward and "counter it unless" ask the same question, whoever can't pay.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task WardAndUnlessPaysDoNotCounterItWhenNobodyPays(bool fourSeats, bool withSource)
    {
        using var game = AtSeats(fourSeats);
        var opponent = game.Players.Last();
        if (withSource) game.Place(game.Alice, Source);
        var warded = game.Place(opponent, "Burly Breaker // Dire-Strain Demolisher");
        var pacifism = game.Place(game.Alice, "Pacifism", ZoneType.Hand);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();

        await Cast(game, game.Alice, pacifism, "1W", warded);
        await game.ResolveAsync();
        var spell = await Cast(game, game.Alice, bears, "1G");
        await Cast(game, opponent, game.Place(opponent, "Mana Leak", ZoneType.Hand), "1U", spell);
        await game.ResolveAsync();

        countered.Should().HaveCount(withSource ? 0 : 2);
        var end = withSource ? ZoneType.Battlefield : ZoneType.Graveyard;
        pacifism.Zone.Should().Be(end);
        bears.Zone.Should().Be(end);
    }

    // CR 707.2: a copy of the source has the ability, for its own controller. CR 708.2: a face-down source has none.
    [Fact]
    public async Task ACopyOfTheSourceProtectsAndAFaceDownSourceDoesNot()
    {
        using var game = AtSeats(false);
        var spinner = (Permanent)game.Place(game.Bob, Source);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var spell = await Cast(game, game.Alice, bears, "1G");
        CounterRules.CanBeCountered(spell).Should().BeTrue("the source is Bob's");

        game.Script(game.Alice).QueueFromPile(spinner);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        CounterRules.CanBeCountered(spell).Should().BeFalse("Alice's copy has the ability");
        game.Leave(clone, ZoneType.Graveyard);
        CounterRules.CanBeCountered(spell).Should().BeTrue();

        var own = (Permanent)game.Place(game.Alice, Source);
        CounterRules.CanBeCountered(spell).Should().BeFalse();
        own.MarkFaceDown();
        CounterRules.CanBeCountered(spell).Should().BeTrue("a face-down permanent has no abilities");
        own.TurnFaceUp();
        CounterRules.CanBeCountered(spell).Should().BeFalse();
    }

    // CR 715.3b: the card is a creature card, the spell an instant. The copy keeps that when the card has left the stack.
    [Fact]
    public async Task AnAdventureOfACreatureCardIsNoCreatureSpellNorIsItsCopy()
    {
        using var game = AtSeats(false);
        game.Place(game.Alice, Source);
        var card = game.Place(game.Alice, "Brightcap Badger // Fungus Frolic", ZoneType.Hand);
        game.AddMana(game.Alice, "2G");
        CastOption adventure;
        using (game.Game.EnterScope())
            adventure = CastOptions.Candidates(game.Alice, game.Context(game.Alice))
                .Single(o => o.Card == card && o.Kind == CastOptions.AdventureKind);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: adventure.Alternative)))
            .Should().BeTrue();
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original);
        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);

        CounterRules.CanBeCountered(original).Should().BeTrue();
        await Cast(game, game.Bob, game.Place(game.Bob, "Counterspell", ZoneType.Hand), "UU", original);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard);
        CounterRules.CanBeCountered(copy).Should().BeTrue("still an instant spell");
    }

    /// <summary>A save is the seed and the commands, played again: with the protected spell and the counterspell on the
    /// stack the answer is the same, and the finished game ends as it did.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASavedGameReplaysTheProtectedSpellOnTheStack(bool fourSeats)
    {
        const int Seed = 7078;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var live = table.Facade;
        var bears = table.In(table.Alice, ZoneType.Hand, "Grizzly Bears");
        var counter = table.In(table.Bob, ZoneType.Hand, "Counterspell");
        GameSnapshot? saved = null;

        await table.RunAsync(_ =>
        {
            Save();
            return bears.Zone == ZoneType.Hand && table.AliceTurn && table.IsMain && table.StackCount == 0
                ? LiveTable.Cast(bears) : null;
        }, _ =>
        {
            Save();
            if (counter.Zone != ZoneType.Hand || live.LiveStack.Top is not Spell spell) return null;
            table.PreferTargets.Add(spell.Id);
            return LiveTable.Cast(counter);
        });

        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull("both spells were on the stack");
        counter.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield);

        using var replay = await Replay(saved!);
        replay.LiveStack.GetAll().Should().HaveCount(2);
        var again = replay.LiveStack.GetAll().OfType<Spell>().Single(s => s.Card.Name == "Grizzly Bears");
        CounterRules.CanBeCountered(again).Should().BeFalse("the replayed source is asked");

        using var finished = await Replay(live.SaveSnapshot());
        finished.LiveStack.IsEmpty.Should().BeTrue();
        Board(finished).Should().Equal(Board(live));

        void Save()
        {
            if (table.StackCount == 2) saved ??= live.SaveSnapshot();
        }

        static string[] Board(GameFacade facade) =>
            [.. facade.Seats.SelectMany(p => new[] { ZoneType.Battlefield, ZoneType.Hand, ZoneType.Graveyard }
                .SelectMany(z => p.Zones.GetZone(z).GetCards().Select(c => $"{p.Name} {z} {c.Name}")))];

        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Grizzly Bears"], Battlefield: [Source, "Forest", "Forest"]);
            var bob = new Seat(Hand: ["Counterspell"], Battlefield: ["Island", "Island"], Library: ["Island"]);
            var made = fourSeats ? LiveTable.Create(alice, bob, new Seat(), new Seat()) : LiveTable.Create(alice, bob);
            made.KeepOpeningHands = true;
            return made;
        }

        async Task<GameFacade> Replay(GameSnapshot snapshot)
        {
            using var sameIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);
        }
    }

    private static async Task<Spell> Cast(TestGame game, Player player, ICard card, string mana, params object[] targets)
    {
        game.AddMana(player, mana);
        (await game.CastAsync(player, card, targets)).Should().BeTrue("{0} is cast", card.Name);
        return Assert.IsType<Spell>(game.Services.Stack.Top);
    }

    private static TestGame AtSeats(bool fourSeats) => new(alice: new(Deck: ["Forest"]), bob: new(Deck: ["Island"]),
        carol: fourSeats ? new() : null, dave: fourSeats ? new(Deck: ["Island"]) : null);
}
