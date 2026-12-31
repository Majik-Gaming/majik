using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Core.Definitions;

internal abstract partial record KeywordActionKind
{
    internal sealed record Bolster : KeywordActionKind;
}

/// <summary>CR 701.39a. Bolster chooses among the controller's creatures with the least current toughness.</summary>
internal sealed class BolsterKeywordCase : KeywordActionCase<KeywordActionKind.Bolster>
{
    internal const string Words = "bolster ";
    internal override string Id => "bolster";
    internal override string Prefix => Words;
    internal override InstructionHost Hosts => InstructionHost.Spell | InstructionHost.Activation | InstructionHost.Trigger;
    internal override InstructionHost JoinedHosts => InstructionHost.Spell;
    internal override string JoinedPrefix => Words;
    internal override bool UsesControllerAlone => true;

    internal override EffectDef.KeywordAction? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith(Words, StringComparison.OrdinalIgnoreCase)) return null;
        var number = phrase.Text[Words.Length..];
        var amount = CountQuantityFamily.Printing(number);
        if (amount is not null) return new(new KeywordActionKind.Bolster(), Amount: amount);
        return CountedSentence.ReadWhereX(phrase, session) is { Head: var head, Amount: var count }
            && head.AsSpan(Words.Length).SequenceEqual("X") && MatchCount(count)
            ? new(new KeywordActionKind.Bolster(), Amount: count) : null;
    }

    internal override bool Matches(EffectDef.KeywordAction effect) => effect.Subject is null
        && (effect.Amount is QuantityDef.Fixed { Value: > 0 and <= CountQuantityFamily.Largest }
            || effect.Amount is { } amount && MatchCount(amount));

    private static bool MatchCount(QuantityDef amount) =>
        amount is not QuantityDef.Scaled && CountQuantityFamily.IsCounted(amount);

    internal override string Render(EffectDef.KeywordAction effect, IRenderer renderer) =>
        effect.Amount is QuantityDef.Fixed { Value: var fixedAmount }
            ? Words + DefinitionLiterals.Number(fixedAmount)
            : CountedSentence.Insert(Words + "X", effect.Amount!, CountedSentence.Placement.DefinedX, renderer);

    internal override TriggerOffer Needs(EffectDef.KeywordAction effect) =>
        CountedSentence.NeedsSource(effect.Amount!) ? TriggerOffer.Source : TriggerOffer.None;

    internal override int ActivationValue(EffectDef.KeywordAction effect, GameContext game, ICard source,
        Func<Permanent, bool>? givesUp) =>
        CounterActions.BolsterCandidates(game.Self, givesUp).Count == 0 ? 0
            : CounterActionPolicy.GrowthValue(effect.Amount?.Printed ?? 1);

    internal override Func<SpellEmptinessProbe, bool> WouldChangeSpell(EffectDef.KeywordAction effect) => probe =>
        effect.Amount!.AboveZero(probe) && CounterActions.BolsterCandidates(probe.Caster).Count > 0;

    internal override ValueTask Resolve(EffectDef.KeywordAction effect, EffectContext context) =>
        CounterActions.BolsterAsync(context.Controller, effect.Amount!.Evaluate(context), context.Resolution);
}
