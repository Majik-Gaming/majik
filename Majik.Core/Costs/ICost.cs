using Majik.Core.Players;

namespace Majik.Core.Costs;

/// <summary>
/// Interface for costs that must be paid to cast spells or activate abilities.
/// </summary>
public interface ICost
{
    /// <summary>
    /// Description of the cost (for display purposes).
    /// </summary>
    string Description { get; }

    /// <summary>
    /// Check if the cost can be paid.
    /// </summary>
    bool CanPay(Player player);

    /// <summary>
    /// Pay the cost.
    /// </summary>
    void Pay(Player player);

    /// <summary>
    /// Whether paying this cost can take a permanent other than <paramref name="source"/>, the object
    /// that has the ability: tap, sacrifice, exile or return it, or remove a counter from it. Not what
    /// the current board holds, only what the cost allows. No default: every cost says which it is.
    /// </summary>
    bool SpendsOtherPermanent(object source);
}
