using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The clause after a sentence join in <see cref="OrderedSteps"/> (CR 608.2c).</summary>
internal static class ConditionalStep
{
    internal static EffectDef.Conditional? Read(Phrase phrase, IGrammar grammar, IStepReader reader)
    {
        var comma = phrase.Text.IndexOf(", ", StringComparison.Ordinal);
        if (comma <= 3
            || ConditionPhrases.Condition(phrase.Text[3..comma], phrase.Card,
                withEventObject: phrase.Referent == Referent.TriggeringPlayer, asStep: true) is not { } condition
            || !Supports(condition, phrase.Referent)) return null;

        var body = phrase with { Text = phrase.Text[(comma + 2)..], AsStep = true };
        var before = grammar.Targets.Count;
        // The branch is an untargeted step. The choice to follow it is made during resolution.
        var step = reader.Read(body, grammar);
        if (grammar is Grammar.Session session && session.Targets.Count != before)
        {
            session.UseTargets(session.Targets.Take(before).ToArray());
            return null;
        }
        return step is not null && grammar.Targets.Count == before && reader.Joins(step, grammar.Targets)
            ? new(condition, step) : null;
    }

    private static bool Supports(ConditionDef condition, Referent referent) => condition switch
    {
        ConditionDef.PlayerCount or ConditionDef.CountersPutThisWay or ConditionDef.GraveyardCount => true,
        ConditionDef.SelfCounterThreshold => referent == Referent.Source,
        ConditionDef.YouControl or ConditionDef.YouControlAtLeast or ConditionDef.YouControlNone => true,
        _ => false,
    };

    internal static string? Render(EffectDef.Conditional step, IRenderer renderer, IStepReader reader) =>
        reader.Render(step.Then, renderer) is { } words
            ? $"if {SliceInfo.Lower(renderer.Render(NodeKind.Condition, step.Condition))}, {words}"
            : null;
}
