using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using static Majik.Core.Definitions.EffectDef;
using static Majik.Core.Definitions.EffectDef.LookRemainder;
using static Majik.Core.Definitions.EffectDef.TopTake;

namespace Majik.Core.CardText;

/// <summary>Battlefield destination clauses of the shared bounded library selection (CR 401.4, 608.2c, 614.12).</summary>
internal static partial class TopBattlefieldPhrase
{
    internal const string Label = "Strange new worlds — ";
    private const string BeforeEntry = "You may put one of them into your hand. Then ";
    private const string IfNoEntry = ". If you don't, put a card from among them into your hand";
    private const string Failed = ". Then put all cards revealed this way that weren't put onto the battlefield";
    private const string Bottom = "on the bottom of your library in ";

    [GeneratedRegex(@"^(?<verb>Put|You may put|put) (?<how>all |any number of |up to (?<cap>\w+) )?(?<noun>.+?) cards?(?: with (?<metric>total mana value|mana value|power) (?<bound>X|\d+) or (?<comparison>less|greater))? (?<reference>from among them|revealed this way) onto the battlefield(?<entry> tapped(?: and attacking)?)?(?: and up to one (?<hand>.+?) card from among them into your hand)?(?<fallback>\. If you don't, put a card from among them into your hand)?(?<join> and the rest|\. Put the rest|\. Then put all cards revealed this way that weren't put onto the battlefield) (?<rest>into your graveyard|into your hand|on the bottom of your library in (?:any order|a random order))$")]
    private static partial Regex Placement();

    internal static LookAssignments? Read(string text, TriggerAmountKind eventAmount)
    {
        var body = text.StartsWith(Label, StringComparison.Ordinal) ? text[Label.Length..] : text;
        var wording = body.Length != text.Length ? AssignmentWording.StrangeNewWorlds : AssignmentWording.Default;
        var dot = body.IndexOf(". ", StringComparison.Ordinal);
        if (dot < 0 || LookAssignmentsPhrase.ReadBattlefieldPrefix(body[..dot], eventAmount) is not { } count) return null;
        var tail = body[(dot + 2)..];
        var handSlot = TopHandSlot.None;
        if (tail.StartsWith(BeforeEntry, StringComparison.Ordinal))
        {
            handSlot = TopHandSlot.BeforeEntry;
            tail = tail[BeforeEntry.Length..];
        }
        var match = Placement().Match(tail);
        if (!match.Success) return null;
        string Part(string name) => match.Groups[name].Value;
        var may = Part("verb") == "You may put";
        var take = Part("how") switch
        {
            "all " => All, "any number of " => Any, "" => may ? Optional : RequiredOne, _ => Capped,
        };
        var kind = CardKindPhrase.ReadEntryWords(Part("noun"), take is Optional or RequiredOne);
        if (kind is null) return null;
        QuantityDef? keep = take switch
        {
            All or Any => null,
            Capped when Part("cap") == "X" => new QuantityDef.X(),
            Capped => LookAssignmentsPhrase.ReadNumber(Part("cap")),
            _ => new QuantityDef.Fixed(1),
        };
        if (take == Capped && keep is null) return null;
        var metric = Part("metric");
        var bound = Part("bound");
        var greater = Part("comparison") == "greater";
        var usesX = bound == "X";
        int? limit = int.TryParse(bound, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;
        if (metric.Length != 0 && limit is null && !usesX || greater && metric != "power"
            || usesX && metric != "mana value" || metric == "total mana value" && take != Capped) return null;

        var entry = Part("entry") switch
        {
            " tapped" => BattlefieldEntry.Tapped, " tapped and attacking" => BattlefieldEntry.Attacking, _ => BattlefieldEntry.Untapped,
        };
        var rest = Part("rest") switch
        {
            "into your hand" => ToHand, "into your graveyard" => ToGraveyard, Bottom + "any order" => ChosenBottom, _ => RandomBottom,
        };
        var join = Part("join");
        var reveal = body.StartsWith("Reveal ", StringComparison.Ordinal);
        var handKind = Part("hand") is { Length: > 0 } hand ? CardKindPhrase.ReadWords(hand) : null;
        if (match.Groups["hand"].Success)
        {
            if (handSlot != TopHandSlot.None || handKind is null || take != Capped || keep?.Printed != 1) return null;
            handSlot = TopHandSlot.WithEntry;
        }
        if (match.Groups["fallback"].Success)
        {
            if (handSlot != TopHandSlot.None || take != Optional || !join.StartsWith('.')) return null;
            handSlot = TopHandSlot.IfNoEntry;
        }
        if ((!reveal && (join == Failed || Part("reference") == "revealed this way"))
            || (handSlot == TopHandSlot.BeforeEntry) != (count is QuantityDef.TriggeringEventAmount { Kind: TriggerAmountKind.Attackers }))
            return null;
        var effect = new LookAssignments(count, keep, rest)
        {
            Take = take, Kind = kind, Destination = LookDestination.Battlefield, Entry = entry, Reveal = reveal, UpTo = may,
            SeparateRemainder = join.StartsWith('.'), RemainderIncludesFailedEntries = join == Failed,
            FromAmong = Part("reference") == "from among them",
            MaximumPower = metric == "power" && !greater ? limit : null,
            MinimumPower = metric == "power" && greater ? limit : null,
            MaximumManaValue = metric == "mana value" ? limit : null, ManaValueUsesX = usesX,
            TotalManaValue = metric == "total mana value" ? limit : null,
            HandSlot = handSlot, HandKind = handKind,
            Wording = wording,
        };
        return Print(effect) == text ? effect : null;
    }

    internal static string? Print(LookAssignments effect)
    {
        if (LookAssignmentsPhrase.TopWords(effect.Count) is not { } count || effect.Kind is not { } kind) return null;
        // CR 508.4. The attacking entry moves its one card alone: a remainder or a hand card of the same event has no route.
        if (effect.Entry == BattlefieldEntry.Attacking && (effect.Take is not (Optional or RequiredOne)
            || !effect.SeparateRemainder || effect.HandSlot != TopHandSlot.None)) return null;
        var show = effect.Reveal ? "Reveal" : "Look at";
        var noun = CardKindPhrase.PrintEntryWords(kind, effect.Take is Optional or RequiredOne);
        var keep = effect.Keep is QuantityDef.X ? "X" : LookAssignmentsPhrase.Number(effect.Keep?.Printed);
        var take = effect.Take switch
        {
            All => $"all {noun} cards",
            Any => $"any number of {noun} cards",
            Capped when keep is not null => $"up to {keep} {noun} {(keep == "one" ? "card" : "cards")}",
            Optional or RequiredOne => $"{noun} card",
            _ => null,
        };
        if (take is null) return null;
        var bound = effect.MinimumPower is { } minimum ? FormattableString.Invariant($" with power {minimum} or greater")
            : effect.MaximumPower is { } power ? FormattableString.Invariant($" with power {power} or less")
            : effect.TotalManaValue is { } total ? FormattableString.Invariant($" with total mana value {total} or less")
            : effect.ManaValueUsesX ? " with mana value X or less"
            : effect.MaximumManaValue is { } mana ? FormattableString.Invariant($" with mana value {mana} or less") : "";
        var entry = effect.Entry switch
        {
            BattlefieldEntry.Attacking => " tapped and attacking", BattlefieldEntry.Tapped => " tapped", _ => "",
        };
        var join = effect.RemainderIncludesFailedEntries ? Failed : effect.SeparateRemainder ? ". Put the rest" : " and the rest";
        var rest = effect.Remainder switch
        {
            ToHand => "into your hand", ToGraveyard => "into your graveyard",
            ChosenBottom => Bottom + "any order", RandomBottom => Bottom + "a random order", _ => null,
        };
        if (rest is null) return null;
        var before = effect.HandSlot == TopHandSlot.BeforeEntry ? BeforeEntry : "";
        var verb = effect.UpTo ? "You may put" : before.Length == 0 ? "Put" : "put";
        var reference = effect.FromAmong ? "from among them" : "revealed this way";
        var hand = effect.HandSlot == TopHandSlot.WithEntry && effect.HandKind is { } handKind
            ? $" and up to one {CardKindPhrase.PrintBare(handKind)} card from among them into your hand"
            : effect.HandSlot == TopHandSlot.IfNoEntry ? IfNoEntry : "";
        var label = effect.Wording.HasFlag(AssignmentWording.StrangeNewWorlds) ? Label : "";
        return $"{label}{show} {count}. {before}{verb} {take}{bound} {reference} onto the battlefield{entry}{hand}{join} {rest}";
    }
}
