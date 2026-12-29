using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Primitives;

/// <summary>
/// Shared effects-primitive facade. One canonical entry point for the
/// verbs that show up in instant / sorcery / ability resolve bodies —
/// re-exporting the existing helpers (<see cref="OracleSpellBinder"/>,
/// <see cref="MillAction"/>, <see cref="ScryAction"/>,
/// <see cref="SurveilAction"/>, <see cref="TokenFactory"/>,
/// <see cref="ZoneService"/>, <see cref="Player"/> verbs,
/// <see cref="CounterCollection"/>) plus a small number of new
/// primitives (<see cref="Cards.DrawCards"/>, <see cref="Hand.DiscardN"/>,
/// <see cref="Library.LookAtTopN"/>) that didn't have a single canonical
/// home.
///
/// The audit (<c>docs/EFFECTS_AUDIT.md</c>) shows the verb fan-out across
/// the 288 named factories is already mostly absorbed by existing
/// helpers — the leverage here is consolidating the import surface so a
/// new factory can write <c>Fx.DealDamage(target, 3)</c> instead of
/// hunting through six namespaces.
///
/// Class named <see cref="Fx"/> (not <c>Effects</c>) deliberately: the
/// <c>Majik.Core.Effects</c> namespace already exists as a sibling of
/// <c>Majik.Core.CardData</c>, so an unqualified <c>Effects</c>
/// identifier inside a factory file resolves to that namespace first
/// (C# name lookup walks enclosing namespaces before <c>using</c>
/// directives) and shadows the class. <see cref="Fx"/> sidesteps the
/// collision entirely.
///
/// All entry points are static and free of hidden state. Effects that
/// need event-bus / zone-service / replacement-bus plumbing accept those
/// as optional parameters — when omitted the operation falls back to the
/// raw-zone path the existing helpers already use.
/// </summary>
public static class Fx
{
    // ------------------------------------------------------------------
    // Damage (CR 119 / 120) — re-exports OracleSpellBinder.DealDamage
    // and SearingBlazeFactory.DealDamageWithPlaneswalker so callers no
    // longer have to know about the Searing Blaze hop for the
    // planeswalker case.
    // ------------------------------------------------------------------

    /// <summary>
    /// CR 119 / 120 — deal <paramref name="amount"/> damage to
    /// <paramref name="target"/> (a creature, planeswalker or player) through
    /// the one damage funnel (#3991): the source is the spell or ability
    /// resolving now, the game's replacement bus applies once, and lifelink,
    /// deathtouch, wither and infect are read from the source.
    /// </summary>
    public static void DealDamage(object target, int amount)
    {
        if (amount <= 0) return;
        DamageFunnel.Deal(target, amount);
    }

    /// <summary>As <see cref="DealDamage(object,int)"/>; "any target" resolution
    /// (player, creature or planeswalker: Lightning Bolt, Searing Blaze).</summary>
    public static void DealDamageAny(object target, int amount)
    {
        if (amount <= 0) return;
        DamageFunnel.Deal(target, amount);
    }

    /// <summary>
    /// As <see cref="DealDamageAny(object,int)"/> with an explicit
    /// <paramref name="source"/> (CR 120.1): the creature that deals the
    /// damage when it is not the resolving object's own source. A null source
    /// is the resolving object's source.
    /// </summary>
    public static void DealDamageAny(object target, int amount, Permanent? source)
    {
        if (amount <= 0) return;
        DamageFunnel.Deal(target, amount, source);
    }

    /// <summary>CR 120.1 — <paramref name="source"/> deals
    /// <paramref name="amount"/> damage to <paramref name="target"/>, through
    /// the funnel. Returns the damage dealt.</summary>
    public static int DealDamageFrom(object source, object target, int amount) =>
        amount <= 0 ? 0 : DamageFunnel.Deal(target, amount, source);

    /// <summary>
    /// CR 601.2d / CR 119.4 / CR 306.7 — resolve a "deals N damage divided as
    /// you choose among …" TRIGGERED ability off its live
    /// <see cref="ResolutionContext"/>: deal each chosen target the amount the
    /// controller's agent announced at stack entry
    /// (<see cref="ResolutionContext.DamageDivision"/>), routing
    /// Player / Creature / Planeswalker through <see cref="DealDamageAny(object,int,Creature?)"/>.
    /// <para>
    /// When no division was recorded (the no-agent dispatcher path, or a
    /// single legal target) the printed <paramref name="totalDamage"/> is split
    /// EVENLY over the chosen targets of slot <paramref name="targetSlotIndex"/>
    /// (remainder front-loaded — <see cref="DamageDivisionDefaults.EvenSplit"/>),
    /// preserving the historical pre-prompt behaviour. An announced split is
    /// mapped by its <see cref="Game.DamageAllocation.TargetSlotPosition"/> onto
    /// the live (re-resolved) slot, so a target that became illegal at
    /// resolution (CR 608.2b) is simply skipped without shifting the others'
    /// amounts.
    /// </para>
    /// </summary>
    public static ValueTask DealDividedDamageAnyAsync(
        ResolutionContext rc, int totalDamage, Permanent? source = null, int targetSlotIndex = 0) =>
        DealDividedDamageAsync(rc, source, targetSlotIndex, totalDamage);

    internal static ValueTask DealAnnouncedDividedDamageAsync(ResolutionContext rc, int targetSlotIndex) =>
        DealDividedDamageAsync(rc, source: null, targetSlotIndex, fallbackDamage: null);

    private static async ValueTask DealDividedDamageAsync(
        ResolutionContext rc, Permanent? source, int targetSlotIndex, int? fallbackDamage)
    {
        ArgumentNullException.ThrowIfNull(rc);
        if (fallbackDamage is <= 0) return;

        var slots = rc.ChosenTargets;
        if (targetSlotIndex < 0 || targetSlotIndex >= slots.Count) return;
        var targets = slots[targetSlotIndex];
        if (targets.Count == 0) return;

        var perPosition = new int[targets.Count];
        var announced = rc.DamageDivisionOrEmpty;
        if (announced.Count > 0)
        {
            // CR 601.2d — map the announced split onto each slot position.
            foreach (var alloc in announced)
            {
                if (alloc.TargetSlotPosition >= 0 && alloc.TargetSlotPosition < perPosition.Length)
                {
                    perPosition[alloc.TargetSlotPosition] = alloc.Amount;
                }
            }
        }
        else if (fallbackDamage is int totalDamage)
        {
            // CR 119.4 — no division recorded: degenerate to the even split.
            var even = DamageDivisionDefaults.EvenSplit(totalDamage, targets.Count);
            for (var i = 0; i < perPosition.Length; i++) perPosition[i] = even[i];
        }
        else return;

        // CR 120.4 — the shares are dealt at once. A 0 share is an illegal-at-resolution slot or nothing allotted.
        var damage = new List<DamageToDeal>(targets.Count);
        for (var i = 0; i < targets.Count; i++) damage.Add(new(targets[i], perPosition[i], source));
        await DamageFunnel.DealTogetherAsync(damage, rc).ConfigureAwait(false);
    }

    /// <summary>
    /// CR 701.14 — Fight. <paramref name="a"/> and <paramref name="b"/> each
    /// deal damage equal to their (current) power to the other SIMULTANEOUSLY
    /// (CR 701.14a). This is damage, but NOT combat damage — first strike,
    /// double strike, combat triggers, and trample do not apply — yet
    /// deathtouch (CR 702.2 — any lethal-marking source) and lifelink (CR
    /// 702.15 — any damage a source deals gains its controller that much life)
    /// DO apply, because those key off the damage event, not combat.
    ///
    /// <para>
    /// Both powers are read BEFORE any damage is applied so a creature that
    /// dies (or shrinks) from the exchange still deals its full pre-fight
    /// power (CR 701.14a). Zero/negative power deals no
    /// damage (a creature only deals damage if its power is greater than 0).
    /// Deathtouch from a fighter that deals ≥1 damage marks the other for
    /// destruction (CR 702.2b); the lethal-damage / deathtouch state-based
    /// action that follows is the CALLER's responsibility (mirrors how combat
    /// marks then SBAs run — CR 704).
    /// </para>
    ///
    /// <para>
    /// No-op for a null fighter. Each creature is the source of its own
    /// damage, dealt through <see cref="DamageFunnel"/> (#3991).
    /// </para>
    /// </summary>
    public static void Fight(Permanent? a, Permanent? b)
    {
        if (a is null || b is null) return;
        // CR 701.14b — a creature that left the battlefield or is no longer a
        // creature does not fight, and then neither deals damage.
        if (!CurrentCharacteristics.IsCreatureOnBattlefield(a) || !CurrentCharacteristics.IsCreatureOnBattlefield(b)) return;

        // CR 701.14a — snapshot both powers before any damage applies so the
        // exchange is genuinely simultaneous. #4352 — either fighter may be a
        // land animated into a creature: its power comes from the layers.
        var aPower = a.GetEffectivePower();
        var bPower = b.GetEffectivePower();

        using var change = (a.ActiveEffects ?? b.ActiveEffects)?.ChangeTogether();
        DealFightDamage(a, b, aPower);
        DealFightDamage(b, a, bPower);

        PublishFight(a, b, a.Controller ?? a.Owner);
    }

    /// <summary>A creature object named by the fight instruction (CR 400.7, 701.14b).</summary>
    internal readonly record struct Fighter(Permanent Card, ObjectRef Object)
    {
        public Fighter(Permanent card) : this(card, card.Ref) { }

        public Permanent? Current =>
            TrackedObject.StillNames(Card, Object) && CurrentCharacteristics.IsCreatureOnBattlefield(Card) ? Card : null;
    }

    internal readonly record struct FightPair(Fighter First, Fighter Second);

    /// <summary>CR 701.14, 120.4. Prepare the valid fights together. Each creature's damage uses the
    /// power and source it had before any of the fights dealt damage.</summary>
    internal static async ValueTask<ImmutableArray<ObjectRef>> FightTogetherAsync(IReadOnlyList<FightPair> pairs, ResolutionContext context,
        bool recordFighters = true)
    {
        if (pairs.Count == 0) return [];
        var damage = new List<DamageToDeal>(pairs.Count * 2);
        var fightOfDamage = new List<int>(pairs.Count * 2);
        var fighting = new List<FightPair>(pairs.Count);
        foreach (var pair in pairs)
        {
            var (first, second) = pair;
            if (first.Current is not { } a || second.Current is not { } b) continue;
            fighting.Add(pair);
            var firstPower = a.GetEffectivePower();
            if (ReferenceEquals(a, b))
            {
                // CR 701.14c. A self-fight deals twice its power in one hit.
                if (firstPower > 0) Add(new(a, firstPower * 2, a, first.Object));
                continue;
            }
            var secondPower = b.GetEffectivePower();
            if (firstPower > 0) Add(new(b, firstPower, a, first.Object));
            if (secondPower > 0) Add(new(a, secondPower, b, second.Object));
        }

        if (fighting.Count == 0) return [];

        // CR 701.14b. The two directions and the fight itself depend on the same
        // original pair, even when a replacement redirected or prevented a hit.
        (Permanent? First, Permanent? Second, Player? Controller)[]? fought = null;
        var discarded = new bool[fighting.Count];
        var players = context.Controller?.Game?.Players;
        bool GameContinues() => players is not { Count: > 1 } || players.Count(player => player.IsInGame) >= 2;

        bool Includes(int hit)
        {
            var index = fightOfDamage[hit];
            return fought is { } committed ? committed[index].First is not null
                : ReadFight(index).First is not null;
        }

        (Permanent? First, Permanent? Second, Player? Controller) ReadFight(int index)
        {
            if (discarded[index]) return default;
            var pair = fighting[index];
            if (GameContinues() && pair.First.Current is { } first && pair.Second.Current is { } second)
                return (first, second, first.Controller ?? first.Owner);

            discarded[index] = true;
            return default;
        }

        void Freeze()
        {
            fought = new (Permanent?, Permanent?, Player?)[fighting.Count];
            for (var i = 0; i < fighting.Count; i++)
                fought[i] = ReadFight(i);
        }

        if (damage.Count == 0) Freeze();
        else await DamageFunnel.DealTogetherAsync(damage, context, validity: new(Includes, Freeze)).ConfigureAwait(false);
        // CR 701.14, 704.3. Freeze object identities before the caller runs state-based actions.
        // An accepted fight counts even if neither creature actually dealt damage.
        var fighters = recordFighters ? ImmutableArray.CreateBuilder<ObjectRef>() : null;
        var seen = recordFighters && fighting.Count > 1 ? new HashSet<ObjectRef>() : null;
        for (var i = 0; i < fought!.Length; i++)
        {
            var (first, second, player) = fought[i];
            if (first is null || second is null) continue;
            if (fighters is not null)
            {
                var pair = fighting[i];
                if (seen is null || seen.Add(pair.First.Object)) fighters.Add(pair.First.Object);
                if (pair.Second.Object != pair.First.Object && (seen is null || seen.Add(pair.Second.Object)))
                    fighters.Add(pair.Second.Object);
            }
            PublishFight(first, second, player);
        }
        return fighters is null ? [] : fighters.ToImmutable();

        void Add(DamageToDeal hit)
        {
            damage.Add(hit);
            fightOfDamage.Add(fighting.Count - 1);
        }
    }

    private static void PublishFight(Permanent first, Permanent second, Player? player)
    {
        if (player is not null)
            EventBusRegistry.Get(player)?.Publish(new KeywordActionEvent(KeywordActionFamilies.Fight, player, 1, [first, second]));
    }

    /// <summary>
    /// One direction of a <see cref="Fight"/>: <paramref name="source"/> deals
    /// <paramref name="amount"/> damage to <paramref name="target"/>, honoring
    /// deathtouch (CR 702.2b — mark for destruction) and lifelink (CR 702.15a —
    /// the source's controller gains that much life). Mirrors
    /// <c>CombatFlow.DealDamageToCreature</c>'s keyword handling without the
    /// combat-only riders (first/double strike, trample, combat-damage event).
    /// </summary>
    private static void DealFightDamage(Permanent source, Permanent target, int amount)
    {
        if (amount <= 0) return;
        // #3991 — through the funnel: wither / infect counters, deathtouch and
        // lifelink are read from the fighting creature, and the bus applies.
        DamageFunnel.Deal(target, amount, source);
    }

    // ------------------------------------------------------------------
    // Life (CR 119) — the one funnel for life changes (#4617). Gain, loss
    // and payment all go through the player's replacement step and publish
    // one LifeChangedEvent per change. Damage reaches the same step from
    // DamageFunnel (CR 120.3a, 702.15b).
    // ------------------------------------------------------------------

    /// <summary>CR 119.3 — <paramref name="player"/> gains
    /// <paramref name="amount"/> life, as replaced (CR 614, 616.1; "can't gain
    /// life", CR 119.7). Zero or less is no event.</summary>
    public static void GainLife(Player player, int amount)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (amount <= 0) return;
        player.GainLife(amount);
    }

    /// <summary>CR 119.3 — <paramref name="player"/> loses
    /// <paramref name="amount"/> life, as replaced (CR 614, 616.1; "can't lose
    /// life", CR 119.8). Zero or less is no event.</summary>
    public static void LoseLife(Player player, int amount)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (amount <= 0) return;
        player.LoseLife(amount);
    }

    /// <summary>CR 119.5 — Set a player's total by gaining or losing the difference, subject to replacements.</summary>
    public static void MakeLifeTotal(Player player, int total) =>
        player.AnnounceLifeChange(player.CommitLifeChange(player.PrepareLifeChange(total - player.LifeTotal)));

    /// <summary>CR 119.7–8, 701.12 — Exchange totals as one event. A prohibition on an original gain
    /// or loss prevents the exchange. A replacement may change what either participant gains or loses.</summary>
    public static void ExchangeLifeTotals(Player first, Player second)
    {
        if (first.HasLost || second.HasLost || first.LifeTotal == second.LifeTotal) return;
        var gain = first.LifeTotal < second.LifeTotal ? first : second;
        var loss = ReferenceEquals(first, gain) ? second : first;
        var amount = loss.LifeTotal - gain.LifeTotal;
        if (!Rules.LifePayment.CanGain(gain, amount)
            || loss.Replacements?.Prohibits(new LifeLossIntent(loss, amount)) == true) return;

        var increase = gain.PrepareLifeChange(amount);
        if (first.HasLost || second.HasLost) return;
        var decrease = loss.PrepareLifeChange(-amount);
        if (first.HasLost || second.HasLost) return;
        var raised = gain.CommitLifeChange(increase);
        var lowered = loss.CommitLifeChange(decrease);
        gain.AnnounceLifeChange(raised);
        loss.AnnounceLifeChange(lowered);
    }

    /// <summary>
    /// CR 119.4 — <paramref name="player"/> pays <paramref name="amount"/> life
    /// for a cost or a "you may pay": they lose that much life and one
    /// <see cref="LifePaidEvent"/> is published. Paying 0 is no event. The
    /// caller asks <see cref="Rules.LifePayment.CanPay"/> first (CR 118.3,
    /// 119.4): costs are checked before any of them is paid.
    /// </summary>
    /// <exception cref="InvalidOperationException">CR 119.8 — the player can't
    /// lose life, so nothing can be paid.</exception>
    public static void PayLife(Player player, int amount, IEventBus? eventBus = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (amount <= 0) return;
        if (player.Replacements?.Prohibits(new Majik.Core.Effects.LifeLossIntent(player, amount)) == true)
            throw new InvalidOperationException($"{player.Name} can't lose life, so can't pay it");
        player.LoseLife(amount);
        if (player.HasLost) return; // CR 800.4a: the payer left at the life-loss replacement question.
        (eventBus ?? player.Bus)?.Publish(new LifePaidEvent(player, amount, wasCost: true));
    }

    // ------------------------------------------------------------------
    // Card draw / hand (CR 120 / CR 701.16).
    // ------------------------------------------------------------------

    /// <summary>
    /// CR 121.1 / 121.2 — the draw itself: <paramref name="card"/> (the top
    /// card of <paramref name="player"/>'s library) moves to their hand, and
    /// a <see cref="CardDrawnEvent"/> is published for it, so "whenever a
    /// player draws a card" triggers, miracle (CR 702.94) and the per-turn
    /// draw tally see it. The draw loop calls this only after replacements
    /// and only when a card is available (CR 614.1a, 704.5b).
    /// </summary>
    private static bool CompleteDraw(Player player, ICard card, ref List<ICard>? drawn, DrawReceipt? receipt)
    {
        var wasShown = HiddenZoneReveals.WasShownForDraw(card);
        if (!player.Zones.Library.RemoveCard(card)) return false;
        player.Zones.Hand.AddCard(card);
        card.SetZone(ZoneType.Hand);
        // CR 614.6 / 903.9b — a commander its owner put into the command zone
        // instead was not put into a hand: no card was drawn.
        if (card.Zone == ZoneType.Hand)
        {
            if (wasShown) HandReveals.KeepRevealed(card);
            player.RecordCardDrawn();
            receipt?.Record(player);
            EventBusRegistry.Get(player)?.Publish(new CardDrawnEvent(card, player, player.CardsDrawnThisTurn));
            (drawn ??= []).Add(card);
        }
        return true;
    }

    /// <summary>Draw without questions for tests that set up state directly.</summary>
    internal static IReadOnlyList<ICard> DrawCardsForTests(Player player, int count) =>
        DrawCardsWithoutChoices(player, count);

    /// <summary>The direct mana API can still run a non-game mana ability without a decision channel.</summary>
    internal static void DrawForDetachedManaAbility(Player player, int count)
    {
        if (player.Game is not null)
            throw new InvalidOperationException("A game mana ability must draw through the game activator.");
        DrawCardsWithoutChoices(player, count);
    }

    private static IReadOnlyList<ICard> DrawCardsWithoutChoices(Player player, int count)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (count <= 0) return Array.Empty<ICard>();
        // CR 121.2a — settle the quantity once before the individual attempts.
        if (player.Replacements is { } quantityBus)
            count = quantityBus.Apply(new DrawCountIntent(player, count))?.Count ?? 0;

        List<ICard>? drawn = null;
        for (var i = 0; i < count; i++)
        {
            if (player.Replacements is { } bus && bus.Apply(new DrawCardIntent(player)) is null) continue;
            if (!CompleteDrawAttempt(player, ref drawn)) break;
        }
        return drawn is null ? Array.Empty<ICard>() : drawn;
    }

    /// <summary>CR 121.2b, 121.3, 608.2d — whether <paramref name="player"/> may choose an option that includes drawing
    /// <paramref name="count"/> cards: not when a "can't" stops any of the draws. A short library stops nobody.</summary>
    internal static bool MayChooseToDraw(Player player, int count) =>
        player.Replacements?.Prohibits(new DrawCardIntent(player) { Ahead = count - 1 }) != true;

    /// <summary>Draws in order and awaits each replacement choice before continuing (CR 121.6b).</summary>
    public static async ValueTask<IReadOnlyList<ICard>> DrawCardsAsync(Player player, int count, ResolutionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(ctx);
        if (count <= 0 || player.HasLost) return Array.Empty<ICard>();
        if (player.Replacements is { } quantityBus && quantityBus.Has<DrawCountIntent>())
        {
            var settled = await quantityBus.ApplyAsync(new DrawCountIntent(player, count), ctx).ConfigureAwait(false);
            if (settled is null) return Array.Empty<ICard>();
            count = settled.Count;
            if (!settled.ReplacementHistory.IsDefaultOrEmpty)
                ctx = ctx.WithDrawReplacementHistory(settled.ReplacementHistory);
        }

        List<ICard>? drawn = null;
        for (var i = 0; i < count && !player.HasLost; i++)
        {
            var drawer = player;
            if (player.Replacements is { } bus && bus.Has<DrawCardIntent>())
            {
                var settled = await bus.ApplyAsync(new DrawCardIntent(player), ctx).ConfigureAwait(false);
                if (settled is null) continue;
                drawer = settled.Player;
            }
            // CR 800.4a — a player who left while the draw was being replaced makes no more draws.
            if (player.HasLost) break;
            if (drawer.HasLost) continue;
            if (!CompleteDrawAttempt(drawer, ref drawn, ctx.DrawReceipt) && ReferenceEquals(drawer, player)) break;
        }
        return drawn is null ? Array.Empty<ICard>() : drawn;
    }

    // False when the remaining attempts cannot change anything.
    private static bool CompleteDrawAttempt(Player player, ref List<ICard>? drawn, DrawReceipt? receipt = null)
    {
        var library = player.Zones.Library.CardsView;
        if (library.Count == 0)
        {
            player.MarkTriedToDrawFromEmptyLibrary();
            // CR 121.6a, 704.5b — a later draw can still be replaced on an empty library.
            // Without an individual replacement, further empty attempts only set the same flag.
            return player.Replacements?.Has<DrawCardIntent>() == true;
        }

        return CompleteDraw(player, library[0], ref drawn, receipt) || player.Replacements?.Has<DrawCardIntent>() == true;
    }

    /// <summary>
    /// CR 701.9a — central discard chokepoint. Moves <paramref name="card"/>
    /// from <paramref name="player"/>'s hand to their graveyard as a discard,
    /// then publishes a <see cref="DiscardedEvent"/> on the player's
    /// registered bus (looked up via <see cref="EventBusRegistry.Get(Player?)"/>,
    /// best-effort — no publish if none is registered) so "Whenever you
    /// discard a card …" / "When you discard ~ …" triggers (Flameblade Adept,
    /// Horror of the Broken Lands, Curator of Mysteries; madness later)
    /// observe the post-move state.
    ///
    /// <para>EVERY real discard route funnels through here: effect discards
    /// (<see cref="DiscardChoice"/>), the discard-cost surface in
    /// <c>Majik.Core/Costs/</c>, and the cleanup-step max-hand-size trim
    /// (<c>TurnDriver.DiscardToMaximumHandSizeAsync</c>, CR 514.1).</para>
    /// </summary>
    /// <param name="player">The discarding player (CR 701.9a).</param>
    /// <param name="card">The card to discard. Must currently be in
    /// <paramref name="player"/>'s hand.</param>
    /// <param name="wasCost"><see langword="true"/> when the discard is paid
    /// as a cost (discard cost / additional cost / "discard this card"),
    /// <see langword="false"/> for an effect discard or the cleanup trim.</param>
    /// <param name="eventBus">Optional explicit bus. When supplied the
    /// <see cref="DiscardedEvent"/> is published there directly; otherwise the
    /// player's registered bus (via <see cref="EventBusRegistry"/>) is used.</param>
    public static void DiscardCard(Player player, ICard card, bool wasCost, IEventBus? eventBus = null, bool forCycling = false, ICard? source = null) =>
        DiscardCard(player, card, wasCost, eventBus, forCycling, source, receipt: null);

    internal static void DiscardCard(Player player, ICard card, bool wasCost, IEventBus? eventBus,
        bool forCycling, ICard? source, List<DiscardReceipt>? receipt)
    {
        if (player is null) throw new ArgumentNullException(nameof(player));
        if (card is null) throw new ArgumentNullException(nameof(card));

        var bus = eventBus ?? EventBusRegistry.Get(player);

        // CR 614 / CR 702.35b — a discard is a Hand → Graveyard move, so it must
        // pass through the replacement bus before it commits. "Exile cards you'd
        // discard" replacements (Necropotence — CR 614.13) and the Madness
        // discard → exile rewrite (CR 702.35b) live there. The funnel previously
        // did a RAW Hand → Graveyard move and bypassed the bus entirely, so an
        // effect / cost discard (the common case) silently skipped both.
        //
        // CR 702.35b — Madness is intrinsic to the card while it is in hand, but
        // the prod build path never calls the Create(owner, bus) overload that
        // registers a per-card MadnessReplacement. So pre-resolve the destination
        // from the catalog: a Madness discard is a Hand → EXILE move (no transient
        // graveyard hop that a graveyard-entry trigger could mis-observe), while a
        // registered replacement (Necropotence, or a pre-registered Madness card)
        // is still honoured by the bus. Route the chosen move through the player's
        // bus-wired ZoneService (preferred — fires CardMovedEvent) or, failing
        // that, the player's own ReplacementBus inline, mirroring the draw funnel.
        var replacements = ReplacementBusFor(player);
        var requestedDest = MadnessCatalog.HasMadness(card) ? ZoneType.Exile : ZoneType.Graveyard;
        var zones = ZoneServiceRegistry.Get(player);
        if (zones is not null && card.Zone == ZoneType.Hand)
        {
            // ZoneService owns the hand-removal + add-to-(replaced)-destination
            // and the CardMovedEvent publish; do NOT pre-remove the card.
            if (requestedDest == ZoneType.Exile)
                zones.MoveCard(card, ZoneType.Hand, ZoneType.Exile, controller: player);
            else
                zones.MoveCard(card, ZoneType.Hand, ZoneType.Graveyard, controller: player);
        }
        else if (replacements is not null && card.Zone == ZoneType.Hand)
        {
            // No ZoneService in scope (direct-construction paths) but the player
            // carries a ReplacementBus — apply the intent inline like DrawCards.
            var intent = new ZoneMoveIntent(card, ZoneType.Hand, requestedDest, player);
            var replaced = replacements.Apply(intent);
            var dest = replaced?.ToZone ?? requestedDest;
            player.Zones.Hand.RemoveCard(card);
            AddToZone(player, card, dest);
            replaced?.CompleteExile(card);
        }
        else if (card.Zone == ZoneType.Hand)
        {
            // Raw fallback (no bus) — still honour the catalog-resolved destination
            // so Madness exiles even on direct-construction paths.
            player.Zones.Hand.RemoveCard(card);
            AddToZone(player, card, requestedDest);
        }
        else
        {
            // Card not in hand (defensive) — preserve the prior raw graveyard move.
            player.Zones.Hand.RemoveCard(card);
            player.Zones.Graveyard.AddCard(card);
            card.SetZone(ZoneType.Graveyard);
        }

        var discard = new PendingDiscard(player, card, wasCost, bus, forCycling, source);
        // CR 603.2c — a discard made with others is announced with them.
        if (zones?.JoinDiscards() is { } together) together.Add(discard, receipt);
        else if (Settle(discard, receipt) is { } discarded) bus?.Publish(discarded);
    }

    /// <summary>What a discard does once the card has moved, short of announcing it: the event to publish,
    /// or null when nothing was discarded.</summary>
    internal static DiscardedEvent? Settle(PendingDiscard discard, List<DiscardReceipt>? receipt)
    {
        var (player, card, wasCost, _, forCycling, source) = discard;

        // CR 614.6 — a discard that was replaced by nothing never happened: the card is
        // still in the hand, so nothing was discarded.
        if (card.Zone == ZoneType.Hand) return null;

        // CR 701.9c: a card discarded into an unrevealed hidden zone has no usable characteristics.
        var knownNonland = receipt is not null && card.Zone != ZoneType.Library
            && card is not Card { IsExiledFaceDown: true } && !CurrentCharacteristics.HasType(card, CardType.Land);

        // CR 702.35a — a card with madness exiled this way triggers.
        if (card is Card { Zone: ZoneType.Exile } madnessCard && MadnessCatalog.CostFor(madnessCard) is { } cost)
            Keywords.Madness.Trigger(player, madnessCard, cost);

        var result = new DiscardedEvent(player, card, wasCost) { ForCycling = forCycling, Source = source };
        receipt?.Add(new(result, knownNonland));
        return result;
    }

    /// <summary>
    /// The <see cref="ReplacementBus"/> the discard funnel routes a would-discard
    /// through — the player's bus-wired <see cref="ZoneService"/>'s bus when one
    /// is registered for the game, else the player's own attached bus. Null when
    /// neither is present (shape / dispatcher paths).
    /// </summary>
    private static ReplacementBus? ReplacementBusFor(Player player)
        => ZoneServiceRegistry.Get(player)?.Replacements ?? player.Replacements;

    /// <summary>Add <paramref name="card"/> to <paramref name="player"/>'s
    /// <paramref name="zone"/> collection and stamp its zone (inline
    /// replacement-bus path only — Graveyard / Exile destinations).</summary>
    private static void AddToZone(Player player, ICard card, ZoneType zone)
    {
        switch (zone)
        {
            case ZoneType.Exile: player.Zones.Exile.AddCard(card); break;
            case ZoneType.Graveyard: player.Zones.Graveyard.AddCard(card); break;
            case ZoneType.Hand: player.Zones.Hand.AddCard(card); break;
            case ZoneType.Library: player.Zones.Library.AddCard(card); break;
            default: player.Zones.Graveyard.AddCard(card); zone = ZoneType.Graveyard; break;
        }
        card.SetZone(zone);
    }

    // ------------------------------------------------------------------
    // Library — re-exports MillAction / ScryAction / SurveilAction, plus
    // a small LookAtTopN peek.
    // ------------------------------------------------------------------

    /// <summary>CR 701.13 — see <see cref="MillAction.Apply"/>. Returns
    /// the cards milled in milled order.</summary>
    public static IReadOnlyList<ICard> Mill(Player player, int count)
        => MillAction.Apply(player, count);

    /// <summary>Read up to the top N cards of a library in order (CR 401.7).</summary>
    public static IReadOnlyList<ICard> LookAtTopN(Player player, int n)
    {
        if (player is null) throw new ArgumentNullException(nameof(player));
        if (n <= 0) return Array.Empty<ICard>();
        return player.Zones.Library.GetCards().Take(n).ToList();
    }

    // ------------------------------------------------------------------
    // Zone moves (CR 400.7 / 701.20) — aliases for the helpers that
    // factories actually reach for today.
    // ------------------------------------------------------------------

    /// <summary>CR 701.7 — move <paramref name="card"/> from the
    /// battlefield to its owner's graveyard, treated as a "destroy"
    /// effect (Indestructible / regeneration gates apply). Aliases
    /// <see cref="OracleSpellBinder.MoveToGraveyard(ICard)"/>.</summary>
    public static void MoveToGraveyard(ICard card)
        => OracleSpellBinder.MoveToGraveyard(card);

    /// <summary>
    /// Move <paramref name="card"/> from the battlefield to its owner's
    /// graveyard with an explicit <paramref name="reason"/>. Routes
    /// through the binder's reason-gated path so destroy effects honour
    /// Indestructible (CR 702.12) and regeneration (CR 701.15), while
    /// sacrifice / SBA / mill paths bypass.
    /// </summary>
    public static void MoveToGraveyard(ICard card, ZoneMoveReason reason)
        => OracleSpellBinder.MoveToGraveyard(card, reason);

    /// <summary>CR 701.20 — move <paramref name="card"/> from its current
    /// zone to its owner's exile zone. Aliases the binder's existing
    /// helper.</summary>
    public static void MoveToExile(ICard card)
        => OracleSpellBinder.MoveToExile(card);

    /// <summary>
    /// CR 701.20 — bounce <paramref name="permanent"/> from the
    /// battlefield to its owner's hand. The move is the zone service's
    /// (<see cref="ZoneService.MoveCard"/>), so replacement effects can
    /// rewrite it and it is announced once with last-known information
    /// (CR 614, 603.10a): <paramref name="zones"/> when supplied, else the
    /// service of the game the owner is seated in (#4999: a caller that
    /// passed none moved the card with no event, so nothing saw it leave).
    /// Only a card in no game is moved by hand.
    /// </summary>
    public static void BounceToHand(ICard permanent, ZoneService? zones = null)
    {
        if (permanent is null) throw new ArgumentNullException(nameof(permanent));
        var owner = permanent.Owner;
        if (owner is null) return;

        zones ??= ZoneServiceRegistry.Get(owner);
        if (zones is not null)
        {
            zones.MoveCard(permanent, permanent.Zone, ZoneType.Hand, owner);
            return;
        }

        if (permanent.Zone == ZoneType.Battlefield) owner.Zones.Battlefield.RemoveCard(permanent);
        else if (permanent.Zone == ZoneType.Graveyard) owner.Zones.Graveyard.RemoveCard(permanent);
        else if (permanent.Zone == ZoneType.Exile) owner.Zones.Exile.RemoveCard(permanent);
        owner.Zones.Hand.AddCard(permanent);
        permanent.SetZone(ZoneType.Hand);
    }


    // The awaited departures (CR 610.3): the move, its announcement and the immediate returns
    // it causes are one operation, so the next line of an effect is its next instruction. An
    // effect uses these; the synchronous ones are left to costs and to what cannot wait.

    /// <summary>CR 701.8 - destroy <paramref name="card"/>.</summary>
    public static ValueTask MoveToGraveyardAsync(ICard card, ResolutionContext ctx) =>
        MoveToGraveyardAsync([card], ZoneMoveReason.Destroy, ctx);

    /// <summary><see cref="MoveToGraveyard(ICard, ZoneMoveReason)"/>, awaited.</summary>
    public static ValueTask MoveToGraveyardAsync(ICard card, ZoneMoveReason reason, ResolutionContext ctx) =>
        MoveToGraveyardAsync([card], reason, ctx);

    /// <summary>The same for several permanents, which leave as one event (CR 603.10a).</summary>
    public static ValueTask MoveToGraveyardAsync(IReadOnlyList<ICard> cards, ZoneMoveReason reason, ResolutionContext ctx) =>
        OracleSpellBinder.MoveToGraveyardAsync(cards, reason, ctx);

    /// <summary>CR 701.8 - destroy <paramref name="cards"/> as one event.</summary>
    public static ValueTask MoveToGraveyardAsync(IReadOnlyList<ICard> cards, ResolutionContext ctx) =>
        MoveToGraveyardAsync(cards, ZoneMoveReason.Destroy, ctx);

    /// <summary>CR 701.8, 614.6. The departures this destruction actually committed.</summary>
    internal static ValueTask<IReadOnlyList<CommittedZoneMove>> DestroyAndReportAsync(IReadOnlyList<ICard> cards,
        ResolutionContext ctx) => OracleSpellBinder.DestroyAndReportAsync(cards, ctx);

    /// <summary><see cref="MoveToExile(ICard)"/>, awaited.</summary>
    public static ValueTask MoveToExileAsync(ICard card, ResolutionContext ctx) => MoveToExileAsync([card], ctx);

    /// <summary>The same for several cards, which are exiled as one event.</summary>
    public static ValueTask MoveToExileAsync(IReadOnlyList<ICard> cards, ResolutionContext ctx) =>
        OracleSpellBinder.MoveToExileAsync(cards, ctx);

    /// <summary>CR 701.13a, 614.6. The moves this exile instruction committed, including redirected moves.</summary>
    internal static ValueTask<IReadOnlyList<CommittedZoneMove>> ExileAndReportAsync(IReadOnlyList<ICard> cards,
        ResolutionContext ctx) => OracleSpellBinder.ExileAndReportAsync(cards, ctx);

    /// <summary><see cref="BounceToHand"/>, awaited.</summary>
    public static ValueTask BounceToHandAsync(ICard permanent, ResolutionContext ctx, ZoneService? zones = null)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        if (permanent.Owner is { } owner && (zones ?? ZoneServiceRegistry.Get(owner)) is { } game)
            return game.MoveCardToAsync(permanent, ZoneType.Hand, ctx, owner);
        BounceToHand(permanent);
        return ValueTask.CompletedTask;
    }

    /// <summary>The same for several permanents, which are returned as one event.</summary>
    public static async ValueTask BounceToHandAsync(
        IReadOnlyList<ICard> permanents, ResolutionContext ctx, ZoneService? zones = null)
    {
        ArgumentNullException.ThrowIfNull(permanents);
        if (permanents.Count == 0) return;
        if ((zones ?? ZoneServiceRegistry.Get(permanents[0].Owner)) is { } game)
            await game.MoveCardsToAsync(
                permanents.Select(card => new ZoneMove(card, ZoneType.Hand, card.Owner)).ToList(), ctx).ConfigureAwait(false);
        else
            foreach (var permanent in permanents) BounceToHand(permanent);
    }

    /// <summary>CR 401.7, 610.3 - put <paramref name="card"/> into its owner's library:
    /// <paramref name="index"/> 0 is the top, null the bottom.</summary>
    public static ValueTask MoveToLibraryAsync(ICard card, ResolutionContext ctx, int? index = null) =>
        MoveToLibraryAsync([card], ctx, index);

    /// <summary>The same for several cards, which leave as one event.</summary>
    public static ValueTask MoveToLibraryAsync(IReadOnlyList<ICard> cards, ResolutionContext ctx, int? index = null)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(ctx);
        // Cards made outside a game are moved by a game of no players, as they are put onto the battlefield.
        var zones = cards.Select(card => ZoneServiceRegistry.Get(card.Owner)).FirstOrDefault(found => found is not null)
            ?? Game.GameBuilder.BuildDetached().Services.Zones;
        return zones.MoveCardsToAsync(
            cards.Select(card => new ZoneMove(card, ZoneType.Library) { LibraryIndex = index }).ToArray(), ctx);
    }

    /// <summary>CR 701.21a - "sacrifice [it]": the resolving ability's controller sacrifices
    /// <paramref name="permanent"/> if it is on the battlefield under their control and, being the
    /// ability's own source, still that object (CR 400.7). Returns whether it was sacrificed, for
    /// "if you do". Where a player chose the permanent ("sacrifice a creature") it may be the source as a
    /// new object: use <see cref="SacrificeIfYouControlAsync(ICard, Player, ResolutionContext)"/>, also
    /// where the text names another player, or <see cref="EachPlayer"/> for several players.</summary>
    public static ValueTask<bool> SacrificeAsync(ICard permanent, ResolutionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        ArgumentNullException.ThrowIfNull(ctx);
        return permanent is Card card && ctx.SourceHasLeft(card)
            ? ValueTask.FromResult(false)
            : SacrificeAsync([permanent], ctx);
    }

    /// <summary>CR 701.21a - "sacrifice them", "sacrifice all creatures you control": the resolving ability's
    /// controller sacrifices those of <paramref name="permanents"/> they control, as one event. Which objects
    /// "them" are is the caller's to say (<see cref="About"/>).</summary>
    public static ValueTask<bool> SacrificeAsync(IReadOnlyList<ICard> permanents, ResolutionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(permanents);
        ArgumentNullException.ThrowIfNull(ctx);
        var you = (Player?)ctx.Controller;
        return OracleSpellBinder.SacrificeAsync(
            permanents.Select(card => (you ?? card.Controller ?? card.Owner, card)).ToArray(), ctx);
    }

    /// <summary>CR 701.21a - <paramref name="you"/> (the player the text names) sacrifices
    /// <paramref name="permanent"/>, which they chose or which the text names for them, if it is on the
    /// battlefield under their control. Returns whether it was sacrificed.</summary>
    public static ValueTask<bool> SacrificeIfYouControlAsync(ICard permanent, Player you, ResolutionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        ArgumentNullException.ThrowIfNull(you);
        ArgumentNullException.ThrowIfNull(ctx);
        return OracleSpellBinder.SacrificeAsync([((Player?)you, permanent)], ctx);
    }

    /// <summary>The same for several permanents <paramref name="you"/> sacrifices, as one event.</summary>
    public static ValueTask<bool> SacrificeIfYouControlAsync(IReadOnlyList<ICard> permanents, Player you, ResolutionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(permanents);
        ArgumentNullException.ThrowIfNull(you);
        return OracleSpellBinder.SacrificeAsync(permanents.Select(card => ((Player?)you, card)).ToArray(), ctx);
    }

    /// <summary>The same for a resolving ability's own source, which must still be that object.</summary>
    public static async ValueTask<bool> SacrificeIfYouControlAsync(ResolutionContext ctx, ICard permanent, Player you)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.SourceIsStillThatPermanent(permanent)
            && await SacrificeIfYouControlAsync(permanent, you, ctx).ConfigureAwait(false);
    }

    /// <summary>
    /// CR 701.20 — move a card from a graveyard to its owner's
    /// battlefield (reanimate). Routes through ZoneService when
    /// supplied so ETB triggers fire (CR 603.6a); otherwise applies the
    /// raw-zone fallback Reanimate / Animate Dead use today.
    /// </summary>
    public static void ReturnFromGraveyardToBattlefield(
        ICard card,
        Player newController,
        ZoneService? zones = null,
        bool entersTapped = false)
    {
        if (card is null) throw new ArgumentNullException(nameof(card));
        if (newController is null) throw new ArgumentNullException(nameof(newController));

        if (zones is not null)
        {
            zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Battlefield, newController, entersTapped);
            return;
        }

        if (entersTapped) { ZoneService.PutOntoBattlefieldTapped(card, newController, zones: null); return; }

        var owner = card.Owner ?? newController;
        owner.Zones.Graveyard.RemoveCard(card);
        newController.Zones.Battlefield.AddCard(card);
        card.SetZone(ZoneType.Battlefield);
        if (card is Permanent perm) perm.SetController(newController);
    }

    /// <summary>
    /// <see cref="ReturnFromGraveyardToBattlefield"/> on the awaited move
    /// (#4710): a choice the returning permanent makes as it enters (CR
    /// 614.1c "you may pay 2 life or it enters tapped", CR 614.12 "as this
    /// enters, choose") is asked through <paramref name="ctx"/>. An effect that
    /// can return a card with such a choice uses this one.
    /// </summary>
    public static async ValueTask ReturnFromGraveyardToBattlefieldAsync(
        ICard card,
        Player newController,
        ResolutionContext ctx,
        ZoneService? zones = null,
        bool entersTapped = false)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (zones is null)
        {
            ReturnFromGraveyardToBattlefield(card, newController, zones, entersTapped);
            return;
        }

        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(newController);
        await zones.MoveCardAsync(card, ZoneType.Graveyard, ZoneType.Battlefield, ctx, newController, entersTapped)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// CR 701.20 — return a card from <paramref name="owner"/>'s
    /// graveyard to that player's hand. ZoneService-routed when
    /// supplied; raw-zone fallback otherwise.
    /// </summary>
    public static void ReturnFromGraveyardToHand(
        ICard card,
        ZoneService? zones = null)
    {
        if (card is null) throw new ArgumentNullException(nameof(card));
        var owner = card.Owner;
        if (owner is null) return;

        if (zones is not null)
        {
            zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Hand, owner);
            return;
        }

        owner.Zones.Graveyard.RemoveCard(card);
        owner.Zones.Hand.AddCard(card);
        card.SetZone(ZoneType.Hand);
    }

    /// <summary>
    /// CR 701.16 — sacrifice <paramref name="permanent"/>. Owner-routed
    /// move from battlefield to graveyard. Routes through
    /// <see cref="OracleSpellBinder.MoveToGraveyard(ICard, ZoneMoveReason)"/>
    /// with <see cref="ZoneMoveReason.Sacrifice"/> so the binder skips
    /// the Indestructible (CR 702.12b) / regeneration (CR 701.15c)
    /// gates — sacrifice is not a "destroy" effect. In a game the sacrifice is
    /// announced with the move (<see cref="PermanentSacrificedEvent"/>, #5315), so
    /// no caller needs a bus for the aristocrat payoffs to see it.
    /// </summary>
    public static void Sacrifice(ICard permanent)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        // CR 701.21a — only a permanent is sacrificed: a card that has left the
        // battlefield stays where it is.
        if (!permanent.IsPresentOnBattlefield) return;
        OracleSpellBinder.MoveToGraveyard(permanent, ZoneMoveReason.Sacrifice);
    }

    /// <summary><see cref="SacrificeIfYouControl(ICard, Player)"/>
    /// for a resolving ability's "sacrifice it": nothing happens to a source
    /// that has left the battlefield, also when it is back (CR 400.7).</summary>
    public static bool SacrificeIfYouControl(ResolutionContext ctx, ICard permanent, Player you)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.SourceIsStillThatPermanent(permanent) && SacrificeIfYouControl(permanent, you);
    }

    /// <summary>
    /// CR 701.21a — "sacrifice this" for <paramref name="you"/>, the resolving
    /// ability's controller (#4225): a player can sacrifice only a permanent
    /// they control, so if <paramref name="permanent"/> has left the
    /// battlefield or another player controls it now (control changed while
    /// the ability waited on the stack), nothing happens. Otherwise it is
    /// sacrificed (<see cref="Sacrifice(ICard)"/>: to its owner's graveyard,
    /// CR 400.3, announced by the game's zone service, #5315). Returns whether
    /// it was sacrificed.
    /// </summary>
    public static bool SacrificeIfYouControl(ICard permanent, Player you)
    {
        if (permanent is null) throw new ArgumentNullException(nameof(permanent));
        if (you is null) throw new ArgumentNullException(nameof(you));
        if (!SacrificeChoice.CanSacrifice(you, permanent, default)) return false;
        Sacrifice(permanent);
        return true;
    }

    // ------------------------------------------------------------------
    // Stack (CR 701.5) — counter target spell/ability.
    // ------------------------------------------------------------------

    /// <summary>
    /// CR 701.5 — remove <paramref name="spell"/> from
    /// <paramref name="stack"/> and place the card in its owner's
    /// graveyard. Aliases <see cref="OracleSpellBinder.RemoveFromStack"/>
    /// + the canonical "card to graveyard" tail. Caller is responsible
    /// for the targeting / illegal-target check (CR 608.2b).
    /// </summary>
    public static void Counter(Majik.Core.Stack.Stack stack, Majik.Core.Spells.ISpell spell)
    {
        if (stack is null) throw new ArgumentNullException(nameof(stack));
        if (spell is null) throw new ArgumentNullException(nameof(spell));

        // CR 701.5b — uncounterable spells stay on the stack. RemoveFromStack
        // signals the veto by returning false; skip the graveyard tail so the
        // spell's card tracking zone stays aligned with the live stack
        // (the spell will resolve normally).
        // CR 701.6a — to its owner's graveyard, by the spell's own exit rules
        // (flashback exiles, a copy ceases to exist: SpellStackExit).
        OracleSpellBinder.CounterSpell(stack, spell);
    }

    // ------------------------------------------------------------------
    /// <summary>Rule 611.2b. Commit all the member writes of one instruction before
    /// judging durations. Use the participants of the resolving game, including a simulation.</summary>
    internal static ContinuousEffectsService.SimultaneousChange? ChangeTogether(IEnumerable<Player> participants)
    {
        foreach (var player in participants)
            if (player.Game is { } game) return game.Services.Effects.ChangeTogether();
        return null;
    }

    internal static ContinuousEffectsService.SimultaneousChange? ChangeTogether(object? participant) =>
        (participant switch
        {
            ContinuousEffectsService effects => effects,
            Permanent permanent => permanent.ActiveEffects ?? permanent.Controller?.Game?.Services.Effects,
            Player player => player.Game?.Services.Effects,
            ResolutionContext resolution => ResolvingGame.Services(resolution)?.Effects,
            _ => null,
        })?.ChangeTogether();

    // Counters (CR 122) — both ways go through CountersService; putting is
    // CountersService.Add.
    // ------------------------------------------------------------------

    /// <summary>CR 122 — remove <paramref name="amount"/> counters of
    /// <paramref name="type"/> from <paramref name="permanent"/>.
    /// Negative amounts no-op.</summary>
    public static void RemoveCounter(Permanent permanent, CounterType type, int amount = 1) =>
        Majik.Core.Services.CountersService.Remove(permanent, type, amount);

    // ------------------------------------------------------------------
    // Tap / Untap (CR 701.26) — the one way a permanent becomes tapped or
    // untapped (#4616). "Put onto the battlefield tapped" is neither: it is the
    // status the permanent enters with (CR 110.5b), given by the zone move
    // (ZoneService.PutOntoBattlefieldTapped).
    // ------------------------------------------------------------------

    /// <summary>
    /// CR 701.26a — tap <paramref name="permanent"/> and announce it once
    /// (<see cref="Majik.Core.Domain.DomainEvents.PermanentTappedEvent"/>, the
    /// "becomes tapped" event, CR 603.2e). Nothing happens to a permanent that
    /// is already tapped.
    /// </summary>
    /// <param name="permanent">The permanent to tap.</param>
    /// <param name="causedBy">The player who taps it: the controller of the
    /// spell or ability, the payer of the cost, the attacking player (CR
    /// 508.1f). "Whenever you tap …" reads it. Null only when no player
    /// does.</param>
    /// <param name="asCost">CR 107.5, 118.3 — the tap pays a cost: a permanent
    /// that can't be tapped throws instead of doing nothing.</param>
    /// <returns>Whether it became tapped.</returns>
    public static bool Tap(Permanent permanent, Player? causedBy, bool asCost = false)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        if (!WouldTap(permanent))
        {
            if (asCost) throw new InvalidOperationException($"{permanent.Name} can't be tapped to pay a cost");
            return false;
        }
        permanent.Tap(causedBy);
        return true;
    }

    /// <summary>CR 608.2f, 701.26a: commit the taps as one change, then announce only those that occurred.</summary>
    internal static void TapTogether(IReadOnlyList<object> group, Player causedBy)
    {
        if (group.Count == 0) return;
        if (group.Count == 1 && group[0] is Permanent only)
        {
            Tap(only, causedBy);
            return;
        }

        List<Permanent>? changed = null;
        using (ChangeTogether(causedBy))
        {
            for (var i = 0; i < group.Count; i++)
            {
                if (group[i] is not Permanent permanent || !WouldTap(permanent)) continue;
                permanent.CommitTap();
                (changed ??= []).Add(permanent);
            }
        }

        if (changed is not null)
            foreach (var permanent in changed) permanent.AnnounceTapped(causedBy);
    }

    private static bool WouldTap(Permanent permanent) => !permanent.IsTapped && HasTappedStatus(permanent);

    /// <summary>
    /// CR 701.26b — untap <paramref name="permanent"/> and announce it once
    /// (<see cref="Majik.Core.Domain.DomainEvents.PermanentUntappedEvent"/>).
    /// Nothing happens to a permanent that is already untapped. CR 122.1d — with
    /// a stun counter on it, one is removed instead and it stays tapped,
    /// whatever would untap it. "Doesn't untap during your untap step" (CR
    /// 502.3) restricts that step only, which asks
    /// <see cref="Majik.Core.Effects.UntapStepRestrictions"/> before it calls
    /// this.
    /// </summary>
    /// <returns>Whether it became untapped.</returns>
    public static bool Untap(Permanent permanent)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        if (!WouldUntap(permanent)) return false;
        permanent.Untap();
        return true;
    }

    /// <summary>CR 502.3: commit the selected untaps together, then finish
    /// durations and announce the changes. Stun counters replace their own untaps.</summary>
    internal static void UntapTogether(List<Permanent> chosen, ContinuousEffectsService? effects)
    {
        effects ??= chosen.FirstOrDefault()?.ActiveEffects;
        using (effects?.ChangeTogether())
        {
            chosen.RemoveAll(static permanent => !WouldUntap(permanent));
            foreach (var permanent in chosen) permanent.SetUntapped();
        }
        foreach (var permanent in chosen) permanent.AnnounceUntapped();
    }

    private static bool WouldUntap(Permanent permanent)
    {
        if (!permanent.IsTapped || !HasTappedStatus(permanent)) return false;
        if (permanent.Counters.Count(CounterType.Stun) == 0) return true;
        RemoveCounter(permanent, CounterType.Stun);
        return false;
    }

    // CR 110.5d, 702.26b — a card off the battlefield or phased out can't change tap status.
    // Library is not listed: it is also the zone of an object never placed.
    private static bool HasTappedStatus(Permanent permanent) =>
        !permanent.IsPhasedOut && permanent.Zone is not (ZoneType.Hand or ZoneType.Graveyard or ZoneType.Exile
            or ZoneType.Stack or ZoneType.Sideboard);

    // ------------------------------------------------------------------
    // Tokens (CR 111) — passthroughs to TokenFactory.
    // ------------------------------------------------------------------

    /// <summary>CR 111 — create a Treasure token under
    /// <paramref name="controller"/>. Aliases
    /// <see cref="TokenFactory.CreateTreasure"/>.</summary>
    public static Artifact CreateTreasure(Player controller, ZoneService? zones = null)
        => TokenFactory.CreateTreasure(controller, zones);

    /// <summary>CR 111 — create a Clue token. Aliases
    /// <see cref="TokenFactory.CreateClue"/>. Modelled as Investigate
    /// (CR 701.18) for callers that just need a one-shot Investigate.</summary>
    public static Artifact Investigate(Player controller, ZoneService? zones = null)
    {
        ArgumentNullException.ThrowIfNull(controller);
        var clue = TokenFactory.CreateClue(controller, zones);
        EventBusRegistry.Get(controller)?.Publish(
            new KeywordActionEvent(KeywordActionFamilies.Investigate, controller, 1, [clue]));
        return clue;
    }

    internal static async ValueTask InvestigateAsync(Player controller, ResolutionContext context, ZoneService? fallback = null)
    {
        Permanent? clue = null;
        await TokenFactory.CreatePredefinedAsync(PredefinedToken.Clue, controller, 1, context, false, fallback,
            onCommittedEntry: (card, _) =>
            {
                if (clue is null && ReferenceEquals(card.PrintedBuild, PredefinedToken.Clue))
                    clue = card;
            }).ConfigureAwait(false);
        EventBusRegistry.Get(controller)?.Publish(
            new KeywordActionEvent(KeywordActionFamilies.Investigate, controller, 1, clue is not null ? [clue] : []));
    }

    /// <summary>CR 111 — create a Food token. Aliases
    /// <see cref="TokenFactory.CreateFood"/>.</summary>
    public static Artifact CreateFood(Player controller, ZoneService? zones = null)
        => TokenFactory.CreateFood(controller, zones);

    /// <summary>CR 111 — create a Blood token. Aliases
    /// <see cref="TokenFactory.CreateBlood"/> (Crimson Vow looting
    /// artifact: "{1}, {T}, Discard a card, Sacrifice this artifact:
    /// Draw a card.").</summary>
    public static Artifact CreateBlood(Player controller, ZoneService? zones = null)
        => TokenFactory.CreateBlood(controller, zones);

    /// <summary>CR 111 — create an Eldrazi Spawn token. Aliases
    /// <see cref="TokenFactory.CreateEldraziSpawn"/>.</summary>
    public static Creature CreateEldraziSpawn(Player controller, ZoneService? zones = null)
        => TokenFactory.CreateEldraziSpawn(controller, zones);

    // ------------------------------------------------------------------
    // Mana pool (CR 106.4) — add mana to a player's pool.
    // ------------------------------------------------------------------

    /// <summary>
    /// CR 106.4 — add the mana parsed from <paramref name="manaShortForm"/>
    /// (e.g. <c>"BBB"</c>, <c>"{R}{R}"</c>) to <paramref name="player"/>'s
    /// mana pool, as mana <paramref name="source"/> produced (CR 106.3) that
    /// empties with the step. Empty / whitespace adds nothing.
    /// </summary>
    public static void AddMana(Player player, string manaShortForm, ObjectRef source)
    {
        if (player is null) throw new ArgumentNullException(nameof(player));
        if (string.IsNullOrWhiteSpace(manaShortForm)) return;
        player.AddManaToPool(ManaCost.Parse(manaShortForm), source, Majik.Core.Mana.ManaDuration.Step);
    }

    // ------------------------------------------------------------------
    // Keyword resolve verbs (CR 701) — connive / amass. Re-export the
    // ConniveAction / AmassAction keyword helpers so the declarative card
    // systems route their resolve bodies through Fx rather than reaching
    // into Majik.Core.Keywords directly.
    // ------------------------------------------------------------------

    /// <summary>CR 701.50. One connive action for the named permanent, including after departure.</summary>
    public static ValueTask ConniveAsync(Permanent creature, ObjectRef subject, int amount, ResolutionContext context) =>
        ConniveAction.ApplyNAsync(creature, subject, amount, context);

    // ------------------------------------------------------------------
    // Effect wrappers — convenience helpers so factories can build a
    // resolve body as `new Effect("...", () => Effects.DealDamageAny(t, 3))`
    // without having to import the Abilities namespace just for `Effect`.
    // ------------------------------------------------------------------

    /// <summary>
    /// "Draw N cards" in an ability or spell of <paramref name="source"/>: its
    /// controller as it resolves draws (CR 603.3a, 109.5, 121.1), never a
    /// player kept from when the card was built, so a permanent controlled by
    /// a player who does not own it draws for that player (#5000).
    /// <paramref name="whenNoneIsKnown"/> is for an effect run by hand, with a
    /// context that has no controller, against a card that has none either.
    /// </summary>
    public static IEffect ControllerDraws(ICard source, int count, string description, Player? whenNoneIsKnown = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return ControllerDraws(count, description, whenNoneIsKnown, source);
    }

    // Rule 109.5: spell templates without a source card draw for the resolving
    // controller. The fallback is for callers executing an effect by itself.
    internal static IEffect ControllerDraws(int count, string description, Player? legacyController, ICard? source = null) =>
        new Effect(description, async ctx =>
        {
            var you = (Player?)ctx.Controller ?? source?.Controller ?? source?.Owner ?? legacyController
                ?? throw new InvalidOperationException($"{source?.Name ?? description} has no controller or owner");
            await DrawCardsAsync(you, count, ctx).ConfigureAwait(false);
        });

    /// <summary>
    /// Build a one-shot <see cref="IEffect"/> wrapping
    /// <paramref name="body"/>. Convenience for resolve-time inline
    /// effects — factories used to import <c>Majik.Core.Abilities</c>
    /// just to get the <see cref="Effect"/> ctor; this lets them stay in
    /// <c>Majik.Core.Primitives</c>.
    /// </summary>
    public static IEffect Inline(string description, Action body)
        => new Effect(description, body);

    /// <summary>
    /// PLAN 01 Slice D — async overload of <see cref="Inline(string, Action)"/>.
    /// Wraps an async body that reads the live <see cref="ResolutionContext"/>
    /// (agent / game / chosen targets) so resolve-time inline effects can
    /// genuinely prompt instead of blocking on a sync-over-async wart.
    /// </summary>
    public static IEffect Inline(string description, Func<ResolutionContext, ValueTask> body)
        => new Effect(description, body);
}
