using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Return [who] to its owner's hand": each permanent named that is still on the battlefield goes to its owner's
    /// hand, all of them at the same time (CR 400.3, 603.10a). The targets are rechecked before this reads them (CR 608.2b);
    /// a group is picked as the effect resolves (CR 608.2c, 611.2c). A token ceases to exist (CR 111.7).</summary>
    public sealed record ReturnToOwnersHand(Affected Who) : EffectDef
    {
        internal override int? JoinedTargetSlot => (Who as Affected.Target)?.Slot;

        internal override EffectDef? AtJoinedTarget(int slot) =>
            Who is Affected.Target target ? this with { Who = target with { Slot = slot } } : null;

        /// <summary>A printed fact: several targets returned "to their owner's hand" (CR 400.3: each still goes to its own
        /// owner's).</summary>
        public bool OneOwner { get; init; }

        public override XGroup? DescribeXGroup() => Who is Affected.Each { ManaValue: { AtLeast: false } bound } each
            && bound.Value == QuantityDef.AnnouncedX ? new XGroup(each, XGroupTakes.ReturnByManaValue) : null;

        internal override string? SelfWords => Who.SelfWords;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Affected.Each? Removes => Who as Affected.Each;
        internal override bool MovesTargetOffBattlefield(int slot) => Who is Affected.Target target && target.Slot == slot;

        internal override BotIntent Intent => BotIntent.Bounce;
        internal override bool HasInstructionValue => Who is Affected.AttachedHost || ReturnHostRow.IncludesAura(Who);

        internal override int WatchedDamageTargetValue(object target, in WatchedDamageTargetWorth worth)
        {
            if (target is not Permanent permanent) return 0;
            return WatchedDamageTargets.GivesOpponentAnotherEntry(worth.Game, permanent)
                ? -1 : worth.ForHarming(permanent, SacrificeTradePolicy.Value(permanent));
        }

        internal override AttachedHostActionWorth.Action? HostAction =>
            HasInstructionValue ? AttachedHostActionWorth.Action.Return : null;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            HasInstructionValue ? AttachedHostActionWorth.For(game, source, AttachedHostActionWorth.Action.Return, givesUp) : 0;

        internal override (Targeting.ObjectFilter Filter, int Count)? MustReturn(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.Target && targets is [{ Min: > 0, Filter: Targeting.ZoneSelector aimed } spec]
                ? (aimed.Filter, spec.Min) : null;

        internal override string? CastInstructionOnStack(IReadOnlyList<Targeting.TargetSpec> targets) =>
            OptionalQuestion(targets);

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.Target && targets is [var target]
                ? $"return {target.Description} to {(target.Max > 1 ? "their owners' hands" : "its owner's hand")}"
                : Who is Affected.TriggeringPermanent { PrintedReference: { } noun }
                    ? $"return {noun} to its owner's hand" : null;

        // An optional return is the watcher's controller's to use, never a loss they must take.
        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            new(Loses: !optional && Names(Who, itself), 0, 0, 0);

        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: false, Temporary: false, Returns: true);

        public override CastMoment? DescribeCastMoment() => new(CastNeed.OpposingOrThreatened, Who);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who
                ? $"new EffectDef.ReturnToOwnersHand({who})" + (OneOwner ? " { OneOwner = true }" : "") : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var permanents = OnTheBattlefield(Who, context);
            return permanents.Count == 0 ? ValueTask.CompletedTask
                : Fx.BounceToHandAsync([.. permanents.Where(permanent => permanent.Owner is not null)], context.Resolution,
                    ResolvingGame.Zones(context.Resolution, null));
        }
    }
}
