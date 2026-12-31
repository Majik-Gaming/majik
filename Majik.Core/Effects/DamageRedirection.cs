using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Effects;

/// <summary>CR 614.5, 614.9, 616.1. A change to the recipient, ordered with the other replacements.</summary>
internal sealed class DamageRedirection(DamageMatch match, DamageDestination destination, DamageMatchBindings bindings,
    Permanent? standing = null, bool onlyUntapped = false, bool nextEvent = false, object? bound = null)
    : IReplacementEffect<DamageIntent>, IEndOfTurnExpirable, IScopedDamageReplacement
{
    private readonly TrackedObject? _destination = TrackedObject.Of(bound as Permanent);
    private readonly Player? _player = bound as Player;

    public bool OneShot => false;
    public object Tag => this;
    public bool ExpiresAtEndOfTurn => standing is null;
    DamageReplacementScope IScopedDamageReplacement.Scope => new(RequiresCreatureSource: match.RequiresCreatureSource);
    internal DamageMatch Match => match;
    internal bool MayReachAPlayer => _player is not null || destination.Kind is
        DamageDestinationKind.You or DamageDestinationKind.SourceController or DamageDestinationKind.RecipientController;
    internal DamageSourceChoice? ChosenSource => bindings.Chosen;

    private DamageMatchBindings Bindings => standing?.Controller is { } you
        ? bindings with { You = you, Self = standing.Ref } : bindings;

    private bool IsActive => standing is null || standing.IsPresentOnBattlefield && (!onlyUntapped || !standing.IsTapped);

    public bool Applies(DamageIntent intent, IReadOnlyList<object> history) =>
        intent.Amount > 0 && IsActive
        && match.Matches(intent, Bindings)
        && (intent.Group?.RedirectChoice(intent.RecipientController, match) is not { } choice
            || choice == this || history.Contains(choice) || !choice.IsActive || !choice.Match.Matches(intent, choice.Bindings)
            || choice.Preview(intent, history) is null)
        && Preview(intent, history) is not null;

    public DamageIntent? Preview(DamageIntent intent, IReadOnlyList<object> history) =>
        destination.Redirect(intent, Bindings, _destination, _player);

    public DamageIntent Replace(DamageIntent intent, IReadOnlyList<object> history)
    {
        // A destination may have left while the ordering question was open (CR 614.9).
        if (Preview(intent, history) is not { } moved) return intent;
        intent.Group?.RememberRedirect(intent.RecipientController, this);
        if (nextEvent && bindings.You.Replacements is { } bus)
        {
            if (intent.Group is { } group)
            {
                if (!group.IsReserved(this)) group.ReserveUse(this, () => bus.ConsumeRedirection(this));
            }
            else bus.ConsumeRedirection(this);
        }
        return moved;
    }
}
