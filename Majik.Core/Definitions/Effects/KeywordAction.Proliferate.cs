using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Proliferate(bool ThenAgain = false) : KeywordActionKind;
}

/// <summary>CR 701.34a and 115.10. The controller chooses any number of counter recipients as this resolves.</summary>
internal sealed class ProliferateKeywordCase : KeywordActionCase<KeywordActionKind.Proliferate>
{
    internal override string Id => KeywordActionFamilies.Proliferate;
    internal override string Prefix => "proliferate";
    internal override InstructionHost Hosts => InstructionHost.Spell | InstructionHost.Activation | InstructionHost.Trigger;
    internal override InstructionHost JoinedHosts => Hosts;
    internal override string JoinedPrefix => Prefix;
    internal override bool UsesControllerAlone => true;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        SliceInfo.Lower(phrase.Text) switch
        {
            "proliferate" => new(new KeywordActionKind.Proliferate()),
            "proliferate twice" => new(new KeywordActionKind.Proliferate(), Amount: QuantityDef.Of(2)),
            "proliferate, then proliferate again" => new(new KeywordActionKind.Proliferate(ThenAgain: true)),
            _ => null,
        };

    internal override bool Matches(EffectDef.KeywordAction effect) => effect is { Subject: null }
        && (effect.Amount is null || effect is { Action: KeywordActionKind.Proliferate { ThenAgain: false }, Amount: QuantityDef.Fixed { Value: 2 } });
    internal override string OptionalQuestion => Prefix;
    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) => effect.Action switch
    {
        KeywordActionKind.Proliferate { ThenAgain: true } => "proliferate, then proliferate again",
        _ when effect.Amount is not null => "proliferate twice",
        _ => Prefix,
    };

    internal override string Source(KeywordActionKind action, DefinitionSourceWriter writer) =>
        action is KeywordActionKind.Proliferate { ThenAgain: true }
            ? "new KeywordActionKind.Proliferate(ThenAgain: true)" : base.Source(action, writer);

    internal override bool UsesOnlyWhatIsThere => true;

    internal override int ActivationValue(EffectDef.KeywordAction effect, Game.GameContext game,
        Cards.ICard source, Func<Cards.Permanent, bool>? givesUp) =>
        ProliferatePolicy.Worth(game, givesUp);

    internal override async ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context)
    {
        // CR 701.34a, 608.2c. An occurrence takes a fresh snapshot, after the preceding occurrence has finished.
        await Proliferate.RunAsync(context.Resolution).ConfigureAwait(false);
        if (!context.Controller.HasLost && (effect.Amount is not null || effect.Action is KeywordActionKind.Proliferate { ThenAgain: true }))
            await Proliferate.RunAsync(context.Resolution).ConfigureAwait(false);
    }
}
