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
/// A static ability that gives a quoted triggered ability to a group of battlefield permanents or to the creature an Aura
/// or Equipment is attached to, or gives that creature the quoted ability that copies it (CR 301.5, 303.4, 604.1, 611.3a, 613.1f), as a whole line of a one-faced card:
/// "&lt;group&gt; have "&lt;quoted triggered ability&gt;"" or "Enchanted creature has "..."", with a change of power and toughness
/// and keywords before the quote as printed ("... get +1/+1 and have flying and "..."").
/// <para>An attached subject is "Enchanted creature" on an Aura or "Equipped creature" on an Equipment that is no creature
/// itself. A group is one <see cref="AffectedGroupFamily.ReadDeclarationGroup"/> reads ("Other creatures", "Sliver creatures
/// you control"); "All ...", "Each ..." and a list of types are not. The quote is read against a card with the bearer's
/// types, so "this creature" is the permanent that has the ability and "you" is its controller (CR 109.5, 201.5). The
/// card's name in the quote is the granter (CR 201.5a): it is marked before the quote is read, and the reading stands only
/// if the frame uses the granter. An activated quote is read for an attached creature only, and only when it makes a token
/// copy of that creature with a delayed instruction about the token (CR 602.1, 603.7c, 707.2): no game plays another one
/// yet. Left unread: a quote no family reads whole, any other quote, two quotes, and a line that does not end in
/// its quote. The line must print back exactly.</para>
/// <para>Parameters: the group or attached subject as printed, the change of power and toughness or nothing, the keywords joined by "|" and the
/// quote, joined by ";": <c>Sliver creatures you control;;;Whenever this creature deals combat damage to a player, ...</c>.</para>
/// </summary>
public sealed partial class StaticGrantFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "static-grant";
    internal const string Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=351694901";

    /// <summary>A group of battlefield permanents has a quoted triggered ability.</summary>
    public const string GroupTrigger = "group-trigger";

    /// <summary>The creature an Aura or Equipment is attached to has a quoted triggered ability.</summary>
    public const string AttachedTrigger = "attached-trigger";

    /// <summary>The creature an Aura or Equipment is attached to has a quoted activated ability.</summary>
    public const string AttachedActivation = "attached-activation";

    private const string Enchanted = "Enchanted creature";
    private const string Equipped = "Equipped creature";
    private const string Comma = "%2C";
    private const CharacteristicSet Unframed =
        CharacteristicSet.Abilities | CharacteristicSet.Power | CharacteristicSet.Toughness;

    [GeneratedRegex(@"^(?<power>[+-]\d{1,3})/(?<toughness>[+-]\d{1,3})$", RegexOptions.CultureInvariant)]
    private static partial Regex Change();

    public StaticGrantFamily() : base(FamilyName, "CR 201.5", "CR 301.5", "CR 303.4", "CR 604.1", "CR 611.3a", "CR 613.1f",
        "CR 613.4c")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = Item,
            Partitions = [GroupTrigger, AttachedTrigger, AttachedActivation],
            Exclusions =
            [
                new ScenarioExclusion(Scenario.Replacement,
                    "CR 611.3a, 614.1: a static change of power, toughness or abilities is not an event; no replacement effect applies to it"),
            ],
        };
    }

    /// <summary>What a reading's parameters hold.</summary>
    internal sealed record Parts(string Subject, (int Power, int Toughness)? Change, ImmutableArray<string> Keywords, string Quote);

    public static string? PartitionOf(LineReading reading) => Parse(reading.Parameters) is not { } parts
        ? null : !IsAttached(parts.Subject) ? GroupTrigger : IsTriggerQuote(parts.Quote) ? AttachedTrigger : AttachedActivation;

    // CR 603.1: a triggered ability begins "When", "Whenever" or "At".
    private static bool IsTriggerQuote(string quote) =>
        quote.StartsWith("When", StringComparison.Ordinal) || quote.StartsWith("At ", StringComparison.Ordinal);

    internal static bool IsAttached(string subject) => subject is Enchanted or Equipped;

    private static bool CanRead(CardEntity card) =>
        LineText.HasOneFace(card) && card.Faces.Count == 0 && !LineText.IsInstantOrSorcery(card);

    // CR 301.5, 303.4: only an Aura enchants and only an Equipment equips. One that is a creature too is not read.
    private static bool CanAttach(CardEntity card, string subject) =>
        card.TypeLine.Contains(subject == Equipped ? "Equipment" : "Aura", StringComparison.Ordinal)
        && !LineText.IsA(card, "Creature");

    // The verbs agree with the subject: a group "get"s and "have"s, one creature "gets" and "has".
    private static (string Get, string Have) Verbs(string subject) =>
        IsAttached(subject) ? (" gets ", " has ") : (" get ", " have ");

    internal override string? Refusal(CardEntity card, PrintedLine line) =>
        line.Text.StartsWith(Equipped + " gets ", StringComparison.Ordinal)
        && line.Text.Contains(" and has \"", StringComparison.Ordinal) && CanAttach(card, Equipped)
            ? $"unproved static grant in '{line.Text}'" : null;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.Contains('"', StringComparison.Ordinal) || !CanRead(card)) return null;
        var line = LineText.Bare(text);
        var open = line.IndexOf('"', StringComparison.Ordinal);
        if (open < 0 || line[^1] != '"' || line.Length - open < 3) return null;
        var quote = line[(open + 1)..^1];
        var head = line[..open];
        if (quote.Contains('"', StringComparison.Ordinal)) return null;

        var (get, have) = Verbs(head.StartsWith(Enchanted + " ", StringComparison.Ordinal) ? Enchanted
            : head.StartsWith(Equipped + " ", StringComparison.Ordinal) ? Equipped : head);
        var verb = head.IndexOf(get, StringComparison.Ordinal);
        if (verb < 0) verb = head.IndexOf(have, StringComparison.Ordinal);
        if (verb <= 0) return null;
        var subject = head[..verb];
        if (IsAttached(subject) && !CanAttach(card, subject)) return null;
        var rest = head[verb..];
        string change = "";
        if (rest.StartsWith(get, StringComparison.Ordinal))
        {
            var and = " and" + have;
            var has = rest.IndexOf(and, StringComparison.Ordinal);
            if (has < 0) return null;
            change = rest[get.Length..has];
            rest = have + rest[(has + and.Length)..];
        }
        if (!rest.StartsWith(have, StringComparison.Ordinal)) return null;
        var words = rest[have.Length..].Split([", and ", " and ", ", ", " and", ","],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var reading = new LineReading(Name, string.Join(';', subject, change, string.Join('|', words), quote));
        // The reading has to print as the line: a list or a quote the rules do not spell so is not read.
        return PrintLine(reading) == line && Frame(reading, card) is not null ? reading : null;
    }

    /// <summary>What a citation's parameters hold, or null when they are not ones this family writes.</summary>
    internal static Parts? Parse(string parameters)
    {
        if (parameters.Split(';', 4) is not [var subject, var change, var keywords, var quote]
            || quote.Length == 0 || (!IsAttached(subject) && AffectedGroupFamily.ReadDeclarationGroup(subject) is null)) return null;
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
        var (get, have) = Verbs(parts.Subject);
        var head = parts.Change is null ? have : $"{get}{reading.Parameters.Split(';')[1]} and{have}";
        return parts.Subject + head + StaticBonusFamily.List(items);
    }

    // A done record separates its proofs with commas, which a quoted ability holds.
    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", Comma, StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace(Comma, ",", StringComparison.Ordinal), card);

    /// <summary>The quote is read against the bearer's types and the card's name, so a definition needs the card (<see cref="DefineOn"/>).</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) => Defined(reading, OwnName);

    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading) => Defined(reading, card.Name, card);

    private static Seq<AbilityDef>? Defined(LineReading reading, string cardName, CardEntity? card = null) =>
        Frame(reading, card) is { } frame && Write(frame, cardName) is not null ? Seq.Of<AbilityDef>(frame) : null;

    // The static ability of a reading, or null when its quote is not an ability this family gives that a family reads
    // whole. With the card, its name in the quote is the granter (CR 201.5a).
    private static AbilityDef.Static? Frame(LineReading reading, CardEntity? card)
    {
        if (Parse(reading.Parameters) is not { } parts) return null;
        Selector affected = Selector.AttachedTo;
        var bearer = new CardEntity { Name = "", TypeLine = "Creature" };
        if (!IsAttached(parts.Subject))
        {
            if (AffectedGroupFamily.ReadDeclarationGroup(parts.Subject) is not { } group
                // No frame applies an ability change to a group chosen by its abilities, power or toughness (CR 613.8,
                // #3890, #4592).
                || (group.Filter.Reads & Unframed) != 0) return null;
            (affected, bearer) = (group, Bearer(group.Filter));
        }
        var quote = card is null ? parts.Quote : SelfReference.MarkNames(parts.Quote, card, QuotedAbility.GranterMark);
        var granted = (AbilityDef?)Granted(quote, QuotedAbility.Read(quote, bearer))
            ?? (IsAttached(parts.Subject) ? ReadCopyOfBearer(quote, bearer) : null);
        if (granted is null) return null;
        List<AbilityDef> abilities = [.. parts.Keywords.Select(k => new AbilityDef.Keyword(SliceInfo.Sentence(k))), granted];
        List<LayerPart> layers = [];
        if (parts.Change is { } c) layers.Add(new LayerPart.PtModify(PtFormula.Of(c.Power, c.Toughness)));
        layers.Add(new LayerPart.Abilities(AbilityChange.Add([.. abilities])));
        return new AbilityDef.Static(ContinuousEffectDef.Of(affected, [.. layers]));
    }

    /// <summary>The ability a marked quote gives: a triggered ability that uses its granter exactly when the quote names it
    /// (CR 201.5a), or null.</summary>
    internal static TriggeredAbilityDef? Granted(string marked, FrameDef? read) =>
        // Granted triggers have their own proof coverage. Keeping a permanent by paying mana is proved only for
        // the permanent's own trigger in this slice (CR 113.2a, 613.1f).
        read is TriggeredAbilityDef trigger
            && !(trigger.Effect is EffectDef.CreateCreatureTokens made && !CreatureTokenEffectFamily.IsTriggeredToken(made))
            && trigger.Effect is not EffectDef.MayPay { Form: EffectDef.PaymentForm.Unless, Otherwise: EffectDef.SacrificeSource }
            && QuotedAbility.UsesGranterAsPrinted(marked, trigger) ? trigger : null;

    // CR 602.1, 707.2: "{T}: Create a token that's a copy of this creature, ... Exile that token ...".
    private static ActivatedAbilityDef? ReadCopyOfBearer(string quote, CardEntity bearer) =>
        ActivatedFrameFamily.Read(new Phrase(quote, bearer), Grammar.Engine.Start(), TokenCopyPhrase.ReadSelfWithFate)
            is { } read && CopiesItsBearer(read) && StaticActivatedAbilityGrant.Words(read) == quote ? read : null;

    private static bool CopiesItsBearer(ActivatedAbilityDef activation) =>
        activation.Effect is EffectDef.CreateTokenCopies { Of: CopiedObject.ThisObject, Fate: not null };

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

    // Exactly the effects Frame makes: the attached creature or a battlefield group, a change, then keywords and one quoted
    // ability.
    private static AbilitySourceCall? Write(AbilityDef ability, string cardName)
    {
        if (ability is not AbilityDef.Static { CharacteristicDefining: false, FunctionsIn: null } fixedAbility
            || fixedAbility.Effect is not { } effect
            || effect.Duration != DurationDef.WhileAbilityExists
            || WriteAffected(effect.Affects) is not { } selector) return null;

        var rest = effect.Parts.ToList();
        var lines = new List<string>();
        if (rest is [LayerPart.PtModify { Delta: { Power: Quantity.Constant p, Toughness: Quantity.Constant t } }, ..])
        {
            lines.Add($"new LayerPart.PtModify(PtFormula.Of({DefinitionLiterals.Number(p.Value)}, {DefinitionLiterals.Number(t.Value)}))");
            rest.RemoveAt(0);
        }
        if (rest is not [LayerPart.Abilities { Change: AbilityChange.AddAbilities add }] || add.Added.IsDefaultOrEmpty)
            return null;

        var writer = new DefinitionSourceWriter(cardName);
        var added = new List<string>();
        foreach (var keyword in add.Added[..^1])
        {
            if (keyword is not AbilityDef.Keyword { Value: null } k || !StaticBonusFamily.IsReadKeyword(SliceInfo.Lower(k.Name)))
                return null;
            added.Add($"new AbilityDef.Keyword({DefinitionLiterals.Literal(k.Name)})");
        }
        var quoted = add.Added[^1] switch
        {
            TriggeredAbilityDef trigger => TriggeredLineFamily.SourceOf(trigger, writer),
            ActivatedAbilityDef activation when effect.Affects.Equals(Selector.AttachedTo)
                && CopiesItsBearer(activation) => SourceOf(activation, writer),
            _ => null,
        };
        if (quoted is null) return null;
        added.Add(quoted);
        lines.Add($"new LayerPart.Abilities(AbilityChange.Add({string.Join(",\n            ", added)}))");

        return AbilitySourceCall.Needing(
            $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of({selector},\n            "
            + string.Join(",\n            ", lines) + ")))",
            ["Majik.Core.Cards.Types", "Majik.Core.Counters", "Majik.Core.Layers", "Majik.Core.Targeting", .. writer.Namespaces]);
    }

    private static string? SourceOf(ActivatedAbilityDef activation, DefinitionSourceWriter writer)
    {
        if (activation is not { Targets.Count: 0, Timing: var timing, CostsLess: null, FlavorWord: null }
            || activation.Effect.SourceIn(writer) is not { } made
            || ActivationRestrictionText.Source(timing, writer) is not { } when) return null;
        var costs = new List<string>(activation.Costs.Count);
        foreach (var cost in activation.Costs)
        {
            if (ActivationCostSource.Write(cost, "", writer.Namespaces) is not { } source) return null;
            costs.Add(source);
        }
        return $"new ActivatedAbilityDef(Seq.Of<CostDef>({string.Join(", ", costs)}), default,\n            {made}, {when})";
    }

    private static string? WriteAffected(Selector affected) => affected switch
    {
        _ when affected.Equals(Selector.AttachedTo) => "Selector.AttachedTo",
        ZoneSelector { Zone: Majik.Core.Zones.ZoneType.Battlefield } group
            when AffectedGroupFamily.PrintDeclarationGroup(group.Filter) is not null
                && TargetSpecSource.WriteFilter(group.Filter) is { } filter => $"Selector.Permanents({filter})",
        _ => null,
    };
}
