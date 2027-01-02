using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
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
        bool Defending = false, bool AttackOnly = false);

    /// <summary>A printed condition read for a form. <paramref name="Defender"/> is one about the defending player, read with
    /// that player as "you".</summary>
    internal readonly record struct PrintedCondition(ConditionDef Condition, bool Defender);

    private static readonly Form[] Conditional =
    [
        new("attack-block-unless", " can't attack or block unless ", AttackAndBlock, Unless: true),
        new("attack-unless", " can't attack unless ", Attack, Unless: true, Defending: true, AttackOnly: true),
        new("attack-if", " can't attack if ", Attack, Defending: true, AttackOnly: true),
        new("block-unless", " can't block unless ", Block, Unless: true),
        new("block-if", " can't block if ", Block),
        new("unblockable-while", " can't be blocked as long as ", Unblockable, Defending: true),
        new("unblockable-if", " can't be blocked if ", Unblockable, Defending: true),
        new("unblockable-unless", " can't be blocked unless ", Unblockable, Unless: true, Defending: true),
        new("attack-block-if", " can't attack or block if ", AttackAndBlock),
    ];

    private const string Bare = "attack-block";
    private const string BareWords = " can't attack or block.";

    private const string Pair = "pair;";
    private const string PairWords = " can't be blocked by ";
    private const string While = " as long as ";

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

    protected override LineReading? ReadPrintedLine(PrintedLine paragraph, CardEntity card, string text)
    {
        if (!text.Contains("can't", StringComparison.Ordinal)) return null;
        var bare = LineText.Bare(text);
        if (!bare.EndsWith('.')) return null;
        if (card.Faces.Count > 0) return ReadFaceLine(paragraph, card);
        return CanRead(card) ? Parse(bare, card, attackOnly: false) : null;
    }

    // CR 201.5, 712.6: a face's line names that face and is that face's ability.
    private static LineReading? ReadFaceLine(PrintedLine paragraph, CardEntity card)
    {
        if (LineText.FaceEntity(card, paragraph.Face) is not { } face || !LineText.IsA(face, "Creature")) return null;
        // The face's name labels the printed line, so the reading carries it.
        return Parse(paragraph.Text, face, attackOnly: true) is { } reading ? reading with { Rest = paragraph.Face } : null;
    }

    private static LineReading? Parse(string bare, CardEntity card, bool attackOnly)
    {
        // A label such as Threshold only names the ability (CR 207.2c).
        const string dash = " — ";
        var label = bare.IndexOf(dash, StringComparison.Ordinal);
        var prefix = label >= 0 ? bare[..(label + dash.Length)] : "";
        if (label >= 0)
        {
            if (attackOnly || TriggeredFrameFamily.IsRestrictingWord(bare[..label])) return null;
            bare = bare[prefix.Length..];
        }
        if (bare.EndsWith(BareWords, StringComparison.Ordinal))
            return !attackOnly && Own(bare[..^BareWords.Length], card) is { } alone
                ? new(FamilyName, Bare, Self: prefix + alone) : null;
        var by = bare.IndexOf(PairWords, StringComparison.Ordinal);
        if (!attackOnly && by > 0 && Own(bare[..by], card) is { } paired)
        {
            var at = bare.IndexOf(While, by + PairWords.Length, StringComparison.Ordinal);
            if (at > 0)
            {
                var parameters = bare[(by + PairWords.Length)..at] + ";" + bare[(at + While.Length)..^1];
                if (PairFilter(parameters, card) is not null) return new(FamilyName, Pair + parameters, Self: prefix + paired);
            }
        }
        foreach (var form in Conditional)
        {
            var at = bare.IndexOf(form.Words, StringComparison.Ordinal);
            if (at <= 0 || (attackOnly && !form.AttackOnly) || Own(bare[..at], card) is not { } self) continue;
            var condition = bare[(at + form.Words.Length)..^1];
            return ReadRuleCondition(condition, card, form) is null
                ? null : new(FamilyName, $"{form.Name};{condition}", Self: prefix + self);
        }
        return null;
    }

    /// <summary>A condition about the defending player is read as the same question addressed to that player.</summary>
    internal static PrintedCondition? ReadCondition(string words, CardEntity? card, bool defendingForm) =>
        ReadAnyCondition(words, card, defendingForm) is { } read
        && LiveDefinition.SupportsStatic(read.Condition.AsFilter()) ? read : null;

    // A condition only the live game reads (the hands, the turn's damage) is no rule's: a static restriction is built on a filter the layer
    // engine's view can ask, so a line that words one this way stays unread.
    private static PrintedCondition? ReadAnyCondition(string words, CardEntity? card, bool defendingForm)
    {
        if (!words.StartsWith(Defender, StringComparison.Ordinal))
            return StaticClause.ReadCondition(words, card) is { } own ? new PrintedCondition(own, Defender: false) : null;
        if (!defendingForm) return null;
        var rest = words[Defender.Length..];
        var mine = rest.StartsWith("controls ", StringComparison.Ordinal) ? $"you control {rest["controls ".Length..]}"
            : rest.StartsWith("is ", StringComparison.Ordinal) ? $"you're {rest["is ".Length..]}"
            : rest.StartsWith("has ", StringComparison.Ordinal) && rest.EndsWith(" in their graveyard", StringComparison.Ordinal)
                ? $"you have {rest[4..^"their graveyard".Length]}your graveyard"
            : null;
        return mine is not null && StaticClause.ReadCondition(mine, card) is { } theirs ? new PrintedCondition(theirs, Defender: true) : null;
    }

    private static string? Own(string subject, CardEntity card) => Normalised(subject, card) == OwnName ? subject : null;

    /// <summary>The rule a reading stands for, as the creature's frame.</summary>
    internal static FrameDef? Frame(LineReading reading, CardEntity? card = null)
    {
        if (reading.Family != FamilyName) return null;
        if (reading.Parameters == Bare) return RuleEffects.StaticCombatRestrictions(Selector.Source, AttackAndBlock);
        if (reading.Parameters.StartsWith(Pair, StringComparison.Ordinal))
            return PairFilter(reading.Parameters[Pair.Length..], card) is { } pair
                ? RuleEffects.CantBeBlockedBy(Selector.Source, pair) : null;
        if (Split(reading.Parameters) is not var (form, words)
            || ReadRuleCondition(words, card, form) is not var (when, relative)) return null;
        if (form.Unless) when = !when;
        if (!relative)
            return RuleEffects.StaticCombatRestrictions(Selector.SourceMatching(when), form.Restrictions);
        if (form.AttackOnly) return RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any, when);
        var side = form.Restrictions == Block ? BlockSide.Blocker : BlockSide.Attacker;
        return side == BlockSide.Blocker ? RuleEffects.CantBlockCreatures(Selector.Source, when)
            : RuleEffects.CantBeBlockedBy(Selector.Source, when);
    }

    private static (ObjectFilter Filter, bool Relative)? ReadRuleCondition(string words, CardEntity? card, Form form)
    {
        if (ReadCondition(words, card, form.Defending) is { Condition: var condition, Defender: var relative })
        {
            var filter = condition.AsFilter();
            return (relative ? ObjectFilter.For(PlayerRef.DefendingPlayer, filter) : filter, relative);
        }
        if (form.Restrictions.Length == 1 && StaticClause.ReadCombatPlayer(words, card, form.AttackOnly) is { } opponent
            && (form.AttackOnly || form.Restrictions == Unblockable || opponent is ObjectFilter.ControlsMoreThanCombatOpponent))
            return (opponent, true);
        return StaticClause.ReadDeclarationCondition(words, card) is { } own ? (own, false) : null;
    }

    private static ObjectFilter? PairFilter(string parameters, CardEntity? card)
    {
        var at = parameters.IndexOf(';');
        return at > 0 && BlockingPairFamily.DeclarationGroup(parameters[..at]) is { } blockers
            && StaticClause.ReadCombatPlayer(parameters[(at + 1)..], card, forAttack: false) is { } when
            ? blockers & when : null;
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
        if (reading.Parameters.StartsWith(Pair, StringComparison.Ordinal))
        {
            var parameters = reading.Parameters[Pair.Length..];
            return PairFilter(parameters, null) is null ? null : self + PairWords + parameters.Replace(";", While) + ".";
        }
        if (Split(reading.Parameters) is not var (form, words) || ReadRuleCondition(words, null, form) is null) return null;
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
        return ReadDistinctPrintedLines(card).FirstOrDefault(found => found.Parameters == reading.Parameters);
    }

    /// <summary>The frame of the reading, when the definition writer can spell its selector.</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame
        && (frame is RuleEffects.BlockPairRule || Write(frame, new DefinitionSourceWriter(OwnName)) is not null)
            ? new Seq<AbilityDef>([frame]) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        Write(ability, new DefinitionSourceWriter(cardName));

    // The whole frame or nothing: the selector and the prohibitions are written, and the call they make is checked to be
    // the frame.
    private static AbilitySourceCall? Write(AbilityDef ability, DefinitionSourceWriter writer)
    {
        if (ability is RuleEffects.StaticAttackRule rule) return WriteAttackRule(rule, writer);
        if (ability is not RuleEffects.StaticCombatRule { Affects: SourceSelector affects }) return null;
        var restrictions = new[] { AttackAndBlock, Attack, Block, Unblockable }.FirstOrDefault(set =>
            RuleEffects.StaticCombatRestrictions(affects, set).Equals(ability));
        if (restrictions is null) return null;
        var selector = affects switch
        {
            { Filter: ObjectFilter.AnyObject } => "Selector.Source",
            { Filter: { } filter } when (WriteFilter(filter, writer) ?? writer.Filter(filter)) is { } written => $"Selector.SourceMatching({written})",
            _ => null,
        };
        if (selector is null) return null;
        var forbidden = string.Join(", ", restrictions.Select(r => $"CombatRestriction.{r}"));
        return AbilitySourceCall.Needing($"WithAbility(RuleEffects.StaticCombatRestrictions({selector},\n            {forbidden}))",
            ["Majik.Core.Cards.Types", "Majik.Core.Counters", "Majik.Core.Effects", "Majik.Core.Rules", "Majik.Core.Targeting",
                .. writer.Namespaces]);
    }

    // "Can't attack unless/if defending player C": the source, any defender, and the condition on the defending player.
    private static AbilitySourceCall? WriteAttackRule(RuleEffects.StaticAttackRule rule, DefinitionSourceWriter writer)
    {
        if (SourceOfGiven(rule, writer) is not { } expression) return null;
        return AbilitySourceCall.Needing($"WithAbility({expression})",
            ["Majik.Core.Cards.Types", "Majik.Core.Effects", "Majik.Core.Layers", "Majik.Core.Players", "Majik.Core.Targeting",
                "Majik.Core.ValueObjects", .. writer.Namespaces]);
    }

    private static ObjectFilter? DefenderCondition(RuleEffects.StaticAttackRule rule) =>
        rule.Definition is { Affects: SourceSelector { Filter: ObjectFilter.AnyObject },
                Parts: [LayerPart.Rule { Change: RuleChange.ForbidsAttack { Attacked: AttackedKinds.Any } forbids }] }
            && RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any, forbids.When).Equals(rule)
            ? forbids.When : null;

    /// <summary>The expression that makes the rule, for an effect that gives it; null for a rule of another shape.</summary>
    internal static string? SourceOfGiven(RuleEffects.StaticAttackRule rule, DefinitionSourceWriter writer) =>
        DefenderCondition(rule) is { } condition
        && (WriteFilter(condition, writer) ?? writer.Filter(condition)) is { } when
            ? $"RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any,\n            {when})" : null;

    private const string GivenHead = "This creature can't attack unless defending player controls ";

    /// <summary>The printed words of a rule an effect gives in quotes (CR 508.1c): "This creature can't attack unless
    /// defending player controls an Island."; null for any rule these words don't print.</summary>
    internal static string? PrintGiven(RuleEffects.StaticAttackRule rule) =>
        DefenderCondition(rule) is ObjectFilter.Not(ObjectFilter.ReadAs
        { Condition: ObjectFilter.YouControlOne { Matching: ObjectFilter.HasCardSubtype { Subtype: var subtype } } })
            ? $"{GivenHead}{SliceInfo.Article(SubtypeNames.Printed(subtype))} {SubtypeNames.Printed(subtype)}." : null;

    // The filters the conditions make (ConditionDef.AsFilter over the noun family's terms).
    internal static string? WriteFilter(ObjectFilter filter, DefinitionSourceWriter? writer = null) => filter switch
    {
        ObjectFilter.HasCardType { Type: var type } => $"ObjectFilter.Is(CardType.{type})",
        ObjectFilter.HasCardSubtype { Subtype: var subtype } => $"ObjectFilter.Is(CardSubtype.{subtype})",
        ObjectFilter.IsHistoricObject => "ObjectFilter.Historic",
        ObjectFilter.GraveyardQuantity count when writer?.Condition(count.Condition) is { } source =>
            $"new ObjectFilter.GraveyardQuantity({source})",
        ObjectFilter.NotTheSource => "ObjectFilter.Other",
        ObjectFilter.IsAToken => "ObjectFilter.Token",
        ObjectFilter.IsTappedNow => "ObjectFilter.Tapped",
        ObjectFilter.ControlledByAnOpponent => "ObjectFilter.AnOpponentControls",
        ObjectFilter.ColorsCounted { Several: true } => "ObjectFilter.Multicolored",
        ObjectFilter.WithKeyword { Keyword: var keyword } => $"ObjectFilter.HasKeyword({DefinitionLiterals.Literal(keyword)})",
        ObjectFilter.PowerCompared { Value: var value, AtLeast: var atLeast } =>
            $"ObjectFilter.PowerAt{(atLeast ? "Least" : "Most")}({DefinitionLiterals.Number(value)})",
        ObjectFilter.Not(var inner) => WriteFilter(inner, writer) is { } not ? $"!{not}" : null,
        ObjectFilter.And(var left, var right) => Join(left, "&", right, writer),
        ObjectFilter.Or(var left, var right) => Join(left, "|", right, writer),
        ObjectFilter.YouControlOne { Matching: var one } =>
            WriteFilter(one) is { } a ? $"ObjectFilter.YouControlA({a})" : null,
        ObjectFilter.YouControlSeveral { Count: var count, Matching: var several } =>
            WriteFilter(several) is { } a ? $"ObjectFilter.YouControlAtLeast({DefinitionLiterals.Number(count)}, {a})" : null,
        ObjectFilter.IsCommander => "new ObjectFilter.IsCommander()",
        ObjectFilter.OwnedByTheController => "ObjectFilter.OwnedByYou",
        ObjectFilter.NonlandEntriesForYou { AtLeast: var entries } =>
            $"ObjectFilter.YouHadNonlandEntries({DefinitionLiterals.Number(entries)})",
        ObjectFilter.YouAreAtMaxSpeed => "ObjectFilter.YouHaveMaxSpeed",
        ObjectFilter.YouHavePoison => "ObjectFilter.YouArePoisoned",
        ObjectFilter.YouHoldTheCrown => "ObjectFilter.YouAreTheMonarch",
        ObjectFilter.AnyOnTheBattlefield { Matching: var any } =>
            WriteFilter(any) is { } a ? $"ObjectFilter.OnTheBattlefield({a})" : null,
        ObjectFilter.ReadAs { Who: var who, Condition: var theirs } when who == PlayerRef.DefendingPlayer =>
            WriteFilter(theirs, writer) is { } a ? $"ObjectFilter.For(PlayerRef.DefendingPlayer, {a})" : null,
        ObjectFilter.HasCardSupertype { Supertype: var supertype } => $"ObjectFilter.Is(CardSupertype.{supertype})",
        ObjectFilter.HasColor { Color: var color } => $"ObjectFilter.Is(ManaColor.{color})",
        ObjectFilter.ExactPt size => $"new ObjectFilter.ExactPt({size.Power}, {size.Toughness})",
        ObjectFilter.WithAttached { Attachment: var attachment, AtLeast: 1, AtMost: null } =>
            WriteFilter(attachment) is { } a ? $"ObjectFilter.HasAttached({a})" : null,
        ObjectFilter.IsAttackingAlone => "new ObjectFilter.IsAttackingAlone()",
        ObjectFilter.WithCounters { Kind: null, AtLeast: 1 } => "ObjectFilter.HasCounters()",
        ObjectFilter.WithCounters { Kind: { } kind, AtLeast: var atLeast } when kind == CounterType.PlusOnePlusOne =>
            $"ObjectFilter.HasCounters(CounterType.PlusOnePlusOne, {DefinitionLiterals.Number(atLeast)})",
        _ => null,
    };

    private static string? Join(ObjectFilter left, string op, ObjectFilter right, DefinitionSourceWriter? writer) =>
        WriteFilter(left, writer) is { } a && WriteFilter(right, writer) is { } b ? $"({a} {op} {b})" : null;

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
        foreach (var line in PrintedLines.Of(entity).Skip(1))
        {
            if (family.Read(entity, line) is not { } reading) continue;
            Give(reading, entity, permanent, effects, line.Number, line.Text);
        }
    }

    // CR 712.6a: a permanent built from a double-faced card is its front face.
    private static void BindFrontFace(CardEntity entity, Permanent permanent, ContinuousEffectsService effects)
    {
        var front = entity.Faces[0].Name;
        if (LineText.FaceEntity(entity, front) is not { } face) return;
        var family = new ConditionalCombatRestrictionFamily();
        foreach (var line in PrintedLines.Of(entity))
            if (line.Face == front && family.Read(entity, line) is { } reading)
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
