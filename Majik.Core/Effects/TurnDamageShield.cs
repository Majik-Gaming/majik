using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Effects;

/// <summary>CR 615.1, 615.6, 514.2. Prevent every hit meeting the resolved match until cleanup.</summary>
public sealed class TurnDamageShield : IDamagePrevention, IEndOfTurnExpirable
{
    private static readonly DamageMatch AllCombat = new(DamageEndpoint.Any, DamageEndpoint.Any, DamageKind.Combat);
    private readonly DamageMatch _match;
    private readonly DamageMatchBindings _bindings;
    private readonly int? _combatNumber;

    public TurnDamageShield() : this(AllCombat, default) { }

    internal TurnDamageShield(DamageMatch match, DamageMatchBindings bindings, int? combatNumber = null)
    {
        _match = match;
        _bindings = bindings;
        _combatNumber = combatNumber;
    }

    internal static TurnDamageShield CombatToPlayers() =>
        new(new(DamageEndpoint.Any, new(DamageEndpointKind.Players), DamageKind.Combat), default);

    internal static TurnDamageShield ToPlayerAndPermanents(Player player, bool creaturesOnly = false) =>
        new(new(DamageEndpoint.Any, new(DamageEndpointKind.YouAndFiltered,
            creaturesOnly ? ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl : ObjectFilter.YouControl)),
            new(player ?? throw new ArgumentNullException(nameof(player))));

    internal static TurnDamageShield ToPermanent(Permanent permanent, ObjectFilter? source = null)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        return new(new(source is null ? DamageEndpoint.Any : new(DamageEndpointKind.Filtered, source),
            new(DamageEndpointKind.Self)), new(permanent.Controller!, permanent.Ref, permanent));
    }

    public bool OneShot => false;
    public object Tag => this;
    public bool ExpiresAtEndOfTurn => true;

    internal DamageSourceChoice? ChosenSource => _bindings.Chosen;

    internal bool WasPlayedForCombat(Player player, int? combatNumber) =>
        _bindings.You == player && _match.Kind != DamageKind.Noncombat
        && _combatNumber is not null && _combatNumber == combatNumber;

    public bool Applies(DamageIntent intent, IReadOnlyList<object> history) =>
        intent.Amount > 0 && _match.Matches(intent, _bindings);

    public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history) => null;
}
