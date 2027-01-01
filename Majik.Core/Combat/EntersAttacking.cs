using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;

namespace Majik.Core.Combat;

/// <summary>
/// #4431 — the one way a permanent is put onto the battlefield attacking (CR
/// 508.4) or blocking (CR 509.4). Every card that says so goes through here:
/// the creature joins the game's own combat
/// (<see cref="CombatState"/>, which <see cref="CombatFlow"/> reads for
/// blocks and damage), so it can be blocked, deals combat damage and is an
/// attacking creature for other abilities.
/// <list type="bullet">
/// <item>It was never declared: no <see cref="CreatureAttacksEvent"/>, and
/// attack restrictions, requirements and costs do not apply (CR 508.4, 508.4c).</item>
/// <item>Its controller chooses what it attacks unless the effect names a defender
/// (CR 508.4). The effect can also limit the legal options (CR 702.116a).</item>
/// <item>"Tapped" is a status it enters with, not a tap (CR 110.5b). A card
/// that says only "attacking" (Brimaz) leaves it untapped.</item>
/// <item>With no combat, under a player who is not attacking, or against a
/// defender that is gone, it enters but is not attacking (CR 506.3b, 508.4a-b).</item>
/// <item>It leaves combat with everything else (CR 506.4, 511.3).</item>
/// </list>
/// </summary>
public static class EntersAttacking
{
    /// <summary>Create <paramref name="count"/> tokens under
    /// <paramref name="controller"/> that are attacking (CR 111.1, 508.4).
    /// Token-creation replacements apply, and every token made attacks.</summary>
    /// <param name="against">"… attacking that player or a planeswalker they
    /// control": the controller chooses among that player's only.</param>
    public static ValueTask<IReadOnlyList<Creature>> CreateTokensAsync(
        ResolutionContext ctx,
        Player controller,
        TokenFactory.TokenSpec spec,
        int count = 1,
        bool tapped = true,
        Player? against = null) => CreateTokenBatchAsync<Creature>(ctx, controller, spec, count, tapped, against,
            static committed => [.. committed.Where(entry => entry.Card.TokenDefinition is { IsCreature: true })
                .Select(entry => (Creature)entry.Card)]);

    internal static ValueTask<IReadOnlyList<TokenFactory.TokenEntrant>> CreateTokenEntrantsAsync(
        ResolutionContext ctx, Player controller, TokenFactory.TokenSpec spec, int count, bool tapped = true, Player? against = null) =>
        CreateTokenBatchAsync<TokenFactory.TokenEntrant>(ctx, controller, spec, count, tapped, against, static committed => committed);

    private static async ValueTask<IReadOnlyList<T>> CreateTokenBatchAsync<T>(ResolutionContext ctx, Player controller,
        TokenFactory.TokenSpec spec, int count, bool tapped, Player? against,
        Func<IReadOnlyList<TokenFactory.TokenEntrant>, IReadOnlyList<T>> collect)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(spec);

        var entries = await TokenFactory.PrepareNewEntriesAsync(spec, controller, count, ctx).ConfigureAwait(false);
        if (entries.Length == 0) return [];
        var zones = ResolvingGame.Zones(ctx, ZoneServiceRegistry.Get(entries[0].Controller))
            ?? Game.GameBuilder.BuildDetached().Services.Zones;
        var committed = await PutBatchAsync(ctx, zones, entries, tapped, against, originalOpponents: null).ConfigureAwait(false);
        return committed.Count == 0 ? [] : collect(committed);
    }

    /// <summary>CR 702.116a. Each accepted opponent's token creation is replaced for that
    /// opponent, then all the resulting copies from this firing enter together.</summary>
    internal static async ValueTask CreateMyriadCopiesAsync(ResolutionContext ctx, CombatState combat,
        Permanent source, Player controller, IReadOnlySet<Player> opponents)
    {
        if (controller.HasLost) return;
        var zones = combat.Game.Services.Zones;
        var copied = CopyEffects.CopiableValuesOf(source, sourceObject: ctx.SourceObject);
        var prepared = new List<TokenFactory.PreparedCopy>();
        var entries = new List<ZoneService.NewEntry>();
        var originalOpponents = new Dictionary<ICard, Player>();
        try
        {
            foreach (var opponent in ApnapOrdering.Players(combat.Game.Players, controller))
            {
                if (!opponents.Contains(opponent) || opponent.HasLost) continue;
                var group = await TokenFactory.PrepareCopiesAsync(copied, controller, 1, zones, ctx).ConfigureAwait(false);
                prepared.AddRange(group);
                foreach (var copy in group)
                {
                    entries.Add(new(copy.Token, copy.Controller));
                    originalOpponents.Add(copy.Token, opponent);
                }
            }

            var committed = await PutBatchAsync(ctx, zones, entries, tapped: true, against: null, originalOpponents)
                .ConfigureAwait(false);
            if (committed.Count > 0)
                ExileAtEndOfCombat(ctx, source, controller, TokenFactory.AboutEntrants(committed));
        }
        finally
        {
            foreach (var copy in prepared) copy.Dispose();
        }
    }

    // CR 508.4, 603.6a. Ask for the replacement-adjusted entries, then attach their attacks
    // once the whole battlefield is in place and before any arrival is announced.
    private static async ValueTask<IReadOnlyList<TokenFactory.TokenEntrant>> PutBatchAsync(ResolutionContext ctx, ZoneService zones,
        IReadOnlyList<ZoneService.NewEntry> entries, bool tapped, Player? against, Dictionary<ICard, Player>? originalOpponents)
    {
        if (entries.Count == 0) return [];
        var members = entries.Select(entry => entry.Object).ToHashSet();
        var choices = new Dictionary<Permanent, (CombatState Combat, EntryDestination Destination)>();
        var pendingDamage = new Dictionary<object, int>();
        var committed = new List<TokenFactory.TokenEntrant>();
        var validator = new CombatValidator();
        await zones.PutNewObjectsOntoBattlefieldAsync(entries, ctx, tapped, auraEntry: null,
            onSettledEntry: (entrant, reference) =>
            {
                committed.Add(new(entrant, reference));
                if (TrackedObject.StillNames(entrant, reference)
                    && CurrentCharacteristics.HasType(entrant, CardType.Creature)
                    && choices.TryGetValue(entrant, out var chosen)
                    && ReferenceEquals(CombatStatus.Of(entrant), chosen.Combat) && CanJoin(entrant, chosen.Combat)
                    && DestinationOf(chosen.Combat, chosen.Destination.Choice, validator) == chosen.Destination)
                    chosen.Combat.PutAttacking(entrant, chosen.Destination.Target);
            },
            chooseEntry: async ready =>
            {
                choices.Clear();
                pendingDamage.Clear();
                foreach (var (card, controller) in ready)
                {
                    if (card is not Permanent entrant || !members.Contains(card) || !CurrentCharacteristics.HasType(entrant, CardType.Creature)
                        || CombatStatus.Of(controller) is not { } combat || combat.AttackingPlayerId != controller.Id
                        || !MayEnter(card)) continue;
                    var only = originalOpponents?.GetValueOrDefault(card) ?? against;
                    var chosen = await ChooseEntryDefenderAsync(ctx, combat, controller, entrant, only, pendingDamage)
                        .ConfigureAwait(false);
                    if (chosen is not { } destination || !MayEnter(card)
                        || DestinationOf(combat, destination.Choice, validator) != destination) continue;
                    choices.Add(entrant, (combat, destination));
                    pendingDamage[destination.Choice] = pendingDamage.GetValueOrDefault(destination.Choice)
                        + OpponentThreat.AttackDamage(entrant);
                }
            },
            entryAllowed: originalOpponents is null ? null : MayEnter).ConfigureAwait(false);
        return committed;

        bool MayEnter(ICard card) => originalOpponents?.GetValueOrDefault(card)?.HasLost != true;
    }

    private static async ValueTask<EntryDestination?> ChooseEntryDefenderAsync(ResolutionContext ctx, CombatState combat,
        Player controller, Permanent entrant, Player? against, IReadOnlyDictionary<object, int> pendingDamage)
    {
        var offered = Offer();
        if (offered.Count == 0) return null;
        if (offered.Count == 1 || ctx.DecisionsOf(controller) is not { } decisions) return offered.Values.First();
        var question = DeclarativeChoice.Of(controller, ctx.Game?.AsSeenBy(controller), Request());
        var chosen = await decisions.Ask(question with
        {
            Context = ctx.ForObject(question.Context),
            RebuildAfterDeparture = original =>
            {
                offered = Offer();
                return offered.Count > 0 ? (DeclarativeChoice)original with { Request = Request() } : null;
            },
        }, ctx.Ct).ConfigureAwait(false);
        return chosen is [var to] && offered.TryGetValue(to, out var target) ? target : null;

        ChoiceRequest Request() => new(ChoiceKind.PickOne, $"{entrant.Name} enters attacking: choose what it attacks",
            Min: 1, Max: 1, Candidates: offered.Keys.ToArray()) { AttackEntry = new(entrant, pendingDamage) };

        Dictionary<object, EntryDestination> Offer()
        {
            var options = new Dictionary<object, EntryDestination>(ReferenceEqualityComparer.Instance);
            if (controller.HasLost || !ReferenceEquals(CombatStatus.Of(controller), combat) || against?.HasLost == true)
                return options;
            var validator = new CombatValidator();
            var players = against is null ? combat.Game.Players : (IReadOnlyList<Player>)[against];
            foreach (var option in CombatDeclarationRules.LegalDefenders(controller, players, includeBattles: against is null))
                if (DestinationOf(combat, option, validator) is { } destination) options.Add(option, destination);
            return options;
        }
    }

    private static EntryDestination? DestinationOf(CombatState combat, object choice, CombatValidator validator)
    {
        var attacker = combat.AttackingPlayer;
        if (DefendingPlayerOf(choice) is not { } defender || !combat.Game.AreOpponents(attacker.Id, defender.Id)
            || !validator.CanAttackPlayer(defender, attacker)) return null;
        if (choice is Permanent permanent && (!permanent.IsPresentOnBattlefield
            || !permanent.IsBattle && !validator.CanAttackPlaneswalker(permanent, attacker))) return null;
        return AttackTarget.From(choice) is { } target ? new(choice, target) : null;
    }

    /// <summary>CR 508.4. Move an existing object through the awaited entry pipeline and join
    /// combat at commitment, before entry observers read the creature's state.</summary>
    internal static async ValueTask PutAsync(ResolutionContext ctx, Permanent card, ZoneType from,
        Player controller, bool tapped = true, object? defender = null)
    {
        var origin = card.Ref;
        var zones = ResolvingGame.Zones(ctx, ZoneServiceRegistry.Get(controller));
        if (zones is null || from == ZoneType.Battlefield || !CanMove()) return;

        Action<Permanent, ObjectRef>? onEntry = null;
        if (CombatStatus.Of(controller) is { } combat && combat.AttackingPlayerId == controller.Id)
        {
            var validator = new CombatValidator();
            var chosen = defender is null ? await ChooseAsync().ConfigureAwait(false) : DestinationOf(defender);
            if (chosen is { } destination)
                onEntry = (entrant, reference) =>
                {
                    if (TrackedObject.StillNames(entrant, reference)
                        && ReferenceEquals(CombatStatus.Of(entrant), combat) && CanJoin(entrant, combat)
                        && DestinationOf(destination.Choice) == destination)
                        combat.PutAttacking(entrant, destination.Target);
                };

            async ValueTask<EntryDestination?> ChooseAsync()
            {
                while (CanMove() && ReferenceEquals(CombatStatus.Of(controller), combat))
                {
                    var offered = new Dictionary<object, EntryDestination>(ReferenceEqualityComparer.Instance);
                    foreach (var candidate in CombatDeclarationRules.LegalDefenders(controller, combat.Game.Players))
                        if (DestinationOf(candidate) is { } target) offered.Add(candidate, target);
                    if (offered.Count == 0) return null;

                    // Only the deciding player needs the context for an entry from a private zone.
                    var choice = await ChooseDefenderAsync(ctx, controller, "The entering creature", offered.Keys.ToArray())
                        .ConfigureAwait(false);
                    if (offered.TryGetValue(choice, out var held) && DestinationOf(choice) == held) return held;
                }
                return null;
            }

            EntryDestination? DestinationOf(object choice) => EntersAttacking.DestinationOf(combat, choice, validator);
        }

        if (CanMove())
            await zones.MoveWithCommittedEntryAsync(card, from, origin, ctx, controller, tapped, onEntry).ConfigureAwait(false);

        bool CanMove() => !controller.HasLost && card.Zone == from && TrackedObject.StillNames(card, origin);
    }

    /// <summary>CR 702.190b, 508.4a–d. The paid attacker fixes the defender of the resolving spell.</summary>
    internal static ValueTask PutAsync(ResolutionContext ctx, ZoneService zones, Spells.Spell spell, AuraEntry? attachment) =>
        zones.MoveResolvedSpellAsync(spell, ZoneType.Battlefield, ctx, attachment, tapped: true,
            onSettledEntry: PaidAttackerEntry(spell));

    internal static Action<Permanent, ObjectRef>? PaidAttackerEntry(Spells.Spell spell) =>
        spell.Program?.Alternative.SneakTarget is { } fixedTarget
            ? (entrant, reference) =>
            {
                if (!TrackedObject.StillNames(entrant, reference) || CombatStatus.Of(entrant) is not { } combat
                    || !CanJoin(entrant, combat)) return;

                // CR 508.4c. Only the defending side and the target's current object and type matter here.
                var target = fixedTarget.Permanent is { } permanent
                    ? (object?)combat.Game.TryGet(permanent)
                    : combat.Game.Players.FirstOrDefault(player => player.Id == fixedTarget.DefendingPlayer);
                if (target is null || EntersAttacking.DefendingPlayerOf(target) is not { HasLost: false } defender
                    || !combat.Game.AreOpponents(entrant.Controller!.Id, defender.Id)
                    || target is Permanent p && !(fixedTarget.IsBattle ? p.IsBattle
                        : CurrentCharacteristics.HasType(p, CardType.Planeswalker))) return;
                if (AttackTarget.From(target) is { } attack) combat.PutAttacking(entrant, attack);
            }
            : null;

    // The answer for one pending entrant, with its target identity held through commitment.
    private readonly record struct EntryDestination(object Choice, AttackTarget Target);

    /// <summary>Put a card onto the battlefield attacking: a return from a
    /// graveyard (Phoenix Chick) or ninjutsu (CR 702.49c).
    /// <paramref name="move"/> performs the zone change.</summary>
    /// <param name="defender">The player or planeswalker the effect says it
    /// attacks; null leaves the choice to its controller.</param>
    public static async ValueTask PutAsync(
        ResolutionContext ctx,
        Permanent permanent,
        Action move,
        bool tapped = true,
        object? defender = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(permanent);
        ArgumentNullException.ThrowIfNull(move);

        if (tapped) ZoneService.MoveEnteringTapped(permanent, move);
        else move();
        if (!permanent.IsPresentOnBattlefield) return;
        await JoinAsync(ctx, permanent, against: null, defender).ConfigureAwait(false);
    }

    /// <summary>CR 509.4 — <paramref name="blocker"/>, just put onto the
    /// battlefield, is blocking <paramref name="attacker"/>. It was never
    /// declared as a blocker. The attacker can still become blocked by it (CR 509.3d).</summary>
    public static void Block(Permanent blocker, Permanent attacker)
    {
        ArgumentNullException.ThrowIfNull(blocker);
        ArgumentNullException.ThrowIfNull(attacker);

        // CR 506.3a, 506.3e — only a creature, blocking a creature that is
        // still attacking its controller, a planeswalker they control or a
        // battle they protect.
        if (CombatStatus.Of(blocker) is not { } combat
            || !blocker.IsPresentOnBattlefield
            || blocker.IsBattle || !blocker.IsEffectivelyCreature()
            || !combat.IsAttacking(attacker)
            || !ReferenceEquals(combat.DefendingPlayerOf(attacker), blocker.Controller))
        {
            return;
        }
        combat.PutBlocking(blocker, attacker);
    }

    /// <summary>"Exile that token at end of combat" (CR 511.2, 603.7).</summary>
    /// <param name="built">The trigger manager the card was built with, for a
    /// resolution outside a game (<see cref="ResolvingGame"/>).</param>
    public static void ExileAtEndOfCombat(
        ResolutionContext ctx,
        ICard source,
        Player controller,
        IReadOnlyList<Creature> tokens,
        TriggerManager? built = null)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        if (tokens.Count > 0) ExileAtEndOfCombat(ctx, source, controller, About.Objects(tokens), built);
    }

    private static void ExileAtEndOfCombat(ResolutionContext ctx, ICard source, Player controller, About created,
        TriggerManager? built = null)
    {
        if (ResolvingGame.Triggers(ctx, built) is { } triggers)
            EndOfCombat.Exile(ctx, source, controller, triggers, created);
    }

    private static async ValueTask JoinAsync(
        ResolutionContext ctx, Permanent permanent, Player? against, object? defender)
    {
        // CR 506.3a-b — only a creature, and only an attacking player's.
        if (CombatStatus.Of(permanent) is not { } combat || !CanJoin(permanent, combat)) return;
        var attackingPlayer = combat.AttackingPlayer;

        // CR 508.4, 802.2a — any player the attacking player could attack, or
        // a planeswalker of theirs; the first in turn order is the default
        // answer.
        var legal = CombatDeclarationRules.LegalDefenders(attackingPlayer, combat.Game.Players)
            .Where(d => against is null || ReferenceEquals(DefendingPlayerOf(d), against))
            .ToList();
        if (defender is not null)
        {
            // CR 508.4a-b — the named defender is gone: not attacking.
            if (!legal.Contains(defender)) return;
        }
        else if (legal.Count > 0)
        {
            defender = await ChooseDefenderAsync(ctx, attackingPlayer, permanent.Name, legal)
                .ConfigureAwait(false);
        }
        if (AttackTarget.From(defender) is not { } target) return;
        combat.PutAttacking(permanent, target);
    }

    private static bool CanJoin(Permanent permanent, CombatState combat) =>
        permanent.IsPresentOnBattlefield && !permanent.IsBattle && permanent.IsEffectivelyCreature()
        && permanent.Controller?.Id == combat.AttackingPlayerId;

    private static Player? DefendingPlayerOf(object defender) =>
        CreatureAttacksEvent.DefendingPlayerOf(defender);

    private static async ValueTask<object> ChooseDefenderAsync(
        ResolutionContext ctx, Player controller, string entrant, IReadOnlyList<object> legal)
    {
        if (legal.Count == 1 || ctx.DecisionsOf(controller) is not { } decisions) return legal[0];
        var chosen = await decisions.Ask(
            Majik.Core.Decisions.DeclarativeChoice.Of(
                controller,
                ctx.Game,
                new ChoiceRequest(
                    ChoiceKind.PickOne,
                    $"{entrant} enters attacking: choose what it attacks",
                    Min: 1, Max: 1, Candidates: legal)),
            ctx.Ct).ConfigureAwait(false);
        return chosen[0];
    }
}
