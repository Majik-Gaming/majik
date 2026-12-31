using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Targeting;

/// <summary>A graveyard card's mana value must be no greater than a quantity read at each
/// target decision (CR 202.3, 603.3d, 608.2b). An inline comparison and a defined X are the
/// same check, with different printed positions for the quantity.</summary>
internal sealed record GraveyardManaValueSelector(ZoneSelector Basis, QuantityDef Maximum, bool Inline = false) : Selector
{
    internal override string? SelfWords => Maximum.ObjectAmountSelf;

    public override IReadOnlyList<object> Select(SelectorView view) => Select(view, null);

    internal IReadOnlyList<object> Select(SelectorView view, int? eventAmount) =>
        TargetEvaluator.SelectGraveyard(Basis, view,
            ReadMaximum(view.Game, view.Viewer, view.SourceCard, view.SourceRef, eventAmount));

    internal int ReadMaximum(GameContext? game, Players.Player controller, Cards.ICard? source, Cards.ObjectRef? sourceRef,
        int? eventAmount = null)
    {
        if (Maximum is QuantityDef.TriggeringCombatDamage && eventAmount is null)
            throw new InvalidOperationException("The graveyard target bound requires the firing's combat damage.");

        var resolution = new ResolutionContext(controller, null, game, [])
        {
            SourceCard = source,
            SourceObject = sourceRef,
            TriggeringAmount = eventAmount,
        };
        return Maximum.Evaluate(new EffectContext(resolution, source));
    }
}
