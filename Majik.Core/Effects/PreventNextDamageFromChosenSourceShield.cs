using Majik.Core.Players;

namespace Majik.Core.Effects;

internal abstract record PreventionAftermath
{
    internal sealed record ReturnDamage(object Source) : PreventionAftermath;
    internal sealed record GainLife : PreventionAftermath;
}

/// <summary>
/// CR 615 — one-shot "the next time a source of your choice would deal
/// damage to you this turn, prevent that damage" shield. Backs the
/// Deflecting Palm / Honorable Passage / Intervention Pact / Reverse
/// Damage family.
///
/// The shield is registered on resolution and fires at most once: the
/// first <see cref="DamageIntent"/> aimed at <see cref="Beneficiary"/>
/// is cancelled, then an optional <see cref="OnPrevent"/> callback runs
/// with the prevented amount so riders ("deals that much damage to that
/// source's controller", "you gain life equal to the damage prevented")
/// can fire. The bus uses the shield up before the rider runs, including when
/// a simultaneous hit commits (CR 614.5, 615.5). Damage dealt by the rider
/// starts a new event. Auto-drops at end of turn via
/// <see cref="IEndOfTurnExpirable"/>.
///
/// "Choose a source" is lossy at v1 — we accept the first qualifying
/// damage intent rather than gating on a player-selected source. This
/// matches every text in the family for the common case (caster targeted
/// directly by a single damage spell or combat damage step).
/// </summary>
public sealed class PreventNextDamageFromChosenSourceShield
    : IDamagePrevention, IEndOfTurnExpirable, IReplacementSource
{
    public DamageIntent? Preview(DamageIntent intent, IReadOnlyList<object> history) => null;

    public string? Instead(DamageIntent intent) =>
        OnPrevent is null && Aftermath is null ? null : $"and {Source?.Name ?? "the shield"} does the rest";

    /// <inheritdoc />
    public Majik.Core.Cards.ICard? Source { get; }

    /// <summary>
    /// The player the damage is being prevented for ("you" in oracle
    /// text). v1 templates target the caster.
    /// </summary>
    public Player Beneficiary { get; }

    /// <summary>CR 609.7 - the source chosen as the shield was made; null only for an effect run with no game.</summary>
    internal Majik.Core.Cards.ICard? ChosenSource { get; init; }

    /// <summary>
    /// Optional rider — invoked with the amount of damage prevented
    /// once the intent is cancelled. Used by Deflecting Palm (deals that
    /// much damage to source's controller), Intervention Pact / Reverse
    /// Damage (you gain that much life), etc.
    /// </summary>
    public Action<int, DamageIntent>? OnPrevent { get; }
    internal PreventionAftermath? Aftermath { get; init; }

    internal IReplaceableEvent? AftermathFor(DamageIntent prevented) => Aftermath switch
    {
        PreventionAftermath.ReturnDamage returned when prevented.SourceController is { } controller =>
            DamageFunnel.IntentFor(controller, prevented.Amount, returned.Source, combat: false),
        PreventionAftermath.GainLife => new LifeGainIntent(Beneficiary, prevented.Amount),
        _ => null,
    };

    public PreventNextDamageFromChosenSourceShield(
        Player beneficiary,
        Action<int, DamageIntent>? onPrevent = null,
        Majik.Core.Cards.ICard? source = null)
    {
        Source = source;
        Beneficiary = beneficiary ?? throw new ArgumentNullException(nameof(beneficiary));
        OnPrevent = onPrevent;
    }

    public bool OneShot => true;
    public object? Tag => this;
    public bool ExpiresAtEndOfTurn => true;

    public bool Applies(DamageIntent intent, IReadOnlyList<object> history) =>
        intent.Amount > 0 && ReferenceEquals(intent.TargetPlayer, Beneficiary)
        && (ChosenSource is null || ReferenceEquals(intent.Source, ChosenSource));

    public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history)
    {
        // CR 615.1 — prevention cancels the damage entirely. Capture the
        // amount BEFORE we return null so the rider sees what was prevented.
        // CR 615.5 — the rider takes place immediately afterward, with the shield already used up: after all of
        // the damage event this one is part of (CR 120.4).
        if (OnPrevent is { } rider) intent.Afterwards(() => rider(intent.Amount, intent));
        else if (Aftermath is not null)
            intent.Afterwards(() =>
            {
                switch (AftermathFor(intent))
                {
                    case DamageIntent { TargetPlayer: { } player } hit:
                        DamageFunnel.Deal(player, hit.Amount, hit.Source);
                        break;
                    case LifeGainIntent gain:
                        Primitives.Fx.GainLife(gain.Target, gain.Amount);
                        break;
                }
            });
        return null;
    }
}
