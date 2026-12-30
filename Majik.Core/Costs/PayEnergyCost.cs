using Majik.Core.Players;

namespace Majik.Core.Costs;

/// <summary>"Pay {E}…": energy counters spent by the activating player (CR 107.14, 118.3, 122.1).</summary>
public sealed class PayEnergyCost : ICost
{
    private readonly int _amount;

    public PayEnergyCost(int amount)
    {
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "Energy amount cannot be negative.");
        }
        _amount = amount;
    }

    public int Amount => _amount;

    public string Description => $"Pay {string.Concat(Enumerable.Repeat("{E}", _amount))}";

    public bool CanPay(Player player)
    {
        if (player == null) return false;
        // CR 119.4 — players can't pay a resource they don't have.
        return player.EnergyCounters >= _amount;
    }

    public void Pay(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!player.PayEnergy(_amount))
        {
            throw new InvalidOperationException(
                $"Cannot pay {_amount} energy: controller has {player.EnergyCounters}.");
        }
    }

    /// <inheritdoc/>
    public bool SpendsOtherPermanent(object source) => false;
}
