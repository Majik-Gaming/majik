using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>
/// #6489, #6425, #4870 — the printed tapped-entry lines of a complete record against the replacements the named build
/// registered (CR 614.1c, 614.1d, 614.12): a condition held as data by its number, a reveal by its two types and its
/// exception, and on a generated definition the unconditional line too.
/// Each occurrence uses its own registration. Legacy land-count and subtype predicates are probed on boards
/// that separate the printed conditions. The general comparison of static and replacement lines is #6321's.
/// </summary>
internal static class ConstructedEntryReplacements
{
    private const string ControlPrefix = "This land enters tapped unless you control ";

    private static readonly EntersTappedUnlessPlayerLifeFamily Life = new();
    private static readonly EntersTappedUnlessBasicLandsFamily BasicLands = new();
    private static readonly EntersTappedUnlessYouControlFamily YouControl = new();
    private static readonly EntersTappedUnlessMoreOtherLandsFamily MoreOtherLands = new();
    private static readonly EntersTappedUnlessFewerOtherLandsFamily FewerOtherLands = new();
    private static readonly EntersTappedFamily Tapped = new();
    private static readonly EntersTappedUnlessOpponentCountFamily Opponents = new();
    private static readonly EntersTappedUnlessOpponentsLandsFamily OpponentsLands = new();
    private static readonly PayLifeOrEntersTappedFamily PayLife = new();
    private static readonly RevealOrEntersTappedFamily Reveal = new();

    /// <summary>The entry replacements of one build by the card each belongs to: read once for each build.</summary>
    internal static ILookup<Card, IReplacementEffect<ZoneMoveIntent>> Index(ReplacementBus bus) =>
        bus.Registered<ZoneMoveIntent>().Select(r => (Card: bus.MadeFor(r), Replacement: r))
            .Where(entry => entry.Card is not null)
            .ToLookup(entry => entry.Card!, entry => entry.Replacement, EqualityComparer<Card>.Default);

    /// <param name="installed">The card's own registrations.</param>
    /// <param name="unconditional">Whether the unconditional line is compared too: the card is a generated
    /// definition.</param>
    internal static (List<string> Problems, int Compared) Check(CardEntity row, Card card,
        IEnumerable<IReplacementEffect<ZoneMoveIntent>> installed, bool unconditional, Action<int>? claimLine = null)
    {
        var problems = new List<string>();
        var compared = 0;
        var open = installed.ToList();
        // Read the printed words independently of both the citation and the frame the generator produced.
        foreach (var line in PrintedLines.Of(row).Skip(1))
        {
            var conditional = line.Text.StartsWith("This land enters tapped unless ", StringComparison.Ordinal);
            var reveal = Reveal.Read(row, line.RecordText);
            var payment = PayLife.Read(row, line.RecordText);
            if (!conditional && reveal is null && payment is null
                && !(unconditional && Tapped.Read(row, line.RecordText) is not null)) continue;

            compared++;
            claimLine?.Invoke(line.Number);
            var face = ConstructedLines.FaceOf(row, line.Face);
            bool Matches(IReplacementEffect<ZoneMoveIntent> live)
            {
                // A reveal and an optional payment ask their controller (Rule 614.12a).
                if (live.OneShot || live.RequiresChoice != (reveal is not null || payment is not null)
                    || !ReferenceEquals(live.EntryAbilitySource, card)) return false;
                if (live is FaceReplacement<ZoneMoveIntent> f)
                {
                    if (f.FaceOrdinal != face || !ReferenceEquals(f.Source, card) || !ReferenceEquals(f.Inner, f.Tag))
                        return false;
                    if (reveal is not null) return MatchesReveal(reveal, f.Inner);
                    if (payment is not null) return MatchesPayment(payment, f.Inner);
                    return conditional ? MatchesCondition(row, line, card, f.Inner) : f.Inner is EntersTappedReplacement;
                }

                // A single-face legacy build registers its replacement directly.
                if (payment is not null) return !unconditional && face == 0 && MatchesPayment(payment, live);
                return conditional && LineText.HasOneFace(row) && face == 0
                    && (live is ConditionalEntersTappedReplacement { Condition: null }
                        || !unconditional && live is ConditionalEntersTappedReplacement { Condition: PermanentsControlled })
                    && MatchesCondition(row, line, card, live);
            }

            var matches = open.Where(Matches).ToList();
            if (matches.Count != 1)
                problems.Add($"{row.Name} (face {line.Face ?? row.Name}, {line.Section}) line {line.Number} " +
                    $"[{line.RecordText}]: expected one matching installed replacement, found {matches.Count}");
            else open.Remove(matches[0]);
        }

        // Even a card with no printed entry must not acquire the typed condition or a definition's reveal.
        foreach (var extra in open.Where(r => r.Tag is ConditionalEntersTappedReplacement { Condition: not null }
                or RevealCardFromHandReplacement { FromDefinition: true }
            || (unconditional && r.Tag is PayLifeOrEntersTappedReplacement)
            || (compared > 0 && r.Tag is EntersTappedReplacement or ConditionalEntersTappedReplacement)))
            problems.Add($"{row.Name}: a tapped-entry replacement no line accounts for: " +
                $"{(extra.Tag as ConditionalEntersTappedReplacement)?.Condition?.ToString() ?? extra.Tag?.GetType().Name}");
        return (problems, compared);
    }

    // By value: the types in the printed order, and "or you control one" exactly when the line prints it.
    private static bool MatchesReveal(LineReading reading, IReplacementEffect<ZoneMoveIntent> effect)
    {
        const string orControl = " or control";
        var control = reading.Parameters.EndsWith(orControl, StringComparison.Ordinal);
        var types = (control ? reading.Parameters[..^orControl.Length] : reading.Parameters)
            .Split(" or ").Select(Enum.Parse<CardSubtype>).ToArray();
        return effect is RevealCardFromHandReplacement { FromDefinition: true } live
            && live.AnyOf.SequenceEqual(types)
            && Equals(live.OrElse,
                control ? new PermanentsControlled(CountedControl.You, 1, ObjectFilter.Is(types[0])) : null);
    }

    private static bool MatchesPayment(LineReading reading, IReplacementEffect<ZoneMoveIntent> effect) =>
        effect is PayLifeOrEntersTappedReplacement live && live.Life == int.Parse(reading.Parameters, CultureInfo.InvariantCulture);

    private static bool MatchesCondition(CardEntity row, PrintedLine line, Card card, IReplacementEffect<ZoneMoveIntent> effect)
    {
        if (effect is not ConditionalEntersTappedReplacement live) return false;
        if (Life.Read(row, line.RecordText) is { } reading)
            return live.Condition is APlayerHasLifeAtMost condition
                && condition.Life == int.Parse(reading.Parameters, CultureInfo.InvariantCulture);

        // By value: the side, the number, the filter and "or fewer" each. A condition no line here reads fails.
        if (BasicLands.Read(row, line.RecordText) is { } counted && live.Condition is PermanentsControlled)
            return live.Condition.Equals(new PermanentsControlled(CountedControl.You,
                int.Parse(counted.Parameters, CultureInfo.InvariantCulture),
                ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSupertype.Basic)));

        // A fast or slow land: your own lands, "or fewer" or "or more", with the printed number (CR 614.12).
        var fewer = FewerOtherLands.Read(row, line.RecordText);
        if ((fewer ?? MoreOtherLands.Read(row, line.RecordText)) is { } others && live.Condition is PermanentsControlled)
            return live.Condition.Equals(new PermanentsControlled(CountedControl.You,
                int.Parse(others.Parameters, CultureInfo.InvariantCulture), ObjectFilter.Is(CardType.Land), fewer is not null));

        var subtype = ReadSubtypeCount(line.Text);
        if (subtype is { } countedSubtype && live.Condition is PermanentsControlled installed)
        {
            var expected = new PermanentsControlled(CountedControl.You, countedSubtype.Count, ObjectFilter.Is(countedSubtype.Type));
            return installed == expected
                && (!countedSubtype.Other || ExcludesEntering(installed, countedSubtype.Type));
        }

        // A check land: one permanent of the two types, in the printed order. A build from text still holds a
        // predicate, which the boards below probe.
        if (YouControl.Read(row, line.RecordText) is { } either && live.Condition is PermanentsControlled)
        {
            var named = either.Parameters.Split(" or ").Select(Enum.Parse<CardSubtype>).ToArray();
            return live.Condition.Equals(EntersTappedUnlessYouControlFamily.Ability(named[0], named[1]).Condition);
        }

        if (Opponents.Read(row, line.RecordText) is { } players)
            return Equals(live.Condition, new OpponentsAtLeast(int.Parse(players.Parameters, CultureInfo.InvariantCulture)));
        if (OpponentsLands.Read(row, line.RecordText) is { } theirs)
            return Equals(live.Condition, new PermanentsControlled(CountedControl.YourOpponents,
                int.Parse(theirs.Parameters, CultureInfo.InvariantCulture), ObjectFilter.Is(CardType.Land)));

        // Pre-definition lands still use delegates. Exercise the actual registration on both sides of
        // the printed boundary. Unknown predicates fail closed until their comparisons are supplied.
        if (live.Condition is not null) return false;
        bool Taps(params string[] lands)
        {
            using var game = new TestGame();
            foreach (var land in lands) game.Place(game.Alice, land);
            var move = new ZoneMoveIntent(card, ZoneType.Library, ZoneType.Battlefield, game.Alice);
            return live.Preview(move, [])!.EntersTapped;
        }

        if (!line.Text.StartsWith(ControlPrefix, StringComparison.Ordinal)) return false;
        var words = line.Text[ControlPrefix.Length..];
        switch (words)
        {
            case "two or fewer other lands.":
                return !Taps() && !Taps("Forest", "Wastes") && Taps("Forest", "Wastes", "Mutavault");
            case "two or more other lands.":
                return Taps() && Taps("Forest") && !Taps("Forest", "Mutavault");
            case "two or more basic lands.":
                return Taps("Forest") && Taps("Forest", "Mutavault") && !Taps("Forest", "Wastes");
        }

        if (subtype is { Other: true } other)
        {
            var land = other.Type.ToString();
            var wrong = other.Type == CardSubtype.Island ? "Forest" : "Island";
            var oneFewer = Enumerable.Repeat(land, other.Count - 1).ToArray();
            return Taps([.. oneFewer, wrong]) && !Taps([.. oneFewer, land]);
        }

        string[] types = ["Plains", "Island", "Swamp", "Mountain", "Forest"];
        var allowed = types.Where(type => words.Contains(type, StringComparison.Ordinal)).ToArray();
        var printed = words.TrimEnd('.').Split(" or ");
        return printed.Length is 1 or 2 && allowed.Length == printed.Length
            && allowed.All(type => printed.Contains($"{LineText.Article(type)} {type}"))
            && Taps() && types.All(type => Taps(type) != allowed.Contains(type));
    }

    private static (CardSubtype Type, int Count, bool Other)? ReadSubtypeCount(string text)
    {
        if (!text.StartsWith(ControlPrefix, StringComparison.Ordinal) || !text.EndsWith('.')) return null;
        var words = text[ControlPrefix.Length..^1];
        if (words.Split(' ', 2) is [var article, var name] && article == LineText.Article(name)
            && BasicLandWords.Singular.TryGetValue(name, out var single))
            return (single, 1, false);

        if (words.Split(" or more other ", StringSplitOptions.None) is [var number, var plural]
            && BasicLandWords.Plural.TryGetValue(plural, out var type)
            && SpellTemplateHelpers.WordToInt(number) is > 0 and var count)
            return (type, count, true);
        return null;
    }

    private static bool ExcludesEntering(PermanentsControlled condition, CardSubtype subtype)
    {
        using var game = new TestGame();
        var entering = game.Place(game.Alice, subtype.ToString());
        for (var i = 1; i < condition.Count; i++) game.Place(game.Alice, subtype.ToString());
        // The entering object is normally absent. Present it here so counting it crosses the printed boundary (CR 614.12).
        return !condition.Holds(game.Alice, entering);
    }
}
