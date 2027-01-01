using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Rules;

namespace Majik.Core.Definitions;

/// <summary>"You have no maximum hand size." (CR 402.2): a static ability of a permanent. Its controller has no maximum
/// hand size while the permanent is on the battlefield and has the ability, so a face-down permanent (CR 708.2) or one
/// that lost all its abilities (CR 613.1f) gives nothing. <see cref="MaximumHandSize.For"/> is the one reader.</summary>
public sealed record NoMaximumHandSizeDef : FrameDef
{
    // The hand size is read in the cleanup step (CR 514.1), never while a cost is paid.
    internal override PaymentSight PaymentSight => PaymentSight.Nothing;

    internal NoMaximumHandSizeAbility Bind(Permanent bearer) => new(bearer);

    internal override void Materialize(FrameBuildContext context) =>
        context.Add(Bind((Permanent)context.Card));
}
