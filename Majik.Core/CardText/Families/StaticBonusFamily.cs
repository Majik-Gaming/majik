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
/// A static ability of an Equipment or an Aura that changes the creature it is attached to (CR 611.3a), as a whole line of
/// a one-faced card: "Equipped creature gets +1/+1 and has trample.", "Enchanted creature has flying and first strike.",
/// "Enchanted creature gets -2/-2." Also reads a single keyword granted to all, other, or attacking creatures you
/// control, and fixed power and toughness bonuses for controlled permanents of a printed creature subtype.
/// A change, keywords or both can also apply to a union of live permanent groups under a source-wide condition.
/// The power and toughness change applies in layer 7c (CR 613.4c) and the keywords in layer 6 (CR 613.1f).
/// The subject is "Equipped creature" on an Equipment (CR 301.5) and "Enchanted creature" on an Aura (CR 303.4); the
/// verb agrees with it, and a card that is also a creature (Bestow, Reconfigure) is not read.
/// <para>Read: a change of power and toughness with a sign on each number ("+1/+1", "-2/-2", "+0/-1"), the keywords
/// that work from their marker alone (flying, first strike, lifelink, hexproof, haste, and the others of
/// <see cref="GrantedAbility.WorksFromItsMarker"/> that <see cref="GrantedKeywordFamily"/> reads), or both, joined by
/// "and has". A list prints as the rules print it: "A", "A and B", "A, B, and C". The reading prints back as the line,
/// word for word. An Equipment's power and toughness change can also come with a pair of protection qualities
/// (CR 702.16g). Beside its plain keywords an attached creature can be given ward with a generic price (CR 702.21a)
/// and protection from one quality, and a change can come with "can't block", "can't be blocked" or "can't attack or
/// block" (CR 508.1c, 509.1b), the restriction <see cref="StaticCombatRestrictionFamily"/> reads. A group can be given
/// exalted: each instance triggers by itself (CR 702.83a, 702.83b).</para>
/// <para>Left unread: "Equipped creature gets +N/+M." (<see cref="EquippedCreatureGetsFamily"/> reads that exact line);
/// another keyword that needs a number, an ability object or a trigger of its own (melee, prowess, myriad, flanking:
/// step 6 of #3842); a ward with another price; a quoted ability (step 4); a computed bonus ("for each"); other
/// protection shapes,
/// an unknown rider, a group held to power or toughness, keywords
/// for a group held to a keyword (CR 613.8), other
/// attachments (later steps of #3842); and a line that is no whole line of the card.</para>
/// <para>Parameters: the subject word, then the change when there is one, then the keywords joined by "|" in printed
/// order: <c>equipped +1/+1 trample</c>, <c>enchanted -2/-2</c>, <c>equipped deathtouch|lifelink</c>.</para>
/// </summary>
public sealed partial class StaticBonusFamily : WholeLineFamily, IAbilitySourceWriter
{
    /// <summary>A change of power and toughness that leaves toughness as it was or raises it.</summary>
    public const string AttachedPt = "attached-pt";

    /// <summary>A change that takes from toughness, so the creature can die of it (CR 704.5f).</summary>
    public const string AttachedLowersToughness = "attached-lowers-toughness";

    /// <summary>Keywords alone.</summary>
    public const string AttachedKeywords = "attached-keywords";

    /// <summary>A change and keywords.</summary>
    public const string AttachedPtKeywords = "attached-pt-keywords";

    private const string Equipped = "equipped";
    private const string Enchanted = "enchanted";

    private static readonly Regex Shape = new(
        @"^(?<subject>Equipped|Enchanted) creature (?:gets (?<power>[+-]\d+)/(?<toughness>[+-]\d+)(?: and has (?<gets>[A-Za-z0-9 ,{}\-]+)| and can't (?<cant>[a-z ]+))?|has (?<has>[A-Za-z0-9 ,{}\-]+))\.$",
        RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(
        @"^(?<subject>equipped|enchanted|creatures-you-control|other-creatures-you-control|attacking-creatures-you-control)(?: (?<power>[+-]\d+)/(?<toughness>[+-]\d+))?(?: (?<keywords>[A-Za-z0-9 {}\-]+(?:\|[A-Za-z0-9 {}\-]+)*))?(?:; can't (?<cant>[a-z ]+))?$",
        RegexOptions.CultureInvariant);

    internal const string FamilyName = "static-bonus";

    public StaticBonusFamily() : base(FamilyName, "CR 301.5", "CR 303.4", "CR 611.3a", "CR 613.1f", "CR 613.4c")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#5940",
            Partitions = [AttachedPt, AttachedLowersToughness, AttachedKeywords, AttachedPtKeywords, GroupKeywords, GroupPt, GroupPtOther, GroupPtControlled,
                GroupOfPt, GroupOfLowers, GroupOfKeywords, GroupOfPtKeywords, TurnHexproof],
            Exclusions =
            [
                new ScenarioExclusion(Scenario.Replacement,
                    "CR 611.3a, 614.1: a static change of power, toughness or abilities is not an event; no replacement effect applies to it"),
            ],
        };
    }

    /// <summary>What a reading holds: the subject word, the change of power and toughness, and the keywords as printed.</summary>
    internal sealed record Parts(string Subject, (int Power, int Toughness)? Change, ImmutableArray<string> Keywords,
        CardSubtype? GroupSubtype = null, bool ExcludesSource = false, ZoneSelector? Group = null, bool IncludesSource = false, ImmutableArray<ProtectionGrantDef> Protections = default)
    {
        internal StaticClause.Change? PrintedChange { get; init; }
        internal ObjectFilter? AttachmentFilter { get; init; }
        internal ImmutableArray<Parts> AttachmentFollowing { get; init; }
        internal string? AttachmentPrinted { get; init; }
        internal ObjectFilter? GroupCondition { get; init; }
        /// <summary>What the attached creature can't do, in the line's words.</summary>
        internal string? Restriction { get; init; }
        internal bool Equipment => Subject == Equipped;
        internal bool IsGroup => Subject is Controlled or OtherControlled or Attacking or Of or TurnHexproof;
        internal bool AttackingOnly => Subject == Attacking;
    }

    /// <summary>The partition of a reading, or null for one this family does not read.</summary>
    public static string? PartitionOf(LineReading reading) => Parse(reading.Parameters) switch
    {
        null => null,
        { Subject: TurnHexproof } => TurnHexproof,
        { Group: not null, Change.Toughness: < 0 } => GroupOfLowers,
        { Group: not null, Change: not null, Keywords.IsEmpty: false } => GroupOfPtKeywords,
        { Group: not null, Change: not null } => GroupOfPt,
        { Group: not null } => GroupOfKeywords,
        { GroupSubtype: not null, ExcludesSource: true } => GroupPtOther,
        { GroupSubtype: not null } => GroupPt,
        { IsGroup: true, Change: not null } => GroupPtControlled,
        { IsGroup: true } => GroupKeywords,
        { Change.Toughness: < 0 } => AttachedLowersToughness,
        { AttachmentFollowing.IsDefaultOrEmpty: false } attached when attached.AttachmentFollowing.Any(arm => arm.Change is { Toughness: < 0 }) =>
            AttachedLowersToughness,
        { Change: not null, Protections.IsDefaultOrEmpty: false } => AttachedPtKeywords,
        { Change: not null, Keywords.IsEmpty: false } => AttachedPtKeywords,
        { Change: not null } => AttachedPt,
        _ => AttachedKeywords,
    };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !HasBonusVerb(text) || !LineText.HasOneFace(card)) return null;
        var line = LineText.Bare(text).Replace('−', '-');
        // Every shape is one sentence that no trigger begins (CR 603.1, 604.1).
        if (!line.EndsWith('.') || line.StartsWith("When ", StringComparison.Ordinal)
            || line.StartsWith("Whenever ", StringComparison.Ordinal)
            || line.StartsWith("At the beginning of ", StringComparison.Ordinal)) return null;
        if (ReadControlPair(line, card) is { } pair) return pair;
        if (ReadAttachmentClause(line, card) is { } attachment) return attachment;
        // The one creature this card is attached to is no group.
        if (line.StartsWith("Equipped creature ", StringComparison.Ordinal) || line.StartsWith("Enchanted creature ", StringComparison.Ordinal))
            return ReadAttached(line, card);
        if (line.StartsWith(DuringYourTurn, StringComparison.Ordinal) && ReadTurnHexproof(line, card) is { } hexproof)
            return hexproof;
        if ((ReadGroup(line, card) ?? ReadGroupPt(line, card) ?? ReadGroupOf(line, card)) is { } group) return group;
        const string dash = " — ";
        if (line.Contains(EntryHistoryPhrase.ShortRelativeClause, StringComparison.Ordinal)
            && line.IndexOf(dash, StringComparison.Ordinal) is > 0 and var flavor
            && !ActivatedFrameFamily.IsRulesWord(line[..flavor])
            && ReadGroupOf(line[(flavor + dash.Length)..], card) is { } recent)
            return recent with { Rest = line[..flavor] };
        return ReadLiveGroup(line, card);
    }

    private LineReading? ReadAttached(string line, CardEntity card)
    {
        if (LineText.IsA(card, "Creature")) return null;
        if (Shape.Match(line) is not { Success: true } m) return null;
        var equipment = m.Groups["subject"].Value == "Equipped";
        if (!card.TypeLine.Contains(equipment ? "Equipment" : "Aura", StringComparison.Ordinal)) return null;

        var keywordText = m.Groups["gets"].Success ? m.Groups["gets"].Value : m.Groups["has"].Success ? m.Groups["has"].Value : null;
        if (m.Groups["cant"].Success)
        {
            var (pt, restriction) = ((Number(m.Groups["power"].Value), Number(m.Groups["toughness"].Value)), m.Groups["cant"].Value);
            var restricted = new LineReading(Name, $"{Cite(equipment ? Equipped : Enchanted, pt, [])}; can't {restriction}");
            return PrintLine(restricted) == line ? restricted : null;
        }
        if (equipment && m.Groups["power"].Success && keywordText?.StartsWith(ProtectionFrom, StringComparison.Ordinal) == true
            && keywordText.Contains(AndFrom, StringComparison.Ordinal))
            return ReadProtection(line, m.Groups["power"].Value, m.Groups["toughness"].Value, keywordText);
        ImmutableArray<string> keywords = [];
        if (keywordText is not null)
        {
            if (KeywordsOf(keywordText, IsAttachedKeyword) is not { } read) return null;
            keywords = read;
        }
        (int, int)? change = m.Groups["power"].Success
            ? (Number(m.Groups["power"].Value), Number(m.Groups["toughness"].Value))
            : null;
        // Zero has no effect on a characteristic, but the printed sign belongs to the reading.
        var negativeZero = m.Groups["power"].Value == "-0" || m.Groups["toughness"].Value == "-0";
        var printedPt = negativeZero ? $"{m.Groups["power"].Value}/{m.Groups["toughness"].Value}" : null;
        var reading = new LineReading(Name, Cite(equipment ? Equipped : Enchanted, change, keywords, printedPt));
        // The reading has to print as the line: a spelling of a list the rules do not use is not read.
        return PrintLine(reading) == line ? reading : null;
    }

    private static bool HasBonusVerb(string text) =>
        text.Contains(" get ", StringComparison.Ordinal) || text.Contains(" gets ", StringComparison.Ordinal)
        || text.Contains(" have ", StringComparison.Ordinal) || text.Contains(" has ", StringComparison.Ordinal);

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Parameters.StartsWith(ControlPairPrefix, StringComparison.Ordinal))
            return ReadControlPairParts(DecodeControlPair(reading.Parameters))?.Printed;
        if (reading.Parameters.StartsWith(LiveGroupPrefix, StringComparison.Ordinal))
        {
            var line = LiveGroupWords(reading.Parameters);
            var printed = StaticClause.ReadGroupBonus(line)?.Printed ?? StaticClause.ReadChosenContinuation(line)?.Second.Printed;
            return printed?.Replace(OwnName, reading.Self ?? OwnName, StringComparison.Ordinal);
        }
        if (Parse(reading.Parameters) is not { } parts) return null;
        if (parts.AttachmentPrinted is { } attached) return reading is { Self: null, Rest: null } ? attached : null;
        if (reading.Rest is { } word)
            return parts.Group is { } entrants && GroupTerms.Has(entrants.Filter, EntryHistoryPhrase.Short)
                && PrintGroupOf(parts) is { } words ? $"{word} — {words}" : null;
        if (parts.Subject == TurnHexproof) return PrintTurnHexproof(parts, reading.Self);
        if (reading.Self is not null) return null;
        if (parts.Group is not null) return PrintGroupOf(parts);
        if (parts.GroupSubtype is { } subtype && parts.Change is { } groupPt) return PrintGroupPt(subtype, groupPt, parts.ExcludesSource);
        if (parts.IsGroup) return parts.Change is { } all ? PrintControlledPt(all) : PrintGroup(parts);
        if (!parts.Protections.IsDefaultOrEmpty && parts.Change is { } protectedPt)
            return $"Equipped creature gets {Signed(protectedPt.Power)}/{Signed(protectedPt.Toughness)} and has {ProtectionFrom}{parts.Protections[0].Text}{AndFrom}{parts.Protections[1].Text}.";
        var subject = parts.Equipment ? "Equipped creature" : "Enchanted creature";
        if (parts is { Restriction: { } restriction, Change: { } restricted })
            return $"{subject} gets {AttachedNumbers(reading, restricted)} and can't {restriction}.";
        var keywords = parts.Keywords.IsEmpty ? null : $"has {List(parts.Keywords)}";
        return (parts.Change, keywords) switch
        {
            // The one line EquippedCreatureGetsFamily reads: it is that family's, whoever asks.
            ({ Power: >= 0 }, null) when parts.Equipment && SignOf(reading.Parameters) == '+' => null,
            (null, null) => null,
            ({ } change, null) => $"{subject} gets {AttachedNumbers(reading, change)}.",
            ({ } change, { }) => $"{subject} gets {AttachedNumbers(reading, change)} and {keywords}.",
            (null, { }) => $"{subject} {keywords}.",
        };
    }

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (reading.Parameters.StartsWith(ControlPairPrefix, StringComparison.Ordinal))
            return ReadControlPairParts(DecodeControlPair(reading.Parameters)) is { } pair ? Seq.Of<AbilityDef>(pair.Frame) : null;
        if (TryRender(reading) is null || Parse(reading.Parameters) is not { } parts) return null;
        if (parts.AttachmentPrinted is not null) return Seq.Of(DefineAttachment(parts));
        if (reading.Parameters.StartsWith(LiveGroupPrefix, StringComparison.Ordinal)
            && StaticClause.ReadChosenContinuation(LiveGroupWords(reading.Parameters)) is { } continuation)
        {
            var grant = continuation.Second;
            var change = continuation.First.Size!.Value.Values;
            return Seq.Of<AbilityDef>(new GroupBonusWithConditionalKeywordsDef(grant.Members.Filter, change.Power,
                change.Toughness, grant.Condition!,
                new Seq<AbilityDef.Keyword>(grant.Keywords.Select(keyword => new AbilityDef.Keyword(SliceInfo.Sentence(keyword))))));
        }
        AbilityDef ability = parts switch
        {
            { Subject: TurnHexproof } => new AbilityDef.Static(GroupEffect(TurnGroup(parts), null, ["Hexproof"])),
            { Group: { } any } => new AbilityDef.Static(GroupEffect(any, parts.Change, parts.Keywords.Select(SliceInfo.Sentence), parts.GroupCondition)),
            { GroupSubtype: { } subtype, Change: { } change } => new AbilityDef.Static(GroupPtEffect(subtype, change, parts.ExcludesSource)),
            { IsGroup: true, Change: { } change } => new AbilityDef.Static(ControlledPtEffect(change)),
            { IsGroup: true } => GroupKeyword(SliceInfo.Sentence(parts.Keywords[0]), parts.Subject),
            { Restriction: { } restriction, Change: { } change } => new AbilityDef.Static(Effect(change, [])),
            { Protections.IsDefaultOrEmpty: false, Change: { } change } =>
                new AbilityDef.Static(ProtectionEffect(change, parts.Protections)),
            _ => new AbilityDef.Static(Effect(parts.Change, parts.Keywords.Select(SliceInfo.Sentence))),
        };
        // The restriction is the ability the restriction line alone would be (CR 508.1c, 509.1b).
        return parts.Restriction is { } cant ? Seq.Of(ability, Restriction(parts.Subject, cant)!) : Seq.Of(ability);
    }

    // Keep the original split-bonus definitions and citations. Other combat clauses share one frame.
    private static AbilityDef? Restriction(string subject, string clause) =>
        StaticClause.ReadCombatRule("can't " + clause) is [RuleChange.CantBeBlocked]
            or [RuleChange.CantBlock] or [RuleChange.CantAttack, RuleChange.CantBlock]
        && (subject != Equipped || clause == "be blocked") ? StaticCombatRestrictionFamily.FrameFor(
        subject == Equipped ? "Equipped creature" : "Enchanted creature", clause) : null;

    // A named factory can install the same printed static ability alongside its other abilities.
    internal static void Bind(FrameBuildContext context, (int Power, int Toughness) change, IEnumerable<string> keywords) =>
        context.AddStatic(new AbilityDef.Static(Effect(change, keywords)));

    // The effect of the line, one part for each layer it applies in (CR 613.6): the same effect for the definition the
    // reader makes and the one the writer recognises.
    private static ContinuousEffectDef Effect((int Power, int Toughness)? change, IEnumerable<string> keywords, Selector? selector = null)
    {
        List<LayerPart> parts = [];
        if (change is { } c) parts.Add(new LayerPart.PtModify(PtFormula.Of(c.Power, c.Toughness)));
        var names = keywords.ToArray();
        if (names.Length > 0)
            parts.Add(new LayerPart.Abilities(names.Any(NeedsItsOwnRecord)
                ? AbilityChange.Add([.. names.Select(Given)]) : AbilityChange.AddKeywords(names)));
        return ContinuousEffectDef.Of(selector ?? Selector.AttachedTo, [.. parts]);
    }

    // The static ability of a line with keywords. The change of power and toughness alone is the one
    // EquippedCreatureGetsFamily writes for every attached subject, so it is not written here (one writer for a shape).
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is StaticAttachedBonuses bonuses) return WriteAttachmentBonuses(bonuses, cardName);
        if (ability is GroupBonusWithConditionalKeywordsDef guarded) return WriteGuardedGroup(guarded, cardName);
        if (ability is StaticBonusPair pair) return WriteControlPair(pair, cardName);
        if (ability is not AbilityDef.Static { CharacteristicDefining: false, FunctionsIn: null } fixedAbility) return null;
        if (fixedAbility.Effect.Affects is ZoneSelector)
            return WriteTurnHexproof(fixedAbility.Effect, cardName) ?? WriteGroup(fixedAbility.Effect, cardName);
        if (WriteAttachmentClause(fixedAbility.Effect, cardName) is { } attached) return attached;
        if (WritePairedProtection(fixedAbility.Effect) is { } protection) return protection;
        if (Written(fixedAbility.Effect) is not { } written) return null;
        var change = written.Change is { } c
            ? $"\n            new LayerPart.PtModify(PtFormula.Of({DefinitionLiterals.Number(c.Power)}, {DefinitionLiterals.Number(c.Toughness)})),"
            : "";
        var abilities = written.Keywords.Any(NeedsItsOwnRecord)
            ? $"Add({string.Join(", ", written.Keywords.Select(GivenSource))})"
            : $"AddKeywords({string.Join(", ", written.Keywords.Select(DefinitionLiterals.Literal))})";
        return AbilitySourceCall.Needing(
            "WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,"
            + change
            + $"\n            new LayerPart.Abilities(AbilityChange.{abilities}))))",
            "Majik.Core.Definitions", "Majik.Core.Layers", "Majik.Core.Targeting");
    }

    // Exactly the effect Define makes from some reading, with keywords: an ability the line does not print, another
    // selector, a duration, a keyword with a number or a part in another layer is no reading's.
    private static ((int Power, int Toughness)? Change, ImmutableArray<string> Keywords)? Written(
        ContinuousEffectDef effect, AttachedToSelector? selector = null)
    {
        (int Power, int Toughness)? change = null;
        ImmutableArray<string> keywords = [];
        foreach (var part in effect.Parts)
        {
            switch (part)
            {
                case LayerPart.PtModify { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } } pt
                    when change is null && keywords.IsEmpty && pt.Equals(new LayerPart.PtModify(PtFormula.Of(p.Value, t.Value))):
                    change = (p.Value, t.Value);
                    break;
                case LayerPart.Abilities { Change: AbilityChange.AddAbilities add } when keywords.IsEmpty:
                    if (add.Added.IsDefaultOrEmpty || add.Added.Any(a => ItemOf(a) is null)) return null;
                    keywords = [.. add.Added.Select(a => ItemOf(a)!)];
                    if (keywords.Distinct(StringComparer.Ordinal).Count() != keywords.Length) return null;
                    break;
                default:
                    return null;
            }
        }
        if (keywords.IsEmpty && (selector is null || change is null)) return null;
        var expected = Effect(change, keywords, selector);
        return effect.Affects.Equals(expected.Affects) && effect.Duration.Equals(expected.Duration)
            && effect.Parts.Length == expected.Parts.Length
            && effect.Parts.Zip(expected.Parts).All(pair => PartsAlike(pair.First, pair.Second))
            ? (change, keywords)
            : null;
    }

    // Two parts are alike when they are equal; an ability part holds an array that compares by reference, so its keywords
    // are compared one by one.
    private static bool PartsAlike(LayerPart left, LayerPart right) => (left, right) switch
    {
        (LayerPart.Abilities { Change: AbilityChange.AddAbilities a }, LayerPart.Abilities { Change: AbilityChange.AddAbilities b })
            => a.Added.SequenceEqual(b.Added),
        _ => left.Equals(right),
    };

    internal static bool IsReadKeyword(string printed) =>
        GrantedKeywordFamily.IsPlain(printed) && GrantedAbility.WorksFromItsMarker(SliceInfo.Sentence(printed));

    internal static ImmutableArray<string>? KeywordsOf(string list, Func<string, bool>? reads = null)
    {
        reads ??= IsReadKeyword;
        string[] items;
        if (list.Contains(", and ", StringComparison.Ordinal))
        {
            var heads = list.Split(", ", StringSplitOptions.None);
            if (heads.Length < 3 || !heads[^1].StartsWith("and ", StringComparison.Ordinal)) return null;
            items = [.. heads[..^1], heads[^1]["and ".Length..]];
        }
        else items = list.Contains(" and ", StringComparison.Ordinal) ? list.Split(" and ", StringSplitOptions.None) : [list];
        if (items.Any(item => !reads(item)) || items.Distinct(StringComparer.Ordinal).Count() != items.Length) return null;
        return [.. items];
    }

    internal static string List(ImmutableArray<string> keywords) => keywords.Length switch
    {
        1 => keywords[0],
        2 => $"{keywords[0]} and {keywords[1]}",
        _ => $"{string.Join(", ", keywords[..^1])}, and {keywords[^1]}",
    };

    private static string AttachedNumbers(LineReading reading, (int Power, int Toughness) change)
    {
        var power = Signed(change.Power);
        var toughness = Signed(change.Toughness);
        if (reading.Parameters.Contains("-0", StringComparison.Ordinal))
        {
            var printed = Parameters.Match(reading.Parameters);
            if (printed.Groups["power"].Value == "-0") power = "-0";
            if (printed.Groups["toughness"].Value == "-0") toughness = "-0";
        }
        return $"{power}/{toughness}";
    }

    private static string Cite(string subject, (int Power, int Toughness)? change, ImmutableArray<string> keywords,
        string? attachedNumbers = null) =>
        string.Join(' ', new[]
        {
            subject,
            attachedNumbers ?? (change is { } c ? $"{Signed(c.Power)}/{Signed(c.Toughness)}" : null),
            keywords.IsEmpty ? null : string.Join('|', keywords),
        }.OfType<string>());

    /// <summary>What a citation's parameters hold, or null when they are not ones this family reads.</summary>
    internal static Parts? Parse(string parameters)
    {
        if (parameters.StartsWith(ControlPairPrefix, StringComparison.Ordinal))
            return ReadControlPairParts(DecodeControlPair(parameters))?.Group;
        if (parameters.StartsWith(AttachmentClause, StringComparison.Ordinal)) return ParseAttachmentClause(parameters);
        if (parameters.StartsWith(LiveGroupPrefix, StringComparison.Ordinal) && ParseLiveGroup(parameters) is { } live)
            return new Parts(Of, live.Size?.Values, live.Keywords, Group: live.Members)
            {
                PrintedChange = live.Size,
                GroupCondition = live.Condition,
            };
        if (parameters.StartsWith(TurnHexproof + " ", StringComparison.Ordinal)) return ParseTurnHexproof(parameters);
        if (parameters.StartsWith(GroupPt + " ", StringComparison.Ordinal)
            || parameters.StartsWith(GroupPtOther + " ", StringComparison.Ordinal)) return ParseGroupPt(parameters);
        if (parameters.StartsWith(Of + " ", StringComparison.Ordinal)) return ParseGroupOf(parameters);
        if (Parameters.Match(parameters) is not { Success: true } m) return null;
        (int, int)? change = m.Groups["power"].Success ? (Number(m.Groups["power"].Value), Number(m.Groups["toughness"].Value)) : null;
        ImmutableArray<string> keywords = [];
        var subject = m.Groups["subject"].Value;
        var attached = subject is Equipped or Enchanted;
        if (m.Groups["keywords"].Success)
        {
            var text = m.Groups["keywords"].Value;
            if (subject == Equipped && change is not null && text.StartsWith(ProtectionFrom, StringComparison.Ordinal)
                && ReadPair(text[ProtectionFrom.Length..], "|") is { IsDefault: false } pair)
                return new Parts(Equipped, change, [], Protections: pair);
            var items = text.Split('|');
            if (items.Any(item => !(attached ? IsAttachedKeyword(item) : IsGroupKeyword(item)))
                || items.Distinct(StringComparer.Ordinal).Count() != items.Length) return null;
            keywords = [.. items];
        }
        if (m.Groups["cant"].Success)
            return attached && change is not null && keywords.IsEmpty && Restriction(subject, m.Groups["cant"].Value) is not null
                ? new Parts(subject, change, []) { Restriction = m.Groups["cant"].Value } : null;
        var parts = new Parts(subject, change, keywords, ExcludesSource: subject == OtherControlled);
        // A group takes one keyword, or (every creature you control only) a change that is not a penalty.
        if (parts.IsGroup)
            return change is null ? keywords.Length == 1 ? parts : null
                : keywords.IsEmpty && subject == Controlled
                    && m.Groups["power"].Value[0] == '+' && m.Groups["toughness"].Value[0] == '+' ? parts : null;
        return change is null && keywords.IsEmpty ? null : parts;
    }

    // The sign printed before the power, which tells "+2/+0" from "-0/-1" and from a bare zero.
    private static char SignOf(string parameters) => Parameters.Match(parameters).Groups["power"].Value is [var sign, ..] ? sign : ' ';

    internal static int Number(string printed) => int.Parse(printed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    internal static string Signed(int n) => n.ToString("+0;-0;+0", CultureInfo.InvariantCulture);
}
