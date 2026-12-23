using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A static ability that gives a quoted triggered ability to a group of battlefield permanents (CR 604.1, 611.3a,
/// 613.1f), as a whole line of a one-faced card: "&lt;group&gt; have "&lt;quoted triggered ability&gt;"", with a change of power
/// and toughness and keywords before the quote as printed ("... get +1/+1 and have flying and "..."").
/// <para>The group is one <see cref="AffectedGroupFamily.ReadDeclarationGroup"/> reads ("Other creatures", "Sliver creatures
/// you control"); "All ...", "Each ..." and a list of types are not. The quote is read against a card with the bearer's
/// types, so "this creature" is the permanent that has the ability and "you" is its controller (CR 109.5, 201.5). The
/// card's name in the quote is the granter (CR 201.5a): it is marked before the quote is read, and the reading stands only
/// if the frame uses the granter. Left unread: a quote no family reads whole, a quote that is no triggered ability, two quotes, and a line that does not end in
/// its quote. The line must print back exactly.</para>
/// <para>Parameters: the group as printed, the change of power and toughness or nothing, the keywords joined by "|" and the
/// quote, joined by ";": <c>Sliver creatures you control;;;Whenever this creature deals combat damage to a player, ...</c>.</para>
/// </summary>
public sealed partial class StaticGrantFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-grant";
    internal const string Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=351694901";

    /// <summary>A group of battlefield permanents has a quoted triggered ability.</summary>
    public const string GroupTrigger = "group-trigger";

    private const string Get = " get ";
    private const string Have = " have ";
    private const string And = " and have ";
    private const string Comma = "%2C";
    private const CharacteristicSet Unframed =
        CharacteristicSet.Abilities | CharacteristicSet.Power | CharacteristicSet.Toughness;

    [GeneratedRegex(@"^(?<power>[+-]\d{1,3})/(?<toughness>[+-]\d{1,3})$", RegexOptions.CultureInvariant)]
    private static partial Regex Change();

    public StaticGrantFamily() : base(FamilyName, "CR 201.5", "CR 604.1", "CR 611.3a", "CR 613.1f", "CR 613.4c")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = Item,
            Partitions = [GroupTrigger],
            Exclusions =
            [
                new ScenarioExclusion(Scenario.Replacement,
                    "CR 611.3a, 614.1: a static change of power, toughness or abilities is not an event; no replacement effect applies to it"),
            ],
        };
    }

    /// <summary>What a reading's parameters hold.</summary>
    internal sealed record Parts(string Subject, (int Power, int Toughness)? Change, ImmutableArray<string> Keywords, string Quote);

    public static string? PartitionOf(LineReading reading) => Parse(reading.Parameters) is null ? null : GroupTrigger;

    private static bool CanRead(CardEntity card) =>
        LineText.HasOneFace(card) && card.Faces.Count == 0 && !LineText.IsInstantOrSorcery(card);

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.Contains('"', StringComparison.Ordinal) || !CanRead(card)) return null;
        var line = LineText.Bare(text);
        var open = line.IndexOf('"', StringComparison.Ordinal);
        if (open < 0 || line[^1] != '"' || line.Length - open < 3) return null;
        var quote = line[(open + 1)..^1];
        var head = line[..open];
        if (quote.Contains('"', StringComparison.Ordinal)) return null;

        var verb = head.IndexOf(Get, StringComparison.Ordinal);
        if (verb < 0) verb = head.IndexOf(Have, StringComparison.Ordinal);
        if (verb <= 0) return null;
        var subject = head[..verb];
        var rest = head[verb..];
        string change = "";
        if (rest.StartsWith(Get, StringComparison.Ordinal))
        {
            var has = rest.IndexOf(And, StringComparison.Ordinal);
            if (has < 0) return null;
            change = rest[Get.Length..has];
            rest = rest[has..];
            rest = Have + rest[And.Length..];
        }
        if (!rest.StartsWith(Have, StringComparison.Ordinal)) return null;
        var words = rest[Have.Length..].Split([", and ", " and ", ", ", " and", ","],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var reading = new LineReading(Name, string.Join(';', subject, change, string.Join('|', words), quote));
        // The reading has to print as the line: a list or a quote the rules do not spell so is not read.
        return PrintLine(reading) == line && Frame(reading, card) is not null ? reading : null;
    }

    /// <summary>What a citation's parameters hold, or null when they are not ones this family writes.</summary>
    internal static Parts? Parse(string parameters)
    {
        if (parameters.Split(';', 4) is not [var subject, var change, var keywords, var quote]
            || quote.Length == 0 || AffectedGroupFamily.ReadDeclarationGroup(subject) is null) return null;
        (int, int)? pt = null;
        if (change.Length > 0)
        {
            var match = Change().Match(change);
            if (!match.Success) return null;
            pt = (StaticBonusFamily.Number(match.Groups["power"].Value), StaticBonusFamily.Number(match.Groups["toughness"].Value));
        }
        ImmutableArray<string> words = keywords.Length == 0 ? [] : [.. keywords.Split('|')];
        if (words.Any(w => !StaticBonusFamily.IsReadKeyword(w)) || words.Distinct(StringComparer.Ordinal).Count() != words.Length)
            return null;
        return new(subject, pt, words, quote);
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Self is not null || reading.Rest is not null || Parse(reading.Parameters) is not { } parts) return null;
        ImmutableArray<string> items = [.. parts.Keywords, $"\"{parts.Quote}\""];
        // Signs are taken from the citation, so "+0" and "-0" print as they are printed.
        var head = parts.Change is null ? Have : $"{Get}{reading.Parameters.Split(';')[1]}{And}";
        return parts.Subject + head + StaticBonusFamily.List(items);
    }

    // A done record separates its proofs with commas, which a quoted ability holds.
    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", Comma, StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace(Comma, ",", StringComparison.Ordinal), card);

    /// <summary>The quote is read against the card's group, so a definition needs the card (<see cref="DefineOn"/>).</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) => Defined(reading, OwnName);

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading) => Defined(reading, card.Name, card);

    private static Seq<AbilityDef>? Defined(LineReading reading, string cardName, CardEntity? card = null) =>
        Frame(reading, card) is { } frame && Write(frame, cardName) is not null ? Seq.Of<AbilityDef>(frame) : null;

    // The static ability of a reading, or null when its quote is not a triggered ability a family reads whole. With the
    // card, its name in the quote is the granter (CR 201.5a).
    private static AbilityDef.Static? Frame(LineReading reading, CardEntity? card)
    {
        if (Parse(reading.Parameters) is not { } parts
            || AffectedGroupFamily.ReadDeclarationGroup(parts.Subject) is not { } group
            // No frame applies an ability change to a group chosen by its abilities, power or toughness (CR 613.8, #3890, #4592).
            || (group.Filter.Reads & Unframed) != 0) return null;
        var quote = card is null ? parts.Quote : SelfReference.MarkNames(parts.Quote, card, QuotedAbility.GranterMark);
        if (Granted(quote, QuotedAbility.Read(quote, Bearer(group.Filter))) is not { } trigger) return null;
        List<AbilityDef> abilities = [.. parts.Keywords.Select(k => new AbilityDef.Keyword(SliceInfo.Sentence(k))), trigger];
        List<LayerPart> layers = [];
        if (parts.Change is { } c) layers.Add(new LayerPart.PtModify(PtFormula.Of(c.Power, c.Toughness)));
        layers.Add(new LayerPart.Abilities(AbilityChange.Add([.. abilities])));
        return new AbilityDef.Static(ContinuousEffectDef.Of(group, [.. layers]));
    }

    /// <summary>The ability a marked quote gives: a triggered ability that uses its granter exactly when the quote names it
    /// (CR 201.5a), or null.</summary>
    internal static TriggeredAbilityDef? Granted(string marked, FrameDef? read) =>
        // The games of a granted trigger see no token made, so one that creates tokens is not read.
        read is TriggeredAbilityDef { Effect: not EffectDef.CreateCreatureTokens } trigger
            && QuotedAbility.UsesGranterAsPrinted(marked, trigger) ? trigger : null;

    // CR 201.5: what the quote calls its bearer. A card of the group's types and creature types; every permanent is also
    // "this permanent".
    private static CardEntity Bearer(ObjectFilter filter)
    {
        var types = new List<string>();
        var subtypes = new List<string>();
        Collect(filter);
        if (types.Count == 0) types.Add(subtypes.Count > 0 ? "Creature" : "Permanent");
        var line = string.Join(' ', types.Distinct(StringComparer.Ordinal));
        return new CardEntity { Name = "", TypeLine = subtypes.Count == 0 ? line : $"{line} — {string.Join(' ', subtypes)}" };

        void Collect(ObjectFilter part)
        {
            switch (part)
            {
                case ObjectFilter.And(var first, var second): Collect(first); Collect(second); break;
                case ObjectFilter.HasCardType(var type): types.Add(type.ToString()); break;
                case ObjectFilter.HasCardSubtype(var subtype) when CreatureTypes.IsCreatureType(subtype): subtypes.Add(subtype.ToString()); break;
            }
        }
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) => Write(ability, cardName);

    // Exactly the effects Frame makes: a battlefield group, a change, then keywords and one trigger.
    private static AbilitySourceCall? Write(AbilityDef ability, string cardName)
    {
        if (ability is not AbilityDef.Static { CharacteristicDefining: false, FunctionsIn: null } fixedAbility
            || fixedAbility.Effect is not { Affects: ZoneSelector group } effect
            || group.Zone != Majik.Core.Zones.ZoneType.Battlefield
            || effect.Duration != DurationDef.WhileAbilityExists
            || TargetSpecSource.WriteFilter(group.Filter) is not { } filter
            || AffectedGroupFamily.PrintDeclarationGroup(group.Filter) is null) return null;

        var rest = effect.Parts.ToList();
        var lines = new List<string>();
        if (rest is [LayerPart.PtModify { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } }, ..])
        {
            lines.Add($"new LayerPart.PtModify(PtFormula.Of({DefinitionLiterals.Number(p.Value)}, {DefinitionLiterals.Number(t.Value)}))");
            rest.RemoveAt(0);
        }
        if (rest is not [LayerPart.Abilities { Change: AbilityChange.AddAbilities add }] || add.Added.IsDefaultOrEmpty
            || add.Added[^1] is not TriggeredAbilityDef trigger) return null;

        var writer = new DefinitionSourceWriter(cardName);
        var added = new List<string>();
        foreach (var keyword in add.Added[..^1])
        {
            if (keyword is not AbilityDef.Keyword { Value: null } k || !StaticBonusFamily.IsReadKeyword(SliceInfo.Lower(k.Name)))
                return null;
            added.Add($"new AbilityDef.Keyword({DefinitionLiterals.Literal(k.Name)})");
        }
        if (TriggeredLineFamily.SourceOf(trigger, writer) is not { } source) return null;
        added.Add(source);
        lines.Add($"new LayerPart.Abilities(AbilityChange.Add({string.Join(",\n            ", added)}))");

        return AbilitySourceCall.Needing(
            $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents({filter}),\n            "
            + string.Join(",\n            ", lines) + ")))",
            ["Majik.Core.Cards.Types", "Majik.Core.Counters", "Majik.Core.Layers", "Majik.Core.Targeting", .. writer.Namespaces]);
    }
}
