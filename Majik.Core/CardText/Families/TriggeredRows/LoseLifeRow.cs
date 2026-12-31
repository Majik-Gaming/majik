using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>You, each opponent or the player the event names ("that player", "they") lose a fixed amount of life
/// (CR 119.3, 603.2). Read only as a step, so the row reads it.</summary>
internal sealed class LoseLifeRow : TriggerInstructionRow
{
    internal override string Id => "lose-life";
    internal override InstructionHost JoinedHosts => InstructionHost.Trigger | InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["lose ", "you lose ", "each opponent loses ", "target player loses ", "target opponent loses ",
        LoseLifeEffectFamily.Defender, LoseLifeEffectFamily.ItsController, LoseLifeEffectFamily.ThatCreaturesController];
    // "Each player loses" is no step of an activation yet: no card prints it there, so no game plays it.
    internal override bool MatchesJoined(EffectDef effect) =>
        effect is not EffectDef.LoseLife { Who: LifeLosers.EachPlayer } && MatchesExposed(effect);
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.LoseLife),
        InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger,
        ["you lose ", "each opponent loses ", "each player loses ", "target player loses ", "target opponent loses ", "that player loses ", "they lose "]);

    internal override bool MatchesExposed(EffectDef effect) => effect is EffectDef.LoseLife { Amount: QuantityDef.Fixed { Value: > 0 } }
        || effect is EffectDef.LoseLife { Who: LifeLosers.Target, Amount: QuantityDef.TriggeringEventAmount
            { Kind: TriggerAmountKind.LifeGain } };

    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.LoseLife { Who: LifeLosers.Target } loss ? loss.Slot : null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.LoseLife { Who: LifeLosers.Target }
            ? targets is [var target] && LoseLifeEffectFamily.IsPlayer(target)
            : base.Takes(effect, targets);

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        session.Read<EffectDef.LoseLife>(NodeKind.Effect, phrase with { AsStep = true, Text = SliceInfo.Lower(phrase.Text) });
    internal override bool Records(EffectDef effect) => effect is EffectDef.LoseLife;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.LoseLife
        { Who: LifeLosers.You or LifeLosers.EachOpponent or LifeLosers.EachPlayer or LifeLosers.ThatPlayer
            or LifeLosers.ItsController or LifeLosers.ThatCreaturesController or LifeLosers.DefendingPlayer, Amount: QuantityDef.Fixed { Value: > 0 } }
        or EffectDef.LoseLife { Who: LifeLosers.Target, Amount: QuantityDef.TriggeringEventAmount { Kind: TriggerAmountKind.LifeGain } }
        || effect is EffectDef.LoseLife { Who: LifeLosers.You or LifeLosers.ItsController or LifeLosers.ThatCreaturesController or LifeLosers.ThatPlayer, Amount: var amount }
            && QuantityDef.TriggeringEventAmount.IsDamage(amount);

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect.EventAmountNeeds | (((EffectDef.LoseLife)effect).Who switch
        {
            LifeLosers.ThatPlayer => TriggerOffer.Player,
            LifeLosers.DefendingPlayer => TriggerOffer.DefendingPlayer,
            LifeLosers.ItsController or LifeLosers.ThatCreaturesController => TriggerOffer.ObjectController,
            _ => TriggerOffer.None,
        });

    // Only an event names "that player", so no other frame's steps take it.
    internal override bool Joins(EffectDef effect) => base.Joins(effect)
        || effect is EffectDef.LoseLife { Who: LifeLosers.ThatPlayer, Amount: QuantityDef.Fixed };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith("you lose ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("each opponent loses ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("each player loses ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("that player loses ", StringComparison.Ordinal)
            || phrase.Text.StartsWith(LoseLifeEffectFamily.Defender, StringComparison.Ordinal)
            || phrase.Text.StartsWith(LoseLifeEffectFamily.ItsController, StringComparison.Ordinal)
            || phrase.Text.StartsWith(LoseLifeEffectFamily.ThatCreaturesController, StringComparison.Ordinal)
            || phrase.Text.StartsWith("they lose ", StringComparison.Ordinal)
            || phrase.EventAmount == TriggerAmountKind.LifeGain && phrase.Text.StartsWith("target opponent loses ", StringComparison.Ordinal)
            ? session.Read<EffectDef.LoseLife>(NodeKind.Effect, phrase with { AsStep = true })
            : null;
}
