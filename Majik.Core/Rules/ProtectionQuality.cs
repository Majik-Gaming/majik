using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Rules;

/// <summary>
/// #3892 — CR 702.16a: one quality of a protection ability ("protection from
/// [quality]"). <see cref="Parse"/> reads every quality the card data prints or
/// a granting effect names; <see cref="Matches"/> answers whether an object
/// (a card, a spell, an ability's source) has the quality. Damage, attach,
/// block and target all ask through <see cref="Protection.IsProtectedFrom"/>.
/// </summary>
public abstract record ProtectionQuality
{
    /// <summary>True when <paramref name="source"/> (a card, spell, ability or
    /// player) has this quality.</summary>
    public abstract bool Matches(object source);

    /// <summary>A quality this model does not read; it matches nothing and
    /// the protection guard reports it.</summary>
    public virtual bool IsKnown => true;

    // ── Qualities ───────────────────────────────────────────────────────

    /// <summary>From a colour ("red").</summary>
    public sealed record OfColor(ManaColor Color) : ProtectionQuality
    {
        public override bool Matches(object source) => Characteristics.Colors(source).Contains(Color);
    }

    /// <summary>From all colours / each colour: any coloured object (CR 702.16a, 105.2).</summary>
    public sealed record AnyColor() : ProtectionQuality
    {
        public override bool Matches(object source) => Characteristics.Colors(source).Count > 0;
    }

    /// <summary>From colorless.</summary>
    public sealed record Colorless() : ProtectionQuality
    {
        public override bool Matches(object source) =>
            (source is ObjectSnapshot || Characteristics.Card(source) is not null) && Characteristics.Colors(source).Count == 0;
    }

    /// <summary>From multicolored (two or more colours, CR 105.4).</summary>
    public sealed record Multicolored() : ProtectionQuality
    {
        public override bool Matches(object source) => Characteristics.Colors(source).Count >= 2;
    }

    /// <summary>From monocolored (exactly one colour, CR 105.4).</summary>
    public sealed record Monocolored() : ProtectionQuality
    {
        public override bool Matches(object source) => Characteristics.Colors(source).Count == 1;
    }

    /// <summary>From a card type ("artifacts", "instants").</summary>
    public sealed record OfCardType(CardType Type) : ProtectionQuality
    {
        public override bool Matches(object source) => Characteristics.Types(source).Contains(Type);
    }

    /// <summary>From a subtype ("Humans", "Demons").</summary>
    public sealed record OfSubtype(CardSubtype Subtype) : ProtectionQuality
    {
        public override bool Matches(object source) => Characteristics.Subtypes(source).Contains(Subtype);
    }

    /// <summary>From creatures without a subtype ("non-Spirit creatures").</summary>
    public sealed record CreaturesWithoutSubtype(CardSubtype Subtype) : ProtectionQuality
    {
        public override bool Matches(object source) =>
            Characteristics.Types(source).Contains(CardType.Creature)
            && !Characteristics.Subtypes(source).Contains(Subtype);
    }

    /// <summary>From a supertype ("snow").</summary>
    public sealed record OfSupertype(CardSupertype Supertype) : ProtectionQuality
    {
        public override bool Matches(object source) => source switch
        {
            Entering { Copy: { } copy } => copy.Values.Supertypes.Contains(Supertype),
            _ when Characteristics.LastKnown(source)?.DamageCharacteristics is { } last => last.Supertypes.Contains(Supertype),
            DamageSourceInfo { Source: Permanent permanent } => permanent.HasEffectiveSupertype(Supertype),
            _ => Characteristics.Card(source) is { } c && CurrentCharacteristics.HasSupertype(c, Supertype),
        };
    }

    /// <summary>From "mana value N or greater".</summary>
    public sealed record ManaValueAtLeast(int Value) : ProtectionQuality
    {
        public override bool Matches(object source) => Characteristics.ManaValue(source) is { } mv && mv >= Value;
    }

    /// <summary>From everything: each object (CR 702.16j).</summary>
    public sealed record Everything() : ProtectionQuality
    {
        public override bool Matches(object source) =>
            ReferenceEquals(source, Protection.UnknownSource) || source is ObjectSnapshot || Characteristics.Card(source) is not null;
    }

    /// <summary>From a player: each object that player controls (CR 702.16k-style
    /// "protection from [a player]").</summary>
    public sealed record FromPlayer(Player Player) : ProtectionQuality
    {
        public override bool Matches(object source) =>
            ReferenceEquals(source, Player) || ReferenceEquals(Characteristics.Controller(source), Player);
    }

    /// <summary>From a card name ("the chosen card name").</summary>
    public sealed record Named(string Name) : ProtectionQuality
    {
        public override bool Matches(object source)
        {
            if (source is Entering { Copy: { } copy }) return copy.Values.Names.Has(Name);
            if (Characteristics.LastKnown(source) is { } last) return last.Names.Has(Name);
            var card = Characteristics.Card(Stack.StackEntry.Unwrap(source));
            if (card is Card concrete && Stack.StackEntry.SourceObjectOf(source) is { } reference
                && ObjectViews.Of(concrete, reference) is ObjectSnapshot departed)
                return departed.Names.Has(Name);
            return card is not null && CardNames.Has(card, Name);
        }
    }

    /// <summary>From spells only (the object must be a spell on the stack), with
    /// an optional further quality: "spells that are one or more colors".</summary>
    public sealed record SpellsOnly(ProtectionQuality? Also) : ProtectionQuality
    {
        public override bool Matches(object source) =>
            source is Majik.Core.Spells.ISpell && (Also is null || Also.Matches(source));
    }

    /// <summary>A quality held by a predicate over the spell (a factory's
    /// shape the text form cannot name).</summary>
    public sealed record SpellPredicate(Func<Majik.Core.Spells.ISpell, bool> Predicate) : ProtectionQuality
    {
        public override bool Matches(object source) => source is Majik.Core.Spells.ISpell s && Predicate(s);
    }

    /// <summary>From abilities (CR 702.11d: "hexproof from activated and
    /// triggered abilities"): an activated or a triggered ability, whatever its
    /// source. A spell does not match.</summary>
    public sealed record Abilities(bool Activated, bool Triggered) : ProtectionQuality
    {
        public override bool Matches(object source) => source switch
        {
            IActivatedAbility => Activated,
            ITriggeredAbility => Triggered,
            _ => false,
        };
    }

    /// <summary>Not read by this model.</summary>
    public sealed record Unknown(string Text) : ProtectionQuality
    {
        public override bool IsKnown => false;
        public override bool Matches(object source) => false;
    }

    // ── Parsing ─────────────────────────────────────────────────────────

    private static readonly Regex Separator = new(@"\s*(?:,\s*(?:and\s+|or\s+)?|\s+and\s+|\s+or\s+)from\s+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ManaValue = new(@"^mana value (\d+) or greater$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NonSubtypeCreatures = new(@"^non-(\w+) creatures$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Parses the text after "protection" ("from Humans", "from black
    /// and from red", "from red, from white, and from blue", or one bare
    /// quality "red") into its qualities.</summary>
    public static IReadOnlyList<ProtectionQuality> Parse(string? text) =>
        Tokens(text).SelectMany(ParseList).ToList();

    private static readonly Regex ListSeparator = new(@"\s*,\s*(?:and\s+|or\s+)?|\s+and\s+|\s+or\s+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Used when a legacy ability object holds a list but the new grants are separate (CR 702.16g).
    internal static Dictionary<ProtectionQuality, string> IndividualLabels(string text)
    {
        var labels = new Dictionary<ProtectionQuality, string>();
        foreach (var token in Tokens(text))
        {
            var whole = ParseOne(token);
            if (whole.IsKnown) labels.TryAdd(whole, token);
            else
            {
                var parts = SplitList(token).Select(part => (Text: part, Quality: ParseOne(part))).ToArray();
                if (parts.Length > 1 && parts.All(part => part.Quality.IsKnown))
                    foreach (var (part, quality) in parts)
                        labels.TryAdd(quality, part);
            }
        }
        return labels;
    }

    // CR 702.11g, 702.16h. A shortcut that means one ability for each color.
    internal static IEnumerable<(ProtectionQuality Quality, string Text)> IndividualColors(ProtectionQuality quality, string text)
    {
        if (quality is AnyColor && text.Equals("each color", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var color in new[] { ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green })
                yield return (new OfColor(color), color.ToString().ToLowerInvariant());
        }
        else yield return (quality, text);
    }

    /// <summary>#5299 — one "from" phrase that lists several qualities with one
    /// "from" ("hexproof from artifacts, creatures, and enchantments"): each
    /// item is a quality. A phrase that reads as one quality stays whole, as
    /// does a list with an item the vocabulary does not read.</summary>
    private static IEnumerable<ProtectionQuality> ParseList(string token)
    {
        var whole = ParseOne(token);
        if (whole.IsKnown) return new[] { whole };
        var items = SplitList(token).Select(ParseOne).ToList();
        return items.Count > 1 && items.All(q => q.IsKnown) ? items : new[] { whole };
    }

    private static IEnumerable<string> SplitList(string token) =>
        ListSeparator.Split(token.Trim()).Where(p => p.Length > 0);

    /// <summary>The quality phrases of a protection text, one per "from"
    /// ("from black and from red" → "black", "red").</summary>
    public static IReadOnlyList<string> Tokens(string? text)
    {
        var t = (text ?? string.Empty).Trim().TrimEnd('.');
        if (t.StartsWith("protection", StringComparison.OrdinalIgnoreCase)) t = t["protection".Length..].Trim();
        if (t.StartsWith("from ", StringComparison.OrdinalIgnoreCase)) t = t[5..];
        if (t.Length == 0) return Array.Empty<string>();
        return Separator.Split(t).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
    }

    /// <summary>One quality token.</summary>
    public static ProtectionQuality ParseOne(string token)
    {
        var q = token.Trim().ToLowerInvariant();
        switch (q)
        {
            case "white": return new OfColor(ManaColor.White);
            case "blue": return new OfColor(ManaColor.Blue);
            case "black": return new OfColor(ManaColor.Black);
            case "red": return new OfColor(ManaColor.Red);
            case "green": return new OfColor(ManaColor.Green);
            case "all colors": case "each color": case "all colours": return new AnyColor();
            case "colorless": return new Colorless();
            case "multicolored": return new Multicolored();
            case "monocolored": return new Monocolored();
            case "everything": return new Everything();
            case "snow": return new OfSupertype(CardSupertype.Snow);
            case "spells": return new SpellsOnly(null);
            case "spells that are one or more colors": return new SpellsOnly(new AnyColor());
            case "artifacts": return new OfCardType(CardType.Artifact);
            case "creatures": return new OfCardType(CardType.Creature);
            case "enchantments": return new OfCardType(CardType.Enchantment);
            case "instants": return new OfCardType(CardType.Instant);
            case "sorceries": return new OfCardType(CardType.Sorcery);
            case "lands": return new OfCardType(CardType.Land);
            case "planeswalkers": return new OfCardType(CardType.Planeswalker);
            case "kindreds": return new OfCardType(CardType.Kindred);
            case "battles": return new OfCardType(CardType.Battle);
            case "abilities": return new Abilities(Activated: true, Triggered: true);
            case "activated and triggered abilities": return new Abilities(Activated: true, Triggered: true);
            case "activated abilities": return new Abilities(Activated: true, Triggered: false);
            case "triggered abilities": return new Abilities(Activated: false, Triggered: true);
        }
        if (ManaValue.Match(q) is { Success: true } mv && int.TryParse(mv.Groups[1].Value, out var manaValue))
            return new ManaValueAtLeast(manaValue);
        if (NonSubtypeCreatures.Match(q) is { Success: true } ns && TryParseSubtype(ns.Groups[1].Value, out var not))
            return new CreaturesWithoutSubtype(not);
        if (TryParseSubtype(q, out var subtype)) return new OfSubtype(subtype);
        return new Unknown(token);
    }

    /// <summary>A subtype by its printed name, singular or plural
    /// ("Humans", "Dragons", "Elves", "Zombies").</summary>
    internal static bool TryParseSubtype(string text, out CardSubtype subtype)
    {
        subtype = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        foreach (var candidate in new[]
                 {
                     t,
                     t.EndsWith("ves", StringComparison.OrdinalIgnoreCase) ? t[..^3] + "f" : null,
                     t.EndsWith("ies", StringComparison.OrdinalIgnoreCase) ? t[..^3] + "y" : null,
                     t.EndsWith("es", StringComparison.OrdinalIgnoreCase) ? t[..^2] : null,
                     t.EndsWith("s", StringComparison.OrdinalIgnoreCase) ? t[..^1] : null,
                 })
        {
            if (candidate is not null && Enum.TryParse(candidate, ignoreCase: true, out subtype) && Enum.IsDefined(subtype))
                return true;
        }
        return false;
    }

    /// <summary>Rule 614.12. The incoming face and controller before the permanent exists.</summary>
    internal sealed record Entering(Permanent Aura, Player You, Layers.CopySpec? Copy);

    /// <summary>
    /// The characteristics of a source (CR 702.16: protection looks at the
    /// source's characteristics). A permanent is read through its effective
    /// (layered) characteristics; a spell through its card; an ability through
    /// the object it came from. For a departed source, the snapshot holds its
    /// last known characteristics (CR 113.7a, 608.2b, 608.2h).
    /// </summary>
    internal static class Characteristics
    {
        internal static ObjectSnapshot? LastKnown(object source) => source switch
        {
            ObjectSnapshot snapshot => snapshot,
            DamageSourceInfo damage => damage.LastKnown,
            _ => null,
        };

        public static ICard? Card(object source) => source switch
        {
            Entering entry => entry.Aura,
            DamageSourceInfo { Source: ICard c } => c,
            ICard c => c,
            Majik.Core.Spells.ISpell s => s.Card,
            IActivatedAbility a => Card(a.Source),
            TriggeredAbility t => Card(t.Source),
            _ => null,
        };

        public static IReadOnlySet<ManaColor> Colors(object source) => source switch
        {
            Entering { Copy: { } copy } => copy.Values.Colors,
            _ when LastKnown(source)?.DamageCharacteristics is { } last => last.Colors,
            Majik.Core.Spells.ISpell spell => CurrentCharacteristics.Colors(spell),
            // CR 707.10: a copy and its original have one card, so the spell that resolves answers for it.
            DamageSourceInfo or ICard and not Permanent { IsPresentOnBattlefield: true }
                when DamageSourceScope.Current is Majik.Core.Spells.ISpell spell && ReferenceEquals(Card(source), spell.Card)
                => CurrentCharacteristics.Colors(spell),
            _ => Card(source) is { } card ? CurrentCharacteristics.Colors(card)
                : System.Collections.Immutable.ImmutableHashSet<ManaColor>.Empty,
        };

        public static IReadOnlyCollection<CardType> Types(object source) => source switch
        {
            Entering { Copy: { } copy } => copy.Values.Types,
            _ when LastKnown(source)?.DamageCharacteristics is { } last => last.Types,
            _ => Card(source) switch
            {
                Permanent { ActiveEffects: { } fx } p => fx.Compute(p).Types,
                { } c => CurrentCharacteristics.Types(c),
                null => Array.Empty<CardType>(),
            },
        };

        public static IReadOnlySet<CardSubtype> Subtypes(object source) => source switch
        {
            Entering { Copy: { } copy } => copy.Values.Subtypes,
            _ when LastKnown(source)?.DamageCharacteristics is { } last => last.Subtypes,
            _ => Card(source) switch
            {
                Permanent p => p.GetEffectiveSubtypes(),
                { } c => CurrentCharacteristics.Subtypes(c).ToHashSet(),
                null => new HashSet<CardSubtype>(),
            },
        };

        public static int? ManaValue(object source)
        {
            if (LastKnown(source)?.DamageCharacteristics is { } last) return last.ManaValue;
            var card = Card(source);
            if (card is Permanent permanent && source is not Entering { Copy: not null })
                return permanent.GetEffectiveManaValue();
            var cost = source is Entering { Copy: { } copy }
                ? ValueObjects.ManaCost.Parse(copy.Values.ManaCost)
                : (card as Cards.Card)?.ManaCostValue;
            return cost?.TotalValue;
        }

        public static Player? Controller(object source) => source switch
        {
            Entering entry => entry.You,
            ObjectSnapshot snapshot => snapshot.Controller,
            DamageSourceInfo info => info.Controller,
            Majik.Core.Spells.ISpell s => s.Card.Controller,
            _ => Card(source)?.Controller,
        };
    }
}
