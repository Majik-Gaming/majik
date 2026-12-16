using Majik.Core.CardText;
using Majik.Core.Cards;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>"This creature": the source, only while it is the same object on the
    /// battlefield (CR 400.7). Last-known information is for reading, never for being
    /// affected.</summary>
    public sealed record ThisObject(string? PrintedReference = null) : Affected
    {
        /// <summary>The same source object with the standard creature reference for rendered labels (CR 201.5).</summary>
        internal static ThisObject ThisCreature { get; } = new("This creature");

        internal override bool OnlyWhileACreature => false;

        internal override string? SelfWords => PrintedReference;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            $"new Affected.ThisObject({writer.Self(PrintedReference)})";

        internal static Permanent? OnBattlefield(EffectContext context) =>
            context.CurrentSource is { Zone: Zones.ZoneType.Battlefield } source ? source : null;

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            OnBattlefield(context) is { } source ? [source] : [];
    }

    /// <summary>The permanent named by this trigger, provided it is still the same object (CR 400.7).</summary>
    internal sealed record TriggeringPermanent : Affected
    {
        internal override bool OnlyWhileACreature => false;

        internal override string? SourceIn(DefinitionSourceWriter writer) => "new Affected.TriggeringPermanent()";

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Resolution.TriggeringObject is { Card: Cards.Permanent { Zone: Zones.ZoneType.Battlefield } permanent } named
                && permanent.Ref == named.Object
                ? [permanent]
                : [];
    }
}
