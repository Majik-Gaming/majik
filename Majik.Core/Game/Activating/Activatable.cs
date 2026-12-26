using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game.Proposals;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;

namespace Majik.Core.Game.Activating;

/// <summary>
/// CR 602.1, 606.1 — what a player activates: an activated ability, or a
/// loyalty ability, which is one whose cost is a change in loyalty. The stages
/// of <see cref="ActivationPipeline"/> are the same for both; what differs is
/// here.
/// </summary>
internal abstract class Activatable
{
    public static Activatable Of(IActivatedAbility ability) => new Printed(ability);

    public static Activatable Of(LoyaltyAbility ability) => new Loyalty(ability);

    /// <summary>The object whose ability it is (CR 113.7).</summary>
    public abstract object Source { get; }

    public string SourceName => (Source as ICard)?.Name ?? "that ability";

    /// <summary>The activation cost as printed (CR 602.1a).</summary>
    public abstract IReadOnlyList<ICost> Costs { get; }

    public virtual int MinimumX => 0;
    public virtual int GenericDiscount(Player activator) => 0;

    public abstract IReadOnlyList<TargetRequest> TargetRequests { get; }

    public abstract DamageDivisionSpec? DamageDivision { get; }

    /// <summary>CR 602.5 — why <paramref name="activator"/> may not begin to
    /// activate it now; null when they may.</summary>
    public abstract ActivationRefusal? WhyNot(Player activator, GameContext game);

    /// <summary>The announced choices are also kept where the ability's effects
    /// read them; the journal puts back what was there (CR 734.1).</summary>
    public virtual void KeepChoices(ProposalJournal journal) { }

    public virtual void Chose(IReadOnlyList<IReadOnlyList<object>> targets) { }

    public virtual void Divided(IReadOnlyList<DamageAllocation> division) { }

    /// <summary>CR 602.2a — the object that goes on the stack, with what the
    /// proposal chose.</summary>
    public abstract ActivatedAbility ToStackObject(ActivationProposal proposal);

    /// <summary>CR 602.5b — remember that it was activated this turn, where
    /// it may be activated only once in one.</summary>
    public virtual void CountUse(GameContext game) { }

    /// <summary>CR 601.2i — what else is announced once it is on the stack,
    /// activated and its targets announced (<see cref="Majik.Core.Stack.OntoTheStack"/>).</summary>
    public virtual void Activated(ActivationProposal proposal, ActivatedAbility onStack, IEventBus events) { }

    private sealed class Printed(IActivatedAbility ability) : Activatable
    {
        private readonly ActivatedAbility? _concrete = ability as ActivatedAbility;

        public override object Source => ability.Source;

        public override IReadOnlyList<ICost> Costs => ability.Costs;

        public override int MinimumX => _concrete?.MinimumX ?? 0;
        public override int GenericDiscount(Player activator)
        {
            var boast = _concrete?.IsBoast == true ? Keywords.BoastAbility.GenericDiscount(activator) : 0;
            if (_concrete?.Definition is not ActivatedAbilityDef { CostsLess: { } less }) return boast;
            // CR 109.5, 601.2f, 602.2b. Read the current objects with the activator as "you".
            var layers = activator.Game?.Services.Effects;
            var scope = new LiveScope(Source as Permanent, activator, layers) { CostSource = Source as ICard };
            var count = Math.Max(0, LiveDefinition.Evaluate(less.Count, scope));
            return (int)Math.Min(int.MaxValue, boast + (long)less.GenericEach * count);
        }

        public override IReadOnlyList<TargetRequest> TargetRequests =>
            _concrete?.TargetRequests ?? Array.Empty<TargetRequest>();

        public override DamageDivisionSpec? DamageDivision => _concrete?.DamageDivision;

        public override ActivationRefusal? WhyNot(Player activator, GameContext game)
        {
            // An effect that says it can't be activated (Pithing Needle, a
            // land under Blood Moon).
            if (ActivatedAbilityRestrictions.IsActivatedAbilityRestricted(ability))
                return new("Its abilities can't be activated",
                    $"Cannot activate {SourceName}: an effect says it can't be activated (CR 602.5c).");
            // CR 113.6 / 602.2 / 602.5d — permission, condition and timing.
            if (ActivationLegality.Check(ability, activator, game) is not { IsValid: false } illegal) return null;
            var brief = illegal.Violation?.Description == "activate-only-if-condition" ? "Its condition isn't met"
                : ability.IsSorcerySpeed && !ActivationLegality.SorceryWindow(game, activator) ? "Only as a sorcery"
                : "Can't activate now";
            return new(brief, $"Cannot activate {SourceName}: {illegal.ErrorMessage}.");
        }

        public override void KeepChoices(ProposalJournal journal)
        {
            if (_concrete is not null) journal.Record(_concrete.RestoreChoicesAsNow());
        }

        // A factory's effect may have captured this ability, not the object on
        // the stack, and reads its choices here (Agatha's Soul Cauldron).
        public override void Chose(IReadOnlyList<IReadOnlyList<object>> targets)
        {
            if (targets.Count > 0) _concrete?.SetChosenTargets(targets);
        }


        public override void Divided(IReadOnlyList<DamageAllocation> division) =>
            _concrete?.SetChosenDamageDivision(division);

        public override void CountUse(GameContext game) => _concrete?.CountUseOnTurn(game.TurnNumber);

        public override ActivatedAbility ToStackObject(ActivationProposal proposal)
        {
            var costs = proposal.Costs.ToList();
            // CR 602.2a — the object on the stack has the same effects, targets
            // and riders as the ability activated. A new field of
            // ActivatedAbility is mirrored here, or the stack object is a stub.
            var onStack = new StackActivation(
                source: ability.Source,
                controller: proposal.Activator,
                targets: ActivationProposal.Wrapped(proposal.Targets),
                costs: costs,
                effects: _concrete?.Effects,
                targetRequests: _concrete?.TargetRequests,
                sorcerySpeed: ability.IsSorcerySpeed,
                canActivateCheck: _concrete?.CanActivateCheck,
                canActivateCheckCtx: _concrete?.CanActivateCheckCtx,
                damageDivision: _concrete?.DamageDivision)
            {
                Label = _concrete?.Label,
                KeywordName = _concrete?.KeywordName,
                Definition = _concrete?.Definition,
                ChosenX = proposal.X,
                CopyEffect = _concrete?.CopyEffect ?? default, // CR 707.7: the same set of linked abilities.
            };
            // CR 701.27g — how often its source had transformed as it went on the stack.
            onStack.SourceTransformsWhenActivated = (ability.Source as Card)?.MdfcState?.TransformCount;
            onStack.SourceObject = proposal.SourceObject;
            onStack.PaidObjects = proposal.PaidObjects;
            onStack.CostReturn = costs.OfType<IRecordsReturnedAttacker>().Select(c => c.Record).FirstOrDefault(r => r is not null);
            // CR 602.2b / 400.7 — the targets as the objects they were when
            // chosen, which was before the costs were paid.
            if (_concrete is { ChosenTargets.Count: > 0 }) onStack.KeepTargetsOf(_concrete);
            if (_concrete?.ChosenDamageDivision is { } division) onStack.SetChosenDamageDivision(division);
            onStack.SetActivatedFrom(ability.Id);
            if (_concrete?.GrantedFrom is { } grantedFrom) onStack.MarkGrantedFrom(grantedFrom);
            return onStack;
        }

        public override void Activated(ActivationProposal proposal, ActivatedAbility onStack, IEventBus events)
        {
            base.Activated(proposal, onStack, events);
            if (proposal.Costs.Count == 0) return;
            var costs = proposal.Costs.ToList();
            var firstMana = costs.FindIndex(static cost => cost is ManaCostCost);
            if (firstMana >= 0 && proposal.ToPay is { } paid
                && (costs[firstMana] is ManaCostCost printed && !ReferenceEquals(printed.Cost, paid.Mana)
                    || firstMana != costs.FindLastIndex(static cost => cost is ManaCostCost)))
            {
                costs.RemoveAll(static cost => cost is ManaCostCost);
                costs.Insert(firstMana, new ManaCostCost(paid.Mana));
            }
            events.Publish(new CostsPaidEvent(onStack, costs));
        }
    }

    private sealed class Loyalty(LoyaltyAbility ability) : Activatable
    {
        public override object Source => ability.Source;

        public override IReadOnlyList<ICost> Costs => [new LoyaltyCost(ability)];

        public override IReadOnlyList<TargetRequest> TargetRequests => ability.TargetRequests;

        public override DamageDivisionSpec? DamageDivision => ability.DamageDivision;

        public override ActivationRefusal? WhyNot(Player activator, GameContext game)
        {
            if (ActivationPermission.WhyNot(ability, activator) is { } permission)
                return new("Can't activate now", permission);

            var window = ActivationLegality.SorceryWindow(game, activator);
            var may = ability.CanActivate();
            if (may && window) return null;

            var message = may
                ? $"Cannot activate {SourceName}'s loyalty ability: only in your main phase with the stack empty (CR 606.3)."
                : $"Cannot activate {SourceName}'s loyalty ability: one a turn, with loyalty enough to pay it, and no effect that forbids it (CR 606.3, 606.6).";
            // On another player's turn the timing is the reason: the
            // once-a-turn mark is cleared at its controller's turn (CR 606.3).
            var brief = !window && !ReferenceEquals(game.ActivePlayer, activator) ? "Only as a sorcery"
                : ActivatedAbilityRestrictions.IsLoyaltyAbilityRestricted(ability) ? "Its abilities can't be activated"
                : ability.Source.LoyaltyAbilityActivatedThisTurn ? "Loyalty ability already used this turn"
                : !window ? "Only as a sorcery"
                // CR 606.6 — a negative cost can't be paid with too little loyalty.
                : !may ? "Not enough loyalty"
                : "Can't activate now";
            return new(brief, message);
        }

        public override ActivatedAbility ToStackObject(ActivationProposal proposal)
        {
            var onStack = new StackActivation(
                source: ability.Source,
                controller: proposal.Activator,
                targets: ActivationProposal.Wrapped(proposal.Targets),
                costs: null,
                effects: ability.Effects,
                targetRequests: ability.TargetRequests.Count > 0 ? ability.TargetRequests : null,
                sorcerySpeed: true,
                damageDivision: ability.DamageDivision)
            {
                RaisedLoyaltyAsCost = ability.LoyaltyChange > 0,
                ChosenX = proposal.X,
            };
            if (proposal.Targets.Count > 0) onStack.SetChosenTargets(proposal.Targets);
            if (proposal.Division is { } division) onStack.SetChosenDamageDivision(division);
            return onStack;
        }
    }
}
