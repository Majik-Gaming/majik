using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[instruction]. If [condition], [instruction] instead." (CR 608.2c, 608.2h): each instruction is a row of its own, and
/// the condition is one a game of <c>InsteadIfInstructionGame</c> plays. Two base sizes can refer to the same target,
/// announced independently of which instruction resolves (CR 603.3d).
/// </summary>
internal sealed class InsteadIfRow : TriggerInstructionRow
{
    private const string Instead = " instead";
    private const string If = ". If ";
    private const string ThatCreature = "that creature";

    internal override string Id => "instead-if";

    internal override bool Records(EffectDef effect) => effect is EffectDef.InsteadIf;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.InsteadIf choice
        && choice.If is ConditionDef.YouControlAtLeast or ConditionDef.SourceWasKicked
        && (SharedSize(choice) || IsStep(choice.Usually) && IsStep(choice.Instead));

    private static bool SharedSize(EffectDef.InsteadIf choice) => choice is
    {
        If: ConditionDef.YouControlAtLeast,
        Usually: EffectDef.BecomeForm { Subject: Affected.Target { Slot: 0, Distributive: false }, SaysBaseSize: true },
        Instead: EffectDef.BecomeForm { Subject: Affected.Target { Slot: 0, Distributive: false }, SaysBaseSize: true },
    };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.InsteadIf choice && SharedSize(choice)
            ? targets is [var creature] && creature == TargetSpec.CreaturePermanent
            : base.Takes(effect, targets);

    // This branch reads the entry of the permanent that came from the cast (CR 400.7d, 702.33e).
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is EffectDef.InsteadIf choice && SharedSize(choice)
            ? trigger is TriggerDef.ObjectEnters
                { Whose: TriggerPlayer.You, What: ObjectFilter.HasCardType { Type: CardType.Land }, OrSelf: false, OneOrMore: false }
                && condition is null
            : effect is not EffectDef.InsteadIf { If: ConditionDef.SourceWasKicked } || trigger is TriggerDef.EntersSelf;

    private static bool IsStep(EffectDef step) => step is not EffectDef.InsteadIf
        && TriggerProduct.InstructionOf(step) is { } row && row.Takes(step, []);

    internal override bool Joins(EffectDef effect) => false;

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var choice = (EffectDef.InsteadIf)effect;
        return NeedsOf(choice.Usually) | NeedsOf(choice.Instead);
    }

    // A watched land sees no creature token: the two needs that ask for that are its narrower ones.
    private static TriggerOffer NeedsOf(EffectDef step)
    {
        var needs = TriggerProduct.InstructionOf(step)?.Needs(step) ?? TriggerOffer.None;
        if (step is EffectDef.CreateCreatureTokens) return needs & ~TriggerOffer.NewToken | TriggerOffer.NoLandToken;
        return step is EffectDef.CreateTokenCopies { Of: CopiedObject.ThisObject { PrintedReference: "this creature" } }
            ? needs & ~TriggerOffer.Once | TriggerOffer.NoLandCopy | TriggerOffer.Source
            : needs;
    }

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var words = phrase.Text;
        if (!words.EndsWith(Instead, StringComparison.Ordinal)) return null;
        var at = words.IndexOf(If, StringComparison.Ordinal);
        if (at < 0) return null;
        var rest = words[(at + If.Length)..^Instead.Length];
        var comma = rest.IndexOf(", ", StringComparison.Ordinal);
        if (comma < 0 || ConditionPhrases.Condition(rest[..comma], phrase.Card) is not { } condition) return null;
        var second = rest[(comma + 2)..];
        var first = Step(phrase with { Text = words[..at] }, session);
        if (first is EffectDef.BecomeForm { Subject: Affected.Target { Slot: 0 }, SaysBaseSize: true }
            && second.StartsWith(ThatCreature + " has base ", StringComparison.Ordinal)
            && session.Targets is [var target] && target == TargetSpec.CreaturePermanent)
        {
            var apart = Grammar.Engine.Start(phrase.Card);
            return BecomeFormRow.ReadModern(phrase with { Text = target.Description + second[ThatCreature.Length..] }, apart)
                is { Subject: Affected.Target { Slot: 0 } } changed
                ? new EffectDef.InsteadIf(condition, first, changed) : null;
        }
        return first is { } usually && Step(phrase with { Text = second }, session) is { } instead
            ? new EffectDef.InsteadIf(condition, usually, instead)
            : null;
    }

    private static EffectDef? Step(Phrase phrase, Grammar.Session session) =>
        phrase.Text.Contains(If, StringComparison.Ordinal) ? null
            : TriggerProduct.ReadOwnWords(phrase, session) ?? session.Read<EffectDef>(NodeKind.Effect, phrase);

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        var choice = (EffectDef.InsteadIf)effect;
        var condition = SliceInfo.Lower(renderer.Render(NodeKind.Condition, choice.If));
        var otherwise = SharedSize(choice) && choice.Instead is EffectDef.BecomeForm form
            ? BecomeFormRow.ModernWords(form, renderer, ThatCreature) : Words(choice.Instead, renderer);
        return $"{Words(choice.Usually, renderer)}{If}{condition}, {otherwise}{Instead}";
    }

    private static string Words(EffectDef step, IRenderer renderer) =>
        TriggerProduct.RenderOwnWords(step, renderer) ?? renderer.Render(NodeKind.Effect, step);
}
