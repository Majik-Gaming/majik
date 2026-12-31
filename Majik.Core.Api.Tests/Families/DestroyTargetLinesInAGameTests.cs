using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The family of a printed line that is wholly "Destroy target [kinds of permanent]." (CR 701.8), where the
/// kinds are card types only: "creature", "artifact or enchantment",
/// "artifact, enchantment, or planeswalker", "permanent", "nonland
/// permanent". Every card with a definition that prints the line is cast in
/// a real game at a permanent of each card type: one of a printed kind is
/// destroyed, whoever controls it; one of another kind is no target; an
/// indestructible one is a target and stays (CR 702.12b). A line with any
/// other condition ("nonblack", "with flying", "tapped") is not read. The
/// citation is <c>family:destroy-target(artifact or enchantment)</c>. The paid self-sacrifice activation uses the
/// same target and destruction, with <c>family:destroy-target(paid-sacrifice;artifact or enchantment)</c>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily("destroy-target")]
public sealed class DestroyTargetLinesInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
        new DestroyTargetLinesInAGameTests().EveryDestroyTargetLine_DestroysAPermanentOfAPrintedKind_AndTargetsNoOther(name), containedFaults: true);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("destroy-target");
    private static readonly CyclingFamily Cycling = new();
    private static readonly ConvokeKeywordFamily PaymentKeywords = new();
    private static readonly FlashbackKeywordFamily Flashback = new();
    private static readonly Majik.Core.CardText.Families.SuspendKeywordFamily Suspend = new();

    private const string Siege = "Invasion of Gobakhan // Lightshield Array";

    // Every permanent type of CR 110.4, written out here and not taken from the family.
    internal static readonly string[] Types = ["artifact", "battle", "creature", "enchantment", "land", "planeswalker"];

    internal static IReadOnlyList<string>? Kinds(string phrase)
    {
        if (phrase == "permanent") return Types;
        if (phrase == "nonland permanent") return Types.Where(t => t != "land").ToList();
        var parts = phrase.Replace(", or ", ", ", StringComparison.Ordinal).Replace(" or ", ", ", StringComparison.Ordinal).Split(", ");
        return parts.All(Types.Contains) && parts.Distinct().Count() == parts.Length ? parts : null;
    }

    /// <summary>A permanent of exactly one card type each.</summary>
    internal static readonly IReadOnlyDictionary<string, string> Example = new Dictionary<string, string>()
    {
        ["artifact"] = "Lotus Petal", ["creature"] = "Grizzly Bears", ["enchantment"] = "Seal of Fire",
        ["land"] = "Forest", ["planeswalker"] = "Karn Liberated", ["battle"] = Siege,
    };

    public static TheoryData<string> Cards() => Family.Cards();

    /// <summary>The life a revolt paragraph gives whoever resolves the spell after a permanent of theirs left.</summary>
    internal static int RevoltLife(CardEntity row) => System.Text.RegularExpressions.Regex.Match(row.OracleText ?? "",
        @"Revolt — If a permanent left the battlefield under your control this turn, you gain (\d+) life\.") is { Success: true } rider
        ? int.Parse(rider.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;

    // Also play destruction spells with an independent ability such as cycling, flashback, storm or suspend.
    // The paid sacrifice activation is played on generated cards, including flash and combat keyword siblings.
    public static bool Plays(CardEntity card, PrintedLine line)
    {
        // A card whose paragraphs make one spell, this destruction first, is played whole (CR 608.2c).
        if (SplitSpellPrinting.IsFuseSpellPair(card))
            return NamedCardFactory.DeclaredDefinitionOf(card.Name) is { HasFusableSpellFaces: true };
        if (SpellParagraphsInAGameTests.Composes(card.Name)) return true;

        if (!line.Text.StartsWith("Destroy target ", StringComparison.Ordinal))
            return NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

        var siblings = PrintedLines.Of(card).Where(other => other.Number > 0 && other.Number != line.Number
            && new Majik.Core.CardText.Families.PrintedSacrificeCostFamily().Read(card, other) is null).Take(2).ToArray();
        return siblings.Length == 0 || siblings is [var sibling]
            && (Cycling.Read(card, sibling.RecordText) is { } cycling && Cycling.Define(cycling) is not null
                || Flashback.Read(card, sibling.RecordText) is not null && NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
                || DiscardCastLineGames.IsIndependentPrice(card, sibling)
                || OptionalCastPriceInAGameTests.PlaysPrice(card, sibling)
                || AlternativeCastPriceInAGameTests.PlaysPrice(card, sibling)
                || PaymentKeywords.Read(card, sibling) is not null || OwnSpellCostInAGameTests.PlaysCost(card, sibling)
                || Suspend.Read(card, sibling) is not null && SuspendDefinitionsInAGameTests.Selects(card)
                || (UncounterableSibling.Is(card, sibling) || StormKeywordProofTests.ReadsStorm(card, sibling)
                    || CascadeKeywordProofTests.ReadsCascade(card, sibling))
                    && NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task EveryDestroyTargetLine_DestroysAPermanentOfAPrintedKind_AndTargetsNoOther(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        if (SplitSpellPrinting.IsFuseSpellPair(row))
        {
            await FusedSplitSpellsInAGameTests.PlayWay(name, CastOptions.SplitLeftId);
            await FusedSplitSpellsInAGameTests.PlayWay(name, CastOptions.SplitRightId);
            return;
        }
        var line = Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Subject;
        if (Family.Define(line.Reading) is not null)
        {
            await ThrashingBrontodonInAGameTests.PlayTargets(name);
            return;
        }
        var kinds = Kinds(line.Text["Destroy target ".Length..^1])!;

        foreach (var type in Types)
        {
            // An opponent's permanent, and the caster's own ("target", not "you don't control").
            foreach (var own in new[] { false, true })
            {
                using var game = new TestGame(alice: new(Deck: CascadeKeywordProofTests.ReadsCascade(row) ? [] : ScenarioKit.Library));
                var card = SpellLines.InHandWithItsMana(game, row);
                var controller = own ? game.Alice : game.Bob;
                var target = await Arrive(game, controller, Example[type]);
                var others = Types.Where(t => t != type && t is not ("planeswalker" or "battle"))
                    .Select(t => (Permanent)game.Place(game.Bob, Example[t])).ToList();
                var cast = await game.CastAsync(game.Alice, card, target);
                if (kinds.Contains(type))
                {
                    cast.Should().BeTrue($"{Example[type]} is {type}: {name} targets it ({CardImplementation.RefusalOf(card)?.Reason})");
                    await game.ResolveAsync();
                    target.Zone.Should().Be(ZoneType.Graveyard, $"{name} destroys the {type} it targets (CR 701.8a)");
                    target.Owner.Should().Be(controller);
                    SpellLines.HasResolved(game, card, row);
                }
                else
                {
                    SpellLines.WasRefused(game, card, cast, $"{Example[type]} is {type}, which {name} does not print: it is no target (CR 115.1a)");
                    target.Zone.Should().Be(ZoneType.Battlefield);
                }
                others.Should().OnlyContain(o => o.Zone == ZoneType.Battlefield, "only the target is destroyed");
                // CR 608.2c: a revolt rider sees the caster's own permanent the first instruction has just destroyed.
                var gained = own && kinds.Contains(type) ? RevoltLife(row) : 0;
                (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((20 + gained, 20));
            }
        }

        // Indestructible: a legal target that is not destroyed (CR 702.12b).
        // Darksteel Citadel is a land too, so a "nonland permanent" spell may not target it.
        var lasting = kinds.Contains("land") || kinds.Contains("artifact") && !line.Text.Contains("nonland", StringComparison.Ordinal)
            ? "Darksteel Citadel"
            : kinds.Contains("creature") ? "Darksteel Colossus" : null;
        if (lasting is not null)
        {
            using var game = new TestGame(alice: new(Deck: CascadeKeywordProofTests.ReadsCascade(row) ? [] : ScenarioKit.Library));
            var card = SpellLines.InHandWithItsMana(game, row);
            var target = (Permanent)game.Place(game.Bob, lasting);
            (await game.CastAsync(game.Alice, card, target)).Should().BeTrue($"{lasting} is a legal target");
            await game.ResolveAsync();
            target.Zone.Should().Be(ZoneType.Battlefield, $"{lasting} is indestructible: \"destroy\" does not destroy it (CR 702.12b)");
            SpellLines.HasResolved(game, card, row);
        }
    }

    /// <summary>The permanent on the battlefield; a planeswalker or battle enters, so it has its loyalty or defense.</summary>
    internal static async Task<Permanent> Arrive(TestGame game, Majik.Core.Players.Player controller, string name) =>
        name == Siege || EmbeddedCardRepository.Shared.GetByName(name)!.TypeLine.Contains("Planeswalker", StringComparison.Ordinal)
            ? (Permanent)await game.EnterAsync(controller, name)
            : (Permanent)game.Place(controller, name);
}
