using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Keywords;

internal enum SuspendTrigger { Upkeep, LastCounter }

/// <summary>CR 702.62a — the two abilities of suspend that function in exile.</summary>
internal static class SuspendAbility
{
    internal const string Keyword = "Suspend";

    private static readonly TriggeredAbilityDef Upkeep = Frame(SuspendTrigger.Upkeep);
    private static readonly TriggeredAbilityDef LastCounter = Frame(SuspendTrigger.LastCounter);

    private static TriggeredAbilityDef Frame(SuspendTrigger kind) =>
        new(new TriggerDef.SuspendEvent(kind), new EffectDef.ResolveSuspend(kind))
        {
            FunctionsIn = ZoneType.Exile,
            If = new ConditionDef.SuspendObject(kind == SuspendTrigger.Upkeep),
        };

    internal static TriggeredAbilityDef FrameOf(SuspendTrigger kind) =>
        kind == SuspendTrigger.Upkeep ? Upkeep : LastCounter;

    internal static void Attach(Card card, Player owner)
    {
        if (!card.Abilities.OfType<KeywordAbility>().Any(marker => marker.Keyword == Keyword))
            card.AddAbility(new KeywordAbility(Keyword, card, owner));

        if (card.Abilities.OfType<TriggeredAbility>().Any(ability => ability.Program is TriggerProgram.SuspendProgram))
            return;

        card.AddAbility(Build(card, owner, SuspendTrigger.Upkeep));
        card.AddAbility(Build(card, owner, SuspendTrigger.LastCounter));
    }

    private static TriggeredAbility Build(Card card, Player owner, SuspendTrigger kind)
    {
        var program = TriggerProgram.OfKeyword(kind);
        return program.Frame.Build(card, owner, restored: null, carriedProgram: program);
    }

    internal static ITriggerCondition ConditionOf(SuspendTrigger kind, Player owner) =>
        kind == SuspendTrigger.Upkeep
            ? UpkeepOf(owner)
            : new EventTriggerCondition<SuspendCounterDrainedEvent>(LastCounterOfSource);

    private static ITriggerCondition UpkeepOf(Player owner)
    {
        var step = Triggers.OnStepBegin(owner, StepStateType.Upkeep);
        return new EventTriggerCondition<StepStartedEvent>((e, ability) =>
        {
            if (!step.Matches(e, ability) || ability is not TriggeredAbility { Source: Card card } trigger)
                return false;

            trigger.SetTriggeringObject(card);
            trigger.SetTriggeringPlayer(e.Player);
            return true;
        });
    }

    private static bool LastCounterOfSource(SuspendCounterDrainedEvent e, ITriggeredAbility ability)
    {
        if (e.ExileObject is not { } named || e.Card is not Card card
            || ability is not TriggeredAbility trigger || !ReferenceEquals(card, trigger.Source))
            return false;

        trigger.SetTriggeringObject(card, named);
        trigger.SetTriggeringPlayer(e.Owner);
        return true;
    }

    internal static bool StillExiled(TriggeringObject named) =>
        named.Card is { Zone: ZoneType.Exile, HasLeftTheGame: false, IsExiledFaceDown: false }
        && named.Card.Ref == named.Object;

    internal static async ValueTask RemoveAsync(ResolutionContext context)
    {
        // CR 603.4, 400.7 — the intervening condition is checked again at resolution, including on a copy.
        if (context.Controller.HasLost || context.TriggeringObject is not { } named
            || !StillExiled(named) || !named.Card.IsSuspended) return;

        await named.Card.RemoveExileTimeCountersAsync(1, context).ConfigureAwait(false);
    }

    internal static async ValueTask OfferCastAsync(ResolutionContext context)
    {
        var player = context.Controller;
        if (player.HasLost || context.TriggeringObject is not { } named || !StillExiled(named)
            || context.Game is not { CastWhileResolving: { } cast, WhyNotCastWhileResolving: { } whyNot } game)
            return;

        var card = named.Card;
        var offer = EffectCast.FromSuspend.ForExiledObject(named.Object);
        // CR 702.62a, 608.2g — an impossible cast is never offered. A later time counter does not undo the firing.
        if (whyNot(player, card, offer) is not null
            || !await context.Decisions.MayCastAsync(player, game, card, offer,
                $"{card.Name}: its last time counter was removed. Cast it without paying its mana cost?",
                BotIntent.CardAdvantage, card.Name, context.Ct).ConfigureAwait(false)
            || player.HasLost || !StillExiled(named) || whyNot(player, card, offer) is not null
            || !await cast(player, card, offer, context.Ct).ConfigureAwait(false))
            return;

        // CR 702.62a, 400.7 — check the actual cast face and track the spell's battlefield successor.
        if (game.Stack.Top is Spell { WasCastFromSuspend: true, Card: Permanent creature }
            && (ReferenceEquals(creature, card) || ReferenceEquals(creature.BackFaceOf, card))
            && CurrentCharacteristics.HasType(creature, CardType.Creature))
        {
            player.Game?.Services.Effects.Register(AbilityEffects.GrantUntilYouLoseControl(creature, "Haste", player));
        }
    }
}
