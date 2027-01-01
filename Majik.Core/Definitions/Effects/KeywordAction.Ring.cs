using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Tempt : KeywordActionKind;
}

/// <summary>CR 701.54 and 115.10a. The resolving controller is tempted and chooses without targeting.</summary>
internal sealed class RingKeywordCase : KeywordActionCase<KeywordActionKind.Tempt>
{
    internal const string Words = "the Ring tempts you";
    internal override string Id => "ring-temptation";
    internal override string Prefix => Words;
    internal override InstructionHost Hosts => InstructionHost.Trigger | InstructionHost.Spell | InstructionHost.Activation;
    internal override InstructionHost JoinedHosts => Hosts;
    internal override string JoinedPrefix => Words;
    internal override bool UsesControllerAlone => true;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.Equals(Words, StringComparison.OrdinalIgnoreCase) ? new(new KeywordActionKind.Tempt()) : null;

    internal override bool Matches(EffectDef.KeywordAction effect) => effect is { Subject: null, Amount: null };
    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) => Words;
    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context) =>
        TemptAction.RunAsync(context.Controller, context.Resolution);

    internal override int ActivationValue(EffectDef.KeywordAction effect, Game.GameContext game,
        Cards.ICard source, Func<Cards.Permanent, bool>? givesUp) => RingChoices.Worth(game, givesUp);
}
