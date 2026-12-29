using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game.Proposals;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Payments;

/// <summary>
/// The mana abilities a mana step activated (CR 601.2g, 602.2b, 605.3a), each
/// with what activating it did. When the action then turns out illegal,
/// <see cref="Reverse"/> takes them back, last first (CR 734.1): the permanents
/// the ability tapped are untapped, the mana it added leaves the pool and what
/// it caused to trigger is not put on the stack.
/// <para>A self-sacrifice of a nontoken permanent uses the same checkpoint as other
/// object costs. CR 734.1 keeps activations that moved cards of a library,
/// and any activation whose mana was spent on an ability that stays.</para>
/// </summary>
internal sealed class ProducedMana
{
    private sealed record SeatState(Player Player, List<ManaUnit> Pool, Func<Action> FinishDamage);
    private record Activation(
        IManaAbility Ability, ManaCost Made, IReadOnlyList<(Player Player, IReadOnlyList<ManaUnit> Units)> Added,
        IReadOnlyList<Permanent> Tapped, IReadOnlyList<ITriggeredAbility> Triggered, bool TouchedALibrary,
        IReadOnlyList<Action> UndoDamage, int DamageStart, int DamageCount, bool RetainRider);

    private sealed record SacrificeActivation : Activation
    {
        internal PaidCosts Cost { get; }

        internal SacrificeActivation(Activation activation, PaidCosts cost) : base(activation) => Cost = cost;
    }

    /// <summary>Nothing was produced (the pool already paid, or nothing could).</summary>
    public static ProducedMana None => new(null);

    private readonly Player? _payer;
    private readonly List<Activation> _activations = new();
    private IReadOnlyList<string>? _kept;

    internal ProducedMana(Player? payer) => _payer = payer;

    public bool IsEmpty => _activations.Count == 0;

    /// <summary>Each ability activated and the mana it made.</summary>
    internal IReadOnlyList<(IManaAbility Ability, ManaCost Produced)> Produced =>
        _activations.Select(a => (a.Ability, a.Made)).ToList();

    /// <summary>Activate <paramref name="ability"/>, noting what it does. False
    /// when it is refused, with nothing done.</summary>
    internal Task<bool> ActivateAsync(IManaAbility ability, ManaPaymentResolver search,
        Game.GameContext? view, CancellationToken ct) =>
        ability.ExtraCost is { ReversibleSelfSacrifice: true } && ability.Source is Permanent { IsToken: false } source
            && PaidCosts.RememberManaSacrifice(_payer!) is { } checkpoint
            ? ActivateSacrificeAsync(ability, search, view, ct, source, checkpoint)
            : ActivateOrdinaryAsync(ability, search, view, ct);

    private async Task<bool> ActivateSacrificeAsync(IManaAbility ability, ManaPaymentResolver search,
        Game.GameContext? view, CancellationToken ct, Permanent source, PaidCosts checkpoint)
    {
        var count = _activations.Count;
        var before = source.Ref;
        try
        {
            return await ActivateOrdinaryAsync(ability, search, view, ct).ConfigureAwait(false);
        }
        finally
        {
            checkpoint.Paid();
            if (_activations.Count > count)
                _activations[count] = new SacrificeActivation(_activations[count], checkpoint);
            else if (source.Ref != before)
            {
                var activation = new Activation(ability, ManaCost.Zero, [], [], [], false, [], 0, 0, false);
                _activations.Add(new SacrificeActivation(activation, checkpoint));
            }
        }
    }

    private async Task<bool> ActivateOrdinaryAsync(IManaAbility ability, ManaPaymentResolver search,
        Game.GameContext? view, CancellationToken ct)
    {
        var payer = _payer!;
        var triggers = payer.Game?.Services.Triggers;
        var turn = payer.Game?.Services.TurnState;
        var damageStart = turn?.DamageCount ?? 0;
        var queued = triggers?.PendingCount ?? 0;
        var seats = payer.Game?.Players ?? [payer];
        var before = seats.Select(p => new SeatState(p, p.ManaPool.Units.ToList(), p.RecordDamageForReversal())).ToList();
        var untapped = seats.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Where(p => !p.IsTapped).ToList();
        var libraries = LibrarySizes(payer);
        ManaCost? made = null;
        var retainRider = false;
        try
        {
            made = await search.TryProduceAsync(ability, payer, view, ct, () => retainRider = true).ConfigureAwait(false);
            return made is not null;
        }
        finally
        {
            var added = before.Select(seat => (seat.Player, Units: (IReadOnlyList<ManaUnit>)NewUnits(seat))).ToList();
            var tapped = untapped.Where(p => p.IsTapped).ToList();
            var triggered = triggers?.QueuedSince(queued) ?? [];
            var damageCount = (turn?.DamageCount ?? 0) - damageStart;
            if (made is not null || added.Any(a => a.Units.Count > 0) || tapped.Count > 0 || triggered.Count > 0 || retainRider || damageCount > 0)
                _activations.Add(new Activation(ability, made ?? ManaCost.Zero, added, tapped, triggered,
                    !libraries.SequenceEqual(LibrarySizes(payer)), before.Select(p => p.FinishDamage()).ToArray(),
                    damageStart, damageCount, retainRider));
        }
    }

    private static List<ManaUnit> NewUnits(SeatState seat)
    {
        var old = seat.Pool.ToList();
        return seat.Player.ManaPool.Units.Where(u => !old.Remove(u)).ToList();
    }

    private static List<int> LibrarySizes(Player payer) =>
        (payer.Game?.Players ?? (IReadOnlyList<Player>)[payer]).Select(p => p.Zones.Library.GetCards().Count()).ToList();

    /// <summary>Take the activations back. Returns each one that stays, with why.</summary>
    public IReadOnlyList<string> Reverse()
    {
        if (_kept is not null) return _kept;
        var kept = new List<string>();
        for (var i = _activations.Count - 1; i >= 0; i--)
        {
            var activation = _activations[i];
            var name = (activation.Ability.Source as ICard)?.Name ?? "A mana ability";
            if (activation.TouchedALibrary || activation is SacrificeActivation { Cost.LibraryChanged: true })
                kept.Add($"{name}: it moved cards of a library, which may not be reversed (CR 734.1).");
            else if (activation.RetainRider)
                kept.Add($"{name}: a triggered effect stays with its activation (CR 734.1).");
            else if (!activation.Ability.CostOnlyTaps && (activation is not SacrificeActivation || kept.Count != 0))
                kept.Add($"{name}: its cost did more than tap, so it stays activated (CR 734.1).");
            else if (!activation.Added.All(a => Holds(a.Player, a.Units)))
                kept.Add($"{name}: its mana was spent on a mana ability that stays (CR 734.1).");
            else if (activation is SacrificeActivation sacrifice)
                sacrifice.Cost.Undo();
            else
            {
                foreach (var (player, units) in activation.Added) player.TakeBackMana(units);
                foreach (var undo in activation.UndoDamage) undo();
                _payer?.Game?.Services.TurnState.ReverseDamage(activation.DamageStart, activation.DamageCount);
                foreach (var permanent in activation.Tapped)
                {
                    if (permanent.Zone == Zones.ZoneType.Battlefield) permanent.ReverseTap(); // CR 734.1: reversed, not untapped
                }
                _payer?.Game?.Services.Triggers.Withdraw(activation.Triggered);
            }
        }
        return _kept = kept;
    }

    private static bool Holds(Player player, IReadOnlyList<ManaUnit> units)
    {
        var pool = player.ManaPool.Units.ToList();
        return units.All(pool.Remove);
    }
}
