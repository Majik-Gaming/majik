using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Return [who] to its owner's hand": each named permanent still on the battlefield goes to its owner's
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

        /// <summary>The owner is named as "you" in the printed instruction (CR 108.3, 400.3).</summary>
        public bool YourHand { get; init; }

        /// <summary>The printed target text explicitly names the battlefield.</summary>
        public bool FromBattlefield { get; init; }

        /// <summary>Which Auras attached to the named host move with it (CR 303.4, 608.2h).</summary>
        public ObjectFilter? WithAuras { get; init; }

        internal bool ReturnsOneTarget => !YourHand && WithAuras is null
            && Who is Affected.Target { Distributive: false, JoinedSource: null };

        public override XGroup? DescribeXGroup() => Who is Affected.Each { ManaValue: { AtLeast: false } bound } each
            && bound.Value == QuantityDef.AnnouncedX ? new XGroup(each, XGroupTakes.ReturnByManaValue) : null;

        internal override string? SelfWords => Who.SelfWords;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Affected.Each? Removes => Who as Affected.Each;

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

        internal override (ObjectFilter Filter, int Count)? MustReturn(IReadOnlyList<TargetSpec> targets) =>
            Who is Affected.Target && targets is [{ Min: > 0, Filter: ZoneSelector aimed } spec]
                ? (aimed.Filter, spec.Min) : null;

        internal override string? CastInstructionOnStack(IReadOnlyList<TargetSpec> targets) =>
            OptionalQuestion(targets);

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets) =>
            Who is Affected.Target && targets is [var target]
                ? string.Concat("return ", target.Description, FromBattlefield ? " from the battlefield" : "",
                    ReturnToOwnersHandEffectFamily.HandWords(this, target.Max > 1))
                : Who is Affected.TriggeringPermanent { PrintedReference: { } noun }
                    ? $"return {noun} to its owner's hand" : null;

        // An optional return is the watcher's controller's to use, never a loss they must take.
        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            new(Loses: !optional && Names(Who, itself), 0, 0, 0);

        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: false, Temporary: false, Returns: true);

        public override CastMoment? DescribeCastMoment() => new(CastNeed.OpposingOrThreatened, Who);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var who = Who is Affected.Target { JoinedSource: { } source, Distributive: false, NoEach: false } target
                ? $"new Affected.Target({DefinitionLiterals.Number(target.Slot)}, JoinedSource: {source.SourceIn(writer)})"
                : Who.SourceIn(writer);
            if (who is null) return null;
            var effect = $"new EffectDef.ReturnToOwnersHand({who})";
            if (WithAuras is { } auras)
                return writer.Filter(auras) is { } filter ? effect + $" {{ WithAuras = {filter} }}" : null;
            if (YourHand) return effect + (FromBattlefield ? " { YourHand = true, FromBattlefield = true }" : " { YourHand = true }");
            return effect + (OneOwner ? " { OneOwner = true }" : "");
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            if (WithAuras is null && Who is Affected.Target { Distributive: false, JoinedSource: null, NoEach: false } single)
                return context.Target(single.Slot) is Permanent { IsPresentOnBattlefield: true, Owner: not null } permanent
                    ? Fx.BounceToHandAsync(permanent, context.Resolution, ResolvingGame.Zones(context.Resolution, null))
                    : ValueTask.CompletedTask;

            // CR 608.2b: even when an enclosing instruction can proceed, this pair needs its legal target.
            if (Who is Affected.Target { JoinedSource: not null } pair && context.Targets(pair.Slot).Count == 0)
                return ValueTask.CompletedTask;
            var permanents = OnTheBattlefield(Who, context);
            if (WithAuras is { } filter && permanents is [Permanent host])
            {
                // Snapshot the host and its matching attachments before any zone move or replacement (CR 608.2h).
                var scope = context.Scope;
                foreach (var attachment in host.Attachments)
                    if (LiveDefinition.Matches(filter, scope, attachment)) permanents.Add(attachment);
            }
            permanents.RemoveAll(static permanent => permanent.Owner is null);
            return permanents.Count == 0 ? ValueTask.CompletedTask
                : Fx.BounceToHandAsync(permanents, context.Resolution, ResolvingGame.Zones(context.Resolution, null));
        }
    }
}
