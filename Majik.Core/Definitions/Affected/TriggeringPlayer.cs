using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>"That player", the player named by this firing (CR 104.5, 608.2h, 609.3).</summary>
    public sealed record TriggeringPlayer(bool SaysThem = false, EventPlayerWording Wording = EventPlayerWording.ThatPlayer) : Affected
    {
        internal override bool OnlyWhileACreature => false;

        internal override object? CombatForecastObject(Permanent? subject, object? side, Player? namedPlayer) => namedPlayer;

        internal override string? SourceIn(DefinitionSourceWriter writer) => Wording != EventPlayerWording.ThatPlayer
            ? $"new Affected.TriggeringPlayer(Wording: EventPlayerWording.{Wording})"
            : SaysThem ? "new Affected.TriggeringPlayer(SaysThem: true)" : "new Affected.TriggeringPlayer()";

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Resolution.EventPlayer(Wording) is { HasLost: false } player ? [player] : [];
    }

    /// <summary>The recipient is the named permanent's current or last known controller (CR 400.7, 608.2h).</summary>
    internal sealed record TriggeringPermanentController : Affected
    {
        internal string? PrintedReference { get; init; }

        internal override bool OnlyWhileACreature => false;

        internal override object? CombatForecastObject(Permanent? subject, object? side, Player? namedPlayer) => subject?.Controller;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new Affected.TriggeringPermanentController()"
            + (PrintedReference is { } words ? $" {{ PrintedReference = {writer.Self(words)} }}" : "");

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Resolution.TriggeringObjectController is { HasLost: false } player ? [player] : [];
    }
}
