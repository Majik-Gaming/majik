using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Return the still-legal permanent in the named target slot to its owner's hand (CR 400.3, 608.2b).</summary>
    public sealed record ReturnTargetToOwnersHand(int Slot) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Bounce;

        public override RecipientChange? DescribeRecipientChange() =>
            new(new Affected.Target(Slot), Helps: false, Temporary: false);

        public override CastMoment? DescribeCastMoment() =>
            new(CastNeed.OpposingOrThreatened, new Affected.Target(Slot));

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.ReturnTargetToOwnersHand({DefinitionLiterals.Number(Slot)})";

        internal override ValueTask Resolve(EffectContext context) =>
            context.Target(Slot) is Permanent { Zone: ZoneType.Battlefield, Owner: not null } target
                ? Fx.BounceToHandAsync(target, context.Resolution, ResolvingGame.Zones(context.Resolution, null))
                : ValueTask.CompletedTask;
    }
}
