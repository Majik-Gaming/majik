using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Populate : KeywordActionKind;
}

/// <summary>CR 701.36. Choose a creature token as the spell or ability resolves.</summary>
internal sealed class PopulateKeywordCase : KeywordActionCase<KeywordActionKind.Populate>
{
    internal override string Id => KeywordActionFamilies.Populate;
    internal override string Prefix => "populate";
    internal override InstructionHost Hosts => InstructionHost.Spell | InstructionHost.Activation | InstructionHost.Trigger;
    // CR 608.2c, 701.36a: it may follow another instruction without adding a target.
    internal override InstructionHost JoinedHosts => Hosts;
    internal override string JoinedPrefix => Prefix;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.Equals(Prefix, StringComparison.OrdinalIgnoreCase) ? new(new KeywordActionKind.Populate()) : null;

    internal override bool Matches(EffectDef.KeywordAction effect) => effect is { Subject: null, Amount: null };
    internal override TriggerOffer Needs(EffectDef.KeywordAction effect) => TriggerOffer.Once;
    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) => Prefix;

    internal override bool UsesOnlyWhatIsThere => true;

    internal override int ActivationValue(EffectDef.KeywordAction effect, Game.GameContext game,
        Cards.ICard source, Func<Cards.Permanent, bool>? givesUp)
    {
        var best = 0;
        foreach (var token in PopulateAction.CreatureTokensOf(game.Self))
            if (givesUp?.Invoke(token) != true)
                best = Math.Max(best, Players.Agents.BotPolicies.CreatureActionChoices.CopyValue(token));
        return best;
    }

    internal override async ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context) =>
        await PopulateAction.PopulateAsync(context.Controller,
            context.Resolution.Decisions, context.Resolution.Ct, context.Resolution).ConfigureAwait(false);
}
