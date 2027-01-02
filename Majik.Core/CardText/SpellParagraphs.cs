using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>A family whose spell paragraph can be read again after other paragraphs of the same spell, so its target slots
/// follow theirs (CR 601.2c).</summary>
internal interface ISpellParagraph
{
    /// <summary>The instruction of <paramref name="reading"/> on <paramref name="face"/>, its targets declared in
    /// <paramref name="session"/> after those already there, or null.</summary>
    EffectDef? ReadIn(LineReading reading, CardEntity face, IGrammar session);
}

/// <summary>
/// The one spell ability of a card that prints several spell paragraphs: they are followed in printed order as the spell
/// resolves (CR 608.2c), with one list of targets (CR 601.2c, 608.2b). Each paragraph was read and is proved on its own. One
/// that declares targets composes only through <see cref="ISpellParagraph"/>; one that declares none composes as it is read.
/// A replacing paragraph can keep the targets announced for the instruction it replaces.
/// </summary>
internal static class SpellParagraphs
{
    /// <summary>The spell of <paramref name="paragraphs"/>, in printed order, or null when one of them cannot be composed.</summary>
    internal static SpellDef? Compose(
        CardEntity face, IReadOnlyList<(LineReading Reading, SpellDef Spell)> paragraphs, IReadOnlyList<WholeLineFamily> families)
    {
        if (paragraphs.Count < 2) return null;
        // CR 601.2c, 608.2c: the replacing paragraph already read this first instruction and retains its targets.
        if (paragraphs is [var first, var second] && second.Spell.Effect is EffectDef.InsteadIf choice
            && first.Spell.Kicked is null && second.Spell.Kicked is null
            && choice.Usually == first.Spell.Effect && second.Spell.Targets == first.Spell.Targets)
            return second.Spell;
        // A targetless draw or scry printed after a kicked paragraph resolves in both forms (CR 608.2c, 702.33g).
        if (paragraphs is [var front, var tail] && front.Spell.Kicked is { Kicked: null } kicked
            && tail.Spell is { Kicked: null, Targets.Count: 0, Effect: var finish }
            && finish is EffectDef.Draw { Count: QuantityDef.Fixed }
                or EffectDef.LibraryLook { Operation: LibraryOperation.Scry, Count: QuantityDef.Fixed })
        {
            EffectDef Append(EffectDef before) => new EffectDef.Instructions(Seq.Of(before, finish))
                { Joins = Seq.Of(EffectDef.StepJoin.Paragraph) };
            return new SpellDef(front.Spell.Targets, Append(front.Spell.Effect),
                new SpellDef(kicked.Targets, Append(kicked.Effect)), front.Spell.Wording);
        }

        // A complete bound paragraph may be followed by a fixed draw or scry. Its pronoun is internal to that
        // paragraph and both paragraphs still depend on the spell's one announced target (CR 601.2c, 608.2b–c).
        if (paragraphs is [var opening, var follow]
            && opening.Spell is { Kicked: null, Targets.Count: 1, Effect: EffectDef.Instructions bound }
            && OrderedSteps.HasPermanentRider(bound)
            && follow.Spell is { Kicked: null, Targets.Count: 0, Effect: var last }
            && (last is EffectDef.Draw { Count: QuantityDef.Fixed }
                or EffectDef.LibraryLook { Operation: LibraryOperation.Scry, Count: QuantityDef.Fixed }
                || last is EffectDef.CastFromHandForFree { Maximum: QuantityDef.Fixed }
                    && bound.Steps.Any(step => step is EffectDef.GainControl)))
            return new SpellDef(opening.Spell.Targets, new EffectDef.Instructions(Seq.Of<EffectDef>(bound, last))
            {
                Joins = Seq.Of(EffectDef.StepJoin.Paragraph),
            });

        // An opening paragraph of ordered steps about its one target keeps what it refers to inside it, and the second
        // announces a target of its own (CR 601.2c).
        var ownStepsThenTarget = paragraphs is
        [
            { Spell: { Effect: EffectDef.Instructions, Targets.Count: 1 } },
            { Spell.Targets.Count: 1 },
        ];
        var session = Grammar.Engine.Start(face);
        var steps = new List<EffectDef>(paragraphs.Count);
        var divides = false;
        var pumpFirst = false;
        // The slot of the target an earlier paragraph changed and left where it is, which "that creature" may name.
        int? changed = null;
        foreach (var (reading, spell) in paragraphs)
        {
            var family = families.FirstOrDefault(f => f.Name == reading.Family)
                ?? families.FirstOrDefault(f => f.CitationNames.Contains(reading.Family));
            // Instructions inside instructions would hide their own steps' paragraphs; one sentence's pump and grant is a
            // plain sequence about one subject.
            if (family?.TryRender(reading) is not { } words
                || SpellLineFamily.LeansOnAnother(words) && !family.ReferencesStayInParagraph(spell)
                || spell.Effect is EffectDef.Instructions && !(ownStepsThenTarget && steps.Count == 0)
                // A kicked form beside another paragraph has no composition yet (CR 702.33g).
                || spell.Kicked is not null
                // "Another target creature" is one no earlier paragraph chose (CR 601.2c), which no target slot says; on a
                // permanent's ability the same words leave out only its source.
                || spell.Targets.Any(target => target.Rules.NotItsSource)) return null;
            // "Other creatures you control" leaves out what an earlier paragraph targeted, which the group does not say.
            if (session.Targets.Count > 0 && SpellStepReader.NamesOtherObjects(words)) return null;
            var step = spell.Targets.Count == 0 ? spell.Effect : (family as ISpellParagraph)?.ReadIn(reading, face, session);
            if (step is null) return null;
            // A target's pump is composed only as the first paragraph, and no later one chooses a target of its own.
            var aimed = IsPumpParagraph(family) && spell.Targets.Count > 0;
            if (aimed && steps.Count > 0 || pumpFirst && spell.Targets.Count > 0) return null;
            pumpFirst |= aimed;
            // "That creature" is the one creature an earlier paragraph changed (CR 608.2c). One that was destroyed, exiled or
            // returned is another object by now (CR 400.7), and after a token is made the words may mean the token.
            if (LeansOnATarget(spell) && !(changed is 0 && session.Targets is [var sole]
                    && sole.Description.StartsWith("target creature", StringComparison.Ordinal)))
                return null;
            changed = step.ChangedTargetSlot ?? (LeansOnATarget(spell) || OrderedSteps.NamesNoObject(step) ? changed : null);
            if (step is EffectDef.DividedAmongTargets)
            {
                // The cast can store one division (CR 601.2d).
                if (divides) return null;
                divides = true;
            }
            steps.Add(step);
        }

        return new SpellDef(new Seq<TargetSpec>(session.Targets), new EffectDef.Instructions(new Seq<EffectDef>(steps))
        {
            Joins = new Seq<EffectDef.StepJoin>(Enumerable.Repeat(EffectDef.StepJoin.Paragraph, steps.Count - 1)),
        });
    }

    private static bool IsPumpParagraph(WholeLineFamily family) => family is TargetCreatureGetsFamily or PumpUntilEndOfTurnFamily;

    /// <summary>Whether <paramref name="spell"/> declares no target and changes one all the same: a paragraph that says "that
    /// creature" of another paragraph's target. It is no spell alone.</summary>
    internal static bool LeansOnATarget(SpellDef spell) => spell is
    {
        Targets.Count: 0,
        Effect: EffectDef.Conditional
        {
            Then: EffectDef.ModifyPt { Who: Affected.Target } or EffectDef.GrantKeywords { Who: Affected.Target },
        },
    };

    /// <summary>Whether <paramref name="spell"/> is one <see cref="Compose"/> makes.</summary>
    internal static bool IsComposed(SpellDef spell) =>
        spell.Effect is EffectDef.Instructions steps
        && steps.Joins.All(join => join == EffectDef.StepJoin.Paragraph);
}
