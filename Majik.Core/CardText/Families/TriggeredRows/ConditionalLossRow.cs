using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A trailing condition on life loss is asked only as the instruction resolves (CR 603.4, 608.2c).</summary>
internal sealed class ConditionalLossRow : TriggerInstructionRow
{
    private const string UnlessControlled = " if you don't control ";
    private const string Control = "you control ";

    internal override string Id => "conditional-loss";
    internal override bool Records(EffectDef effect) => Matches(effect);
    internal override bool Matches(EffectDef effect) => effect is EffectDef.Conditional
    {
        Condition: ConditionDef.YouControlNone { AsksOnlyPlayers: true },
        Then: EffectDef.LoseLife { Who: LifeLosers.You, Amount: QuantityDef.Fixed },
    };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith("you lose ", StringComparison.Ordinal)
            || phrase.Text.IndexOf(UnlessControlled, StringComparison.Ordinal) is not (> 0 and var at)
            || ConditionPhrases.Condition(Control + phrase.Text[(at + UnlessControlled.Length)..], phrase.Card)
                is not ConditionDef.YouControl { AsksOnlyPlayers: true, ArticleEach: false } has
            || session.Read<EffectDef.LoseLife>(NodeKind.Effect, phrase with { Text = phrase.Text[..at], AsStep = true })
                is not { Who: LifeLosers.You, Amount: QuantityDef.Fixed } loss) return null;
        return new EffectDef.Conditional(new ConditionDef.YouControlNone(has.Filter), loss);
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.Conditional { Condition: ConditionDef.YouControlNone lacks, Then: EffectDef.LoseLife loss }
            ? renderer.Render(NodeKind.Effect, loss) + UnlessControlled
                + renderer.Render(NodeKind.Condition, new ConditionDef.YouControl(lacks.Filter))[Control.Length..] : null;
}
