using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' one rule for an activated ability that returns a permanent to its owner's hand (CR 400.3). Returning one's own
/// permanent gives up its place on the battlefield, so an ability that could only do that is held until the permanent is
/// about to be lost anyway (CR 400.7: the card in hand is kept). One that can take another player's permanent is left to
/// the usual scoring. Not a rule of the game: activating stays legal (CR 602.2), only the bot does not propose it.
/// </summary>
public static class ReturnToHandActivationPolicy
{
    /// <summary>Whether <paramref name="self"/> should activate <paramref name="ability"/> now. Abilities this policy does not
    /// judge return true.</summary>
    public static bool WorthActivating(ActivatedAbility ability, Player self, GameContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(ctx);
        if (ability.Definition is not ActivatedAbilityDef frame) return true;
        if (frame.Effect is EffectDef.ReturnSelfToOwnersHand)
            return ability.Source is Permanent source && Threatened(ctx, self, source);
        if (frame.Effect is EffectDef.MayPay { Price: CostDef.ReturnPermanents price, Then: { } benefit })
            return ability.Source is Permanent card && ReturnPricePolicy.WorthActivating(card, ctx, price, benefit);
        if (frame.Effect is not EffectDef.ReturnToOwnersHand { Who: Affected.Target target } returned) return true;
        // The sacrifice trade accounts for what leaves and supplies the target that makes the payment worthwhile.
        if (ReturnsOwnTarget(frame) && ability.Costs.Any(cost => cost is ISacrificeChoiceCost)) return true;
        if (ActivationTargetPreview.Single(ability, ctx, self.Game?.Services.Effects) is not { } prompt) return true;
        if (returned.YourHand || target.JoinedSource is not null || prompt.MaxTargets > 1)
        {
            var source = ability.Source as Permanent;
            var sacrifice = source is not null && frame.Costs.Any(cost => cost is CostDef.SacrificeSelf)
                ? SacrificeTradePolicy.CostOfGivingUp(source) : 0;
            return BounceWorth.Pick(returned, ctx, prompt.LegalCandidates, prompt.MinTargets, prompt.MaxTargets,
                source).Worth > sacrifice;
        }
        var candidates = 0;
        var saved = 0;
        foreach (var candidate in prompt.LegalCandidates)
        {
            if (candidate is not Permanent permanent) continue;
            if (!ReferenceEquals(permanent.Controller, self)) return true;
            candidates++;
            if (Threatened(ctx, self, permanent)) saved++;
        }
        // The bot's own only: every one it could be made to choose is about to be lost.
        return candidates > 0 && saved == candidates;
    }

    /// <summary>The offer of an optional "return that permanent" (CR 603.5): it names the permanent, and a bot takes its own back
    /// only as a card that an opponent's object on the stack would take from it. Null when that object is gone (CR 400.7,
    /// 608.2d).</summary>
    internal static OptionalTriggerPrompt? Offer(Affected.TriggeringPermanent who, EffectContext context, Player self,
        OptionalTriggerPrompt offered)
    {
        if (who.Resolve(context) is not [Permanent permanent]) return null;
        var name = CardNames.Current(permanent).Display;
        if (who.PrintedReference is { } noun && name.Length > 0)
            offered = offered with { Question = offered.Question.Replace(noun, name, StringComparison.Ordinal) };
        if (!ReferenceEquals(permanent.Controller, self)) return offered;
        // CR 111.8, 400.3: a token is lost by it, and another player's card goes to that player.
        var kept = !permanent.IsToken && ReferenceEquals(permanent.Owner, self)
            && (SacrificeSituation.IsDoomed(permanent) || SacrificeSituation.IsAboutToBeStolen(permanent, self)
                || OpposingAuraIsAimedAt(permanent, self));
        return kept ? offered : offered with { Intent = BotIntent.BenefitsOpponent };
    }

    private static bool OpposingAuraIsAimedAt(Permanent permanent, Player self)
    {
        foreach (var waiting in self.Game!.Services.Stack.GetAll())
            if (waiting is Spells.Spell { Card: { } card } && ContextOpponents.AreOpposed(self, waiting.Controller)
                && CurrentCharacteristics.HasSubtype(card, Cards.Types.CardSubtype.Aura)
                && OntoTheStack.TargetsOf(waiting).Contains(permanent)) return true;
        return false;
    }

    internal static bool ReturnsOwnTarget(ActivatedAbilityDef frame) =>
        frame is { Effect: EffectDef.ReturnToOwnersHand { Who: Affected.Target { Slot: 0 } },
            Targets: [{ Max: 1, Filter: ZoneSelector { Zone: ZoneType.Battlefield } picks }] }
        && EntryReturnPolicy.OnlyYours(picks.Filter);

    internal static int BestReturnGain(ActivatedAbility ability, Player self, IReadOnlyList<Player> players,
        Predicate<Permanent> sacrificed, out object? aim)
    {
        aim = null;
        if (self.Game?.Services is not { Stack.IsEmpty: false } services) return 0;
        var resolve = SpellDefinitionResolverFactory.Create(services.Cards, services);
        var ctx = new GameContext(self, players, self, turnNumber: 0, currentPhase: null, services.Stack)
        {
            SpellDefinitions = resolve is null ? null : (card, caster) => resolve(card, caster, services.Stack),
        };
        if (ActivationTargetPreview.Single(ability, ctx, services.Effects) is not { } prompt) return 0;

        var best = 0;
        foreach (var candidate in prompt.LegalCandidates)
        {
            // CR 111.8, 400.3, 608.2b: a token cannot be recast, the owner receives the card, and the target
            // must still be there after paying the sacrifice.
            if (candidate is not Permanent { IsToken: false } permanent || !ReferenceEquals(permanent.Owner, self)
                || sacrificed(permanent)) continue;
            var gain = (SacrificeSituation.IsDoomed(permanent) || SacrificeSituation.IsAboutToBeStolen(permanent, self))
                && Threatened(ctx, self, permanent)
                    ? SacrificeTradePolicy.Value(permanent)
                    : 0;
            if (gain <= best) continue;
            (best, aim) = (gain, permanent);
        }
        return best;
    }

    // An opposing spell or ability that targets it, or an opposing spell whose group would take it off the battlefield. One that
    // resolves after the bot's own waiting return of the same permanent finds it gone (CR 400.7, 608.1), so a free activation is
    // made once and not again before it resolves.
    internal static bool Threatened(GameContext ctx, Player self, Permanent permanent)
    {
        var stack = ctx.Stack.GetAll();
        for (var i = stack.Count - 1; i >= 0; i--)
        {
            var waiting = stack[i];
            if (ReferenceEquals(waiting.Controller, self))
            {
                if (Returns(ctx, waiting, permanent)) return false;
                continue;
            }
            // CR 400.3: it goes to the same hand anyway, so nothing is saved.
            if (Returns(ctx, waiting, permanent)) continue;
            foreach (var target in OntoTheStack.TargetsOf(waiting))
                if (ReferenceEquals(target, permanent)) return true;
            if (waiting is Spells.Spell spell && EffectOf(ctx, spell)?.Removes is { } group
                && group.IncludesFor(spell, permanent)) return true;
        }
        return false;
    }

    // Whether the waiting object does nothing but return the permanent to its owner's hand.
    private static bool Returns(GameContext ctx, IStackObject waiting, Permanent permanent)
    {
        var effect = waiting is ActivatedAbility activation ? EffectOf(activation)
            : waiting is TriggeredAbility { Definition: TriggeredAbilityDef trigger } ? trigger.Effect
            : waiting is Spells.Spell spell ? EffectOf(ctx, spell) : null;
        if (effect is EffectDef.ReturnSelfToOwnersHand)
            return waiting is ActivatedAbility own && ReferenceEquals(own.Source, permanent);
        if (effect is not EffectDef.ReturnToOwnersHand { Who: var who }) return false;
        if (who is Affected.Target { JoinedSource: not null } && waiting is ActivatedAbility paired
            && ReferenceEquals(paired.Source, permanent) && paired.SourceObject == permanent.Ref) return true;
        return who is Affected.Each group
            ? group.IncludesFor(waiting, permanent)
            : OntoTheStack.TargetsOf(waiting).Contains(permanent);
    }

    // An activation on the stack names the ability it came from; the record is that ability's.
    private static EffectDef? EffectOf(ActivatedAbility activation)
    {
        if (activation.Source is not Card source) return null;
        foreach (var ability in source.Abilities)
            if (ability is ActivatedAbility { Definition: ActivatedAbilityDef frame } printed && printed.Id == activation.ActivatedFromId)
                return frame.Effect;
        return null;
    }

    private static EffectDef? EffectOf(GameContext ctx, Spells.Spell spell) =>
        ctx.SpellDefinitions?.Invoke(spell.Card, spell.Controller)?.AsAnnounced(spell.WasKicked).Effect;
}
