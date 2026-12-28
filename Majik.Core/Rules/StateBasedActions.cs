using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Rules.Sba;
using Majik.Core.Rules.Sba.Checks;
using Majik.Core.Services;

namespace Majik.Core.Rules;

/// <summary>
/// Coordinator for state-based actions (CR 704).
///
/// Runs a registered list of <see cref="IStateBasedActionCheck"/> in a
/// fixed-point loop (CR 704.4) until a pass produces no changes. The
/// check set defaults to the standard rule-704.5 ordering; callers may
/// supply a custom list for tests or to insert format-specific checks.
/// After SBAs settle, state-change triggers are evaluated (CR 603.2c).
/// </summary>
public class StateBasedActions
{
    private readonly IEventBus? _eventBus;
    private readonly ZoneService? _zoneService;
    private readonly TriggerManager? _triggerManager;
    private readonly ReplacementBus? _replacements;
    private readonly IReadOnlyList<IStateBasedActionCheck> _checks;

    /// <summary>The check list active for this coordinator (read-only).</summary>
    public IReadOnlyList<IStateBasedActionCheck> Checks => _checks;

    public StateBasedActions(
        IEventBus? eventBus = null,
        ZoneService? zoneService = null,
        TriggerManager? triggerManager = null,
        ReplacementBus? replacements = null,
        IEnumerable<IStateBasedActionCheck>? checks = null)
    {
        _eventBus = eventBus;
        _zoneService = zoneService;
        _triggerManager = triggerManager;
        _replacements = replacements;
        _checks = (checks ?? DefaultChecks()).ToList();
    }

    /// <summary>
    /// The standard CR 704.5 ordering used when no custom list is passed.
    /// Discovery only collects proposals. Every rule reads the same board (CR 704.3).
    /// </summary>
    public static IEnumerable<IStateBasedActionCheck> DefaultChecks()
    {
        yield return new PlayerLifeCheck();
        yield return new CommanderDamageCheck();
        // CR 704.6d — a commander put into a graveyard or exile by an earlier
        // check of this loop is its owner's to move at the next one.
        yield return new CommanderReturnCheck();
        yield return new CounterCancellationCheck();
        yield return new TokensCeaseToExistCheck();
        yield return new AttachmentLegalityCheck();
        yield return new RoleCheck();
        yield return new BattleDestroyedCheck();
        yield return new SagaSacrificedCheck();
        yield return new DungeonCompletedCheck();
        yield return new SpellWithNoCardCheck();
        yield return new CreatureDeathCheck();
        yield return new PlaneswalkerDeathCheck();
        // CR 704.5j covers legendary planeswalkers too: the planeswalker
        // uniqueness rule is no longer part of the rules.
        yield return new LegendRuleCheck();
        yield return new StartYourEnginesCheck();
    }

    /// <summary>
    /// Run the SBA loop until quiescent (CR 704.4), then evaluate
    /// state-change triggers (CR 603.2c). Returns true when at least one
    /// state-based action was performed (CR 514.3a reads this at cleanup).
    /// </summary>
    /// <para>CR 704.3 - each pass looks at the battlefield as it is when the pass starts, so
    /// this reads it itself: no caller hands in the cards to check.</para>
    public async ValueTask<bool> CheckStateBasedActionsAsync(IEnumerable<Player> players, CancellationToken ct = default)
    {
        if (players == null) return false;

        // CR 104.3a — a player may concede at any time; one who did since the
        // last check leaves the game now, before anything is checked. Not a
        // state-based action (CR 800.4a): it is only taken up here, between
        // two game actions.
        var seated = players.ToList();
        Game.Game? played = null;
        foreach (var game in seated.Select(p => p.Game).Distinct())
        {
            if (game is null) continue;
            played = game;
            await game.TakeUpConcessionsAsync(Game.DepartureBoundary.StateCheck, ct).ConfigureAwait(false);
            if (!IsOver(game)) Keywords.DayboundNightbound.Reconcile(game);
        }

        if (IsOver(played)) return false;
        if (_triggerManager is not null)
            await _triggerManager.SettleReturnsAsync("a pass of state-based actions", ct).ConfigureAwait(false);

        var performed = false;
        SbaContext? ctx = null;
        List<SbaPass.Answer>? earlierAnswers = null;
        while (true)
        {
            // CR 506.4: reconcile combat before discovering actions in the new position.
            played?.Combat?.ReconcileCombatants();
            var active = ApnapOrdering.ActiveAmong(seated);
            var playerList = ApnapOrdering.Players(seated, active);
            var cards = new List<ICard>();
            foreach (var player in seated) cards.AddRange(player.Zones.Battlefield.CardsView);
            var ordered = ReferenceEquals(playerList, seated)
                ? cards : ApnapOrdering.By(cards, static c => c.Controller, seated, active);
            if (ctx is null)
                ctx = new SbaContext(playerList, ordered, _eventBus, _zoneService, _triggerManager, _replacements);
            else ctx.Reset(playerList, ordered);

            foreach (var check in _checks) check.Find(ctx);
            var result = SbaPass.Result.Quiet;
            if (ctx.Actions is { Count: > 0 })
            {
                var pass = new SbaPass(ctx, earlierAnswers);
                result = await pass.ResolveAsync(ct).ConfigureAwait(false);
                earlierAnswers = result == SbaPass.Result.Rediscover ? pass.Answers : null;
            }
            performed |= result == SbaPass.Result.Performed;
            if (IsOver(played)) return performed;
            if (_triggerManager is not null)
                await _triggerManager.DrainReturnsAsync(ct: ct).ConfigureAwait(false);
            if (result == SbaPass.Result.Quiet) break;
        }

        _triggerManager?.EvaluateStateChangeTriggers();
        return performed;
    }

    private static bool IsOver(Game.Game? game)
    {
        if (game is null || !game.HasDepartures) return false;
        var alive = 0;
        foreach (var player in game.Players)
            if (!player.HasLost && ++alive == 2) return false;
        return true;
    }
}
