using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A permanent gives quoted abilities to a group or its current attachment host (CR 301.5, 303.4, 611.3a, 613.1f).
/// The quote is read as the bearer's own ability (CR 109.5, 113.8, 201.5). A bonus on the same line is part of
/// the same continuous effect. A quoted activation must be a complete permanent line; references to the giver
/// (CR 201.5a) and mana abilities have separate rules.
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

    public const string InstructionActivation = "instruction-activation";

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
            Partitions = [GroupTrigger, AttachedTrigger, AttachedActivation, InstructionActivation],
            Exclusions =
            [
                new ScenarioExclusion(Scenario.Replacement,
                    "CR 611.3a, 614.1: a static change of power, toughness or abilities is not an event; no replacement effect applies to it"),
            ],
        };
    }

    /// <summary>What a reading's parameters hold.</summary>
    internal sealed record Parts(string Subject, (int Power, int Toughness)? Change, ImmutableArray<string> Keywords,
        string Quote, string? SecondQuote);

    public static string? PartitionOf(LineReading reading)
    {
        if (Parse(reading.Parameters) is not { } parts) return null;
        if (IsTriggerQuote(parts.Quote)) return IsAttached(parts.Subject) ? AttachedTrigger : GroupTrigger;
        return IsCreatureHost(parts.Subject) && ReadCopyOfBearer(parts.Quote, CreatureBearer()) is not null
            ? AttachedActivation : InstructionActivation;
    }

    private static CardEntity CreatureBearer() => new() { Name = "", TypeLine = "Creature" };

    // CR 603.1: a triggered ability begins "When", "Whenever" or "At".
    internal static bool IsTriggerQuote(string quote) =>
        quote.StartsWith("When", StringComparison.Ordinal) || quote.StartsWith("At ", StringComparison.Ordinal);

    internal static bool IsAttached(string subject) => StaticRuleSubject.Host(subject) is not null;
    private static bool IsCreatureHost(string subject) => subject is Enchanted or Equipped;

    private static ZoneSelector? Group(string subject, bool activation) =>
        AffectedGroupFamily.ReadDeclarationGroup(subject, modifiers: true)
        ?? (subject.StartsWith("All ", StringComparison.Ordinal) && subject.Length > 4
            ? AffectedGroupFamily.ReadDeclarationGroup(subject[4..]) : null)
        ?? (activation ? StaticRuleSubject.QuotedGroup(subject)?.Filter as ZoneSelector : null);

    private static bool CanRead(CardEntity card) =>
        LineText.HasOneFace(card) && card.Faces.Count == 0 && !LineText.IsInstantOrSorcery(card);

    // CR 301.5, 303.4: only an Aura enchants and only an Equipment equips. One that is a creature too is not read.
    private static bool CanAttach(CardEntity card, string subject) =>
        StaticRuleSubject.HasAttachmentType(card, subject)
        && !LineText.IsA(card, "Creature");

    // The verbs agree with the subject: a group "get"s and "have"s, one creature "gets" and "has".
    private static (string Get, string Have) Verbs(string subject) =>
        IsAttached(subject) || subject.StartsWith("Each ", StringComparison.Ordinal)
            ? (" gets ", " has ") : (" get ", " have ");

    internal override string? Refusal(CardEntity card, PrintedLine line) =>
        line.Text.StartsWith(Equipped + " gets ", StringComparison.Ordinal)
        && line.Text.Contains(" and has \"", StringComparison.Ordinal) && CanAttach(card, Equipped)
            ? $"unproved static grant in '{line.Text}'" : null;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.Contains('"', StringComparison.Ordinal) || !CanRead(card)) return null;
        var line = LineText.Bare(text);
        if (LandTokenActivationGrantFamily.IsTreasureGrant(line)) return null;
        if (!QuotedAbility.TrySplitStaticList(line, out var stem, out var quote)) return null;
        var head = stem + " ";

        var (get, have) = Verbs(head);
        if (head.StartsWith("Enchanted ", StringComparison.Ordinal) || head.StartsWith("Equipped ", StringComparison.Ordinal))
            (get, have) = (" gets ", " has ");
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
        if (parameters.Split(';', 4) is not [var subject, var change, var keywords, var payload]
            || QuotedAbility.StaticList(payload) is not { } quotes
            || (!IsAttached(subject) && Group(subject, !IsTriggerQuote(quotes.First)) is null)) return null;
        (int, int)? pt = null;
        if (change.Length > 0)
        {
            var match = Change().Match(change);
            if (!match.Success) return null;
            pt = StaticClause.ReadChange(match)?.Values;
            if (pt is null) return null;
        }
        ImmutableArray<string> words = keywords.Length == 0 ? [] : [.. keywords.Split('|')];
        if (words.Any(w => !StaticBonusFamily.IsReadKeyword(w)) || words.Distinct(StringComparer.Ordinal).Count() != words.Length)
            return null;
        return new(subject, pt, words, quotes.First, quotes.Second);
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Self is not null || reading.Rest is not null || Parse(reading.Parameters) is not { } parts) return null;
        // Signs are taken from the citation, so "+0" and "-0" print as they are printed.
        var change = parts.Change is null ? null : reading.Parameters.Split(';')[1];
        return parts.Subject + " " + StaticClause.PrintBonus(change, parts.Keywords, parts.Quote,
            plural: Verbs(parts.Subject).Have == " have ", secondQuote: parts.SecondQuote);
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
        var trigger = IsTriggerQuote(parts.Quote);
        Selector affected;
        CardEntity bearer;
        if (StaticRuleSubject.Host(parts.Subject) is AttachedToSelector attached)
        {
            // Preserve the existing creature-host definitions. Their attachment rule already selects the creature.
            affected = IsCreatureHost(parts.Subject) ? Selector.AttachedTo : attached;
            bearer = Bearer(attached.Filter, inferCreature: false);
        }
        else
        {
            if (Group(parts.Subject, !trigger) is not { } group
                // A group selected by abilities, power or toughness needs layer dependencies (CR 613.8).
                || (group.Filter.Reads & Unframed) != 0) return null;
            (affected, bearer) = (group, Bearer(group.Filter,
                inferCreature: trigger && !parts.Subject.StartsWith("All ", StringComparison.Ordinal)));
        }
        if (parts.SecondQuote is not null && affected is not AttachedToSelector) return null;
        if (ReadQuote(parts.Quote, parts.SecondQuote is not null) is not { } granted) return null;
        List<AbilityDef> abilities = [.. parts.Keywords.Select(k => new AbilityDef.Keyword(SliceInfo.Sentence(k))), granted];
        if (parts.SecondQuote is { } text)
        {
            if (ReadQuote(text, firstInList: false) is not { } second) return null;
            // A linked reference needs the granting object's identity when the instances are bound.
            if (granted is TriggeredAbilityDef && second is TriggeredAbilityDef
                || granted is TriggeredAbilityDef { NamesGranter: true } || second is TriggeredAbilityDef { NamesGranter: true })
                return null;
            abilities.Add(second);
        }
        List<LayerPart> layers = [];
        if (parts.Change is { } c) layers.Add(new LayerPart.PtModify(PtFormula.Of(c.Power, c.Toughness)));
        layers.Add(new LayerPart.Abilities(AbilityChange.Add([.. abilities])));
        return new AbilityDef.Static(ContinuousEffectDef.Of(affected, [.. layers]));

        AbilityDef? ReadQuote(string words, bool firstInList)
        {
            var quote = card is null ? words : SelfReference.MarkNames(words, card, QuotedAbility.GranterMark);
            if (firstInList && !quote.EndsWith('.')) quote = (quote.EndsWith(',') ? quote[..^1] : quote) + ".";
            if (IsTriggerQuote(quote))
            {
                // These subjects have their own printed forms. A permanent or artifact attachment need not be a creature.
                if (affected is AttachedToSelector && !IsCreatureHost(parts.Subject)
                    && quote.Contains("this creature", StringComparison.Ordinal)) return null;
                var reading = Granted(quote, QuotedAbility.ReadLiveTrigger(quote, bearer));
                if (reading is null
                    || parts.Subject == "All creatures" && reading.When is not TriggerDef.YourStep { Step: StateMachine.StepStateType.Upkeep }
                    || affected is ZoneSelector group && AffectedGroupFamily.IsOwnedCommanderGroup(group.Filter)
                        && reading.When is TriggerDef.CombatDamageSelf
                    || reading.Effect is EffectDef.CreateCreatureTokens token
                        && !CreatureTokenEffectFamily.IsTriggeredToken(token) && !ProvedTokenGrant(parts.Subject, reading, token))
                    return null;

                // Keep the original frame for single quotes the legacy reader already proved.
                if (parts.SecondQuote is null && (IsCreatureHost(parts.Subject)
                        || affected is ZoneSelector && parts.Subject != AffectedGroupFamily.OwnedCommanderWords
                            && AffectedGroupFamily.ReadDeclarationGroup(parts.Subject) is not null)
                    && reading.Effect is not EffectDef.MayPay { Form: EffectDef.PaymentForm.Unless, Otherwise: EffectDef.SacrificeSource }
                    && (reading.Effect is not EffectDef.CreateCreatureTokens made || CreatureTokenEffectFamily.IsTriggeredToken(made))
                    && Granted(quote, QuotedAbility.Read(quote, bearer)) is { } legacy)
                    return legacy;
                return reading;
            }
            if (quote.Contains(QuotedAbility.GranterMark, StringComparison.Ordinal)) return null;
            if (QuotedAbility.ReadActivation(quote, bearer.TypeLine) is { } activation) return activation;
            if (IsCreatureHost(parts.Subject) && ReadCopyOfBearer(quote, bearer) is { } copy) return copy;
            if (parts.SecondQuote is not null)
            {
                bearer.OracleText = quote;
                if (QuotedAbility.ReadPermanentLine(bearer, quote)?.Abilities is [NoMaximumHandSizeDef handSize])
                    return handSize;
            }
            return null;
        }
    }

    private static bool ProvedTokenGrant(string subject, TriggeredAbilityDef trigger, EffectDef.CreateCreatureTokens token) =>
        subject == "Artifact creatures you control" && trigger.When is TriggerDef.CombatDamageSelf { To: TriggerPlayer.APlayer }
            && token is { Count: QuantityDef.Fixed { Value: 1 }, ExtraTypes: [CardType.Artifact], Abilities.Count: 0,
                TappedAndAttacking: false, Fate: null, BodySize: null }
        || IsCreatureHost(subject) && trigger.When is TriggerDef.AttacksSelf
            && token is { Count: QuantityDef.Fixed { Value: 1 }, TappedAndAttacking: true, BodySize: null,
                AttackWording: TokenAttackWording.AfterToken, Fate: { Action: TokenFateAction.Exile, Timing: TokenFateTiming.EndOfCombat } };

    /// <summary>The ability a marked quote gives: a triggered ability that uses its granter exactly when the quote names it
    /// (CR 201.5a), or null.</summary>
    internal static TriggeredAbilityDef? Granted(string marked, FrameDef? read) =>
        // CR 113.8, 603.3a. An upkeep payment belongs to the controller of the permanent that has the ability.
        read is TriggeredAbilityDef trigger
            && QuotedAbility.UsesGranterAsPrinted(marked, trigger) ? trigger : null;

    // CR 602.1, 707.2: "{T}: Create a token that's a copy of this creature, ... Exile that token ...".
    private static ActivatedAbilityDef? ReadCopyOfBearer(string quote, CardEntity bearer) =>
        ActivatedFrameFamily.Read(new Phrase(quote, bearer), Grammar.Engine.Start(), TokenCopyPhrase.ReadSelfWithFate)
            is { } read && StaticActivatedAbilityGrant.CopiesItsBearer(read) && StaticActivatedAbilityGrant.Words(read) == quote ? read : null;

    // CR 201.5: what the quote calls its bearer. A card of the group's types and creature types; every permanent is also
    // "this permanent".
    internal static CardEntity Bearer(ObjectFilter filter, bool inferCreature = true)
    {
        var types = new List<string>();
        var subtypes = new List<string>();
        Collect(filter);
        if (types.Count == 0) types.Add(inferCreature && subtypes.Count > 0 ? "Creature" : "Permanent");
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

    // Exactly the effects Frame makes: the attached permanent or a battlefield group, a change, then keywords and quoted
    // abilities.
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
        var quotes = 0;
        foreach (var item in add.Added)
        {
            if (quotes == 0 && item is AbilityDef.Keyword { Value: null } k && StaticBonusFamily.IsReadKeyword(SliceInfo.Lower(k.Name)))
            {
                added.Add($"new AbilityDef.Keyword({DefinitionLiterals.Literal(k.Name)})");
                continue;
            }
            if (++quotes > (effect.Affects is AttachedToSelector ? 2 : 1)) return null;
            var source = item switch
            {
                TriggeredAbilityDef trigger => TriggeredLineFamily.SourceOf(trigger, writer),
                ActivatedAbilityDef activation when StaticActivatedAbilityGrant.CopiesItsBearer(activation)
                    && effect.Affects.Equals(Selector.AttachedTo) => ActivatedLineFamily.SourceOf(activation, writer),
                ActivatedAbilityDef activation when QuotedAbility.IsBattlefieldActivation(activation) =>
                    ActivatedLineFamily.StaticGrantSource(activation, writer),
                NoMaximumHandSizeDef => "new NoMaximumHandSizeDef()",
                _ => null,
            };
            if (source is null) return null;
            added.Add(source);
        }
        if (quotes == 0) return null;
        lines.Add($"new LayerPart.Abilities(AbilityChange.Add({string.Join(",\n            ", added)}))");

        return AbilitySourceCall.Needing(
            $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of({selector},\n            "
            + string.Join(",\n            ", lines) + ")))",
            ["Majik.Core.Cards.Types", "Majik.Core.Counters", "Majik.Core.Layers", "Majik.Core.Targeting", .. writer.Namespaces]);
    }

    private static string? WriteAffected(Selector affected) => affected switch
    {
        AttachedToSelector => StaticRuleSubject.Write(affected),
        ZoneSelector { Zone: Majik.Core.Zones.ZoneType.Battlefield } group
            when TargetSpecSource.WriteFilter(group.Filter) is { } filter => $"Selector.Permanents({filter})",
        _ => null,
    };
}
