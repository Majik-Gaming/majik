using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Put N +1/+1 counters on target creature [you control]." as the one paragraph of an instant or sorcery, the inset of
/// an adventurer card among them (CR 115.1a, 122.6): every card that prints it is cast in a real game. The counters are
/// one placement, so a replacement applies once (CR 614.16), and a target that stops being legal gets nothing
/// (CR 608.2b).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(FamilyName)]
public sealed class PutCountersSpellInAGameTests
{
    private const string FamilyName = "put-counters-spell";
    private const string Soar = "Whirlwing Stormbrood // Dynamic Soar";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    [Fact]
    public void TheGamesPlayTheCardsOfTheirFrame() => Family.PlayedCards().Should().BeEquivalentTo(["Battlegrowth", Soar]);

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_PutsItsCountersOnTheChosenCreature(string name)
    {
        var line = Family.LinesOf(name).Should().ContainSingle().Subject.Parameters.Split(';');
        var (count, youControl) = (int.Parse(line[0]), line[1].EndsWith("you control", StringComparison.Ordinal));
        using var game = NewGame(3);
        var card = Held(game, name);
        var theirs = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var placements = game.Record<Majik.Core.Events.CounterAddedEvent>();
        var cast = Cast(game, card);
        game.AddMana(game.Alice, "3GG");
        Offered(game, card).Should().Be(!youControl, "\"you control\": another player's creature is no target (CR 601.2c)");
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Offered(game, card).Should().BeTrue();
        (await cast(mine)).Should().BeTrue();
        await game.ResolveAsync();

        mine.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(count);
        theirs.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        placements.Should().ContainSingle().Which.Amount.Should().Be(count, "the counters are one placement");
        card.Zone.Should().Be(card.AdventureSpec is null ? ZoneType.Graveyard : ZoneType.Library);
    }

    // CR 614.16: the replacement applies to the one placement, so one counter is added to all of them.
    [Theory]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_AReplacementOfCountersAppliesOnce(string name)
    {
        var count = int.Parse(Family.LinesOf(name).Single().Parameters.Split(';')[0]);
        using var game = NewGame();
        var card = Held(game, name);
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Hardened Scales");
        game.AddMana(game.Alice, "3GG");

        (await Cast(game, card)(mine)).Should().BeTrue();
        await game.ResolveAsync();

        mine.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(count + 1);
    }

    // CR 608.2b: "you control" is checked again as the spell resolves.
    [Fact]
    public async Task ATargetThatChangesController_GetsNoCounters_AndTheOmenGoesToTheGraveyard()
    {
        using var game = NewGame(3);
        var card = Held(game, Soar);
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var shuffles = game.Record<Majik.Core.Events.LibraryShuffledEvent>();
        game.AddMana(game.Alice, "3GG");

        (await Cast(game, card)(mine)).Should().BeTrue();
        game.Services.Effects.Register(ControlEffects.Gain(mine, game.Carol));
        await game.ResolveAsync();

        mine.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        card.Zone.Should().Be(ZoneType.Graveyard, "a spell that does not resolve is not shuffled in (CR 608.2b)");
        shuffles.Should().BeEmpty();
    }

    private static TestGame NewGame(int seats = 2)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains", "Plains", "Plains"]);
        return new TestGame(seat, seat, seats > 2 ? seat : null);
    }

    private static bool Offered(TestGame game, Card card) =>
        KeywordLines.Offer(game, game.Alice).CastOptions!.Any(option => option.CardInstanceId == card.InstanceId
                && option.Kind == CastOptions.AdventureKind)
            || card.AdventureSpec is null && KeywordLines.Offer(game, game.Alice).CastableCardIds.Contains(card.InstanceId);

    private static Card Held(TestGame game, string name) => (Card)game.Place(game.Alice, name, ZoneType.Hand);

    /// <summary>Casts the card's counters spell (an adventurer card's inset) at one chosen creature.</summary>
    private static Func<Permanent, Task<bool>> Cast(TestGame game, Card card)
    {
        var inset = card.AdventureSpec is null ? null : new AdventureAlternativeCost(card.AdventureSpec);
        return async target =>
        {
            game.Script(game.Alice).QueueTargets([target]);
            return await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: inset));
        };
    }
}
