using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A restriction a creature's own static ability prints on itself, with the condition on it (CR 508.1c, 509.1b, 604.1,
/// 611.3a): "This creature can't attack or block unless C", "... can't block unless C", "... can't block if C", "... can't be
/// blocked as long as C", "... can't be blocked if C", "... can't attack unless C", "... can't attack if C", and the bare
/// "... can't attack or block". The condition is one of the printed conditions about the creature itself, about what its
/// controller has or about the battlefield, read by the condition node families (<see cref="ConditionDef"/>); the rule is
/// one data frame (<c>RuleEffects.StaticCombatRestrictions</c>) with the condition as the selector of the creature.
/// <para>An attack-only condition may be about the defending player ("defending player controls an Island", "defending
/// player is poisoned"): it is read as the same words about "you" and becomes one rule between the attacker and what it
/// attacks (<c>RuleEffects.StaticForbidsAttack</c>), judged for the defending player of each attack (CR 508.5).</para>
/// <para>The reading. The subject is the card's own name or "this creature". The condition is read by the grammar and must
/// render back to the printed words, so no word is dropped or widened. A line with any other subject ("enchanted creature",
/// a group), "unless ... pays", "alone", "this turn" or a condition no family reads is left unread.</para>
/// <para>The condition is read when the declaration is checked and never again (CR 508.1c, 509.1b): a creature already
/// attacking or blocking stays so when it changes (CR 506.4, 509.1h). The rule is an ability of the creature: it goes with
/// the ability (CR 613.1f), is off while the creature is face down (CR 708.2a), and a copy has it, read for the copy's own
/// controller (CR 707.2).</para>
/// </summary>
public sealed class ConditionalCombatRestrictionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "conditional-combat-restriction";

    private static readonly CombatRestriction[] AttackAndBlock = [CombatRestriction.CannotAttack, CombatRestriction.CannotBlock];
    private static readonly CombatRestriction[] Attack = [CombatRestriction.CannotAttack];
    private static readonly CombatRestriction[] Block = [CombatRestriction.CannotBlock];
    private static readonly CombatRestriction[] Unblockable = [CombatRestriction.CannotBeBlocked];

    /// <summary>A printed form: the words between the creature and the condition, what they forbid, whether the
    /// restriction holds while the condition is false ("unless"), and whether the condition may be about the defending
    /// player.</summary>
    private sealed record Form(string Name, string Words, CombatRestriction[] Restrictions, bool Unless = false,
        bool Defending = false);

    /// <summary>A printed condition read for a form. <paramref name="Defender"/> is one about the defending player, read with
    /// that player as "you".</summary>
    internal readonly record struct PrintedCondition(ConditionDef Condition, bool Defender);

    private static readonly Form[] Conditional =
    [
        new("attack-block-unless", " can't attack or block unless ", AttackAndBlock, Unless: true),
        new("attack-unless", " can't attack unless ", Attack, Unless: true, Defending: true),
        new("attack-if", " can't attack if ", Attack, Defending: true),
        new("block-unless", " can't block unless ", Block, Unless: true),
        new("block-if", " can't block if ", Block),
        new("unblockable-while", " can't be blocked as long as ", Unblockable),
        new("unblockable-if", " can't be blocked if ", Unblockable),
    ];

    private const string Bare = "attack-block";
    private const string BareWords = " can't attack or block.";

    private const string Defender = "defending player ";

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

    /// <summary>One face of a creature card: a Vehicle is not read. A face of a double-faced card is read only for an
    /// attack restriction, as that face.</summary>
    internal static bool CanRead(CardEntity card) =>
        LineText.HasOneFace(card) && card.Faces.Count == 0 && LineText.IsA(card, "Creature");

    private static bool IsUnsectioned(PrintedLine line) =>
        line is { Number: > 0, Face: null, IsModal: false, Section.Kind: SectionKind.None };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !text.Contains("can't", StringComparison.Ordinal)) return null;
        var bare = LineText.Bare(text);
        if (!bare.EndsWith('.')) return null;
        if (card.Faces.Count > 0) return ReadFaceLine(bare, card);
        if (!CanRead(card) || Parse(bare, card, attackOnly: false) is not { } reading) return null;
        // A line the card prints in a section, or twice, is not the card's one ability of this kind.
        return PrintedLines.Of(card).Where(line => line.Text == bare).All(IsUnsectioned) ? reading : null;
    }

    // CR 201.5, 712.8: a face's line names that face and is that face's ability.
    private static LineReading? ReadFaceLine(string bare, CardEntity card)
    {
        if (LineText.UnconditionalParagraph(card, bare) is not { } paragraph
            || LineText.FaceEntity(card, paragraph.Face) is not { } face || !LineText.IsA(face, "Creature")) return null;
        // The face's name labels the printed line, so the reading carries it.
        return Parse(paragraph.Text, face, attackOnly: true) is { } reading ? reading with { Rest = paragraph.Face } : null;
    }

    private static LineReading? Parse(string bare, CardEntity card, bool attackOnly)
    {
        if (bare.EndsWith(BareWords, StringComparison.Ordinal))
            return !attackOnly && Own(bare[..^BareWords.Length], card) is { } alone ? new(FamilyName, Bare, Self: alone) : null;
        foreach (var form in Conditional)
        {
            var at = bare.IndexOf(form.Words, StringComparison.Ordinal);
            if (at <= 0 || (attackOnly && !form.Defending) || Own(bare[..at], card) is not { } self) continue;
            var condition = bare[(at + form.Words.Length)..^1];
            return ReadCondition(condition, card, form.Defending) is null
                ? null : new(FamilyName, $"{form.Name};{condition}", Self: self);
        }
        return null;
    }

    /// <summary>The condition of a form. "Defending player controls X" and "defending player is Y" are read as "you control
    /// X" and "you're Y", and only where the form takes a defending player.</summary>
    internal static PrintedCondition? ReadCondition(string words, CardEntity? card, bool defendingForm) =>
        ReadAnyCondition(words, card, defendingForm) is { } read && LiveDefinition.Supports(read.Condition.AsFilter(), inAttackRule: true) ? read : null;

    // A condition only the live game reads (the hands, the turn's damage) is no rule's: a static restriction is built on a filter the layer
    // engine's view can ask, so a line that words one this way stays unread.
    private static PrintedCondition? ReadAnyCondition(string words, CardEntity? card, bool defendingForm)
    {
        if (!words.StartsWith(Defender, StringComparison.Ordinal))
            return Condition(words, card) is { } own ? new PrintedCondition(own, Defender: false) : null;
        if (!defendingForm) return null;
        var rest = words[Defender.Length..];
        var mine = rest.StartsWith("controls ", StringComparison.Ordinal) ? $"you control {rest["controls ".Length..]}"
            : rest.StartsWith("is ", StringComparison.Ordinal) ? $"you're {rest["is ".Length..]}"
            : null;
        return mine is not null && Condition(mine, card) is { } theirs ? new PrintedCondition(theirs, Defender: true) : null;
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
        if (reading.Parameters == Bare) return RuleEffects.StaticCombatRestrictions(Selector.Source, AttackAndBlock);
        if (Split(reading.Parameters) is not var (form, words)
            || ReadCondition(words, card, form.Defending) is not { } condition) return null;
        var when = condition.Condition.AsFilter();
        if (!condition.Defender)
            return RuleEffects.StaticCombatRestrictions(Selector.SourceMatching(form.Unless ? !when : when), form.Restrictions);
        var theirs = ObjectFilter.For(PlayerRef.DefendingPlayer, when);
        return RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any, form.Unless ? !theirs : theirs);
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
        if (Split(reading.Parameters) is not var (form, words) || ReadCondition(words, null, form.Defending) is null) return null;
        var line = $"{self}{form.Words}{words}.";
        return reading.Rest is { } face ? $"{face}: {line}" : line;
    }

    protected override string SelfOf(CardEntity? card) => "This creature";

    /// <summary>The reading of a citation as the card prints it: the card's own line with these parameters, which says how
    /// it names itself.</summary>
    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        var reading = base.UnciteCore(citation, card);
        if (reading is null || card is null) return reading;
        return PrintedLines.Of(card).Where(line => IsUnsectioned(line) || line.Face is not null)
            .Select(line => ReadLine(line.RecordText, card))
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
        if (ability is RuleEffects.StaticAttackRule rule) return WriteAttackRule(rule);
        if (ability is not RuleEffects.StaticCombatRule { Affects: SourceSelector affects }) return null;
        var restrictions = new[] { AttackAndBlock, Attack, Block, Unblockable }.FirstOrDefault(set =>
            RuleEffects.StaticCombatRestrictions(affects, set).Equals(ability));
        if (restrictions is null) return null;
        var selector = affects switch
        {
            { Filter: ObjectFilter.AnyObject } => "Selector.Source",
            { Filter: { } filter } when WriteFilter(filter) is { } written => $"Selector.SourceMatching({written})",
            _ => null,
        };
        if (selector is null) return null;
        var forbidden = string.Join(", ", restrictions.Select(r => $"CombatRestriction.{r}"));
        return AbilitySourceCall.Needing($"WithAbility(RuleEffects.StaticCombatRestrictions({selector},\n            {forbidden}))",
            "Majik.Core.Cards.Types", "Majik.Core.Counters", "Majik.Core.Effects", "Majik.Core.Rules", "Majik.Core.Targeting");
    }

    // "Can't attack unless/if defending player C": the source, any defender, and the condition on the defending player.
    private static AbilitySourceCall? WriteAttackRule(RuleEffects.StaticAttackRule rule)
    {
        if (rule.Definition is not { Affects: SourceSelector { Filter: ObjectFilter.AnyObject },
                Parts: [LayerPart.Rule { Change: RuleChange.ForbidsAttack { Attacked: AttackedKinds.Any } forbids }] }
            || !RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any, forbids.When).Equals(rule)
            || WriteFilter(forbids.When) is not { } when) return null;
        return AbilitySourceCall.Needing($"WithAbility(RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any,\n            {when}))",
            "Majik.Core.Cards.Types", "Majik.Core.Effects", "Majik.Core.Layers", "Majik.Core.Players", "Majik.Core.Targeting",
            "Majik.Core.ValueObjects");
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
        ObjectFilter.YouHavePoison => "ObjectFilter.YouArePoisoned",
        ObjectFilter.YouHoldTheCrown => "ObjectFilter.YouAreTheMonarch",
        ObjectFilter.AnyOnTheBattlefield { Matching: var any } =>
            WriteFilter(any) is { } a ? $"ObjectFilter.OnTheBattlefield({a})" : null,
        ObjectFilter.ReadAs { Who: var who, Condition: var theirs } when who == PlayerRef.DefendingPlayer =>
            WriteFilter(theirs) is { } a ? $"ObjectFilter.For(PlayerRef.DefendingPlayer, {a})" : null,
        ObjectFilter.HasCardSupertype { Supertype: var supertype } => $"ObjectFilter.Is(CardSupertype.{supertype})",
        ObjectFilter.HasColor { Color: var color } => $"ObjectFilter.Is(ManaColor.{color})",
        ObjectFilter.ExactPt size => $"new ObjectFilter.ExactPt({size.Power}, {size.Toughness})",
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
        if (effects is null || card is not Permanent permanent) return;
        if (entity.Faces.Count > 0)
        {
            BindFrontFace(entity, permanent, effects);
            return;
        }

        if (entity.OracleText is not { } text || !text.Contains("can't", StringComparison.Ordinal)) return;

        var family = new ConditionalCombatRestrictionFamily();
        foreach (var line in LineSplitter.Lines(text))
        {
            if (line.Section.Kind != SectionKind.None || line.IsModal
                || family.ReadLine(line.Text, entity) is not { } reading) continue;
            Give(reading, entity, permanent, effects, line.Number, line.Text);
        }
    }

    // CR 712.8a: a permanent built from a double-faced card is its front face.
    private static void BindFrontFace(CardEntity entity, Permanent permanent, ContinuousEffectsService effects)
    {
        var front = entity.Faces[0].Name;
        if (LineText.FaceEntity(entity, front) is not { } face) return;
        var family = new ConditionalCombatRestrictionFamily();
        foreach (var line in PrintedLines.Of(entity))
            if (line.Face == front && line.Number > 0 && family.ReadLine(line.RecordText, entity) is { } reading)
                Give(reading, face, permanent, effects, line.Number, line.RecordText);
    }

    /// <summary>Makes the rule a reading stands for the creature's own static ability, from the printed line.</summary>
    internal static void Give(LineReading reading, CardEntity? entity, Permanent permanent, ContinuousEffectsService effects,
        int lineNumber, string lineText) =>
        Frame(reading, entity)?.Materialize(new FrameBuildContext(permanent, faceOrdinal: 0, effects)
        {
            SourceParagraph = new FaceParagraph(lineNumber, lineText),
        });
}
