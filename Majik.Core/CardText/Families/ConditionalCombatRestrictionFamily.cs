using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Rules;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A restriction a creature's own static ability prints on itself, with the condition on it (CR 508.1c, 509.1b, 604.1,
/// 611.3a): "This creature can't attack or block unless C", "... can't block unless C", "... can't block if C", "... can't be
/// blocked as long as C", "... can't be blocked if C", and the bare "... can't attack or block". The condition is one of the
/// printed conditions about the creature itself or about what its controller has, read by the condition node families
/// (<see cref="ConditionDef"/>); the rule is one data frame (<see cref="RuleEffects.Prohibitions"/>) with the condition as
/// the selector of the creature.
/// <para>The reading. The subject is the card's own name or "this creature". The condition is read by the grammar and must
/// render back to the printed words, so no word is dropped or widened. A line with any other subject ("enchanted creature",
/// a group), "unless ... pays", "alone", an attack-only restriction, "this turn" or a condition no family reads is left
/// unread.</para>
/// <para>The condition is read when the declaration is checked and never again (CR 508.1c, 509.1b): a creature already
/// attacking or blocking stays so when it changes (CR 506.4, 509.1h). The rule is an ability of the creature: it goes with
/// the ability (CR 613.1f), is off while the creature is face down (CR 708.2a), and a copy has it, read for the copy's own
/// controller (CR 707.2).</para>
/// </summary>
public sealed class ConditionalCombatRestrictionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "conditional-combat-restriction";

    private static readonly CombatRestriction[] AttackAndBlock = [CombatRestriction.CannotAttack, CombatRestriction.CannotBlock];
    private static readonly CombatRestriction[] Block = [CombatRestriction.CannotBlock];
    private static readonly CombatRestriction[] Unblockable = [CombatRestriction.CannotBeBlocked];

    /// <summary>A printed form: the words between the creature and the condition, what they forbid, and whether the
    /// restriction holds while the condition is false ("unless").</summary>
    private sealed record Form(string Name, string Words, CombatRestriction[] Restrictions, bool Unless = false);

    private static readonly Form[] Conditional =
    [
        new("attack-block-unless", " can't attack or block unless ", AttackAndBlock, Unless: true),
        new("block-unless", " can't block unless ", Block, Unless: true),
        new("block-if", " can't block if ", Block),
        new("unblockable-while", " can't be blocked as long as ", Unblockable),
        new("unblockable-if", " can't be blocked if ", Unblockable),
    ];

    private const string Bare = "attack-block";
    private const string BareWords = " can't attack or block.";

    public ConditionalCombatRestrictionFamily()
        : base(FamilyName, "CR 508.1c", "CR 509.1b", "CR 509.1h", "CR 604.1", "CR 611.3a", "CR 613.1f", "CR 707.2", "CR 400.7")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = ConditionPhrases.Item,
            Exclusions = [new(Scenario.Replacement, "CR 508.1c, 509.1b, 614.1: checking a declaration is a rules check with no event to replace")],
        };
    }

    /// <summary>One face of a creature card: a Vehicle, a double-faced card and a face of one are not read.</summary>
    internal static bool CanRead(CardEntity card) =>
        LineText.HasOneFace(card) && card.Faces.Count == 0 && LineText.IsA(card, "Creature");

    private static bool IsUnsectioned(PrintedLine line) =>
        line is { Number: > 0, Face: null, IsModal: false, Section.Kind: SectionKind.None };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.Contains("can't", StringComparison.Ordinal) || !CanRead(card)) return null;
        var bare = LineText.Bare(text);
        if (!bare.EndsWith('.') || Parse(bare, card) is not { } reading) return null;
        // A line the card prints in a section, or twice, is not the card's one ability of this kind.
        return PrintedLines.Of(card).Where(line => line.Text == bare).All(IsUnsectioned) ? reading : null;
    }

    private static LineReading? Parse(string bare, CardEntity card)
    {
        if (bare.EndsWith(BareWords, StringComparison.Ordinal))
            return Own(bare[..^BareWords.Length], card) is { } alone ? new(FamilyName, Bare, Self: alone) : null;
        foreach (var form in Conditional)
        {
            var at = bare.IndexOf(form.Words, StringComparison.Ordinal);
            if (at <= 0 || Own(bare[..at], card) is not { } self) continue;
            var condition = bare[(at + form.Words.Length)..^1];
            return Condition(condition, card) is null ? null : new(FamilyName, $"{form.Name};{condition}", Self: self);
        }
        return null;
    }

    private static string? Own(string subject, CardEntity card) => Normalised(subject, card) == OwnName ? subject : null;

    /// <summary>The condition printed after "unless", "if" or "as long as", or null when no family reads it and renders it
    /// back to the same words.</summary>
    internal static ConditionDef? Condition(string words, CardEntity? card)
    {
        if (words.Length == 0 || !char.IsLower(words[0])) return null;
        var sentence = char.ToUpperInvariant(words[0]) + words[1..];
        var session = Grammar.Engine.Start(card);
        return session.Read<ConditionDef>(NodeKind.Condition, new Phrase(sentence, card)) is { } condition
            && session.Render(NodeKind.Condition, condition) == sentence
            ? condition
            : null;
    }

    /// <summary>The rule a reading stands for, as the creature's frame.</summary>
    internal static FrameDef? Frame(LineReading reading, CardEntity? card = null)
    {
        if (reading.Family != FamilyName) return null;
        if (reading.Parameters == Bare) return RuleEffects.Prohibitions(Selector.Source, AttackAndBlock);
        if (Split(reading.Parameters) is not var (form, words) || Condition(words, card) is not { } condition) return null;
        var when = condition.AsFilter();
        return RuleEffects.Prohibitions(Selector.SourceMatching(form.Unless ? !when : when), form.Restrictions);
    }

    private static (Form Form, string Condition)? Split(string parameters)
    {
        var at = parameters.IndexOf(';');
        if (at <= 0) return null;
        var form = Array.Find(Conditional, f => f.Name == parameters[..at]);
        return form is null ? null : (form, parameters[(at + 1)..]);
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Self is not { Length: > 0 } self || self == OwnName) return null;
        if (reading.Parameters == Bare) return $"{self}{BareWords}";
        return Split(reading.Parameters) is var (form, words) && Condition(words, null) is not null
            ? $"{self}{form.Words}{words}."
            : null;
    }

    protected override string SelfOf(CardEntity? card) => "This creature";

    /// <summary>The reading of a citation as the card prints it: the card's own line with these parameters, which says how
    /// it names itself.</summary>
    public override LineReading? Uncite(string citation, CardEntity? card = null)
    {
        var reading = base.Uncite(citation, card);
        if (reading is null || card is null) return reading;
        return PrintedLines.Of(card).Where(IsUnsectioned).Select(line => ReadLine(line.RecordText, card))
            .FirstOrDefault(found => found?.Parameters == reading.Parameters);
    }

    /// <summary>The frame of the reading, when the definition writer can spell its selector.</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame && Write(frame) is not null ? new Seq<AbilityDef>([frame]) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) => Write(ability);

    // The whole frame or nothing: the selector and the prohibitions are written, and the call they make is checked to be
    // the frame.
    private static AbilitySourceCall? Write(AbilityDef ability)
    {
        if (ability is not RuleEffects.ProhibitionRules { Definitions: { Count: > 0 } definitions }) return null;
        var affects = definitions[0].Affects;
        var restrictions = new[] { AttackAndBlock, Block, Unblockable }.FirstOrDefault(set =>
            RuleEffects.Prohibitions(affects, set).Equals(ability));
        if (restrictions is null) return null;
        var selector = affects switch
        {
            SourceSelector { Filter: ObjectFilter.AnyObject } => "Selector.Source",
            SourceSelector { Filter: { } filter } when WriteFilter(filter) is { } written => $"Selector.SourceMatching({written})",
            _ => null,
        };
        if (selector is null) return null;
        var forbidden = string.Join(", ", restrictions.Select(r => $"CombatRestriction.{r}"));
        return AbilitySourceCall.Needing($"WithAbility(RuleEffects.Prohibitions({selector},\n            {forbidden}))",
            "Majik.Core.Cards.Types", "Majik.Core.Counters", "Majik.Core.Effects", "Majik.Core.Rules", "Majik.Core.Targeting");
    }

    // The filters the conditions make (ConditionDef.AsFilter over the noun family's terms).
    private static string? WriteFilter(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: var type } => $"ObjectFilter.Is(CardType.{type})",
        ObjectFilter.HasCardSubtype { Subtype: var subtype } => $"ObjectFilter.Is(CardSubtype.{subtype})",
        ObjectFilter.NotTheSource => "ObjectFilter.Other",
        ObjectFilter.IsAToken => "ObjectFilter.Token",
        ObjectFilter.IsTappedNow => "ObjectFilter.Tapped",
        ObjectFilter.WithKeyword { Keyword: var keyword } => $"ObjectFilter.HasKeyword({DefinitionLiterals.Literal(keyword)})",
        ObjectFilter.PowerCompared { Value: var value, AtLeast: var atLeast } =>
            $"ObjectFilter.PowerAt{(atLeast ? "Least" : "Most")}({DefinitionLiterals.Number(value)})",
        ObjectFilter.Not(var inner) => WriteFilter(inner) is { } not ? $"!{not}" : null,
        ObjectFilter.And(var left, var right) => Join(left, "&", right),
        ObjectFilter.Or(var left, var right) => Join(left, "|", right),
        ObjectFilter.YouControlOne { Matching: var one } =>
            WriteFilter(one) is { } a ? $"ObjectFilter.YouControlA({a})" : null,
        ObjectFilter.YouControlSeveral { Count: var count, Matching: var several } =>
            WriteFilter(several) is { } a ? $"ObjectFilter.YouControlAtLeast({DefinitionLiterals.Number(count)}, {a})" : null,
        ObjectFilter.YouAreAtMaxSpeed => "ObjectFilter.YouHaveMaxSpeed",
        ObjectFilter.WithAttached { Attachment: var attachment } =>
            WriteFilter(attachment) is { } a ? $"ObjectFilter.HasAttached({a})" : null,
        ObjectFilter.IsAttackingAlone => "new ObjectFilter.IsAttackingAlone()",
        ObjectFilter.WithCounters { Kind: { } kind, AtLeast: var atLeast } when kind == CounterType.PlusOnePlusOne =>
            $"ObjectFilter.HasCounters(CounterType.PlusOnePlusOne, {DefinitionLiterals.Number(atLeast)})",
        _ => null,
    };

    private static string? Join(ObjectFilter left, string op, ObjectFilter right) =>
        WriteFilter(left) is { } a && WriteFilter(right) is { } b ? $"({a} {op} {b})" : null;

    /// <summary>Gives the printed lines of a card built from its text to the permanent, as its own static abilities.</summary>
    internal static void Bind(ICard card, CardEntity entity, ContinuousEffectsService? effects)
    {
        if (effects is null || card is not Permanent permanent || entity.OracleText is not { } text
            || !text.Contains("can't", StringComparison.Ordinal)) return;

        var family = new ConditionalCombatRestrictionFamily();
        foreach (var line in LineSplitter.Lines(text))
        {
            if (line.Section.Kind != SectionKind.None || line.IsModal
                || family.ReadLine(line.Text, entity) is not { } reading) continue;
            Give(reading, entity, permanent, effects, line.Number, line.Text);
        }
    }

    /// <summary>Makes the rule a reading stands for the creature's own static ability, from the printed line.</summary>
    internal static void Give(LineReading reading, CardEntity entity, Permanent permanent, ContinuousEffectsService effects,
        int lineNumber, string lineText) =>
        Frame(reading, entity)?.Materialize(new FrameBuildContext(permanent, faceOrdinal: 0, effects)
        {
            SourceParagraph = new FaceParagraph(lineNumber, lineText),
        });
}
