using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>Rules 614.1c and 614.12a. The land's controller may pay life as it enters. A move with no
/// decision context takes the unpaid result and enters tapped.</summary>
public sealed class ShockLandReplacement : IReplacementEffect<ZoneMoveIntent>
{
    private readonly ICard _land;

    public ShockLandReplacement(ICard land, int life = 2)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(life);
        _land = land ?? throw new ArgumentNullException(nameof(land));
        Life = life;
    }

    public int Life { get; }
    public ICard EntryAbilitySource => _land;
    public bool OneShot => false;
    public object? Tag => this;

    /// <summary>The entrant’s controller chooses whether to pay (Rule 614.12a).</summary>
    public bool RequiresChoice => true;

    public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
        ReferenceEquals(intent.Card, _land)
        && intent.ToZone == ZoneType.Battlefield
        && intent.FromZone != ZoneType.Battlefield;

    /// <summary>An entry without a decision context skips the choice and takes the unpaid result.</summary>
    public ZoneMoveIntent? Replace(ZoneMoveIntent intent, IReadOnlyList<object> history)
    {
        if ((intent.Controller ?? _land.Owner) is { } controller)
            Majik.Core.Services.ZoneServiceRegistry.Get(controller)?.ReportChoiceSkipped(_land, this);
        return intent with { EntersTapped = true };
    }

    /// <summary>What <see cref="Replace"/> would do, without reporting.</summary>
    public ZoneMoveIntent? Preview(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
        intent with { EntersTapped = true };

    /// <summary>#4710 — not asked: "if you don't, it enters tapped" (CR 614.1c).</summary>
    public ZoneMoveIntent? IfNotAsked(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
        intent with { EntersTapped = true };

    /// <summary>Rule 119.4 allows a controller to spend their entire life total. Reserve the payment if
    /// several permanents are entering together so later entrants read the life still available.</summary>
    public async ValueTask<ZoneMoveIntent?> ReplaceAsync(
        ZoneMoveIntent intent, IReadOnlyList<object> history, ResolutionContext ctx)
    {
        var controller = intent.Controller ?? _land.Owner;
        if (controller is null)
        {
            return intent with { EntersTapped = true };
        }

        if (!(ctx.EntryBatch?.CanPayLife(controller, Life) ?? Majik.Core.Rules.LifePayment.CanPay(controller, Life)))
        {
            return intent with { EntersTapped = true };
        }

        var decisions = ctx.DecisionsOf(controller);
        if (decisions is null)
        {
            return intent with { EntersTapped = true };
        }

        bool wantsToPay;
        try
        {
            wantsToPay = await Majik.Core.Decisions.EffectQuestions.AsEntersAsync(
                decisions, controller, ctx.Game, PromptText, _land.Name, ctx.Ct).ConfigureAwait(false);
        }
        catch when (!ctx.IsAwaitedEntry)
        {
            // Defensive: any agent fault → fall back to tapped, no payment.
            return intent with { EntersTapped = true };
        }

        if (wantsToPay && ctx.EntryBatch is { } batch)
        {
            batch.ReserveLife(controller, Life);
            return intent;
        }
        return ApplyDecision(intent, controller, wantsToPay);
    }

    private string PromptText => $"Pay {Life} life for {_land.Name} to enter untapped?";

    /// <summary>
    /// Rule 118.8. Apply the controller's choice. On YES debit the stated
    /// life (<see cref="Primitives.Fx.PayLife"/>)
    /// and enter untapped; on NO enter tapped, no payment.
    /// </summary>
    private ZoneMoveIntent ApplyDecision(
        ZoneMoveIntent intent, Player controller, bool wantsToPay)
    {
        if (!wantsToPay)
        {
            return intent with { EntersTapped = true };
        }

        Majik.Core.Primitives.Fx.PayLife(controller, Life);

        // Paying only avoids this land's own "enters tapped": an effect that
        // puts it onto the battlefield tapped, or another replacement, stands.
        return intent;
    }
}
