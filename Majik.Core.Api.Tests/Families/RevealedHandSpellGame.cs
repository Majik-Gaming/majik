using System.Globalization;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RevealedHandSpellGame : BoardSpellGame
{
    internal const string Partition = "revealed-hand";
    internal const string Discard = ". That player discards that card";
    internal const string Reveal = "target player reveals their hand. You choose ";
    internal const string SampleWords = Reveal + "a nonland card from it" + Discard + ". You lose 2 life";
    internal override string Row => Partition;
    internal override string Words => SampleWords;
    internal override bool SharesItsBoardWithMutants => true;
    internal override bool TargetsAnOpponent(string words) => words.StartsWith("target opponent", StringComparison.Ordinal);

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("from it", "from their graveyard", StringComparison.Ordinal),
        Words.Replace("that card", "another card", StringComparison.Ordinal),
        Words.Replace("You choose", "You may choose", StringComparison.Ordinal),
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var nounStart = words.IndexOf("You choose ", StringComparison.Ordinal) + "You choose ".Length;
        var nounEnd = words.IndexOf(" from it", nounStart, StringComparison.Ordinal);
        var noun = words[nounStart..nounEnd];
        var tail = words[(nounEnd + " from it".Length)..];
        var (good, other, bad) = (noun, tail) switch
        {
            ("a nonland card", var suffix) when suffix.StartsWith(" with mana value 3 or less", StringComparison.Ordinal)
                => ("Jace Beleren", "Lightning Bolt", "Hill Giant"),
            ("a card", var suffix) when suffix.StartsWith(" with mana value 4 or greater", StringComparison.Ordinal)
                => ("Hill Giant", "Wrath of God", "Jace Beleren"),
            ("a card", var suffix) when suffix.StartsWith(" with mana value 3 or greater", StringComparison.Ordinal)
                => ("Jace Beleren", "Wrath of God", "Grizzly Bears"),
            _ when tail.StartsWith(" with mana value ", StringComparison.Ordinal) => Witnesses(noun, tail),
            ("a noncreature, nonland card", _) => ("Lightning Bolt", "Counterspell", "Grizzly Bears"),
            ("an instant or sorcery card", _) => ("Lightning Bolt", "Wrath of God", "Grizzly Bears"),
            ("an artifact or creature card", _) => ("Grizzly Bears", "Sol Ring", "Lightning Bolt"),
            ("a creature or planeswalker card", _) => ("Grizzly Bears", "Jace Beleren", "Lightning Bolt"),
            ("a nonland permanent card", _) => ("Grizzly Bears", "Sol Ring", "Lightning Bolt"),
            ("a creature card", _) => ("Grizzly Bears", "Hill Giant", "Lightning Bolt"),
            ("a nonland card", _) => ("Grizzly Bears", "Lightning Bolt", "Island"),
            ("a card", _) => ("Island", "Grizzly Bears", null),
            _ => Witnesses(noun, tail),
        };
        var decline = bad is null ? null : game.Place(foe, bad, ZoneType.Hand);
        var otherCard = game.Place(foe, other, ZoneType.Hand);
        var chosen = casters.Select(caster => (caster, card: game.Place(foe, good, ZoneType.Hand))).ToArray();
        var discard = words.Contains(Discard, StringComparison.Ordinal);
        var loss = words.Contains(". You lose 2 life", StringComparison.Ordinal) ? 2 : 0;
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);
        var reveals = game.Record<CardRevealedEvent>();
        var discards = game.Record<DiscardedEvent>();
        var scry = words.EndsWith(". Scry 1", StringComparison.Ordinal)
            ? casters.Select(caster => (caster, top: caster.Zones.Library.GetCards().First())).ToArray() : [];
        foreach (var (caster, top) in scry) game.Script(caster).QueueScryDecision(new ScryAction.ScryDecision([top], []));

        foreach (var (caster, card) in chosen)
            game.Script(caster).QueueFromRevealed((shown, eligible) =>
            {
                Assert.Contains(otherCard, eligible);
                if (decline is not null)
                {
                    Assert.Contains(decline, shown);
                    Assert.DoesNotContain(decline, eligible);
                }
                return card;
            });

        return new Board(() => string.Join(",", chosen.Select(pick => pick.card.Zone == ZoneType.Exile
            || discard && pick.card.Zone == ZoneType.Graveyard)), string.Join(",", chosen.Select(_ => true)))
        {
            Chosen = [foe],
            Named = TargetsAnOpponent(words)
                ? [.. game.Players.Where(player => player != casters[0])] : [.. game.Players],
            Then = () =>
            {
                if (chosen.Length == 0) return Task.CompletedTask;
                Assert.Contains(reveals, reveal => reveal.Card == otherCard && reveal.From == ZoneType.Hand && reveal.Viewers is null);
                if (decline is not null) Assert.Equal(ZoneType.Hand, decline.Zone);
                Assert.Equal(ZoneType.Hand, otherCard.Zone);
                if (discard) Assert.All(chosen, pick => Assert.Contains(discards, e => e.Card == pick.card && e.Player == foe));
                else Assert.DoesNotContain(discards, e => e.Player == foe);
                Assert.All(scry, entry => Assert.Same(entry.top, entry.caster.Zones.Library.GetCards().Last()));
                Assert.All(game.Players, player =>
                    Assert.Equal(life[player] - loss * casters.Count(caster => caster == player), player.LifeTotal));
                return Task.CompletedTask;
            },
        };
    }

    private static readonly Lazy<CardEntity[]> Pool = new(() =>
        [.. EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(card => card.Layout == "normal" && card.Faces.Count == 0)]);

    // Build the board from the printed quality and the catalog characteristics, independently of the ability's filter.
    private static (string Good, string Other, string? Bad) Witnesses(string noun, string tail)
    {
        const string ManaValue = " with mana value ";
        var quality = noun == "a card" ? "" : noun[(noun.StartsWith("an ", StringComparison.Ordinal) ? 3 : 2)..^" card".Length];
        var bounds = tail.StartsWith(ManaValue, StringComparison.Ordinal) ? tail[ManaValue.Length..].Split(' ', 2) : [];
        var value = bounds.Length == 0 ? 0 : int.Parse(bounds[0], CultureInfo.InvariantCulture);
        var atMost = bounds.Length != 0 && bounds[1].StartsWith("or less", StringComparison.Ordinal);
        var (matches, misses) = (new List<string>(2), new List<string>(1));
        foreach (var card in Pool.Value)
        {
            var eligible = Describes(card, quality) && (bounds.Length == 0
                || (atMost ? card.Cmc.GetValueOrDefault() <= value : card.Cmc.GetValueOrDefault() >= value));
            if (eligible && matches.Count < 2 && !matches.Contains(card.Name)) matches.Add(card.Name);
            if (!eligible && misses.Count == 0) misses.Add(card.Name);
            if (matches.Count == 2 && misses.Count != 0) break;
        }
        Assert.NotEmpty(matches);
        return (matches[0], matches[^1], misses.FirstOrDefault());
    }

    internal static bool Describes(CardEntity card, string quality)
    {
        var types = card.TypeLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Has(string type) => types.Contains(type, StringComparer.OrdinalIgnoreCase);
        return quality switch
        {
            "" => true,
            "permanent" => Has("Artifact") || Has("Battle") || Has("Creature") || Has("Enchantment") || Has("Land") || Has("Planeswalker"),
            "historic" => Has("Artifact") || Has("Legendary") || Has("Saga"),
            "multicolored" => card.Colors.Count(character => character == '"') > 2,
            "noncreature, nonland" => !Has("Creature") && !Has("Land"),
            _ when quality.StartsWith("non", StringComparison.Ordinal) => !Describes(card, quality[3..]),
            _ when quality.Contains(" or ", StringComparison.Ordinal) => quality.Split([", ", " or "], StringSplitOptions.None)
                .Any(part => Describes(card, part.TrimStart().StartsWith("or ", StringComparison.Ordinal) ? part[3..] : part)),
            _ when quality.IndexOf(' ') is var space and > 0 =>
                Describes(card, quality[..space]) && Describes(card, quality[(space + 1)..]),
            "white" => card.Colors.Contains("\"W\"", StringComparison.Ordinal),
            "blue" => card.Colors.Contains("\"U\"", StringComparison.Ordinal),
            "black" => card.Colors.Contains("\"B\"", StringComparison.Ordinal),
            "red" => card.Colors.Contains("\"R\"", StringComparison.Ordinal),
            "green" => card.Colors.Contains("\"G\"", StringComparison.Ordinal),
            _ => Has(quality),
        };
    }
}

[Trait("Category", "Guard")]
public sealed class RevealedHandSpellProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = RevealedHandSpellGame.Partition;
    private static readonly RevealedHandSpellGame Game = new();

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{RevealedHandSpellGame.SampleWords}"));

    [Theory]
    [InlineData("an artifact card", "")]
    [InlineData("a blue instant card", " with mana value 2 or less")]
    [InlineData("a historic card", "")]
    [InlineData("a multicolored card", "")]
    [InlineData("an enchantment, instant, or sorcery card", "")]
    [InlineData("a noncreature, nonland card", " with mana value 2 or greater")]
    [InlineData("an Elf creature card", "")]
    public Task ThePrintedQualitySelectsFromTheRevealedHand(string quality, string bound) =>
        ProofRunner.For(new InstructionSpellProof()).Baseline(new LineReading(InstructionSpellFamily.FamilyName,
            $"{Row};{RevealedHandSpellGame.Reveal}{quality} from it{bound}{RevealedHandSpellGame.Discard}"));

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task Countered() => new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [SecondEffectCase]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task Replacement() => new InstructionSpellProof().Sweep(Row, Variant.Plain,
        (name, variant) => Game.Play(name, variant, 4, restInPeace: true), output);

    private Task Sweep(Variant variant) => new InstructionSpellProof().Sweep(Row, variant,
        (name, layout) => Game.PlayCard(name, layout), output);
}
