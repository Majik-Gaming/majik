using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardData.Definitions;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5962 — "Landfall — Whenever a land you control enters, this creature gets +P/+T until end of turn" (CR 603.6a, 603.2c). Every
/// card the family claims is played by name through the route a deck card takes, under each generated scenario: nothing but a land
/// of its controller's makes one untargeted trigger (a nonland, another player's land, a land the opponent owns that the opponent
/// keeps), nothing changes while the trigger waits (CR 603.3), it gives exactly +P/+T when it resolves, a second land stacks
/// (CR 613.4c), and the bonus ends in cleanup (CR 514.2). A land put onto the battlefield without being played counts as one that was
/// (CR 603.6a), and so does an opponent's land that comes in under the controller's control (CR 109.5).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(LandfallPumpFamily), "family:landfall-pump", "row:f49be9588792", "row:5c21e761ca75", "row:ae882a1e5183")]
[PlaysFamily("landfall-pump")]
public sealed class LandfallPumpInAGameTests
{
    /// <summary>Cards whose line does not hold yet in these games, sorted by name, each value starting with its open item. They
    /// are not claimed.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("landfall-pump");

    public static TheoryData<string> Cards() => Family.Cards();

    /// <summary>The line on a whole card: the same game, played by name.</summary>
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Plays(name, Variant.Plain));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimedCreature_GetsItsPrintedBonusFromEachLandItsControllerPutsOntoTheBattlefield(string name) =>
        Plays(name, Variant.Plain);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimedCreature_IsCastFirst_ThenWatchesItsControllersLands(string name)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var card = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        var printed = Printed(row);
        game.AddMana(game.Alice, KeywordLines.Mana(row.Faces.Count > 0 ? row.Faces[0].ManaCost : row.ManaCost));
        // A modal double-faced card asks which face to cast (CR 712.3): the front.
        if (row.Faces.Count > 0) game.Script(game.Alice).QueueChoiceIndex(0);
        var stacked = Triggers(game, card);
        // Ambrosia Whiteheart asks "you may return" as it enters: declined, so only the line of this family is left.
        game.Script(game.Alice).QueueYesNo(false);
        var entryLooks = PrintedLines.Of(row).Count(line => line.Text.StartsWith("When this creature enters, look ",
            StringComparison.Ordinal) && TopTakeObserver.Match(line.Text).Success);
        if (entryLooks != 0) game.Script(game.Alice).QueueLibraryPick(_ => null);

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        stacked.Should().HaveCount(entryLooks + (name == "Ambrosia Whiteheart" ? 1 : 0),
            "only the printed entry abilities trigger before a land arrives");
        Stats(card).Should().Be(printed);
        await Lands(game, Table.Of(game), card, name, printed);
    }

    /// <summary>The card's game under a generated scenario (<see cref="Variant"/>).</summary>
    internal static async Task Plays(string name, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var card = (Creature)table.Put(name);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        // The class of the card is as printed: its types and its keywords came through the definition (CR 205, 702).
        Types(row).Should().BeSubsetOf(card.CardTypes);
        foreach (var keyword in ScryfallKeywords(row).Where(k => k != "Landfall"))
            card.HasEffectiveKeyword(keyword).Should().BeTrue($"{name} prints {keyword}");
        await Lands(game, table, card, name, Printed(row));
    }

    private static async Task Lands(TestGame game, Table table, Creature card, string name, (int Power, int Toughness) printed)
    {
        var (you, foe) = (table.You, table.Foe);
        var (power, toughness) = Bonus(name);
        var stacked = Triggers(game, card);
        var waiting = new List<((int Power, int Toughness) Stats, int Entries)>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is ITriggeredAbility trigger && ReferenceEquals(trigger.Source, card))
                waiting.Add((Stats(card), game.Services.Stack.GetAll().Count));
        });

        // CR 603.6a — a nonland, a land another player's side puts onto the battlefield, and a land the opponent owns
        // that stays the opponent's: none is "a land you control".
        game.Enter(you, "Grizzly Bears");
        game.Enter(foe, "Forest");
        var theirs = game.Place(foe, "Mountain", ZoneType.Hand);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(theirs, ZoneType.Hand, ZoneType.Battlefield, foe);
        var mine = game.Place(you, "Swamp", ZoneType.Hand);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(mine, ZoneType.Hand, ZoneType.Battlefield, foe);
        await game.ResolveAsync();
        stacked.Should().BeEmpty($"{name} watches only the lands its controller controls as they enter (CR 603.6a, 109.5)");
        Stats(card).Should().Be(printed);

        // A land the controller plays when it is their turn, or else one put onto the battlefield.
        var played = ReferenceEquals(you, table.Active);
        if (played)
        {
            var land = game.Place(you, "Forest", ZoneType.Hand);
            (await game.ActAsync(you, new PriorityAction.PlayLand(land))).Should().BeTrue();
        }
        else
        {
            game.Enter(you, "Forest");
        }

        await game.ResolveAsync();
        stacked.Should().ContainSingle($"{name} has exactly one ability for the line, and one land gives it one trigger (CR 603.2c)")
            .Which.Targets.Should().BeEmpty("it names no target (CR 603.3d)");
        waiting.Should().ContainSingle().Which.Stats.Should().Be(printed, "nothing changes while the trigger waits (CR 603.3)");
        var once = (printed.Power + power, printed.Toughness + toughness);
        Stats(card).Should().Be(once, $"{name} gets +{power}/+{toughness} (CR 613.4c)");

        // A land put onto the battlefield without being played counts as one that was (CR 603.6a), and bonuses stack.
        game.Enter(you, "Mountain");
        await game.ResolveAsync();
        stacked.Should().HaveCount(2);
        var twice = (printed.Power + 2 * power, printed.Toughness + 2 * toughness);
        Stats(card).Should().Be(twice, "a second land gives a second bonus (CR 613.4c)");

        // CR 109.5 — a land the opponent owns, put onto the battlefield under your control, is yours as it enters.
        var borrowed = game.Place(foe, "Island", ZoneType.Hand);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(borrowed, ZoneType.Hand, ZoneType.Battlefield, you);
        await game.ResolveAsync();
        stacked.Should().HaveCount(3);
        Stats(card).Should().Be((printed.Power + 3 * power, printed.Toughness + 3 * toughness));
        stacked.Should().OnlyContain(t => ReferenceEquals(t.Source, card) && t.Controller == you);

        // CR 514.2 — the bonus ends as the turn does.
        await game.PlayOnAsync(table.Active, turn: 1, lastTurn: 1);
        Stats(card).Should().Be(printed, "the bonus ends in cleanup (CR 514.2)");
        card.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>The bonus the card's line prints, as the family reads it.</summary>
    internal static (int Power, int Toughness) Bonus(string name)
    {
        var parts = Family.LinesOf(name).Should().ContainSingle().Which.Parameters.Split(';');
        return (int.Parse(parts[^2], CultureInfo.InvariantCulture), int.Parse(parts[^1], CultureInfo.InvariantCulture));
    }

    internal static (int Power, int Toughness) Stats(Creature creature) => (creature.GetPower(), creature.GetToughness());

    // The creature's own face: the front, for a modal double-faced card (CR 712.1).
    private static (int Power, int Toughness) Printed(CardEntity row)
    {
        var (power, toughness) = row.Faces.Count > 0 ? (row.Faces[0].Power, row.Faces[0].Toughness) : (row.Power, row.Toughness);
        return (int.Parse(power!, CultureInfo.InvariantCulture), int.Parse(toughness!, CultureInfo.InvariantCulture));
    }

    private static IEnumerable<CardType> Types(CardEntity row) =>
        (row.Faces.Count > 0 ? row.Faces[0].TypeLine! : row.TypeLine).Split('\u2014')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => Enum.TryParse<CardType>(word, out var type) ? type : (CardType?)null).OfType<CardType>();

    private static IEnumerable<string> ScryfallKeywords(CardEntity row) =>
        System.Text.Json.JsonSerializer.Deserialize<string[]>(row.Keywords) ?? [];

    /// <summary>The triggers of <paramref name="source"/>, collected as they are put on the stack.</summary>
    internal static List<ITriggeredAbility> Triggers(TestGame game, ICard source)
    {
        var seen = new List<ITriggeredAbility>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is ITriggeredAbility trigger && ReferenceEquals(trigger.Source, source)) seen.Add(trigger);
        });
        return seen;
    }
}
