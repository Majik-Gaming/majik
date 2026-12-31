using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Draw one to three cards, or draw for each damage dealt or target announced (CR 115.9a, 120.4b, 121.2).
/// "You may" is one choice for one card or for the full event amount (CR 603.5). A head that names another player is
/// followed by "you draw a card".</summary>
internal sealed class DrawRow : TriggerInstructionRow
{
    private const string EventWords = "draw that many cards";
    private const string You = "you ";

    internal override string Id => "draw";
    internal override InstructionHost JoinedHosts => InstructionHost.Trigger | InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["draw ", "you draw "];
    internal override bool MatchesJoined(EffectDef effect) => effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: > 0 } };
    internal override bool Records(EffectDef effect) => effect is EffectDef.Draw;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 or 2 or 3 } } || ReadsEventAmount(effect);

    internal override bool MayBeOptional(EffectDef effect) =>
        effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } } || ReadsEventAmount(effect);

    internal override bool Joins(EffectDef effect) => base.Joins(effect) || ReadsEventAmount(effect);

    internal override TriggerOffer Needs(EffectDef effect) => effect.EventAmountNeeds;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (phrase.Text == You + EventWords && QuantityDef.TriggeringEventAmount.IsDamage(phrase.EventAmount))
            return ReadWords(phrase with { Text = EventWords }, session) is EffectDef.Draw draw
                ? draw with { NamesYou = true } : null;
        return ReadWords(phrase, session);
    }

    private static EffectDef? ReadWords(Phrase phrase, Grammar.Session session) => phrase switch
    {
        { Text: EventWords, EventAmount: TriggerAmountKind.CombatDamage } => new EffectDef.Draw(new QuantityDef.TriggeringCombatDamage()),
        { Text: EventWords, EventAmount: TriggerAmountKind.CastTargetCount } => new EffectDef.Draw(new QuantityDef.TriggeringCastTargetCount()),
        { Text: EventWords, EventAmount: var kind } when QuantityDef.TriggeringEventAmount.IsDamage(kind) =>
            new EffectDef.Draw(new QuantityDef.TriggeringEventAmount(kind)),
        _ => phrase.Text.StartsWith("you draw ", StringComparison.Ordinal)
            && session.Read<EffectDef.Draw>(NodeKind.Effect, phrase with { Text = phrase.Text[You.Length..] })
                is { Count: QuantityDef.Fixed { Value: 1 or 2 or 3 } } draw ? draw with { NamesYou = true } : null,
    };

    internal override string? Render(EffectDef effect, IRenderer renderer) => ReadsEventAmount(effect) ? (effect is EffectDef.Draw { NamesYou: true } ? You : "") + EventWords
        : effect is EffectDef.Draw { NamesYou: true } draw ? renderer.Render(NodeKind.Effect, draw) : null;

    private static bool ReadsEventAmount(EffectDef effect) =>
        effect is EffectDef.Draw { Count: QuantityDef.TriggeringCombatDamage or QuantityDef.TriggeringCastTargetCount
            or QuantityDef.TriggeringEventAmount };
}
