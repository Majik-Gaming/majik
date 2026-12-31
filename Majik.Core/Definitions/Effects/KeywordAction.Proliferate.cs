using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Proliferate : KeywordActionKind;
}

/// <summary>CR 701.34a and 115.10. The controller chooses any number of counter recipients as this resolves.</summary>
internal sealed class ProliferateKeywordCase : KeywordActionCase<KeywordActionKind.Proliferate>
{
    internal override string Id => KeywordActionFamilies.Proliferate;
    internal override string Prefix => "proliferate";
    internal override InstructionHost Hosts => InstructionHost.Spell | InstructionHost.Activation | InstructionHost.Trigger;
    internal override bool UsesControllerAlone => true;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.Equals(Prefix, StringComparison.OrdinalIgnoreCase) ? new(new KeywordActionKind.Proliferate()) : null;

    internal override bool Matches(EffectDef.KeywordAction effect) => effect is { Subject: null, Amount: null };
    internal override string OptionalQuestion => Prefix;
    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) => Prefix;

    internal override int ActivationValue(EffectDef.KeywordAction effect, Game.GameContext game,
        Cards.ICard source, Func<Cards.Permanent, bool>? givesUp) =>
        ProliferatePolicy.Worth(game, givesUp);

    internal override async ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context) =>
        await Proliferate.RunAsync(context.Resolution).ConfigureAwait(false);
}
