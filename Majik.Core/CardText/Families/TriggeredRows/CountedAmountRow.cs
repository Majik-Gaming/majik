using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Draw, gain or lose an amount counted as the ability resolves (CR 608.2h): "draw a card for each ...", "you gain
/// life equal to ...". Recipients and the amount are read independently (CR 109.5, 119.3, 121.1).</summary>
internal sealed class CountedAmountRow : TriggerInstructionRow
{
    internal override string Id => "counted";

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.GainLife), InstructionHost.Activation,
        ["you gain ", "you lose ", "each opponent loses ", "each player loses ", "target player loses ",
            "target opponent loses ", .. GainLifeEffectFamily.Players.Prefixes],
        OtherRecords: [typeof(EffectDef.LoseLife)], RequiredText: " life");

    internal override bool ReservesLegacyRecords => false;
    internal override bool Records(EffectDef effect) => Matches(effect);
    internal override bool Matches(EffectDef effect) =>
        !GainLifeRow.UsesWatchedCreatureBody(effect) && AmountOf(effect) is { } amount && CountedSentence.IsAmount(amount);
    internal override bool MatchesExposed(EffectDef effect) => effect is EffectDef.GainLife or EffectDef.LoseLife && Matches(effect);

    internal static QuantityDef? AmountOf(EffectDef effect) => effect switch
    {
        EffectDef.GainLife gain => gain.Amount,
        EffectDef.LoseLife loss => loss.Amount,
        _ => effect.PlayerAmount,
    };

    internal override int? TargetSlot(EffectDef effect) => effect switch
    {
        EffectDef.GainLife { Amount: QuantityDef.TargetPower { SaysTarget: true } target } => target.Slot,
        EffectDef.GainLife { Who: Drawers.Target target } => target.Slot,
        EffectDef.LoseLife { Who: LifeLosers.Target } loss => loss.Slot,
        _ => null,
    };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        TargetSlot(effect) is { } slot ? slot == 0 && targets is [var target]
            && (effect is EffectDef.GainLife { Amount: QuantityDef.TargetPower { SaysTarget: true } }
                ? target == TargetSpec.Creature() : LoseLifeEffectFamily.IsPlayer(target))
        : base.Takes(effect, targets);

    internal override bool MayBeOptional(EffectDef effect) =>
        effect is EffectDef.GainLife { Who: null or Drawers.You } or EffectDef.LoseLife { Who: LifeLosers.Target };

    internal override string OptionalWords(string words) => words.StartsWith("you ", StringComparison.Ordinal)
        ? words["you ".Length..]
        : "have " + words.Replace(" loses ", " lose ", StringComparison.Ordinal);

    // "another creature" and "other creature" are measured from the source (CR 113.7a).
    internal override TriggerOffer Needs(EffectDef effect) =>
        (AmountOf(effect) is { } amount
            ? amount.ObjectAmountOffer | (ReadsTheSource(amount) ? TriggerOffer.Source : TriggerOffer.None)
            : TriggerOffer.None)
        | (effect switch
        {
            EffectDef.GainLife gain => NamedPlayerWords.Needs(gain.Who),
            EffectDef.LoseLife { Who: LifeLosers.ThatPlayer } => TriggerOffer.Player,
            EffectDef.LoseLife { Who: LifeLosers.ItsController or LifeLosers.ThatCreaturesController } => TriggerOffer.ObjectController,
            _ => TriggerOffer.None,
        });

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ReadCounted(phrase, session);
    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) => ReadCounted(phrase, session);

    internal static bool SaysACount(ReadOnlySpan<char> words) =>
        words.Contains(CountedSentence.ForEach, StringComparison.Ordinal)
        || words.Contains(CountedSentence.EqualTo, StringComparison.Ordinal);

    internal static EffectDef? ReadCounted(Phrase phrase, IGrammar grammar)
    {
        if (!SaysACount(phrase.Text)) return null;
        var words = SliceInfo.Lower(phrase.Text);
        if (words.StartsWith("gain ", StringComparison.Ordinal)) words = "you " + words;
        if (words.StartsWith("have target ", StringComparison.Ordinal))
            words = words["have ".Length..].Replace(" lose ", " loses ", StringComparison.Ordinal);
        var step = phrase with { Text = words, AsStep = true };
        if (words.Contains(" gain ", StringComparison.Ordinal) || words.Contains(" gains ", StringComparison.Ordinal))
            return GainLifeEffectFamily.ReadCounted(step, grammar);
        if (words.Contains(" lose ", StringComparison.Ordinal) || words.Contains(" loses ", StringComparison.Ordinal))
            return grammar.Read<EffectDef.LoseLife>(NodeKind.Effect, step);
        return null;
    }

    internal static bool ReadsTheSource(QuantityDef amount) =>
        CountedSentence.NeedsSource(amount);
}
