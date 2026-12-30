using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Check the condition as the spell reaches the instruction. A replacing paragraph keeps the targets
/// announced for the first paragraph (CR 601.2c, 608.2b–c).</summary>
internal sealed class ConditionedSpellRow : SpellInstructionRow
{
    internal const string Name = "conditioned";
    internal const string BasisSeparator = " ^ ";
    private const string InsteadIf = " instead if ";
    private const string Instead = " instead";
    private const string ThatCreature = "that creature ";
    private const string TargetCreature = "target creature ";
    private const string DestroyThat = "destroy that creature ";

    internal override string Id => Name;
    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith(LinkedDamageSpellRow.Landfall, StringComparison.Ordinal) ||
        (paragraph.Contains("graveyard", StringComparison.Ordinal)
            || paragraph.Contains("left the battlefield under your control", StringComparison.Ordinal))
        && paragraph.Contains("if ", StringComparison.OrdinalIgnoreCase);
    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);
    internal override EffectDef? Read(Phrase words, IGrammar grammar) => null;
    internal override bool Accepts(SpellDef spell) =>
        spell.Effect is EffectDef.Conditional { Condition.AsksOnlyPlayers: true } or EffectDef.InsteadIf { If.AsksOnlyPlayers: true };

    internal override (SpellDef Spell, string? Self)? ReadSpell(string words, CardEntity face)
    {
        var separator = words.IndexOf(BasisSeparator, StringComparison.Ordinal);
        var clause = separator < 0 ? words : words[(separator + BasisSeparator.Length)..];
        if (!Candidate(clause)) return null;
        if (clause.StartsWith(LinkedDamageSpellRow.Landfall, StringComparison.Ordinal))
            return separator >= 0 && OneLineSpell.Read(words[..separator], face) is
                { Spell: { Effect: EffectDef.DealDamageTogether usual } basis, Reading.Self: { } name }
                && LinkedDamageSpellRow.ReadLandfall(clause, name) is { } upgraded
                    ? (new SpellDef(basis.Targets, new EffectDef.InsteadIf(
                        new ConditionDef.LandEnteredUnderYourControl(), usual, upgraded)), name) : null;
        var word = clause.IndexOf(" — ", StringComparison.Ordinal);
        if (word > 0) clause = clause[(word + 3)..];
        var end = clause.IndexOf(InsteadIf, StringComparison.Ordinal);
        string condition;
        string instruction;
        var replaces = end > 0;
        if (end > 0) (condition, instruction) = (clause[(end + InsteadIf.Length)..], clause[..end]);
        else if (clause.StartsWith("if ", StringComparison.OrdinalIgnoreCase) && clause.IndexOf(", ", StringComparison.Ordinal) is > 3 and var comma)
        {
            (condition, instruction) = (clause[3..comma], clause[(comma + 2)..]);
            if (instruction.StartsWith("instead ", StringComparison.Ordinal))
                (replaces, instruction) = (true, instruction[8..]);
            else if (instruction.EndsWith(Instead, StringComparison.Ordinal))
                (replaces, instruction) = (true, instruction[..^Instead.Length]);
        }
        else if (clause.LastIndexOf(" if ", StringComparison.Ordinal) is > 0 and var suffix)
            (condition, instruction) = (clause[(suffix + 4)..], clause[..suffix]);
        else return null;

        if (replaces != (separator >= 0) || ConditionPhrases.Condition(condition, face, asStep: true) is not { AsksOnlyPlayers: true } test)
            return null;
        if (!replaces && instruction.StartsWith(ThatCreature, StringComparison.Ordinal))
            // CR 608.2c — a change to the creature an earlier paragraph targets: read as one to a target of its own, and
            // kept with no target, which only the composed spell supplies (SpellParagraphs).
            return OneLineSpell.Read(TargetCreature + instruction[ThatCreature.Length..], face) is
                { Spell: { Targets: [var sole], Effect: EffectDef.ModifyPt or EffectDef.GrantKeywords } alone } found
                && sole == TargetSpec.CreaturePermanent
                    ? (new(default, new EffectDef.Conditional(test, alone.Effect)), found.Reading.Self) : null;
        if (!replaces)
            return OneLineSpell.Read(instruction, face) is { } extra
                ? (new(extra.Spell.Targets, new EffectDef.Conditional(test, extra.Spell.Effect)), extra.Reading.Self) : null;

        if (OneLineSpell.Read(words[..separator], face) is not { Spell.Kicked: null } first) return null;
        // CR 608.2c: "that creature" of the replacing paragraph is the target the first paragraph names.
        if (first.Spell is { Effect: EffectDef.Destroy, Targets: [{ } named] }
            && instruction.StartsWith(DestroyThat, StringComparison.OrdinalIgnoreCase) && named.Description == "target creature")
            instruction = "Destroy target creature " + instruction[DestroyThat.Length..];
        var alternate = OneLineSpell.Read(instruction, face)?.Spell;
        if (alternate is null && first.Spell is
                { Effect: EffectDef.DealDamage { Amount: QuantityDef.Fixed }, Targets: [var target] }
            && first.Reading.Self is { } self && instruction.StartsWith(self + " deals ", StringComparison.Ordinal)
            && instruction.EndsWith(" damage", StringComparison.Ordinal))
            alternate = OneLineSpell.Read($"{instruction} to {target.Description}", face)?.Spell;
        return alternate is { Kicked: null } && alternate.Targets == first.Spell.Targets
            ? (new(first.Spell.Targets, new EffectDef.InsteadIf(test, first.Spell.Effect, alternate.Effect)), first.Reading.Self) : null;
    }

    internal override string? Render(SpellDef spell, string self)
    {
        if (spell.Effect is EffectDef.InsteadIf { If: ConditionDef.LandEnteredUnderYourControl } landfall)
            return LinkedDamageSpellRow.RenderLandfall(spell, landfall, self);
        var leans = SpellParagraphs.LeansOnATarget(spell);
        var targets = leans ? Seq.Of(TargetSpec.CreaturePermanent) : spell.Targets;
        var session = Grammar.Engine.Start();
        session.UseTargets(targets);
        var reader = new SpellStepReader(self, targets);
        if (spell.Effect is EffectDef.Conditional step)
            return ConditionalStep.Render(step, session, reader) is not { } words ? null
                : leans ? words.Replace(TargetCreature, ThatCreature, StringComparison.Ordinal) : words;
        if (spell.Effect is not EffectDef.InsteadIf choice || reader.Render(choice.Usually, session) is not { } first
            || reader.Render(choice.Instead, session) is not { } other) return null;
        var condition = SliceInfo.Lower(session.Render(NodeKind.Condition, choice.If));
        return $"{first}{BasisSeparator}If {condition}, instead {other}";
    }
}
