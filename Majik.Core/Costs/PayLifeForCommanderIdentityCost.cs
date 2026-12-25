using System.Numerics;
using Majik.Core.Abilities;
using Majik.Core.Domain.Exceptions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Rules;

namespace Majik.Core.Costs;

/// <summary>CR 903.4, 119.4. Pay life for each distinct color in the payer's commanders' combined identity.
/// The cost is undefined without a commander. A colorless commander gives a cost of zero.</summary>
internal sealed class PayLifeForCommanderIdentityCost : ICost, IBusAwareCost
{
    public string Description => "Pay life equal to the number of colors in your commanders' color identity";

    internal static int? AmountFor(Player player) =>
        CommanderIdentityMana.DefinedIdentityOf(player) is { } colors ? BitOperations.PopCount((uint)colors) : null;

    public bool CanPay(Player player) => AmountFor(player) is { } amount && LifePayment.CanPay(player, amount);

    public void Pay(Player player) => PayLifeCost.PayAmount(player, RequiredAmount(player), eventBus: null);

    public void Pay(Player player, IEventBus eventBus)
    {
        ArgumentNullException.ThrowIfNull(eventBus);
        PayLifeCost.PayAmount(player, RequiredAmount(player), eventBus);
    }

    private int RequiredAmount(Player player) => AmountFor(player) is { } amount
        ? amount
        : throw new InvalidPlayerActionException($"Cannot {Description}: the payer has no commander.");

    /// <inheritdoc/>
    public bool SpendsOtherPermanent(object source) => false;
}
