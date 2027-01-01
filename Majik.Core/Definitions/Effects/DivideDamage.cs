using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 601.2d and 608.2b — divide damage when casting a spell or activating an ability.
    /// At resolution the recorded position keeps its assigned amount even when other targets are illegal.</summary>
    internal sealed record DivideDamage : DividedAmongTargets
    {
        internal DivideDamage(int targetSlot, QuantityDef.Fixed amount) : this(targetSlot, (QuantityDef)amount) { }

        internal DivideDamage(int targetSlot, QuantityDef.InView amount) : this(targetSlot, (QuantityDef)amount) { }

        [DefinitionConstructor]
        private DivideDamage(int targetSlot, QuantityDef amount) : base(targetSlot, amount, prevents: false) { }

        internal override BotIntent Intent => BotIntent.Burn;

        public override bool TakesLife() => true;

        // CR 601.2d: how it is divided is not read, so a player it names is counted the whole.
        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            probe.Targeted.Contains(player) ? -LifeAmount(probe, Amount) : 0;

        internal override ValueTask Resolve(EffectContext context) =>
            Fx.DealAnnouncedDividedDamageAsync(context.Resolution, TargetSlot);

        internal override string? SourceIn(DefinitionSourceWriter writer) => Amount.SourceIn(writer) is { } amount
            ? $"new EffectDef.DivideDamage({TargetSlot}, {amount})" : null;
    }
}
