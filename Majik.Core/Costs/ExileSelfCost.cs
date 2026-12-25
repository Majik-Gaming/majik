using Majik.Core.Cards;
using Majik.Core.Domain.Exceptions;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// CR 118.3, 602.2b — "Exile this [permanent]" as a cost: paid by the permanent's
/// controller before the ability is on the stack, so it is gone even if the
/// ability is countered.
/// </summary>
public sealed class ExileSelfCost : ICost, IRebindableCost, IRemovesPermanentCost
{
    public ExileSelfCost(Permanent self) => Self = self ?? throw new ArgumentNullException(nameof(self));

    public Permanent Self { get; }

    public ICost RebindTo(object oldSource, object newSource) =>
        ReferenceEquals(Self, oldSource) && newSource is Permanent p ? new ExileSelfCost(p) : this;

    public string Description => $"exile {Self.Name}";

    public bool CanPay(Player player) =>
        player is not null && Self.Zone == ZoneType.Battlefield && ReferenceEquals(Self.Controller, player);

    public void Pay(Player player)
    {
        if (!CanPay(player)) throw new InvalidPlayerActionException($"Cannot pay cost: {Description}.");
        Majik.Core.Primitives.Fx.MoveToExile(Self);
    }

    /// <inheritdoc/>
    public bool SpendsOtherPermanent(object source) => !ReferenceEquals(Self, source);
}
