using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Core.Effects;

/// <summary>CR 615.7, 400.7: a finite pool for the chosen player or the chosen incarnation of a permanent.
/// A permanent keeps its shield through control and type changes. Cleanup ends it (CR 514.2).</summary>
public sealed class FiniteDamageShield : IFiniteDamagePrevention, IEndOfTurnExpirable, IReplacementSource
{
    private readonly object _recipient;
    private readonly ObjectRef? _object;
    private readonly bool _combatOnly;

    public FiniteDamageShield(object recipient, int amount, ICard? source = null, bool combatOnly = false)
    {
        if (recipient is not (Permanent or Player))
            throw new ArgumentException("A shield requires a player or permanent.", nameof(recipient));
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        _recipient = recipient;
        _object = (recipient as Permanent)?.Ref;
        _combatOnly = combatOnly;
        RemainingPool = amount;
        Source = source;
    }

    public ICard? Source { get; }
    public int RemainingPool { get; private set; }
    public bool OneShot => false;
    public object Tag => this;
    public bool ExpiresAtEndOfTurn => true;

    internal bool Names(DamageIntent intent) =>
        (!_combatOnly || intent.IsCombatDamage) && ReferenceEquals(intent.Target, _recipient)
        && (_recipient is not Permanent permanent || _object is { } named && TrackedObject.StillNames(permanent, named));

    public bool Applies(DamageIntent intent, IReadOnlyList<object> history) =>
        intent.Amount > 0 && intent.AvailablePrevention(this) > 0 && Names(intent);

    public string Instead(DamageIntent intent) => $"{Source?.Name ?? "a shield"} prevents {intent.PreventionAmount(this)}";

    public DamageIntent? Preview(DamageIntent intent, IReadOnlyList<object> history) =>
        intent.ReduceByPrevention(intent.PreventionAmount(this));

    public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history) =>
        intent.ApplyPrevention(this);

    public async ValueTask<DamageIntent?> ReplaceAsync(DamageIntent intent, IReadOnlyList<object> history, ResolutionContext context)
    {
        var maximum = intent.PreventionAmount(this);
        var group = intent.Group;
        if (group is null || intent.RecipientController is not { } chooser || context.DecisionsOf(chooser) is not { } decisions)
            return intent.ApplyPrevention(this);

        var (minimum, later) = group.PreventionShare(intent, this, maximum, history);
        if (minimum >= maximum) return intent.ApplyPrevention(this, maximum);

        // CR 615.7. Any share in these bounds leaves enough eligible damage for the rest of the shield.
        var sourceName = (intent.Source as ICard)?.Name ?? "this source";
        var recipientName = (_recipient as ICard)?.Name ?? chooser.Name;
        var question = new ChooseNumber(chooser, new DecisionContext(DecisionReason.ReplacementOrder,
            $"{sourceName} would deal {intent.Amount} damage to {recipientName}. How much of it should "
            + $"{(Source is null ? "the shield" : $"the shield from {Source.Name}")} prevent? "
            + $"It can still prevent {intent.AvailablePrevention(this)}.")
        {
            Source = Source,
            View = context.Game?.AsSeenBy(chooser),
            Origin = ChoiceOrigin.Rule,
        }, minimum, maximum)
        {
            UseGivenBounds = true,
            Suggested = DamageShieldWorth.Share(intent, later, minimum, maximum),
        };
        var chosen = await decisions.Ask(question, context.Ct).ConfigureAwait(false);
        if (!group.CurrentHitIsValid || group.PreparationInvalidated) return null;
        var (currentMinimum, _) = group.PreventionShare(intent, this, maximum, history);
        return intent.ApplyPrevention(this, Math.Clamp(chosen, currentMinimum, maximum));
    }

    void IFiniteDamagePrevention.Spend(int amount) => RemainingPool -= amount;
}
