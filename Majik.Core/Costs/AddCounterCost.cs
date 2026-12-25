using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// "Put a counter on &lt;source&gt;" — activation cost used by abilities
/// whose printed cost is the placement of a counter on the source
/// permanent (e.g. Devoted Druid's "Put a -1/-1 counter on Devoted
/// Druid: Untap Devoted Druid", charge-counter pump abilities).
///
/// CR 614.1a — counters put on as a cost are still "would be put on", so
/// Vizier of Remedies or Hardened Scales changes how many, and the cost is
/// paid whatever that leaves. A cost is not an effect, so Doubling Season
/// does not (CR 614.16). While counters can't be put on the source
/// (Solemnity) the cost can't be paid (<see cref="CountersService.CanPut"/>).
///
/// Implements <see cref="ICost"/> so it can be attached directly to an
/// <see cref="Majik.Core.Abilities.ActivatedAbility"/> alongside mana /
/// tap / sacrifice components.
/// </summary>
public sealed class AddCounterCost : ICost, IRebindableCost
{
    private readonly Permanent _source;
    private readonly ReplacementBus? _replacements;

    public CounterType CounterType { get; }
    public int Amount { get; }

    public AddCounterCost(
        Permanent source,
        CounterType counterType,
        int amount = 1,
        ReplacementBus? replacements = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        CounterType = counterType ?? throw new ArgumentNullException(nameof(counterType));
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be positive.");
        Amount = amount;
        _replacements = replacements;
    }

    /// <summary>
    /// STAGE 1 (re-sourceable abilities) — re-home this counter-placement cost
    /// onto a new source when the owning ability is re-sourced (CR 707.2). Swaps
    /// the captured source only when it is reference-equal to
    /// <paramref name="oldSource"/>; otherwise returns this instance unchanged.
    /// The replacement bus (CR 614.1 — Vizier of Remedies routing) is preserved.
    /// </summary>
    public ICost RebindTo(object oldSource, object newSource) =>
        ReferenceEquals(_source, oldSource) && newSource is Permanent p
            ? new AddCounterCost(p, CounterType, Amount, _replacements)
            : this;

    public string Description =>
        Amount == 1
            ? $"Put a {CounterType.Name} counter on {_source.Name}"
            : $"Put {Amount} {CounterType.Name} counters on {_source.Name}";

    /// <summary>
    /// CR 118.3 — the source must still be the permanent the ability names (it is
    /// not after it left the battlefield, CR 400.7) and able to receive counters
    /// when this cost is paid.
    /// </summary>
    public bool CanPay(Player player) => _source.Zone == ZoneType.Battlefield
        && CountersService.CanPut(new CounterAddIntent(_source, CounterType, Amount) { ByEffect = false, PutBy = player }, _replacements);

    public void Pay(Player player)
    {
        CountersService.Add(_source, CounterType, Amount, _replacements, byEffect: false, putBy: player);
    }

    /// <inheritdoc/>
    public bool SpendsOtherPermanent(object source) => !ReferenceEquals(_source, source);
}
