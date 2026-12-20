using Majik.Core.Cards.Types;
using Majik.Core.Rules;

namespace Majik.Core.Effects;

/// <summary>
/// CR 510.2, 615.1, 514.2. Turn-wide prevention for combat damage, optionally
/// exempting damage from creatures with an effective subtype.
/// </summary>
public sealed class PreventAllCombatDamageShield
    : IDamagePrevention, IEndOfTurnExpirable
{
    private readonly CardSubtype? _exceptSubtype;

    public PreventAllCombatDamageShield() { }

    internal PreventAllCombatDamageShield(CardSubtype exceptSubtype) => _exceptSubtype = exceptSubtype;

    public bool OneShot => false;
    public object? Tag => this;  // unique per shield instance; fires once per intent
    public bool ExpiresAtEndOfTurn => true;

    public bool Applies(DamageIntent intent, IReadOnlyList<object> history) =>
        // CR 510.2 / 615.1 — combat damage only (stamped by CombatFlow), from a
        // creature card or an attacking land animated into one (#4352). Damage
        // a creature deals by an ability or a fight is not combat damage.
        intent.IsCombatDamage && intent.Amount > 0 && (_exceptSubtype is not { } subtype
            || !ProtectionQuality.Characteristics.Subtypes(intent.SourceForQualities).Contains(subtype));

    public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history) =>
        // Returning null cancels the intent entirely — no damage applied,
        // no lifelink, no deathtouch flag (CR 615.6).
        null;
}
