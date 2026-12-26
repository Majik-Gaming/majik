namespace Majik.Core.Definitions;

/// <summary>CR 611.3a, 613.1f, 702.34a. In its controller's graveyard, each instant and sorcery
/// has flashback for its own mana cost while this battlefield ability applies.</summary>
public sealed record StaticFlashbackGrantDef(bool DuringYourTurn = false) : FrameDef
{
    internal sealed class Grant(StaticFlashbackGrantDef definition) : FrameBuildContext.StaticAbility
    {
        internal StaticFlashbackGrantDef Definition { get; } = definition;
    }

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this, new Grant(this), (source, ability) => () =>
        {
            var layers = source.ActiveEffects ?? source.Controller?.Game?.Services.Effects;
            return layers is null ? static () => { } : layers.RegisterFlashbackGrant(source, ability, DuringYourTurn);
        });
}
