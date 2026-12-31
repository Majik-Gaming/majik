using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 609.7a, 611.2c, 614.9. Bind the named objects on resolution and redirect whole hits this turn.</summary>
    public sealed record RedirectDamage(DamageMatch Damage, DamageDestination Destination, bool NextEvent,
        DamageWording Wording, bool ActiveOutcome = false) : EffectDef
    {
        public string? PrintedSelf { get; init; }

        internal override BotIntent Intent => BotIntent.Protection | BotIntent.CombatTrick;
        internal override bool HasInstructionValue => true;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            Players.Agents.BotPolicies.DamageRedirectTargets.Value(game, this, source);

        internal override string? SelfWords =>
            Damage.From.Kind is DamageEndpointKind.Self || Damage.To.Kind is DamageEndpointKind.Self or DamageEndpointKind.YouAndSelf
                || Destination.Kind == DamageDestinationKind.Self ? PrintedSelf ?? "this creature" : null;

        internal int TargetCount => (PreventAllDamageThisTurn.TakesSlot(Damage.From) ? 1 : 0)
            + (PreventAllDamageThisTurn.TakesSlot(Damage.To) ? 1 : 0)
            + (Destination.Kind == DamageDestinationKind.Target ? 1 : 0);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            DamageMatchWords.WriteSource(Damage, writer) is { } match
                ? writer.Using("Majik.Core.Definitions", $"new EffectDef.RedirectDamage({match}, {Destination.SourceIn()}, "
                    + $"{(NextEvent ? "true" : "false")}, new DamageWording(DamageWordOrder.{Wording.Order}, "
                    + $"DamageEndWords.{Wording.From}, DamageEndWords.{Wording.To}), {(ActiveOutcome ? "true" : "false")})"
                    + (PrintedSelf is null ? "" : $" {{ PrintedSelf = {DefinitionLiterals.Literal(PrintedSelf)} }}")) : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            var bus = ResolvingGame.Replacements(context.Resolution) ?? you.Game?.Services.Replacements;
            if (bus is null) return;
            var sources = Bind(Damage.From);
            var recipients = Bind(Damage.To);
            if (sources is { Count: 0 } || recipients is { Count: 0 }) return;

            object? target = Destination.Kind == DamageDestinationKind.Target
                ? context.Targets(Destination.Slot).FirstOrDefault() : null;
            if (Destination.Kind == DamageDestinationKind.Target && target is not (Permanent or Players.Player)) return;
            var targetObject = TrackedObject.Of(target as Permanent);
            DamageSourceChoice? chosen = null;
            if (Damage.From.Kind == DamageEndpointKind.ChosenSource)
            {
                var affected = target ?? (PreventAllDamageThisTurn.TakesSlot(Damage.To)
                    ? context.Targets(Damage.To.Slot).FirstOrDefault() : null);
                var worth = context.Resolution.Game is { } view
                    ? Players.Agents.BotPolicies.DamageRedirectTargets.SourceValues(view, this, context.SourceCard, affected, you) : null;
                chosen = await DamageSourceChoice.ChooseAsync(context.Resolution, you, bus, Damage.From.Filter, Damage, worth)
                    .ConfigureAwait(false);
                if (chosen is null) return;
            }
            else if (Destination.Kind == DamageDestinationKind.ChosenPermanent)
            {
                var options = EveryBattlefield.Permanents(you, chosen: null).OfType<Permanent>()
                    .Where(EligibleDestination)
                    .OrderByDescending(RedirectionValue)
                    .ThenByDescending(card => card.IsEffectivelyCreature() ? card.GetEffectiveToughness() : card.Counters.Count(CounterType.Loyalty))
                    .Cast<ICard>().ToArray();
                if (options.Length == 0) return;
                target = context.Resolution.Decisions.IsSeated(you)
                    ? await context.Resolution.Decisions.FromPileAsync(you, options, "choose a creature or planeswalker you control",
                        BotIntent.Protection, context.Resolution.Ct).ConfigureAwait(false)
                    : options[0];
                if (target is not Permanent selected || !EligibleDestination(selected)) return;
            }
            if (!you.IsInGame || targetObject?.IsGone == true) return;

            var self = context.Resolution.SourceObject ?? context.SourceCard?.Ref;
            bus.Register(new DamageRedirection(Damage, Destination, new(you, self, context.Source, sources, recipients, chosen),
                nextEvent: NextEvent, bound: target));

            int RedirectionValue(Permanent card) =>
                context.Resolution is { Agent.Kind: SeatKind.Bot, Game: { } game }
                    ? Players.Agents.BotPolicies.DamageRedirectTargets.Value(game, this, context.SourceCard, card, controller: you)
                    : 0;

            bool EligibleDestination(Permanent permanent) => permanent.IsPresentOnBattlefield && permanent.Controller == you
                && (permanent.IsEffectivelyCreature() || permanent.IsEffectivePlaneswalker());

            ImmutableHashSet<DamageObject>? Bind(DamageEndpoint endpoint) =>
                PreventAllDamageThisTurn.TakesSlot(endpoint)
                    ? context.Targets(endpoint.Slot).Select(PreventAllDamageThisTurn.DamageObjectOf).ToImmutableHashSet() : null;
        }
    }
}
