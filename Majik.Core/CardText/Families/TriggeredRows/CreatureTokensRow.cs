using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One batch of creature tokens with a fixed or resolution-derived count or body (CR 111.2–4, 608.2h).
/// A replacement applies as the ability's controller creates the batch (CR 603.3a, 614.16).</summary>
internal sealed class CreatureTokensRow : TriggerInstructionRow
{
    internal override string Id => "creature-tokens";
    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["create ", "you create "];
    internal override bool MatchesJoined(EffectDef effect) => effect is EffectDef.CreateCreatureTokens
        { Count: QuantityDef.Fixed { Value: > 0 }, MayByTriggeringController: false, Attachment: null, Abilities: [] or [QuotedAbilityDef] };

    internal override bool Records(EffectDef effect) => effect is EffectDef.CreateCreatureTokens { EachPlayer: false };

    internal override bool Matches(EffectDef effect) => MatchesBatch(effect, includeDeathCount: true);

    internal static bool MatchesBatch(EffectDef effect, bool includeDeathCount = false) => effect is EffectDef.CreateCreatureTokens
        {
            EachPlayer: false, Abilities: [] or [QuotedAbilityDef or TriggeredAbilityDef],
        } tokens && (tokens.OpponentMultiplier is not null || tokens.Count is QuantityDef.OpponentsAttackedThisTurn
            || tokens.Count is QuantityDef.Fixed { Value: >= 1 and <= 10 }
                or QuantityDef.TriggeringCombatDamage or QuantityDef.TriggeringEventAmount
            || TokenBatchCount.IsVariableCreation(tokens) || CreatureTokenEffectFamily.IsCountedAttackingBatch(tokens)
            || includeDeathCount && CreatureTokenEffectFamily.IsDeathCount(tokens.Count))
        && (!tokens.MayByTriggeringController || CreatureTokenEffectFamily.IsOptionalControllerBatch(tokens))
        && (!CountsCommanderCasts(tokens) || tokens is { Count: QuantityDef.Scaled { Multiplier: 1 }, CountWording: CountedTokenWording.ForEachAfter })
        && !CreatureTokenEffectFamily.IsOneAttackingToken(tokens)
        && CreatureTokenEffectFamily.CanWrite(tokens);

    // Only JoinedRow can supply the preceding marker placement that this count follows.
    internal static bool CountsSourceCounters(EffectDef effect) =>
        effect is EffectDef.CreateCreatureTokens { Count: QuantityDef.SourceCounters { XWording: false } } tokens
        && CreatureTokenEffectFamily.CanWrite(tokens);

    internal override bool Joins(EffectDef effect) =>
        effect is EffectDef.CreateCreatureTokens { Fate: null, TappedAndAttacking: false, Attachment: null, MayByTriggeringController: false } tokens
        && !UsesDepartedSource(tokens) && !CountsCommanderCasts(tokens)
        && tokens.Count is not QuantityDef.TriggeringCastManaSpent && !CountsEnteringCreature(tokens)
        && (TokenBatchCount.IsVariableCreation(tokens) || base.Joins(effect));

    internal static bool CountsEnteringCreature(EffectDef effect) => effect is EffectDef.CreateCreatureTokens
        { Count: QuantityDef.TriggeringPermanentManaValue { SaysCreature: true }, CountWording: null };

    private static bool CountsCommanderCasts(EffectDef.CreateCreatureTokens tokens) =>
        tokens.Count is QuantityDef.Scaled { Inner: QuantityDef.CommanderCastCount };

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.CreateCreatureTokens tokens || !CountsEnteringCreature(tokens) && (tokens.MayByTriggeringController
            ? trigger is TriggerDef.ObjectHitsAPlayer
            : (tokens.Creator == TokenCreator.Implicit || tokens.CountWording is not null || trigger is TriggerDef.WatchedDamage)
                && (!CreatureTokenEffectFamily.IsCountedAttackingBatch(tokens)
                    || trigger is TriggerDef.AttacksSelf { While: null } && condition is null)
                && (tokens.Count is not QuantityDef.TriggeringCastManaSpent
                    || tokens.Count is QuantityDef.TriggeringCastManaSpent { SaysCastIt: true }
                        && trigger is TriggerDef.SelfCast && condition is null)
                && (!CountsCommanderCasts(tokens) || trigger is TriggerDef.EntersSelf && condition is null)
                && (!UsesDepartedSource(tokens) || condition is null && (tokens.CountWording is null
                    ? trigger is TriggerDef.DiesSelf
                    : tokens.CountWording == CountedTokenWording.EqualTo && trigger is TriggerDef.LeavesSelf)));

    private static bool UsesDepartedSource(EffectDef.CreateCreatureTokens tokens) =>
        tokens.Count is QuantityDef.SourcePower or QuantityDef.SourceCounters { XWording: true };

    internal static bool BindsCount(TriggeredAbilityDef frame) =>
        (TokenBatchCount.IsVariableCreation(frame.Effect)
            || frame.Effect is EffectDef.CreateCreatureTokens tokens
                && (CreatureTokenEffectFamily.IsDeathCount(tokens.Count) || CreatureTokenEffectFamily.IsCountedAttackingBatch(tokens))
            || frame.Effect is EffectDef.Instructions steps && steps.Steps.Any(TokenBatchCount.IsVariableCreation))
        && WatchedEventPartition.Matches(frame);

    // "You may create a ... creature token" (CR 603.5): asked once as the ability resolves, for a printed number of them.
    internal override bool MayBeOptional(EffectDef effect) =>
        effect is EffectDef.CreateCreatureTokens
        { Abilities: [QuotedAbilityDef] } or EffectDef.CreateCreatureTokens { Count: QuantityDef.TriggeringEventAmount { Kind: TriggerAmountKind.DamageReceived } }
            or EffectDef.CreateCreatureTokens
            {
                Count: QuantityDef.Fixed, Abilities: [], Fate: null, TappedAndAttacking: false, Attachment: null,
                MayByTriggeringController: false,
            };

    // A plain optional token is played as a creature becomes tapped or untapped; on other events the card stays refused.
    internal override bool MayBeOptionalIn(TriggeredAbilityDef frame) => MayBeOptional(frame.Effect)
        && (frame.Effect is not EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed, Abilities: [] }
            || frame is { If: null, When: TriggerDef.BecomesTapped });

    internal override TriggerOffer Needs(EffectDef effect) =>
        (effect is EffectDef.CreateCreatureTokens { ExtraTypes.Count: 0, Count: QuantityDef.Fixed }
            ? TriggerOffer.NoLandToken : TriggerOffer.NewToken)
        | (effect is EffectDef.CreateCreatureTokens { Attachment: not null } ? TriggerOffer.SourcePermanent : TriggerOffer.None)
        | (effect is EffectDef.CreateCreatureTokens { Creator: TokenCreator.ItsController }
            ? TriggerOffer.ObjectController : TriggerOffer.None)
        | (effect is EffectDef.CreateCreatureTokens { MayByTriggeringController: true } ? TriggerOffer.BattlefieldCreature : TriggerOffer.None)
        | effect.EventAmountNeeds
        | (effect.ReadsAnnouncedX ? TriggerOffer.AnnouncedX : TriggerOffer.None)
        | (effect is EffectDef.CreateCreatureTokens { Count: QuantityDef.OpponentsAttackedThisTurn, CountWording: null }
            ? TriggerOffer.ControllerAttacks : TriggerOffer.None);

    internal override TriggerOffer Needs(EffectDef effect, InstructionHost host) => host == InstructionHost.Activation
        ? (Needs(effect) & ~TriggerOffer.NoLandToken) | TriggerOffer.NewToken
        : Needs(effect);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Referent == Referent.TriggeringPermanent
            && phrase.Text.StartsWith(CreatureTokenEffectFamily.ControllerMayCreate, StringComparison.Ordinal)
            ? session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, phrase with
            {
                Text = "create " + phrase.Text[CreatureTokenEffectFamily.ControllerMayCreate.Length..],
            }) is { } token && CreatureTokenEffectFamily.IsOptionalControllerBatch(token)
                ? token with { MayByTriggeringController = true } : null
            : ReadBatch(phrase, session);

    private static EffectDef? ReadBatch(Phrase phrase, Grammar.Session session) =>
        (TokenBatchCount.Starts(phrase.Text)
            || CreatureTokenEffectFamily.MayCountOpponents(phrase.Text)
            || CreatureTokenEffectFamily.MayCountAttackHistory(phrase.Text)
            || QuantityDef.TriggeringEventAmount.IsDamage(phrase.EventAmount)
                && (phrase.Text.StartsWith(CreatureTokenEffectFamily.YouCreate, StringComparison.Ordinal)
                    || phrase.Text.StartsWith(CreatureTokenEffectFamily.ItsControllerCreates, StringComparison.Ordinal))
            || (phrase.EventAmount == TriggerAmountKind.CombatDamage || QuantityDef.TriggeringEventAmount.CanRead(phrase.EventAmount))
                && phrase.Text.StartsWith("create that many ", StringComparison.Ordinal)
            || phrase.Text.StartsWith("create ", StringComparison.Ordinal)
                && (TokenFateWords.MayHaveFate(phrase.Text) || QuotedAbility.OpeningOf(phrase.Text) >= 0))
            ? session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, phrase with { ReadsTokenBatchAmount = true }) : null;
}
