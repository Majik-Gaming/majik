using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>"That player", the player named by this firing (CR 104.5, 608.2h, 609.3).</summary>
    public sealed record TriggeringPlayer(bool SaysThem = false) : Affected
    {
        internal override bool OnlyWhileACreature => false;

        internal override string? SourceIn(DefinitionSourceWriter writer) => SaysThem
            ? "new Affected.TriggeringPlayer(SaysThem: true)" : "new Affected.TriggeringPlayer()";

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Resolution.TriggeringPlayer is { HasLost: false } player ? [player] : [];
    }

    /// <summary>The recipient is the named permanent's current or last known controller (CR 400.7, 608.2h).</summary>
    internal sealed record TriggeringPermanentController : Affected
    {
        internal override bool OnlyWhileACreature => false;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new Affected.TriggeringPermanentController()";

        internal override IReadOnlyList<object> Resolve(EffectContext context) =>
            context.Resolution.TriggeringObject is { } named && context.Controller.Game is { } game
                && named.BattlefieldControllerIn(game) is { HasLost: false } player ? [player] : [];
    }
}
