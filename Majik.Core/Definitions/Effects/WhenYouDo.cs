using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>What an instruction actually did, after choices and replacements (CR 609.3, 614.6).
/// An action can report a count without naming a card.</summary>
internal readonly record struct ActionResult(int Count, IReadOnlyList<ICard>? Cards = null);

/// <summary>The part of an action that meets the reflexive trigger's words (CR 603.12).
/// A kind is checked only when the discarded object's characteristics are known (CR 701.9c).</summary>
public sealed record ActionResultCondition(ObjectFilter? CardKind = null) : IDefinitionData
{
    internal (int Count, Card? Card) Match(ActionResult result, EffectContext context)
    {
        if (CardKind is null)
            return (result.Count, result.Cards is [Card first, ..] ? first : null);

        var scope = context.Scope;
        var count = 0;
        Card? match = null;
        if (result.Cards is { } cards)
        {
            foreach (var card in cards)
            {
                if (card is not Card concrete || !HasCharacteristics(concrete)
                    || !LiveDefinition.Matches(CardKind, scope, concrete)) continue;
                match ??= concrete;
                count++;
            }
        }
        return (count, match);
    }

    internal bool MatchesFromHand(ICard card, Player player) =>
        CardKind is null || card is Card concrete
        && LiveDefinition.Matches(CardKind, new LiveScope(null, player, null), concrete);

    internal static bool HasCharacteristics(ICard card) => card.Zone switch
    {
        ZoneType.Hand or ZoneType.Library => HiddenZoneReveals.IsPubliclyRevealed(card),
        ZoneType.Exile => !SeatCardView.IsExiledFaceDown(card),
        ZoneType.Graveyard or ZoneType.Command or ZoneType.Battlefield or ZoneType.Stack => true,
        _ => false,
    };

    internal string? SourceIn(DefinitionSourceWriter writer) => CardKind is null ? "new ActionResultCondition()"
        : writer.Filter(CardKind) is { } filter ? $"new ActionResultCondition({filter})" : null;
}

public abstract partial record EffectDef
{
    /// <summary>An instruction whose completed action can be read by another part of the same resolution (CR 608.2c).</summary>
    public abstract record ResultAction : EffectDef
    {
        private protected ResultAction() { }

        internal abstract ValueTask<ActionResult> ResolveAction(EffectContext context, WhenYouDo? reflexive = null);
    }

    /// <summary>Do an action and check its result once. A matching result creates a separate, typed firing
    /// with its own targets (CR 603.12, 603.3d). The creator's source and controller are inherited (CR 603.7e).</summary>
    public sealed record WhenYouDo : EffectDef
    {
        public WhenYouDo(ResultAction action, ActionResultCondition condition, TriggeredAbilityDef then,
            EffectDef? continuation = null)
        {
            ArgumentNullException.ThrowIfNull(action);
            ArgumentNullException.ThrowIfNull(condition);
            ArgumentNullException.ThrowIfNull(then);
            if (then.When is not TriggerDef.Reflexive)
                throw new ArgumentException("The action must create a reflexive trigger (CR 603.12).", nameof(then));
            Action = action;
            Condition = condition;
            Then = then;
            Continuation = continuation;
        }

        public ResultAction Action { get; }
        public ActionResultCondition Condition { get; }
        public TriggeredAbilityDef Then { get; }

        /// <summary>Other instructions that finish before the printed reflexive clause is created (CR 608.2c).</summary>
        public EffectDef? Continuation { get; }

        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Action.CausesWatchedAction(trigger) || Continuation?.CausesWatchedAction(trigger) == true
            || Then.Effect.CausesWatchedAction(trigger);

        internal override string? SelfWords => Then.Effect.SelfWords ?? Continuation?.SelfWords ?? Action.SelfWords;

        internal override TriggerOffer EventAmountNeeds => Action.EventAmountNeeds
            | (Continuation?.EventAmountNeeds ?? TriggerOffer.None);

        // The later ability may never exist (CR 603.12). A forecast counts what it would take, never what it would give.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Action.CardsTakenFromLibrary(probe, player)
            + (Continuation?.CardsTakenFromLibrary(probe, player) ?? 0)
            + (Then.Targets.Count == 0 ? Math.Max(0, Then.Effect.CardsTakenFromLibrary(probe, player)) : 0);

        public override bool TakesLife() => Action.TakesLife() || Continuation?.TakesLife() == true || Then.Effect.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Action.LifeChange(probe, player) + (Continuation?.LifeChange(probe, player) ?? 0)
            + (Then.Targets.Count == 0 ? Math.Min(0, Then.Effect.LifeChange(probe, player)) : 0);

        internal override async ValueTask Resolve(EffectContext context)
        {
            var result = await Action.ResolveAction(context, this).ConfigureAwait(false);
            var (count, card) = Condition.Match(result, context);
            TriggeringObject? named = null;
            if (card is not null && ActionResultCondition.HasCharacteristics(card))
                named = Action is Discard
                    ? new TriggeringObject.Discarded(card, card.Ref, CurrentCharacteristics.ManaValue(card))
                    : new TriggeringObject(card, card.Ref);
            if (Continuation is not null) await Continuation.Resolve(context).ConfigureAwait(false);
            if (count == 0 || context.SourceCard is not { } source) return;

            await ReflexiveTrigger.FireAsync(Then, source, context.Controller, context.Resolution, named, count)
                .ConfigureAwait(false);
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Then.When is not TriggerDef.Reflexive { Instruction: null } reflexive
                || Then != new TriggeredAbilityDef(reflexive, Then.Effect, Then.Targets)
                || Action.SourceIn(writer) is not { } action || Condition.SourceIn(writer) is not { } condition
                || Then.Effect.SourceIn(writer) is not { } effect) return null;

            var targets = new List<string>(Then.Targets.Count);
            foreach (var target in Then.Targets)
            {
                if (TargetSpecSource.TryWrite(target, writer) is not { } targetSource) return null;
                targets.Add(targetSource);
            }
            if (targets.Count > 0) writer.Namespaces.UnionWith(["Majik.Core.CardText.Families", "Majik.Core.Targeting"]);
            var targetArg = targets.Count == 0 ? "" : $", Seq.Of({string.Join(", ", targets)})";
            var rest = Continuation?.SourceIn(writer);
            if (Continuation is not null && rest is null) return null;
            var continuation = rest is null ? "" : $", {rest}";
            return $"new EffectDef.WhenYouDo({action}, {condition},\n                "
                + $"new TriggeredAbilityDef(new TriggerDef.Reflexive(), {effect}{targetArg}){continuation})";
        }
    }
}
