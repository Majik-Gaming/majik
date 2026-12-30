using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using ManaColor = Majik.Core.ValueObjects.ManaColor;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Whenever you tap a [permanent] for mana, add ..." (CR 106.12a, 605.1b, 605.4a): tapping a permanent the words
/// name adds the mana at once, to the player who tapped it, without the stack; any other permanent adds nothing.
/// </summary>
[PlaysFamily(TappedForManaFamily.FamilyName)]
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TappedForManaInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(Play);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(TappedForManaFamily.FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    [Fact]
    public void TheGamesPlayTheCardsOfTheirFrame() => Family.PlayedCards().Should().BeEquivalentTo(
        "Badgermole Cub", "Roxanne, Starfall Savant", "Dictate of Karametra", "Forsaken Monument", "Gauntlet of Might", "Groundchuck & Dirtbag",
        "Heartbeat of Spring", "Keeper of Progenitus", "Lavaleaper", "Leyline of Abundance", "Mana Flare", "Mirari's Wake", "Nirkana Revenant", "Vernal Bloom",
        "Zendikar Resurgent", "Zhur-Taa Ancient");

    /// <summary>One wording of the family, the permanent it names and one it does not.</summary>
    private static readonly (string Line, string Named, string Other)[] Wordings =
    [
        ("Whenever you tap a permanent for {C}, add an additional {C}.", "Wastes", "Forest"),
        ("Whenever you tap a land for {C}, add an additional {C}.", "Wastes", "Forest"),
        ("Whenever you tap a land for mana, add one mana of any type that land produced.", "Forest", "Llanowar Elves"),
        ("Whenever you tap a nonland permanent for mana, add one mana of any type that permanent produced.",
            "Llanowar Elves", "Forest"),
        ("Whenever you tap a creature for mana, add an additional {G}.", "Llanowar Elves", "Forest"),
        ("Whenever you tap a land creature for mana, add an additional {G}.", "Dryad Arbor", "Forest"),
        ("Whenever you tap a Swamp for mana, add an additional {B}.", "Swamp", "Forest"),
        ("Whenever you tap a Forest for mana, add an additional {G}.", "Forest", "Swamp"),
        ("Whenever you tap a land for mana, add {G}.", "Swamp", "Llanowar Elves"),
        ("Whenever you tap an artifact token for mana, add one mana of any type that artifact token produced.",
            "Treasure", "Forest"),
        ("Whenever a player taps a land for mana, that player adds one mana of any type that land produced.",
            "Swamp", "Llanowar Elves"),
        ("Whenever a player taps a basic land for mana, that player adds one mana of any type that land produced.",
            "Forest", "Ancient Ziggurat"),
        ("Whenever a player taps a Mountain, Forest, or Plains for mana, that player adds one mana of any type that land produced.",
            "Plains", "Swamp"),
        ("Whenever a Forest is tapped for mana, its controller adds an additional {G}.", "Forest", "Swamp"),
        ("Whenever a Mountain is tapped for mana, its controller adds an additional {R}.", "Mountain", "Swamp"),
    ];

    public static TheoryData<string, int> Lines()
    {
        var data = new TheoryData<string, int>();
        foreach (var (line, _, _) in Wordings)
            foreach (var seats in new[] { 2, 4 }) data.Add(line, seats);
        return data;
    }

    [Theory]
    [MemberData(nameof(Lines))]
    public async Task EveryWording_AddsForItsPermanentAndNoOther(string line, int seats)
    {
        using var floor = Table.SeatAtLeast(seats);
        var (_, named, other) = Wordings.Single(w => w.Line == line);
        var card = new CardEntity { Name = "Source", TypeLine = "Enchantment", OracleText = line };
        var reading = Family.Read(card, line)!;
        Family.TryRender(reading).Should().Be(line);
        var definition = CardDefinition.Enchantment("Tapped Fixture", "{0}")
            .WithAbility(Family.Define(reading)!.Value.Single()).Build();
        await Plays(line, (game, you) => game.Place(you, DefinitionBuild.Build(definition, you)), named, other);
    }

    [Theory]
    [InlineData("Whenever you tap a permanent for {C}, that player adds {C}.")]
    [InlineData("Whenever a player taps a land for {C}, that player adds one mana of any type that land produced.")]
    [InlineData("Whenever you tap a land for mana, add one mana of any color.")]
    [InlineData("Whenever you tap a land for mana, add an additional one mana of any type that land produced.")]
    [InlineData("Whenever you tap a creature for mana, add one mana of any type that land produced.")]
    [InlineData("Whenever you tap an artifact for mana, add an additional {C}.")]
    [InlineData("Whenever a player taps a nonbasic land for mana, that player adds one mana of any type that land produced.")]
    [InlineData("Whenever you tap a land for mana while you're the monarch, add an additional {G}.")]
    [InlineData("Whenever you tap a land for mana, add an additional {G} and you gain 1 life.")]
    [InlineData("Whenever a Forest is tapped for mana, its controller adds one mana of any type that land produced.")]
    [InlineData("Whenever a Forest is tapped for mana, its controller may add an additional {G}.")]
    [InlineData("Whenever an opponent taps a land for mana, that player adds one mana of any type that land produced.")]
    [InlineData("Whenever enchanted land is tapped for mana, its controller adds an additional {G}.")]
    [InlineData("Whenever you tap a land for mana, add an additional {2}.")]
    public void AWordTheFamilyDoesNotCarryLeavesTheLineUnread(string line) =>
        Family.Read(new CardEntity { Name = "Source", TypeLine = "Enchantment", OracleText = line }, line).Should().BeNull();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_AddsItsMana_AtTwoSeats(string name) => await Play(name);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_AddsItsMana_AtFourSeats(string name)
    {
        using var floor = Table.SeatAtLeast(4);
        await Play(name);
    }

    private static async Task Play(string name)
    {
        var line = Family.LinesOf(name).Should().ContainSingle($"{name} prints one such line").Subject.Text;
        var (_, named, other) = Wordings.First(w => Matches(w.Line, line));
        await Plays(line, (game, you) => game.Place(you, name), named, other);
    }

    // A card's line names the same permanent as a wording above; only the added symbols may differ.
    private static bool Matches(string wording, string line) => wording.Split(',')[0] == line.Split(',')[0];

    private static Permanent Source(TestGame game, Player player, string name) => name == "Treasure"
        ? TokenFactory.CreateTreasure(player, game.Services.Zones)
        : (Permanent)game.Place(player, name);

    private static async Task Plays(string line, Func<TestGame, Player, object> put, string named, string other)
    {
        using var game = Table.New(Variant.Plain);
        var you = Table.Of(game).You;
        put(game, you);
        var everyone = !line.StartsWith("Whenever you tap", StringComparison.Ordinal);
        var adds = line[line.LastIndexOf("add", StringComparison.Ordinal)..];
        foreach (var player in game.Players)
        {
            var counted = everyone || ReferenceEquals(player, you);
            var produced = await Tap(game, player, Source(game, player, named));
            var expected = produced.ToList();
            if (counted)
                expected.AddRange(adds.Contains("any type", StringComparison.Ordinal)
                    ? [produced[0]]
                    : ManaUnit.Of(ManaCost.Parse(string.Concat(Regex.Matches(adds, @"\{.\}").Select(m => m.Value))),
                        default, ManaDuration.Step).Select(u => u.Color));
            player.ManaPool.Units.Select(u => u.Color).Should().BeEquivalentTo(expected,
                "{0}: {1} tapped {2}", line, player.Name, named);
            game.Services.Stack.Count.Should().Be(0, "a triggered mana ability never uses the stack (CR 605.4a)");
            foreach (var seat in game.Players.Where(p => p != player)) seat.ManaPool.Total.Should().Be(0);
            player.EmptyManaPool();

            var made = await Tap(game, player, Source(game, player, other));
            player.ManaPool.Units.Select(u => u.Color).Should().BeEquivalentTo(made,
                "{0}: {1} is not what the line names", line, other);
            player.EmptyManaPool();
        }
    }

    // The first mana ability of the permanent, through the action a seat takes.
    private static async Task<IReadOnlyList<ManaColor>> Tap(TestGame game, Player player, Permanent source)
    {
        var ability = Majik.Core.Payments.Payment.AbilitiesOf(source, game.Services.Effects).First();
        (await game.ActAsync(player, new PriorityAction.ActivateManaAbility(source, ability))).Should().BeTrue();
        return ManaUnit.Of(ability.ManaGenerated, default, ManaDuration.Step).Select(u => u.Color).ToList();
    }
}
