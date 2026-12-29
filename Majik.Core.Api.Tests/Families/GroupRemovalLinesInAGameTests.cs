using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6518 — the family of an instant's or sorcery's printed line that is wholly "Destroy all [group]." or "Exile all
/// [group]." (CR 701.8, 701.13). Every card with a definition that prints such a line is cast in a real game of three
/// seats, each with the same board; what leaves is judged by the table below, written from the printed words and not taken
/// from the family. A wording with no entry fails: add the entry with the card. The citation is
/// <c>family:group-removal(destroy;all creatures)</c>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("group-removal")]
public sealed class GroupRemovalLinesInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new GroupRemovalLinesInAGameTests().EveryGroupRemovalLine_TakesExactlyThePrintedGroup_FromEverySeat(name));

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Force of Despair"] = "#350972447: The legacy spell still uses its own sweep. Its pitch cost has no definition reader.",
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("group-removal");

    /// <summary>The X announced for a card that has one.</summary>
    private const int X = 3;

    private sealed record Member(string Name, int Mv, string Types, int Power = 0, string Colour = "", string Has = "")
    {
        public bool Is(string type) => Types.Split(' ').Contains(type);
        public bool With(string word) => Has.Split(' ').Contains(word);
        public bool Creature => Is("creature");
        public bool Land => Is("land");
    }

    private const string TokenName = "Bear token";

    // Colour, power and the words in "Has" are each card's printed ones; Runeclaw Bear's power counts its +1/+1 counter.
    private static readonly Member[] Board =
    [
        new("Grizzly Bears", 2, "creature", 2, "green", "shield"),
        new("Elite Vanguard", 1, "creature", 2, "white"),
        new("Serra Angel", 5, "creature", 4, "white", "flying"),
        new("Hill Giant", 4, "creature", 3, "red", "enchanted"),
        new("Runeclaw Bear", 2, "creature", 3, "green", "counter"),
        new("Gray Ogre", 3, "creature", 2, "red", "tapped"),
        new("Goblin Piker", 2, "creature", 2, "red", "goblin"),
        new("Ornithopter", 0, "artifact creature", 0, Has: "flying"),
        new("Darksteel Myr", 3, "artifact creature", 0, Has: "indestructible"),
        new("Nyxborn Courser", 3, "enchantment creature", 2, "white"),
        new(TokenName, 0, "creature", 2, "green", "token"),
        new("Sol Ring", 1, "artifact"),
        new("Gilded Lotus", 5, "artifact"),
        new("Seat of the Synod", 0, "artifact land"),
        new("Seal of Fire", 1, "enchantment", Colour: "red"),
        new("Pacifism", 2, "enchantment", Colour: "white", Has: "aura"),
        new("Karn Liberated", 7, "planeswalker"),
        new("Forest", 0, "land", Has: "basic forest"),
        new("Plains", 0, "land", Has: "basic plains"),
        new("Tropical Island", 0, "land", Has: "forest island"),
    ];

    /// <summary>The printed line, and whether it takes a permanent; <c>opposing</c> is "the caster does not control it".</summary>
    private static readonly Dictionary<string, Func<Member, bool, bool>> Takes = new(StringComparer.Ordinal)
    {
        ["Destroy all creatures."] = (m, _) => m.Creature,
        ["Destroy all creatures you don't control. They can't be regenerated."] = (m, opposing) => m.Creature && opposing,
        ["Destroy each creature with mana value 3 or less."] = (m, _) => m.Creature && m.Mv <= 3,
        ["Destroy all creatures. They can't be regenerated."] = (m, _) => m.Creature,
        ["Exile all creatures."] = (m, _) => m.Creature,
        ["Destroy all artifacts."] = (m, _) => m.Is("artifact"),
        ["Destroy each artifact with mana value X or less."] = (m, _) => m.Is("artifact") && m.Mv <= X,
        ["Destroy all artifacts. They can't be regenerated."] = (m, _) => m.Is("artifact"),
        ["Destroy each nonland artifact with mana value 4 or less."] = (m, _) => m.Is("artifact") && !m.Land && m.Mv <= 4,
        ["Destroy all enchantments."] = (m, _) => m.Is("enchantment"),
        ["Destroy all lands."] = (m, _) => m.Land,
        ["Destroy all nonbasic lands."] = (m, _) => m.Land && !m.With("basic"),
        ["Destroy all Forests."] = (m, _) => m.With("forest"),
        ["Destroy all Islands."] = (m, _) => m.With("island"),
        ["Destroy all Plains."] = (m, _) => m.With("plains"),
        ["Destroy all Auras."] = (m, _) => m.With("aura"),
        ["Destroy all Goblins."] = (m, _) => m.With("goblin"),
        ["Destroy all non-Aura enchantments."] = (m, _) => m.Is("enchantment") && !m.With("aura"),
        ["Destroy all artifacts and enchantments."] = (m, _) => m.Is("artifact") || m.Is("enchantment"),
        ["Destroy all creatures and lands."] = (m, _) => m.Creature || m.Land,
        ["Destroy all artifacts, creatures, and enchantments."] = (m, _) => m.Is("artifact") || m.Creature || m.Is("enchantment"),
        ["Destroy all artifacts, creatures, and lands. They can't be regenerated."] = (m, _) => m.Is("artifact") || m.Creature || m.Land,
        ["Destroy all white permanents."] = (m, _) => m.Colour == "white",
        ["Destroy all white creatures."] = (m, _) => m.Creature && m.Colour == "white",
        ["Destroy all green creatures."] = (m, _) => m.Creature && m.Colour == "green",
        ["Destroy all green creatures. They can't be regenerated."] = (m, _) => m.Creature && m.Colour == "green",
        ["Destroy all nontoken creatures."] = (m, _) => m.Creature && !m.With("token"),
        ["Destroy all nonwhite creatures."] = (m, _) => m.Creature && m.Colour != "white",
        ["Destroy all nonartifact creatures."] = (m, _) => m.Creature && !m.Is("artifact"),
        ["Destroy all nonenchantment creatures."] = (m, _) => m.Creature && !m.Is("enchantment"),
        ["Destroy all tapped creatures."] = (m, _) => m.Creature && m.With("tapped"),
        ["Destroy all creatures with flying."] = (m, _) => m.Creature && m.With("flying"),
        ["Destroy all creatures with power 4 or greater. They can't be regenerated."] = (m, _) => m.Creature && m.Power >= 4,
        ["Destroy all creatures with no counters on them."] = (m, _) => m.Creature && !m.With("counter"),
        ["Destroy all creatures that aren't enchanted. They can't be regenerated."] = (m, _) => m.Creature && !m.With("enchanted"),
        ["Destroy all creatures with mana value 3 or less."] = (m, _) => m.Creature && m.Mv <= 3,
        ["Destroy all creatures with mana value X or less."] = (m, _) => m.Creature && m.Mv <= X,
        ["Destroy all nonland permanents."] = (m, _) => !m.Land,
        ["Exile all nonland permanents."] = (m, _) => !m.Land,
        ["Destroy all nonartifact permanents."] = (m, _) => !m.Is("artifact"),
        ["Destroy all nonland permanents with mana value 1 or less."] = (m, _) => !m.Land && m.Mv <= 1,
        ["Destroy each nonland permanent with mana value X or less."] = (m, _) => !m.Land && m.Mv <= X,
        ["Destroy all nonland permanents your opponents control."] = (m, opposing) => !m.Land && opposing,
    };

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryGroupRemovalLine_TakesExactlyThePrintedGroup_FromEverySeat(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Subject;
        Takes.Should().ContainKey(line.Text, $"the group {name} prints is written out in this test");
        var takes = Takes[line.Text];
        var exiles = line.Text.StartsWith("Exile ", StringComparison.Ordinal);
        var noRegeneration = line.Text.EndsWith("can't be regenerated.", StringComparison.Ordinal);

        // A card may go on to draw (CR 704.5b: from an empty library its controller would lose).
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new());
        NodePilot.Table.Count();
        var board = new List<(Player Seat, Member Member, Permanent Permanent)>();
        foreach (var seat in game.Players)
        {
            foreach (var member in Board) board.Add((seat, member, await Arrive(game, seat, member)));
            var giant = board.Single(b => b.Seat == seat && b.Member.With("enchanted")).Permanent;
            board.Single(b => b.Seat == seat && b.Member.With("aura")).Permanent.AttachTo(giant);
        }

        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var hasX = row.ManaCost!.Contains("{X}", StringComparison.Ordinal);
        game.AddMana(game.Alice, SpellLines.Mana(row.ManaCost.Replace("{X}", hasX ? $"{{{X}}}" : "", StringComparison.Ordinal)));
        if (hasX) game.Script(game.Alice).QueueX(X);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(card)?.Reason})");
        await game.ResolveAsync();

        foreach (var (seat, member, permanent) in board)
        {
            var taken = takes(member, seat != game.Alice);
            // CR 701.19c, 702.12b: a shield saves unless the text says it cannot; indestructible stops destroy, not exile.
            var leaves = taken && (exiles || (!member.With("indestructible") && (noRegeneration || !member.With("shield"))));
            // CR 704.5m: an Aura whose creature has left goes to its owner's graveyard.
            var falls = !leaves && member.With("aura") && board.Single(b => b.Seat == seat && b.Member.With("enchanted")) is var host
                && takes(host.Member, seat != game.Alice);
            var expected = leaves ? (exiles ? ZoneType.Exile : ZoneType.Graveyard) : falls ? ZoneType.Graveyard : ZoneType.Battlefield;
            var why = $"{name} {(taken ? "takes" : "does not take")} {seat.Name}'s {member.Name}";
            if (member.With("token") && leaves)
                permanent.Zone.Should().NotBe(ZoneType.Battlefield, why);
            else
                permanent.Zone.Should().Be(expected, why);
        }

        card.Zone.Should().Be(ZoneType.Graveyard, $"{name} resolved");
        game.Players.Select(p => p.LifeTotal).Should().AllBeEquivalentTo(20);
    }

    /// <summary>The member on <paramref name="seat"/>'s battlefield, with its shield or counter.</summary>
    private static async Task<Permanent> Arrive(TestGame game, Player seat, Member member)
    {
        var permanent = member.With("token")
            ? TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(2, 2,
                Subtypes: [CardSubtype.Bear], Colors: [ManaColor.Green]), seat, game.Services.Zones)
            : member.Is("planeswalker")
                ? (Permanent)await game.EnterAsync(seat, member.Name)
                : (Permanent)game.Place(seat, member.Name);
        if (member.With("shield")) ((Creature)permanent).AddRegenerationShield();
        if (member.With("counter")) permanent.Counters.Add(CounterType.PlusOnePlusOne, 1);
        if (member.With("tapped")) permanent.Tap();
        return permanent;
    }
}
