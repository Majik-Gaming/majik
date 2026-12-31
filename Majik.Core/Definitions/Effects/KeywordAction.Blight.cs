using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Blight(bool EachOpponent = false) : KeywordActionKind;
}

/// <summary>CR 701.68. Each instructed player chooses a creature they control, without targeting.</summary>
internal sealed class BlightKeywordCase : KeywordActionCase<KeywordActionKind.Blight>
{
    internal const string Words = "blight ";
    private const string Opponents = "each opponent blights ";

    internal override string Id => "blight";
    internal override string Prefix => Words;
    internal override string NumberedSuffix => "blights";
    internal override InstructionHost Hosts => InstructionHost.Spell | InstructionHost.Activation | InstructionHost.Trigger;
    internal override InstructionHost JoinedHosts => InstructionHost.Trigger | InstructionHost.Spell | InstructionHost.Activation;
    internal override string JoinedPrefix => Words;
    internal override bool UsesControllerAlone => true;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session)
    {
        var each = phrase.Text.StartsWith(Opponents, StringComparison.OrdinalIgnoreCase);
        var prefix = each ? Opponents : Words;
        return phrase.Text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && CountQuantityFamily.Printing(phrase.Text.AsSpan(prefix.Length)) is { } count
            ? new(new KeywordActionKind.Blight(each), Amount: count) : null;
    }

    internal override bool Matches(EffectDef.KeywordAction effect) => effect is
        { Subject: null, Amount: QuantityDef.Fixed { Value: > 0 and <= CountQuantityFamily.Largest } };

    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) =>
        (((KeywordActionKind.Blight)effect.Action).EachOpponent ? Opponents : Words)
        + DefinitionLiterals.Number(effect.Amount!.Printed!.Value);

    internal override string Source(KeywordActionKind action, DefinitionSourceWriter writer) =>
        action is KeywordActionKind.Blight { EachOpponent: true }
            ? "new KeywordActionKind.Blight(EachOpponent: true)" : base.Source(action, writer);

    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context) =>
        CounterActions.BlightAsync(context.Controller, ((KeywordActionKind.Blight)effect.Action).EachOpponent,
            effect.Amount!.Evaluate(context), context.Resolution);
}
