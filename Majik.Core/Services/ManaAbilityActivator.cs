using Majik.Core.Abilities;
using Majik.Core.Domain.Exceptions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;

namespace Majik.Core.Services;

/// <summary>
/// Service for activating mana abilities.
/// Mana abilities don't use the stack and can be activated during mana payment (Rule 605).
/// </summary>
public class ManaAbilityActivator
{
    private readonly IEventBus? _eventBus;
    private readonly TriggerManager? _triggers;

    public ManaAbilityActivator(IEventBus? eventBus = null) : this(eventBus, null) { }

    internal ManaAbilityActivator(IEventBus? eventBus, TriggerManager? triggers)
    {
        _eventBus = eventBus;
        _triggers = triggers;
    }

    /// <summary>
    /// Activate a mana ability and add the generated mana to the player's mana pool.
    /// </summary>
    public ManaCost ActivateManaAbility(IManaAbility ability, Player player)
    {
        Validate(ability, player);
        // Nothing was added to a player who left while the activation asked them something.
        if (ProduceBase(ability, player, _eventBus, _triggers) is not { } made) return ManaCost.Zero;
        TriggeredMana.ResolveNow(made.Firings);
        return made.Mana;
    }

    /// <returns>The mana made, or null if the activation was refused or the player left before
    /// the mana was added (<see cref="ProduceAsync"/>).</returns>
    internal async ValueTask<ManaCost?> ActivateManaAbilityAsync(IManaAbility ability, Player player,
        GameContext? view = null, CancellationToken ct = default)
    {
        if (player.HasLost || !Allows(ability, player)) return null;
        return await ProduceAsync(ability, player, _eventBus, view: view, ct: ct).ConfigureAwait(false);
    }

    private static void Validate(IManaAbility ability, Player player)
    {
        if (ability == null)
        {
            throw new ArgumentNullException(nameof(ability));
        }

        if (player == null)
        {
            throw new ArgumentNullException(nameof(player));
        }

        // CR 602.2, 605.3a, 113.6 — who may activate it, from where, and that its source still has it.
        if (ActivationPermission.WhyNot(ability, player) is { } refused)
        {
            throw new InvalidPlayerActionException(refused);
        }

        if (!ability.CanActivate())
        {
            throw new InvalidPlayerActionException("Cannot activate mana ability");
        }
    }

    /// <summary>
    /// CR 605 — the one place a mana ability produces mana, for a player's own
    /// activation (above) and for a payment that taps the source
    /// (ManaPaymentResolver): activate it (tap / pay its cost), add exactly
    /// the mana it produced to <paramref name="player"/>'s pool, then publish
    /// <see cref="ManaAbilityActivatedEvent"/> carrying that mana.
    /// <para>CR 106.3, 106.6 — each unit added carries its source (the
    /// ability's), the ability's spend restriction (Ancient Ziggurat: "spend
    /// this mana only to cast a creature spell") and its rider (Arena of
    /// Glory's exert haste), however the ability was activated
    /// (<see cref="UnitsOf"/>).</para>
    /// <para>The event is the only bus-visible signal of a mana ability (it
    /// doesn't use the stack, CR 605.3): "whenever a player taps X for mana"
    /// ordinary triggers such as Manabarbs key on it.</para>
    /// <para>CR 104.3a, 605.3b, 800.4a — the activation can ask questions (the order of the replacements
    /// of its cost, its damage or its mana; a triggered mana ability's choice), and a player may concede
    /// at any of them. Once <paramref name="player"/> has left the game nothing more is added for them.
    /// When they left before their mana was added, the result is null, so the payment or the action it
    /// was part of is interrupted as any other of a departed player is (CR 734.1). A triggered mana
    /// ability's choice comes after that; <see cref="TriggeredMana"/> skips a departed recipient and the
    /// payment sees the departure.</para>
    /// </summary>
    internal static async ValueTask<ManaCost?> ProduceAsync(IManaAbility ability, Player player, IEventBus? eventBus,
        IReadOnlyList<ManaSelection>? selections = null, GameContext? view = null, CancellationToken ct = default,
        Action? retain = null, IReadOnlyList<ManaUnit>? activationPayment = null)
    {
        var choices = selections is null ? null : new Queue<ManaSelection>(selections);
        var (source, snowOutsideBattlefield) = SourceBeforeCosts(ability);
        using var libraryTopSight = player.Game?.BeginLibraryTopManaActivation() ?? default;
        try
        {
            var produced = ability.ActivateWithPayment(activationPayment);
            if (Payments.ManaPaymentState.BaseAbility(ability) is ManaAbility { DrawsAfterCosts: > 0 } draw)
            {
                var resolution = ResolutionContext.For(player, null, view, chosenTargets: null, ct);
                await Fx.DrawCardsAsync(player, draw.DrawsAfterCosts, resolution).ConfigureAwait(false);
            }
            if (player.Game is { } game)
            {
                await game.Services.Triggers.DrainReturnsAsync(ct: ct).ConfigureAwait(false);
                await game.TakeUpConcessionsAsync(DepartureBoundary.Mana, ct).ConfigureAwait(false);
            }
            if (Deposit(ability, player, eventBus, null, choices, source, snowOutsideBattlefield, produced,
                libraryTopSight) is not { } made) return null;
            await TriggeredMana.ResolveAsync(made.Firings, choices, view, ct, player, retain).ConfigureAwait(false);
            return made.Mana;
        }
        catch (ManaActivationRefused) { return null; }
        // The proposal dispatchers treat InvalidOperationException as a reversible action.
        // A failure inside a replacement, departure, replay or trigger is an engine fault.
        catch (Exception ex) when (ex is (InvalidOperationException or InvalidPlayerActionException)
            and not Players.Agents.CastCancelledException)
        {
            throw new InvalidGameStateException("Mana production failed.", ex);
        }
    }

    private static (ManaCost Mana, IReadOnlyList<ManaFiring> Firings)? ProduceBase(
        IManaAbility ability, Player player, IEventBus? eventBus, TriggerManager? triggers = null,
        Queue<ManaSelection>? choices = null)
    {
        // A sacrifice cost moves the source to a new zone object. The unit
        // belongs to the object whose ability was activated (CR 106.3, 400.7).
        var (source, snowOutsideBattlefield) = SourceBeforeCosts(ability);
        using var libraryTopSight = player.Game?.BeginLibraryTopManaActivation() ?? default;
        return Deposit(ability, player, eventBus, triggers, choices, source, snowOutsideBattlefield,
            ability.Activate(), libraryTopSight);
    }

    // Retain the characteristics of an ability's card in hand or graveyard
    // when its cost moves it. A battlefield permanent is read after paying its
    // cost, using its departure snapshot if it left (CR 113.7a, 608.2h).
    private static (Cards.ObjectRef Source, bool? SnowOutsideBattlefield) SourceBeforeCosts(IManaAbility ability) =>
        (ManaUnit.SourceOf(ability), ability.Source is Cards.Permanent { IsPresentOnBattlefield: true }
            ? null : ManaUnit.IsSnowSource(ability));

    /// <summary>Adds what <paramref name="produced"/> became to the pool; null, with nothing added,
    /// when <paramref name="player"/> has left the game (CR 800.4a).</summary>
    private static (ManaCost Mana, IReadOnlyList<ManaFiring> Firings)? Deposit(
        IManaAbility ability, Player player, IEventBus? eventBus, TriggerManager? triggers,
        Queue<ManaSelection>? choices, Cards.ObjectRef source, bool? snowOutsideBattlefield, ManaCost produced,
        LibraryTopProposalVisibility.Scope libraryTopSight)
    {
        if (player.HasLost) return null;
        var mana = Effects.DampingSphereCappedManaAbility.ApplyReplacement(ability, produced);
        var orders = ManaEventGraph.Outcomes(player, ability.Source, mana);
        var order = ManaEventGraph.ChooseOrder(player, orders, choices, source, false);
        if (player.HasLost) return null;
        mana = ManaEventGraph.Commit(player, ability.Source, orders[order]);
        // Read after the cost: a source that left is read as it last existed (CR 608.2h).
        player.DepositMana(mana, source, DurationOf(ability), ability.SpendRestriction, ability.Rider,
            snowOutsideBattlefield ?? ManaUnit.IsSnowSource(ability.Source, player.Game, source),
            ManaUnit.IsTreasureSource(ability.Source, source), ability.Source);
        libraryTopSight.Dispose();
        var firings = TriggeredMana.ForProduction(ability, player, mana, triggers, source);
        eventBus?.Publish(new ManaAbilityActivatedEvent(ability, player, mana));
        return (mana, firings);
    }

    /// <summary>The units <paramref name="ability"/> added when it produced
    /// <paramref name="produced"/> (<see cref="ProduceAsync"/>): what a reversed
    /// activation takes back (CR 734.1).</summary>
    internal static IReadOnlyList<Majik.Core.Mana.ManaUnit> UnitsOf(IManaAbility ability, ManaCost produced)
    {
        return ManaUnit.Of(produced, ManaUnit.SourceOf(ability), DurationOf(ability), SpendRestriction.ForAbilityOutput(ability),
            ability.Rider, ManaUnit.IsSnowSource(ability), ManaUnit.IsTreasureSource(ability));
    }

    private static ManaDuration DurationOf(IManaAbility ability) =>
        (Payments.ManaPaymentState.BaseAbility(ability) as ManaAbility)?.Lasts ?? ManaDuration.Step;

    /// <summary>
    /// Check if a mana ability can be activated.
    /// </summary>
    public bool CanActivateManaAbility(IManaAbility ability, Player player)
    {
        return ability != null && player != null && Allows(ability, player);
    }

    /// <summary>
    /// CR 605.3a — whether <paramref name="player"/> may activate <paramref name="ability"/> now: the permission
    /// to begin (<see cref="ActivationPermission.WhyNot(IManaAbility, Player)"/>), then its own gates. The one
    /// answer for a submitted action and for the offer, which asks it through the dry run.
    /// </summary>
    internal static bool Allows(IManaAbility ability, Player player) =>
        ActivationPermission.WhyNot(ability, player) is null && ability.CanActivate();
}
