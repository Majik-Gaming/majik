using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Abilities;
using DamageResource = (int Registration, System.Guid Card, int Incarnation);

namespace Majik.Core.Effects;

/// <summary>
/// Central registry of replacement effects. Callers about to apply an
/// effect to game state instead build an intent object and pass it
/// through <see cref="Apply{TIntent}"/>; the bus mutates or cancels it
/// before the caller commits.
///
/// CR 616.1 — when several apply to one event, the affected player (or the
/// affected object's controller) chooses the order; this bus is the one place
/// that decides when they are asked, for every kind of event
/// (<see cref="Choices{TIntent}"/>). A "can't" comes first (CR 614.17), and
/// each effect applies at most once per event (CR 614.5, 616.1f, tracked by
/// <c>Tag</c>; a copy-entry ability by its <see cref="CopyEntryAbility"/>,
/// which the copy of it that a copied object brings shares).
/// </summary>
public sealed partial class ReplacementBus
{
    /// <summary>The steps one event may take besides one for each registered replacement. No
    /// real event comes near it: one past it is a replacement that returns under a new identity
    /// each time it applies.</summary>
    private const int StepsPerEvent = 64;

    /// <summary>How many replacements may be running <c>Replace</c> one inside another on one thread (CR 614.5,
    /// 104.4b). A replacement that does something (a damage rider) starts a new event, and that event is offered
    /// to the bus again. This is a stack safety limit, not proof of a mandatory loop (CR 733.4). Two opposing
    /// shields reach depth two. An unexpectedly deep chain faults the game before the process overflows.</summary>
    internal const int MaxNestedReplacements = 64;

    [Simulation.NotCopied(Simulation.CopyRule.Transient, "Counts the calls on this thread's stack; a copy starts with none running (CR 614.5).")]
    private int _replacing;

    /// <summary>The innermost group of simultaneous damage this game is applying replacements to (CR 120.4b); null
    /// otherwise.</summary>
    internal DamageGroup? PreparingDamage
    {
        get => _preparingDamage;
        set => _preparingDamage = value;
    }

    [Simulation.NotCopied(Simulation.CopyRule.Transient, "Belongs to a resolution under way; a copy prepares its own damage with its own shields.")]
    private DamageGroup? _preparingDamage;

    private readonly List<object> _effects = new();
    // A registration can go away while preparing a move. The hint may stay
    // true, but the actual claims are always read from the live registrations.
    [Simulation.NotCopied(Simulation.CopyRule.Transient, "Rebuilt as effects are registered on the copy's bus.")]
    private bool _hasMoveContributionClaims;
    [Simulation.NotCopied(Simulation.CopyRule.Transient, "Rebuilt as effects are registered on the copy's bus.")]
    private bool _hasStandingDamageRegistration;
    private readonly List<IDamagePreventionSuppressor> _suppressors = new();
    private readonly Dictionary<object, Cards.Permanent> _staticOf = new(ReferenceEqualityComparer.Instance);

    // #6099 — whose each registration is, when nothing else on it says: the card whose build or copy
    // made it. A null value is a rule of the game, which no card owns (RegisterForTheGame).
    private readonly Dictionary<object, Cards.Card?> _madeFor = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// CR 616.1 — asks the affected player which of several replacement orders
    /// with different results to apply: the player, and one description per
    /// order, best for them first; the answer is its index. The game running
    /// this bus sets it. Null (no game): the first order is taken.
    /// </summary>
    public Func<Majik.Core.Players.Player, IReadOnlyList<string>, int>? OrderChooser { get; set; }

    /// <summary>
    /// CR 903.9b — how a replacement applied by synchronous code puts a
    /// question that no move may leave unasked
    /// (<see cref="IReplacementEffect{TIntent}.AsksOnEveryPath"/>): the game
    /// runs the question and its thread waits for the answer, as for
    /// <see cref="OrderChooser"/>. The game running this bus sets it. Null (no
    /// game is running): nobody can be asked, and such a replacement is not
    /// applied.
    /// </summary>
    public Func<Func<CancellationToken, Task<bool>>, bool>? AskNow { get; set; }

    /// <summary>CR 615.12 — register a "damage can't be prevented" effect.
    /// While it covers a damage event, prevention effects are skipped for it.</summary>
    public void RegisterSuppressor(IDamagePreventionSuppressor suppressor)
    {
        ArgumentNullException.ThrowIfNull(suppressor);
        if (!_suppressors.Contains(suppressor)) _suppressors.Add(suppressor);
    }

    /// <summary>Remove a "damage can't be prevented" effect.</summary>
    public void UnregisterSuppressor(IDamagePreventionSuppressor suppressor) => _suppressors.Remove(suppressor);

    /// <summary>CR 615.12 — whether the damage of <paramref name="intent"/>
    /// can't be prevented.</summary>
    public bool CantBePrevented(DamageIntent intent) =>
        intent.CantBePrevented || _suppressors.Count > 0 && _suppressors.ToList().Any(s => s.Suppresses(intent));

    /// <summary>Registered replacement effects (the double-registration
    /// guard and the card-build path compare counts, #3654 stage 1).</summary>
    public int Count => _effects.Count;

    /// <summary>The registered replacements for <typeparamref name="TIntent"/>
    /// (guard tests inspect what a card registered).</summary>
    public IReadOnlyList<IReplacementEffect<TIntent>> Registered<TIntent>() where TIntent : class =>
        _effects.OfType<IReplacementEffect<TIntent>>().ToList();

    internal bool Has<TIntent>() where TIntent : class => _effects.Exists(e => e is IReplacementEffect<TIntent>);

    internal bool MayReplaceDestruction(Permanent target) =>
        target.HasRegenerationShield || ShieldCounter.Protects(target) || Has<DestroyIntent>();

    internal bool MayReplaceDamageTo(object? recipient) => ShieldCounter.Protects(recipient) || Has<DamageIntent>();

    internal bool HasCounterDamagePrevention(object? recipient) => ShieldCounter.Protects(recipient)
        || _hasStandingDamageRegistration && (HasDamageRedirection()
            || _effects.Exists(static effect => CounterPrevention(effect) is not null));

    internal bool HasFiniteDamageShield() =>
        _effects.Exists(static effect => effect is IReplacementEffect<DamageIntent> damage && FiniteShield(damage) is { RemainingPool: > 0 });

    // A resolved turn shield also applies to every matching hit in the proposed combat (CR 615.1).
    internal bool HasStandingDamagePrevention() =>
        _hasStandingDamageRegistration && _effects.Exists(static effect => IsStandingDamagePrevention(effect)
            && effect is not Definitions.IFaceReplacement { Source: Permanent { IsPresentOnBattlefield: false } });

    // The same, without counters that protect a permanent of this player.
    internal bool HasStandingDamagePrevention(Players.Player besides) =>
        HasStandingDamagePrevention() && _effects.Exists(effect => IsStandingDamagePrevention(effect)
            && (effect is not IReplacementEffect<DamageIntent> damage
                || CounterPrevention(damage) is not { } counter || counter.Target.Controller != besides));

    private static bool IsStandingDamagePrevention(object effect) =>
        effect is TurnDamageShield or CounterDamagePrevention or DamageRedirection or Definitions.FaceReplacement<DamageIntent>
            { Inner: Definitions.StaticDamagePreventionDef.StandingDamageShield or CounterDamagePrevention or DamageRedirection };

    internal bool HasDamageRedirection() =>
        _hasStandingDamageRegistration && _effects.Exists(static effect => effect is DamageRedirection
            or Definitions.FaceReplacement<DamageIntent>
                { Inner: DamageRedirection, Source: Permanent { IsPresentOnBattlefield: true } });

    /// <summary>Whether damage dealt to a permanent may reach a player instead (CR 614.9).</summary>
    internal bool HasDamageRedirectionToAPlayer() =>
        _hasStandingDamageRegistration && _effects.Exists(static effect => effect is DamageRedirection { MayReachAPlayer: true }
            or Definitions.FaceReplacement<DamageIntent>
                { Inner: DamageRedirection { MayReachAPlayer: true }, Source: Permanent { IsPresentOnBattlefield: true } });

    // CR 615.7. Only a replacement that is used up makes an earlier hit change a later one.
    internal bool HasSpendableDamageReplacement() =>
        _effects.Exists(static effect => effect is IReplacementEffect<DamageIntent> damage && IsSpendable(damage));

    internal bool HasDepartedDamageReplacement(Func<ICard, bool> departed)
    {
        foreach (var effect in _effects)
            if (effect is IReplacementEffect<DamageIntent> and IReplacementSource { Source: { } source } && departed(source))
                return true;
        return false;
    }

    /// <summary>Whether an effect replaces <paramref name="intent"/> as the game stands (CR 614.1). Allocates
    /// nothing when none does.</summary>
    internal bool AppliesTo<TIntent>(TIntent intent) where TIntent : class => ApplicableNow(intent, []) is not null;

    internal IEnumerable<IReplacementEffect<ZoneMoveIntent>>? StateCheckOneShots(
        ZoneMoveIntent intent, Services.EntryBatch batch) =>
        _effects.Exists(static effect => effect is IReplacementEffect<ZoneMoveIntent> { OneShot: true })
            ? ApplicableNow(intent, [], batch)?.Where(static effect => effect.OneShot) : null;

    /// <summary>Forecast whether a later draw from an empty library can save <paramref name="player"/>
    /// (CR 614.11, 704.5b). Sources and draw prohibitions are checked in the current position (CR 614.17).</summary>
    public bool SavesFromEmptyLibrary(Player player)
    {
        DrawCardIntent? draw = null;
        var saves = false;
        foreach (var raw in _effects)
        {
            if (raw is not IReplacementEffect<DrawCardIntent> effect || ItsAbilityIsLost(raw)) continue;
            if (effect.IsProhibition)
            {
                if (effect.Applies(draw ??= new DrawCardIntent(player), [])) return false;
            }
            else if (!saves && (effect is not Definitions.FaceReplacement<DrawCardIntent> face
                || face.IsAvailableFor(draw ??= new DrawCardIntent(player))))
            {
                saves = SavesFromEmptyLibrary(effect, player);
            }
        }
        return saves;
    }

    private static bool SavesFromEmptyLibrary(IReplacementEffect<DrawCardIntent> effect, Player player) =>
        (effect is Definitions.FaceReplacement<DrawCardIntent> face ? face.Inner : effect) is ISavesFromEmptyLibrary saves
        && saves.Saves(player);

    internal IEnumerable<DamageReplacementScope> DamageScopes()
    {
        foreach (var effect in _effects.OfType<IReplacementEffect<DamageIntent>>())
        {
            var inner = effect is Definitions.FaceReplacement<DamageIntent> face ? face.Inner : effect;
            yield return inner is IScopedDamageReplacement scoped ? scoped.Scope : default;
        }
    }

    // CR 614.12. The legacy front factory and its binders have finished. Keep the
    // registration order and let the same face wrapper judge every intent type.
    internal void BindToPrintedFace(int start, Cards.Card card, int ordinal)
    {
        for (int i = start; i < _effects.Count; i++)
            if (_effects[i] is IReplacementEffect effect and not Definitions.IFaceReplacement)
            {
                // The face wrapper names its card itself.
                _madeFor.Remove(effect);
                _effects[i] = effect.OnPrintedFace(card, ordinal);
            }
    }

    /// <summary>
    /// #6099 — the card a registration belongs to: the card of a face wrapper, the permanent whose static
    /// ability it is (<see cref="IsGatedByItsSource"/>), or the card whose build or copy registered it
    /// (<see cref="StampBuild"/>). Null for a rule of the game (<see cref="IsOfTheGame"/>), and for a
    /// replacement that a resolution registered, which no card owns (CR 611.2).
    /// </summary>
    internal Cards.Card? MadeFor(object effect)
    {
        if (effect is Definitions.IFaceReplacement { Source: Cards.Card face }) return face;
        if (_staticOf.TryGetValue(effect, out var permanent)) return permanent;
        return _madeFor.GetValueOrDefault(effect);
    }

    /// <summary>#6099 — how many registrations have a recorded origin, a card's or the game's (guards read it:
    /// an effect that has gone leaves none behind).</summary>
    internal int OriginCount => _madeFor.Count;

    /// <summary>#6099 — <paramref name="effect"/> is a rule of the game that a card only introduces
    /// (<see cref="RegisterForTheGame{TIntent}"/>): it has no card.</summary>
    internal bool IsOfTheGame(object effect) => _madeFor.TryGetValue(effect, out var card) && card is null;

    /// <summary>
    /// #6099 — the replacements from index <paramref name="first"/> on were registered while
    /// <paramref name="card"/> was built (CR 614.1c–d, 614.12: how it enters; CR 702.52a: what it does
    /// from a graveyard). Each that no face wrapper, static ability, inner build or rule of the game
    /// already names is the card's. The same index range <see cref="BindToPrintedFace"/> reads.
    /// </summary>
    internal void StampBuild(int first, Cards.Card card)
    {
        ArgumentNullException.ThrowIfNull(card);
        for (var i = first; i < _effects.Count; i++)
        {
            var effect = _effects[i];
            if (effect is Definitions.IFaceReplacement || _staticOf.ContainsKey(effect)) continue;
            _madeFor.TryAdd(effect, card);
        }
    }

    /// <summary>
    /// #6099 — register a rule of the game that a card only introduces (finality counters, CR 122.1h):
    /// it outlasts the card and has no card of its own, however many cards mention it.
    /// </summary>
    internal void RegisterForTheGame<TIntent>(IReplacementEffect<TIntent> effect) where TIntent : class
    {
        Register(effect);
        _madeFor[effect] = null;
    }

    /// <summary>#6099 — register a replacement that <paramref name="card"/> gives to itself or to a copy of
    /// another card (CR 707.2).</summary>
    internal void RegisterFor<TIntent>(Cards.Card card, IReplacementEffect<TIntent> effect) where TIntent : class
    {
        ArgumentNullException.ThrowIfNull(card);
        Register(effect);
        _madeFor[effect] = card;
    }

    public void Register<TIntent>(IReplacementEffect<TIntent> effect) where TIntent : class
    {
        if (effect == null) throw new ArgumentNullException(nameof(effect));
        AddRegistration(effect);
    }

    internal long RegistrationVersion { get; private set; }

    private void AddRegistration(object effect)
    {
        RegistrationVersion++;
        _effects.Add(effect);
        _hasMoveContributionClaims |= effect is IReplacementEffect<ZoneMoveIntent> { ExistingMoveContributionClaim: not null };
        _hasStandingDamageRegistration |= IsStandingDamagePrevention(effect);
    }

    internal bool HasMoveContributionClaims => _hasMoveContributionClaims;

    internal bool MayContributeMoveOf(ZoneMoveIntent producer, Cards.ICard physical)
    {
        foreach (var registered in _effects)
            if (registered is IReplacementEffect<ZoneMoveIntent> { ExistingMoveContributionClaim: { } claim }
                && claim(producer, physical))
                return true;
        return false;
    }

    public void Unregister<TIntent>(IReplacementEffect<TIntent> effect) where TIntent : class
    {
        if (effect == null) return;
        if (_effects.Remove(effect))
        {
            RegistrationVersion++;
            _madeFor.Remove(effect);
        }
    }

    /// <summary>#4006 — every registered replacement, whatever its intent
    /// (the card-build path moves what a factory registered onto the game's
    /// bus, <see cref="Majik.Core.CardData.CardBuildContext"/>).</summary>
    internal IReadOnlyList<object> All => _effects.ToList();

    internal IReadOnlyList<IDamagePreventionSuppressor> Suppressors => _suppressors;

    /// <summary>#4006 — register a replacement whose intent type is known only
    /// at run time (one taken from <see cref="All"/>).</summary>
    /// <param name="staticOf">The permanent whose own static ability the effect comes from: it does not
    /// apply while the permanent has lost its abilities (CR 611.3, 613.1f). Null for any other effect.</param>
    /// <param name="madeFor">The card the effect is given to when no static ability of a permanent is its source
    /// (#6099): a permanent that is a copy of another card (CR 707.2).</param>
    /// <param name="ofTheGame">The effect is a rule of the game that no card owns (<see cref="IsOfTheGame"/>).</param>
    internal void RegisterAny(object effect, Cards.Permanent? staticOf = null, Cards.Card? madeFor = null, bool ofTheGame = false)
    {
        ArgumentNullException.ThrowIfNull(effect);
        if (!effect.GetType().GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IReplacementEffect<>)))
            throw new ArgumentException($"{effect.GetType().Name} is not a replacement effect.", nameof(effect));
        AddRegistration(effect);
        if (staticOf is not null) _staticOf[effect] = staticOf;
        else if (madeFor is not null || ofTheGame) _madeFor[effect] = madeFor;
    }

    /// <summary>#4006 — undo <see cref="RegisterAny"/>.</summary>
    internal void UnregisterAny(object effect)
    {
        if (_effects.Remove(effect)) RegistrationVersion++;
        _staticOf.Remove(effect);
        _madeFor.Remove(effect);
    }

    private bool ItsAbilityIsLost(object effect) =>
        _staticOf.TryGetValue(effect, out var permanent) && (permanent.IsPhasedOut || permanent.HasLostItsOwnAbilities);

    /// <summary>The effect is held but does not apply: it is a static ability of a permanent that has none now (face
    /// down, CR 708.2a; "loses all abilities", CR 613.1f). For the guard that no concealed print applies.</summary>
    internal bool IsGatedByItsSource(object effect) => ItsAbilityIsLost(effect);

    /// <summary>#5822 — every replacement in force here is in force in
    /// <paramref name="copy"/>, a simulated copy's bus, in the same order
    /// (CR 614): each bound to the copy. <paramref name="wiring"/> are the
    /// game's own rules, which the copy registers for itself.</summary>
    internal void CarryInto(ReplacementBus copy, Simulation.SimRebinder rebinder, IReadOnlySet<object>? wiring)
    {
        copy._effects.EnsureCapacity(copy._effects.Count + _effects.Count);
        if (_madeFor.Count > 0) copy._madeFor.EnsureCapacity(copy._madeFor.Count + _madeFor.Count);
        for (var i = 0; i < _effects.Count; i++)
        {
            var effect = _effects[i];
            if (wiring?.Contains(effect) == true) continue;
            var made = rebinder.Rebind(effect)!;
            copy.AddRegistration(made);
            if (_staticOf.Count != 0 && _staticOf.TryGetValue(effect, out var permanent))
                copy._staticOf[made] = (Cards.Permanent)rebinder.Rebind(permanent)!;
            else if (_madeFor.TryGetValue(effect, out var card))
                copy._madeFor[made] = card is null ? null : rebinder.RebindCard(card);
        }
        foreach (var suppressor in _suppressors)
            copy.RegisterSuppressor((IDamagePreventionSuppressor)rebinder.Rebind(suppressor)!);
        if (UsedSince is { } used)
            copy.UsedSince = used.Select(item => new Spent(rebinder.Rebind(item.Effect)!,
                item.Recorded, (Cards.Card?)rebinder.Rebind(item.Card))).ToList();
    }

    /// <summary>CR 734.1 — while a cost is being paid, the "the next time" effects it used up
    /// (<see cref="Resume"/>); null otherwise.</summary>
    internal List<Spent>? UsedSince { get; set; }

    // Keep an origin only for as long as the payment can still be reversed.
    internal readonly record struct Spent(object Effect, bool Recorded, Cards.Card? Card);

    /// <summary>CR 734.1 — what used <paramref name="effect"/> up is undone.</summary>
    internal void Resume(Spent effect)
    {
        if (!_effects.Contains(effect.Effect)) AddRegistration(effect.Effect);
        if (effect.Recorded) _madeFor[effect.Effect] = effect.Card;
    }

    /// <summary>
    /// Find an already-registered <see cref="IReplacementEffect{TIntent}"/>
    /// whose <see cref="IReplacementEffect{TIntent}.Tag"/> matches
    /// <paramref name="tag"/> by reference equality, or null when no such
    /// effect is registered. Used by global-replacement factories
    /// (<see cref="FinalityCounterReplacement"/>) to make
    /// <c>Register</c> idempotent across factory calls without forcing
    /// callers to coordinate.
    /// </summary>
    public IReplacementEffect<TIntent>? FindByTag<TIntent>(object tag) where TIntent : class
    {
        if (tag == null) return null;
        return _effects
            .OfType<IReplacementEffect<TIntent>>()
            .FirstOrDefault(eff => ReferenceEquals(eff.Tag, tag));
    }

    /// <summary>
    /// Drop all replacement effects flagged as expiring at end of turn —
    /// per-turn shields like Fog ("prevent all combat damage this turn")
    /// and one-shot "prevent the next N damage this turn" effects.
    /// Called from <c>TurnDriver</c> during the cleanup step so the
    /// shield list parallels <see cref="ContinuousEffectsService.ExpireEndOfTurn"/>.
    /// </summary>
    public void ExpireEndOfTurn()
    {
        _effects.RemoveAll(e =>
        {
            if (e is not IEndOfTurnExpirable { ExpiresAtEndOfTurn: true }) return false;
            RegistrationVersion++;
            _madeFor.Remove(e);
            return true;
        });
        _suppressors.RemoveAll(s => s is IEndOfTurnExpirable eot && eot.ExpiresAtEndOfTurn);
    }

    /// <summary>CR 614.17 — whether a "can't" stops <paramref name="intent"/>
    /// from happening at all. Nothing is applied: for a rule that asks before
    /// it acts (a cost that can't be paid, CR 119.8).</summary>
    public bool Prohibits<TIntent>(TIntent intent) where TIntent : class
    {
        ArgumentNullException.ThrowIfNull(intent);
        return ApplicableNow(intent, Array.Empty<object>()) is { Count: > 0 } eligible && eligible[0].IsProhibition;
    }

    /// <summary>Damage that reaches the named recipient in the affected seat's preferred order (CR 616.1).
    /// A single forecast reads the board without spending a shield or changing state.</summary>
    internal int DamageArriving(DamageIntent hit, DamageProposal? proposal = null)
    {
        var result = PreviewSingleDamage(hit, proposal);
        return result?.Target == hit.Target ? Math.Max(0, result?.Amount ?? 0) : 0;
    }

    internal DamageIntent? PreviewSingleDamage(DamageIntent hit, DamageProposal? proposal = null, bool greatest = false)
    {
        if (!MayReplaceDamageTo(hit.Target) && !ProtectionDamagePrevention.Instance.Applies(hit, [])) return hit;
        if (proposal is not null) hit = WithPreviewDamageResources(hit, ImmutableSortedDictionary<DamageResource, int>.Empty, null, proposal);
        if (ApplicableNow(hit, []) is null) return hit;
        return PreferredDamageOrder(hit, greatest, preserveUseOrder: false) is { } order ? order.Result : hit;
    }

    /// <summary>
    /// Push an intent through the bus, in the order the affected player picks
    /// when it matters (CR 616.1, <see cref="OrderChooser"/>). Returns the
    /// transformed intent, or null if a replacement cancelled it.
    /// </summary>
    public TIntent? Apply<TIntent>(TIntent intent) where TIntent : class =>
        Run(intent);

    // Direct adds keep their no-choice policy when they join an awaited event.
    internal ZoneMoveIntent? ApplyDuringEntry(ZoneMoveIntent intent, Services.EntryBatch batch, Action<object>? onSkipped = null)
    {
        var completed = batch.Resume(intent);
        if (completed is { Prohibited: true }) return (ZoneMoveIntent?)completed.Event;
        using var chain = batch.StartChain(intent, completed);
        return Run(intent, skipChoices: onSkipped is not null, onSkipped: onSkipped, completed: completed, chain: chain, afterStep: step =>
        {
            if (step.Effect.OneShot || chain.HasContributions)
                chain.Save(step.Current, step.History, HistoryKey(step.Effect), step.Effect.IsProhibition);
        });
    }

    /// <summary>Apply a legacy move with no context for a replacement's own question.</summary>
    public TIntent? ApplyWithoutChoices<TIntent>(TIntent intent, Action<object>? onSkipped = null)
        where TIntent : class =>
        Run(intent, skipChoices: true, onSkipped: onSkipped);

    /// <summary>Apply a planned order, subject to the same eligibility and precedence as live choices.</summary>
    public TIntent? ApplyInOrder<TIntent>(TIntent intent, IReadOnlyList<IReplacementEffect<TIntent>> order)
        where TIntent : class
    {
        ArgumentNullException.ThrowIfNull(intent);
        ArgumentNullException.ThrowIfNull(order);
        return Run(intent, order);
    }

    public async ValueTask<TIntent?> ApplyAsync<TIntent>(TIntent intent, ResolutionContext ctx)
        where TIntent : class
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var batch = ctx.EntryBatch;
        var stateCheck = batch?.StateCheck is not null ? batch : null;
        var completed = batch?.Resume(intent);
        if (completed is { Prohibited: true }) return (TIntent?)completed.Event;
        var inherited = intent is DrawCardIntent or DrawCountIntent ? ctx.DrawReplacementHistory : [];
        var application = new Application<TIntent>(this, intent, completed, inherited, stateCheck);
        var group = (intent as DamageIntent)?.Group;
        Services.EntryBatch.ReplacementChain? chain = null;
        try
        {
            foreach (var step in application.Steps())
            {
                if (batch is not null) chain ??= batch.StartChain(intent, completed);
                // The order question and a replacement's own question can both suspend resolution.
                // Track this step's recipient, which may have changed after a redirection.
                var damage = step.Event as DamageIntent;
                var recipient = Cards.TrackedObject.Of(step.Event is DiscardCastMove discard ? discard.Card
                    : step.Event is DestroyIntent destruction ? destruction.Target : damage?.TargetPermanent);
                var asked = step.NeedsOrder ? step.Player : null;
                if (group is { CurrentHitIsValid: false }) return null;
                if (step.NeedsOrder)
                {
                    if (ctx.DecisionsOf(asked!) is { } decisions)
                    {
                        var question = new ChooseOption(asked!,
                            new DecisionContext(DecisionReason.ReplacementOrder) { View = ctx.Game?.AsSeenBy(asked!) }, step.Labels);
                        // CR 800.4a: a token creation for a departing player is abandoned. A departure
                        // by another seat can also change which replacements apply, so rebuild the order.
                        if (group is { HasValidity: true } || step.Event is TokenCreationIntent or DrawCardIntent or DrawCountIntent or DiscardCastMove
                            || step.Event is DestroyIntent { ByEffect: true })
                            question = question with
                            {
                                Context = question.Context with { Origin = ChoiceOrigin.Rule },
                                RebuildAfterDeparture = static _ => null,
                            };
                        var answer = await (stateCheck is null ? decisions.Ask(question, ctx.Ct)
                            : Services.EntryBatch.Ask(decisions, question, step.OfferedEffects, ctx.Ct)).ConfigureAwait(false);
                        if (group is { PreparationInvalidated: true }) return null;
                        if (answer is null)
                        {
                            // The event's affected player and available effects may have changed.
                            if (group is { CurrentHitIsValid: false } || Abandoned(step.Event, recipient, asked)
                                || asked!.Game is { } game && game.PlayersInGame.Count < 2) return null;
                            step.AskAgain();
                            continue;
                        }
                        step.Choose(answer[0]);
                    }
                    else step.Choose(stateCheck is null ? OrderChooser?.Invoke(asked!, step.Labels) ?? 0 : 0);
                }
                ctx.Ct.ThrowIfCancellationRequested();
                // Stop before spending a shield on an object that has gone.
                if (group is { CurrentHitIsValid: false } || Abandoned(step.Event, recipient, asked)) return null;
                // CR 614.5, 615.5: the effect has had its one opportunity; what it causes is a new event.
                UsedUp? used = null;
                chain?.BeginStep(step.Effect);
                try
                {
                    ValueTask<TIntent?> pending;
                    Enter(step.Effect);
                    try
                    {
                        if (stateCheck is not null && step.Effect.OneShot)
                        {
                            var effect = step.Effect;
                            stateCheck.ReserveReplacement(effect, () => TakeOneShot(effect));
                        }
                        else if (group is { HasValidity: true } && step.Effect.OneShot)
                        {
                            var effect = step.Effect;
                            group.ReserveUse(effect, () => TakeOneShot(effect));
                        }
                        else used = step.UseUp(skipChoices: false);
                        var replacementContext = step.Event is DrawCardIntent or DrawCountIntent
                            ? ctx.WithDrawReplacementHistory([.. step.History, HistoryKey(step.Effect)])
                            : ctx;
                        pending = ApplyIndependentPrevention(step.Effect, step.Event)
                            ? new ValueTask<TIntent?>(step.Event)
                            : step.Effect.ReplaceAsync(step.Event, step.History, replacementContext);
                    }
                    finally { Exit(); }
                    application.Current = await pending.ConfigureAwait(false);
                    if (application.Current is DamageIntent redirected) group?.TrackRecipient(redirected.Target);
                }
                catch { step.Restore(used); throw; }
                finally { chain?.EndStep(); }
                if (group is { CurrentHitIsValid: false } or { PreparationInvalidated: true })
                {
                    step.Restore(used);
                    return null;
                }
                if (application.Current is TokenCreationIntent { Controller.HasLost: true })
                {
                    step.Restore(used);
                    return null;
                }
                if (application.Current is DamageIntent result && (result.TargetPlayer?.HasLost == true
                    || (recipient?.IsGone == true && ReferenceEquals(result.Target, recipient.Card))))
                    application.Current = null;
                if (chain is not null && (step.Effect.OneShot || chain.HasContributions))
                    chain.Save(application.Current, step.History, HistoryKey(step.Effect), step.Effect.IsProhibition);
            }
        }
        finally { chain?.Dispose(); }
        if (application.Current is DrawCountIntent count && application.History.Count != inherited.Length)
            return (TIntent)(object)(count with { ReplacementHistory = [.. application.History] });
        return application.Current;
    }

    private TIntent? Run<TIntent>(TIntent intent, IReadOnlyList<IReplacementEffect<TIntent>>? plan = null,
        bool skipChoices = false, Action<object>? onSkipped = null, Services.EntryBatch.ReplacementResult? completed = null,
        Services.EntryBatch.ReplacementChain? chain = null, Action<Application<TIntent>>? afterStep = null) where TIntent : class
    {
        var application = new Application<TIntent>(this, intent, completed);
        foreach (var step in application.Steps(plan))
        {
            if (step.NeedsOrder)
            {
                if (skipChoices && step.Event is ZoneMoveIntent { ToZone: Zones.ZoneType.Battlefield } entry)
                {
                    if (entry.Card is Cards.Permanent incoming) CopyGifts.AbandonEntry(incoming);
                    throw new Events.UnsupportedGameActionException(
                        $"Ordering replacements for {entry.Card.Name} requires an awaited battlefield entry.");
                }
                var asked = step.Player!;
                var cost = intent as CounterAddIntent;
                var recipient = TrackedObject.Of(cost is { IsCost: true }
                    ? cost.Target : step.Event is DiscardCastMove discard ? discard.Card : (step.Event as DamageIntent)?.TargetPermanent);
                var departures = asked.Game?.DepartureCount;
                step.Choose(!skipChoices ? OrderChooser?.Invoke(asked, step.Labels) ?? 0 : 0);
                if (cost is { IsCost: true })
                {
                    // CR 400.7, 601.2h, 800.4a. Stop before using a one-shot on a lost payment.
                    if (cost.PutBy?.HasLost == true || recipient is not { IsGone: false })
                        throw new InvalidOperationException("The counter cost has lost its payer or permanent.");
                    // CR 614.17b, 118.11. A ban on the original action prevents payment.
                    // Once a replacement has applied, its result still pays the cost.
                    if (step.History.Count == 0 && Prohibits(cost))
                        throw new InvalidOperationException("Counters can no longer be put on this permanent.");
                    // CR 616.1. A departure can change the controller or the available replacements.
                    if (asked != step.Player || departures != asked.Game?.DepartureCount)
                    {
                        step.AskAgain();
                        continue;
                    }
                }
                // CR 104.3a, 800.4a: they can concede at that question. As in ApplyAsync, stop before
                // spending a shield on what has gone.
                if (Abandoned(step.Event, recipient, asked)) return null;
                if (step.Event is (LifeGainIntent or DiscardCastMove) && departures != asked.Game?.DepartureCount)
                {
                    step.AskAgain();
                    continue;
                }
            }
            // CR 614.5, 615.5: used up when it applies, before it acts, so what it causes is a new event.
            UsedUp? used = null;
            Enter(step.Effect);
            try
            {
                chain?.BeginStep(step.Effect);
                used = step.UseUp(skipChoices);
                if (skipChoices && step.Effect.RequiresChoice && !step.Effect.AsksOnEveryPath)
                {
                    application.Current = step.Effect.IfNotAsked(step.Event, step.History);
                    onSkipped?.Invoke(step.Effect);
                }
                else application.Current = ApplyIndependentPrevention(step.Effect, step.Event)
                    ? step.Event : step.Effect.Replace(step.Event, step.History);
            }
            catch
            {
                step.Restore(used);
                throw;
            }
            finally
            {
                chain?.EndStep();
                Exit();
            }
            afterStep?.Invoke(step);
        }
        return application.Current;
    }

    // CR 800.4a — what the event was to happen to has left the game, or it is a sacrifice by the
    // player asked, who has left: only a permanent's controller can sacrifice it (CR 701.21a).
    private static bool Abandoned(object intent, Cards.TrackedObject? recipient, Players.Player? asked) =>
        recipient?.IsGone == true
        || intent is DamageIntent { TargetPlayer.HasLost: true } or DestroyIntent { Consequence.IsAbandoned: true }
        || intent is LifeLossIntent { Target.HasLost: true } or LifeGainIntent { Target.HasLost: true }
            or TokenCreationIntent { Controller.HasLost: true }
        || intent is DrawCardIntent { Player.HasLost: true } or DrawCountIntent { Player.HasLost: true }
        || intent is ZoneMoveIntent { Sacrificed: true } && asked?.HasLost == true;

    // Where a used-up effect was, held on the stack of the step that runs it: no allocation.
    private readonly record struct UsedUp(int Index, bool Recorded, Cards.Card? Card);

    internal void ConsumeRedirection(DamageRedirection effect) => TakeOneShot(effect);

    private UsedUp? TakeOneShot(object effect)
    {
        var index = _effects.IndexOf(effect);
        if (index < 0) return null;
        _effects.RemoveAt(index);
        RegistrationVersion++;
        var recorded = _madeFor.Remove(effect, out var card);
        UsedSince?.Add(new Spent(effect, recorded, card));
        return new UsedUp(index, recorded, card);
    }

    // One more replacement is running on this thread. Only synchronous nesting can overflow the stack, so
    // the count wraps the synchronous part of a call alone: no AsyncLocal, no allocation.
    private void Enter(object effect)
    {
        if (_replacing >= MaxNestedReplacements)
            throw new ReplacementLoopException(
                $"More than {MaxNestedReplacements} replacements nested inside one another (CR 614.5, 104.4b): {effect.GetType().Name} ({SourceName(effect)})");
        _replacing++;
    }

    private void Exit() => _replacing--;

    // CR 614.5, 616.1a-f. Yield one eligible decision at a time. The caller supplies its
    // answer and replacement result before eligibility is calculated again.
    private sealed class Application<TIntent>(ReplacementBus bus, TIntent intent,
        Services.EntryBatch.ReplacementResult? completed = null, ImmutableArray<object> inherited = default,
        Services.EntryBatch? stateCheck = null) where TIntent : class
    {
        private IReadOnlyList<object>? _applied = completed is not null ? new List<object>(completed.Applied)
            : inherited.IsDefaultOrEmpty ? null : inherited;
        private IReadOnlyList<ReplacementChoice<TIntent>> _choices = [];
        private bool _askAgain;
        public TIntent? Current { get; set; } = completed is null ? intent : (TIntent?)completed.Event;
        public TIntent Event => Current!;
        public IReplacementEffect<TIntent> Effect { get; private set; } = null!;
        public Players.Player? Player => Affected(Event);
        public bool NeedsOrder => _choices.Count > 1 && Player is not null;
        public IReadOnlyList<string> Labels => ReplacementBus.Labels(_choices);
        public object[] OfferedEffects => _choices.Select(choice => choice.Effects[0] is RegenerationShieldEffect { IsStored: true }
            ? typeof(RegenerationShieldEffect) : (object)choice.Effects[0]).ToArray();
        public IReadOnlyList<object> History => _applied ?? (IReadOnlyList<object>)Array.Empty<object>();
        public void Choose(int pick) => Effect = Pick(_choices, pick);
        public void AskAgain() => _askAgain = true;

        /// <summary>CR 614.5, 615.5 — a "the next time" effect is used up when it is applied, before its
        /// <c>Replace</c> runs: it has had its one opportunity, and what it then does (a rider that deals damage)
        /// is a new event it no longer sees. A cost being paid may take it back (CR 734.1,
        /// <see cref="Resume"/>). Call it once, when the effect is chosen. Returns what puts it back, or null when
        /// nothing was used up.</summary>
        public UsedUp? UseUp(bool skipChoices)
        {
            if (!Effect.OneShot || (skipChoices && Effect.RequiresChoice && !Effect.AsksOnEveryPath)) return null;
            return bus.TakeOneShot(Effect);
        }

        /// <summary>The effect did not finish (an exception, a question cancelled): it is registered again where it
        /// was, and the cost being paid no longer holds it as used.</summary>
        public void Restore(UsedUp? used)
        {
            if (used is not { } back) return;
            bus._effects.Insert(Math.Min(back.Index, bus._effects.Count), Effect);
            bus.RegistrationVersion++;
            if (back.Recorded) bus._madeFor[Effect] = back.Card;
            bus.UsedSince?.RemoveAll(spent => ReferenceEquals(spent.Effect, Effect));
        }

        public IEnumerable<Application<TIntent>> Steps(IReadOnlyList<IReplacementEffect<TIntent>>? plan = null)
        {
            var cap = StepsPerEvent + bus._effects.Count;
            var steps = 0;
            var appliedEntryKeywords = 0;
            object? entryKeywords = null;
            while (Current is { } current && bus.ApplicableNow(current, History, ref entryKeywords, stateCheck) is { } eligible)
            {
                var allowance = cap + appliedEntryKeywords + RemainingEntryKeywords(entryKeywords);
                if (++steps > allowance) throw Endless<TIntent>(allowance, History);
                Effect = eligible[0];
                _choices = [];
                if (eligible.Count > 1)
                {
                    if (plan is not null) Effect = PlannedEffect(plan, eligible);
                    else _choices = bus.ChoicesAt(current, History, eligible, stateCheck);
                }
                var prohibited = Effect.IsProhibition;
                var before = current as ZoneMoveIntent;
                var previousCopy = EntryCopy(before);
                yield return this;
                if (_askAgain)
                {
                    _askAgain = false;
                    steps--;
                    continue;
                }
                if (before?.ToZone == Zones.ZoneType.Battlefield && Current is ZoneMoveIntent after)
                    VerifyEntryStep(Effect, before, after, previousCopy);
                if (prohibited) yield break;
                if (_applied is not List<object> applied) _applied = applied = [.. History];
                applied.Add(HistoryKey(Effect));
                if (Effect is BloodthirstReplacement or UnleashReplacement or RiotReplacement) appliedEntryKeywords++;
            }
        }
    }

    private static IReplacementEffect<TIntent> PlannedEffect<TIntent>(
        IReadOnlyList<IReplacementEffect<TIntent>> plan, List<IReplacementEffect<TIntent>> eligible) where TIntent : class
    {
        foreach (var planned in plan)
            foreach (var candidate in eligible)
                if (Equals(candidate, planned) || SameOffer(candidate, planned)) return candidate;
        return eligible[0];
    }

    private static bool SameOffer<TIntent>(IReplacementEffect<TIntent> first, IReplacementEffect<TIntent> second)
        where TIntent : class =>
        ReferenceEquals(first, second)
        || first is BloodthirstReplacement && second is BloodthirstReplacement && Equals(first.Tag, second.Tag)
        || first is UnleashReplacement && second is UnleashReplacement && Equals(first.Tag, second.Tag)
        || first is RiotReplacement && second is RiotReplacement && Equals(first.Tag, second.Tag);

    private static ReplacementLoopException Endless<TIntent>(int cap, IReadOnlyList<object> history) =>
        new($"More than {cap} replacement steps for one {typeof(TIntent).Name} (CR 614.5). Applied: "
            + string.Join(", ", history.Select(key => key.GetType().Name).Distinct()));

    private static CopyGifts? EntryCopy(ZoneMoveIntent? move) =>
        move is { ToZone: Zones.ZoneType.Battlefield, Card: Cards.Permanent { ActiveEffects.HasRegisteredCopyEffect: true } card }
            ? CopyGifts.Latest(card.ActiveEffects!, card, asEntering: true)?.Copy : null;

    private static void VerifyEntryStep(IReplacementEffect effect, ZoneMoveIntent before, ZoneMoveIntent after,
        CopyGifts? previousCopy)
    {
        var step = effect.Step;
        if (after.ToZone != Zones.ZoneType.Battlefield) return;
        var required = before.Controller != after.Controller ? ReplacementStep.IncomingControl
            : !ReferenceEquals(previousCopy, EntryCopy(after)) ? ReplacementStep.EnterAsCopy
            : !before.EntersTransformed && after.EntersTransformed ? ReplacementStep.EnterBackFaceUp
            : ReplacementStep.Other;
        if (step > required)
            throw new InvalidOperationException($"Entry replacement declared {step} but changed the event at {required}.");
        // What it copied may carry this same ability again: without an identity for it, the
        // carried one would apply too, and so on.
        if (required == ReplacementStep.EnterAsCopy && CopyEntryOf(effect) is null)
            throw new InvalidOperationException(
                $"{effect.GetType().Name} changes the entrant's copy but has no CopyEntryAbility; CR 614.5.");
    }

    private static CopyEntryAbility? CopyEntryOf(object effect) => effect switch
    {
        ICopyEntryReplacement copy => copy.Ability,
        Definitions.IFaceReplacement face => face.CopyEntry,
        _ => null,
    };

    /// <summary>CR 614.5 — what an effect that has had its opportunity is remembered as.</summary>
    private static object HistoryKey<TIntent>(IReplacementEffect<TIntent> effect) where TIntent : class =>
        (object?)CopyEntryOf(effect) ?? effect.Tag ?? effect;

    // A single reference covers the common case. Bundle only when more than one keyword needs an offer.
    private sealed record EntryKeywords(BloodthirstReplacement.Entry? Bloodthirst,
        EntryKeywordChoices<UnleashReplacement>? Unleash, EntryKeywordChoices<RiotReplacement>? Riot)
    {
        internal int Remaining => (Bloodthirst?.Remaining ?? 0) + (Unleash?.Remaining ?? 0) + (Riot?.Remaining ?? 0);
    }

    private static BloodthirstReplacement.Entry? BloodthirstEntry(object? entryKeywords) =>
        entryKeywords as BloodthirstReplacement.Entry ?? (entryKeywords as EntryKeywords)?.Bloodthirst;

    private static int RemainingEntryKeywords(object? entryKeywords) => entryKeywords switch
    {
        BloodthirstReplacement.Entry bloodthirst => bloodthirst.Remaining,
        EntryKeywordChoices<UnleashReplacement> unleash => unleash.Remaining,
        EntryKeywordChoices<RiotReplacement> riot => riot.Remaining,
        EntryKeywords combined => combined.Remaining,
        _ => 0,
    };

    private List<IReplacementEffect<TIntent>>? ApplicableNow<TIntent>(TIntent intent, IReadOnlyList<object> history,
        Services.EntryBatch? stateCheck = null)
        where TIntent : class
    {
        object? entryKeywords = null;
        return ApplicableNow(intent, history, ref entryKeywords, stateCheck);
    }

    private List<IReplacementEffect<TIntent>>? ApplicableNow<TIntent>(TIntent intent, IReadOnlyList<object> history,
        ref object? entryKeywords, Services.EntryBatch? stateCheck = null) where TIntent : class
    {
        // CR 119.10, 614.6: zero and a replacement loss are no longer gains.
        if (intent is LifeGainIntent { Amount: <= 0 }) return null;
        var damage = intent as DamageIntent;
        var unpreventable = damage is not null && CantBePrevented(damage);
        List<IReplacementEffect<TIntent>>? result = null;
        var earliest = ReplacementStep.Other;
        var prohibited = false;
        var entering = intent is ZoneMoveIntent { ToZone: Zones.ZoneType.Battlefield } move
            && move.FromZone != Zones.ZoneType.Battlefield ? move.Card as Cards.Permanent : null;
        Layers.ObjectCharacteristics? entrant = null;
        bool readEntrant = false;

        void Consider(object raw, int registration = -1)
        {
            if (raw is not IReplacementEffect<TIntent> effect || AlreadyApplied(effect, history)
                || stateCheck?.HasReservedReplacement(effect) == true
                || damage?.IsReserved(effect) == true
                || (unpreventable && effect is IDamagePrevention or Definitions.IFaceReplacement { PreventsDamage: true }
                    && IndependentPrevention(effect) is null)
                || ItsAbilityIsLost(raw) || !effect.Applies(intent, history))
                return;

            if (entering is not null && ReferenceEquals(effect.EntryAbilitySource, entering))
            {
                if (entering.IsFaceDown) return;
                if (!readEntrant)
                {
                    entrant = Layers.Legacy.LegacyBoard.EntryCharacteristics((ZoneMoveIntent)(object)intent,
                        Layers.CharacteristicSet.Abilities, this);
                    readEntrant = true;
                }
                if (entrant is not null && !entrant.HasEntryAbility(registration)) return;
            }

            if (prohibited && !effect.IsProhibition) return;
            if (effect.IsProhibition ? !prohibited : effect.Step < earliest)
            {
                result?.Clear();
                earliest = effect.Step;
                prohibited = effect.IsProhibition;
            }

            if (prohibited || effect.Step == earliest)
                (result ??= []).Add(effect);
        }

        if (intent is DamageIntent hit)
        {
            Consider(ProtectionDamagePrevention.Instance);
            if (hit.TargetPermanent is { } struck && ShieldCounter.Protects(struck)) Consider(new ShieldCounter.DamagePrevention(struck));
        }
        if (intent is DestroyIntent destruction)
        {
            if (destruction.ByEffect) Consider(ShieldCounter.Destroy);
            if (destruction.StoredShield is { } shield) Consider(shield);
        }
        if (intent is DiscardCastMove { ToZone: Zones.ZoneType.Graveyard, MadnessPrice: not null })
            Consider(DiscardCastMove.ExileForMadness);
        if (entering is { MdfcState: not null }) Consider(Keywords.DayboundEntry.Instance);
        if (intent is Spells.SpellResolutionMove resolving)
        {
            if (resolving.Rebound) Consider(Spells.SpellResolutionMove.ExileForRebound);
            if (resolving.Buyback) Consider(Spells.SpellResolutionMove.ReturnForBuyback);
            if (resolving.ExileOnExit) Consider(Spells.SpellResolutionMove.ExileForAlternativePrice);
        }
        for (int i = 0; i < _effects.Count; i++) Consider(_effects[i], i);
        if (!prohibited && earliest == ReplacementStep.Other && entering is not null && intent is ZoneMoveIntent entry)
        {
            if (entry is ZoneMoveIntent.WithConditionalCounters { ConditionalCounters: var counters }) Consider(counters);
            var bloodthirst = BloodthirstEntry(entryKeywords);
            var unleash = entryKeywords as EntryKeywordChoices<UnleashReplacement> ?? (entryKeywords as EntryKeywords)?.Unleash;
            var riot = entryKeywords as EntryKeywordChoices<RiotReplacement> ?? (entryKeywords as EntryKeywords)?.Riot;
            if ((bloodthirst is not null || BloodthirstReplacement.MayApply(entry, entering))
                && (bloodthirst ??= new()).Next(entry, entering, history, this, ref readEntrant, ref entrant)
                    is IReplacementEffect<TIntent> addition)
                (result ??= []).Add(addition);
            // Instances of an optional entry keyword offer the same choice. Expose one per keyword at a time.
            if ((unleash is not null || UnleashReplacement.MayApply(entry, entering))
                && (unleash ??= UnleashReplacement.Choices()).Next(entry, entering, history, this, ref readEntrant, ref entrant)
                    is IReplacementEffect<TIntent> optional)
                (result ??= []).Add(optional);

            if ((riot is not null || RiotReplacement.MayApply(entry, entering))
                && (riot ??= RiotReplacement.Choices()).Next(entry, entering, history, this, ref readEntrant, ref entrant)
                    is IReplacementEffect<TIntent> riotChoice)
                (result ??= []).Add(riotChoice);

            if (entryKeywords is not EntryKeywords same
                || !ReferenceEquals(same.Bloodthirst, bloodthirst) || !ReferenceEquals(same.Unleash, unleash)
                || !ReferenceEquals(same.Riot, riot))
                entryKeywords = (bloodthirst is not null && (unleash is not null || riot is not null))
                    || (unleash is not null && riot is not null)
                    ? new EntryKeywords(bloodthirst, unleash, riot)
                    : (object?)bloodthirst ?? (object?)unleash ?? riot;
        }
        return result;
    }

    /// <summary>CR 614.5 — whether <paramref name="eff"/> has had its turn
    /// with this event. One that may apply more than once (CR 903.9b) has had
    /// it only while it is the last one applied: once another replacement has
    /// changed the event, it is looked at again.</summary>
    private static bool AlreadyApplied<TIntent>(IReplacementEffect<TIntent> eff, IReadOnlyList<object> history)
        where TIntent : class
    {
        var key = HistoryKey(eff);
        if (!history.Contains(key)) return false;
        return !eff.MayApplyMoreThanOnce || Equals(history[^1], key);
    }

    /// <summary>
    /// CR 616.1 — the orders the affected player chooses among: one for each
    /// different thing that can happen, best for them first. Fewer than two
    /// means there is nothing to choose. An effect that asks a question is offered
    /// by name when its outcome cannot be previewed.
    /// </summary>
    public IReadOnlyList<ReplacementChoice<TIntent>> Choices<TIntent>(TIntent intent) where TIntent : class
    {
        ArgumentNullException.ThrowIfNull(intent);
        var eligible = ApplicableNow(intent, Array.Empty<object>());
        return eligible is { Count: > 1 } ? ChoicesAt(intent, Array.Empty<object>(), eligible) : [];
    }

    private IReadOnlyList<ReplacementChoice<TIntent>> ChoicesAt<TIntent>(
        TIntent intent, IReadOnlyList<object> history, List<IReplacementEffect<TIntent>> eligible,
        Services.EntryBatch? stateCheck = null) where TIntent : class
    {
        // CR 616.1: the drawer chooses the next single-draw replacement. A substitute can contain
        // arbitrary instructions and fresh questions, so there is no outcome tree to preview.
        if (intent is DrawCardIntent draw)
            return DrawChoices(draw, eligible);

        // Pure token multipliers commute, including for mixed creations (CR 616.1).
        if (intent is TokenCreationIntent { ByEffect: true } && eligible.All(static effect => effect is
                TokenDoublerReplacement or ModifyTokenCreation { IsUnfilteredMultiplier: true }
                or Definitions.FaceReplacement<TokenCreationIntent>
                    { Inner: ModifyTokenCreation { IsUnfilteredMultiplier: true } }))
            return [];

        if (intent is LifeGainIntent gain && LifeGainChoices(gain, eligible) is { } lifeChoices)
            return lifeChoices;

        // Identical standing damage reductions commute (CR 616.1). With no other
        // damage replacement to distinguish them, no order or preview tree is needed.
        if (_hasStandingDamageRegistration && intent is DamageIntent
            && eligible[0] is Definitions.FaceReplacement<DamageIntent>
                { Inner: Definitions.StaticDamagePreventionDef.StandingDamageShield first }
            && eligible.All(choice => SameReduction(choice, first))
            && _effects.TrueForAll(effect => effect is not IReplacementEffect<DamageIntent> || SameReduction(effect, first)))
            return [];

        static bool SameReduction(object effect, Definitions.StaticDamagePreventionDef.StandingDamageShield first) =>
            effect is Definitions.FaceReplacement<DamageIntent> { Inner: Definitions.StaticDamagePreventionDef.StandingDamageShield shield }
            && shield.Reduction == first.Reduction;

        // PreviewOrders stops at an optional entry question.
        if (eligible[^1] is UnleashReplacement or RiotReplacement)
            return eligible.Select(effect => new ReplacementChoice<TIntent>(SourceName(effect), [effect])).ToArray();

        var (orders, complete) = PreviewOrders(intent, history, maxOrders: 120, stateCheck: stateCheck);
        if (intent is not IReplaceableEvent happening)
            return eligible.Select(effect => new ReplacementChoice<TIntent>(SourceName(effect), [effect])).ToArray();

        var outcomes = orders.Select(order => Describe(happening, order)).ToList();
        if (!complete)
        {
            // A prefix may say what happens before the next question, but
            // cannot rule out any of the choices at the current step.
            return eligible.Select(effect =>
            {
                var previews = outcomes.Where(outcome => SameOffer(outcome.Order.Effects[0], effect))
                    .DistinctBy(outcome => outcome.Key).Take(2).ToArray();
                return previews.Length == 1
                    ? new ReplacementChoice<TIntent>(DescribeOrder(previews[0].Order, previews[0].Text), [effect])
                    : new ReplacementChoice<TIntent>(SourceName(effect), [effect]);
            }).ToArray();
        }
        // Identical words can describe using up different copies of the same shield.
        // Only a pure rewrite with the same resulting event proves the choices interchangeable.
        if (outcomes.DistinctBy(outcome => outcome.Key).Count() < 2 &&
            orders.All(order => order.Instead.Count == 0 && order.Effects.All(effect => !effect.OneShot))) return [];

        // Choose the next effect. A complete preview can describe the result
        // when that choice has only one possible continuation.
        return outcomes.OrderByDescending(outcome => outcome.Preference)
            .ThenBy(outcome => outcome.Order.Instead.Count)
            .GroupBy(outcome => outcome.Order.Effects[0])
            .Select(group =>
            {
                var first = group.First();
                var label = group.Select(outcome => outcome.Key).Distinct().Skip(1).Any()
                    ? SourceName(group.Key)
                    : DescribeOrder(first.Order, first.Text);
                return new ReplacementChoice<TIntent>(label, first.Order.Effects);
            }).ToArray();
    }

    private static IReadOnlyList<ReplacementChoice<TIntent>> DrawChoices<TIntent>(
        DrawCardIntent draw, IReadOnlyList<IReplacementEffect<TIntent>> eligible) where TIntent : class
    {
        if (eligible[0].IsProhibition) return [];
        var first = 0;
        if (draw.Player.Zones.Library.Count == 0)
        {
            for (var index = 0; index < eligible.Count; index++)
                if (eligible[index] is IReplacementEffect<DrawCardIntent> single && SavesFromEmptyLibrary(single, draw.Player))
                {
                    first = index;
                    break;
                }
        }
        var choices = new ReplacementChoice<TIntent>[eligible.Count];
        choices[0] = new(SourceName(eligible[first]), [eligible[first]]);
        for (int index = 0, next = 1; index < eligible.Count; index++)
            if (index != first) choices[next++] = new(SourceName(eligible[index]), [eligible[index]]);
        return choices;
    }

    private static string DescribeOrder<TIntent>(ReplacementOrder<TIntent> order, string outcome) where TIntent : class =>
        $"{string.Join(", then ", order.Effects.Select(SourceName))}: {outcome}";

    private static ((string Text, object? Detail) Key, string Text, int Preference, ReplacementOrder<TIntent> Order)
        Describe<TIntent>(IReplaceableEvent initial, ReplacementOrder<TIntent> order) where TIntent : class
    {
        var result = order.Result as IReplaceableEvent;
        var text = result?.Outcome ?? initial.CancelledOutcome;
        if (order.Instead.Count > 0) text += $" ({string.Join(", ", order.Instead)})";
        // The label already compares counter amounts by kind. The immutable bag's own
        // equality is by reference; compare the rest of the event as a value.
        object? detail = order.Result switch
        {
            ZoneMoveIntent move => move with { CountersOnEnter = System.Collections.Immutable.ImmutableDictionary<Counters.CounterType, int>.Empty },
            TokenCreationIntent creation => creation.CompletedOutcome(),
            _ => order.Result,
        };
        var keyText = order.Result is TokenCreationIntent ? string.Join(", ", order.Instead) : text;
        return ((keyText, detail), text, result?.Preference ?? initial.CancelledPreference, order);
    }

    private static Majik.Core.Players.Player? Affected(object intent) => (intent as IReplaceableEvent)?.AffectedPlayer;

    private static IReadOnlyList<string> Labels<TIntent>(IReadOnlyList<ReplacementChoice<TIntent>> choices)
        where TIntent : class =>
        choices.Select(c => c.Label).ToList();

    private static IReplacementEffect<TIntent> Pick<TIntent>(
        IReadOnlyList<ReplacementChoice<TIntent>> choices, int index) where TIntent : class =>
        choices[index >= 0 && index < choices.Count ? index : 0].Effects[0];

    // A replacement with no card to name (a spell's shield) reads as its
    // class name in words.
    internal static string SourceName(object effect) =>
        (effect as IReplacementSource)?.SourceName
        ?? System.Text.RegularExpressions.Regex.Replace(
            effect.GetType().Name.Split('`')[0], "(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ");

    /// <summary>
    /// #4425 — CR 616.1: every order in which the replacements could be applied
    /// to <paramref name="intent"/>. After each one is applied the applicable
    /// set is checked again (CR 616.1f), so an order is a path through those
    /// choices; each ends in its result (null: the event was cancelled).
    /// Nothing is changed: only <see cref="IReplacementEffect{TIntent}.Preview"/>
    /// is evaluated. Orders that reach the same event with the same
    /// replacements used continue identically, so only the first is followed
    /// (#4428): every distinct result is still listed, however many
    /// replacements apply. At most <paramref name="maxOrders"/> are listed.
    /// Paths that require an answer cannot be previewed.
    /// </summary>
    public IReadOnlyList<ReplacementOrder<TIntent>> Orders<TIntent>(TIntent intent, int? maxOrders = 120)
        where TIntent : class
    {
        ArgumentNullException.ThrowIfNull(intent);
        return PreviewOrders(intent, Array.Empty<object>(), maxOrders).Orders;
    }

    // CR 605.4a, 614–616. Each ordering retains its own life loss and shield use.
    // The temporary damage group reads reservations without consuming live effects.
    internal IEnumerable<PaymentDamagePath?> PreviewPaymentDamage(DamageIntent hit, PaymentDamageView view,
        PaymentDamagePath prefix, int depth = 0)
    {
        if (depth >= StepsPerEvent)
        {
            yield return null;
            yield break;
        }
        // CR 702.16e. Protection is a standing rule, absent from _effects.
        // Use ApplicableNow for it as well, including CR 615.12 suppression.
        hit = hit with { PaymentView = view };
        if (!MayReplaceDamageTo(hit.Target) && !ProtectionDamagePrevention.Instance.Applies(hit, []))
        {
            var loss = PreviewDamageLife(hit, view.Payer);
            yield return loss is { } amount ? prefix with { LifeLost = prefix.LifeLost + amount } : null;
            yield break;
        }

        hit = WithPreviewDamageResources(hit, prefix.ShieldUse, view.Departed.Contains);
        // An identical resulting hit can still spend different amounts from
        // individual pools. Only coalesce once that footprint is known.
        var preserveUseOrder = ShieldCounter.Protects(hit.Target) || HasDamageRedirection()
            || _effects.OfType<IReplacementEffect<DamageIntent>>().Any(IsSpendable);
        var (orders, complete) = PreviewOrders(hit, Array.Empty<object>(), maxOrders: 120, preserveUseOrder: preserveUseOrder);
        if (!complete || orders.Count == 0)
        {
            yield return null;
            yield break;
        }
        foreach (var order in orders)
        {
            if (PreviewDamageLife(order.Result, view.Payer) is not { } loss
                || DamageOrderResources(hit, order, prefix.ShieldUse) is not { } remaining)
            {
                yield return null;
                continue;
            }
            var path = new PaymentDamagePath(prefix.LifeLost + loss, remaining.Used);
            switch (remaining.Aftermath)
            {
                case DamageIntent returned:
                    foreach (var result in PreviewPaymentDamage(returned, view with { Life = view.Life - loss }, path, depth + 1))
                        yield return result;
                    break;
                case LifeGainIntent gain when ReferenceEquals(gain.Target, view.Payer):
                    yield return MinimumLifeGain(gain) is { } amount ? path with { LifeLost = path.LifeLost - amount } : null;
                    break;
                default:
                    yield return path;
                    break;
            }
        }
    }

    /// <summary>Read consecutive visible damage events without spending prevention or one-shot replacements on the board
    /// (CR 614–616). Each caller supplies events in the order it projects them.</summary>
    public Func<DamageIntent, DamageIntent?> PreviewDamageSequence(bool greatest)
    {
        var used = ImmutableSortedDictionary<DamageResource, int>.Empty;
        return hit => PreviewDamageHit(hit, greatest, ref used, null, null);
    }

    // Equal step numbers share the counter snapshot for simultaneous damage (CR 120.4b, 510.2).
    internal Func<DamageIntent, DamageProposal?, int, DamageIntent?> PreviewProposedDamageSequence(bool greatest, Func<ICard, bool>? departed = null)
    {
        var used = ImmutableSortedDictionary<DamageResource, int>.Empty;
        var beforeStep = used;
        var step = 0;
        return (hit, proposal, strikeStep) =>
        {
            if (strikeStep == 0 || strikeStep != step) beforeStep = used;
            step = strikeStep;
            return PreviewDamageHit(hit, greatest, ref used, departed, proposal, beforeStep);
        };
    }

    private DamageIntent? PreviewDamageHit(DamageIntent hit, bool greatest, ref ImmutableSortedDictionary<DamageResource, int> used,
        Func<ICard, bool>? departed, DamageProposal? proposal, ImmutableSortedDictionary<DamageResource, int>? counterAtStart = null)
    {
        if (!MayReplaceDamageTo(hit.Target) && !ProtectionDamagePrevention.Instance.Applies(hit, [])) return hit;
        hit = WithPreviewDamageResources(hit, used, departed, proposal, counterAtStart);
        if (ApplicableNow(hit, []) is null || PreferredDamageOrder(hit, greatest, preserveUseOrder: true) is not { } order)
            return hit;
        if (DamageOrderResources(hit, order, used, counterAtStart) is { } resources) used = resources.Used;
        return order.Result;
    }

    /// <summary>What a bot has forecast in the combat decision under way on this game's board, else null.</summary>
    [Simulation.NotCopied(Simulation.CopyRule.Transient, "A copy's bots start their own combat decision.")]
    internal Players.Agents.StandingDamageForecast.CombatForecast? CombatDecision;

    [Simulation.NotCopied(Simulation.CopyRule.Transient, "Measures forecast searches in this game only.")]
    internal Action? MeasureDamagePreview;

    private ReplacementOrder<DamageIntent>? PreferredDamageOrder(DamageIntent hit, bool greatest, bool preserveUseOrder)
    {
        MeasureDamagePreview?.Invoke();
        if (!HasDamageRedirection())
        {
            var (ordinary, _) = PreviewOrders(hit, [], maxOrders: 120, preserveUseOrder: preserveUseOrder,
                best: greatest ? null : static result => result is null || result.Amount == 0);
            return greatest ? ordinary.MaxBy(static order => order.Result?.Amount ?? 0)
                : ordinary.MinBy(static order => order.Result?.Amount ?? 0);
        }
        var original = hit.Target;
        var (orders, _) = PreviewOrders(hit, [], maxOrders: 120, preserveUseOrder: preserveUseOrder,
            best: greatest ? null : result => Arriving(result) == 0);
        return greatest ? orders.MaxBy(order => Arriving(order.Result)) : orders.MinBy(order => Arriving(order.Result));

        int Arriving(DamageIntent? result) => result?.Target == original ? result?.Amount ?? 0 : 0;
    }

    private DamageIntent WithPreviewDamageResources(DamageIntent hit, ImmutableSortedDictionary<DamageResource, int> used,
        Func<ICard, bool>? departed, DamageProposal? proposal = null,
        ImmutableSortedDictionary<DamageResource, int>? counterAtStart = null)
    {
        var validity = new DamageValidity(static _ => true, static () => { });
        var group = new ForecastDamageGroup(validity, proposal) { Departed = departed, UsedAtStart = counterAtStart ?? used };
        group.Begin(0, 0, 0, hit.Target!);
        for (var i = 0; i < _effects.Count; i++)
        {
            if (_effects[i] is not IReplacementEffect<DamageIntent> effect) continue;
            if ((effect as IReplacementSource)?.Source is { } source && departed?.Invoke(source) == true
                || CounterPrevention(effect) is { } counter && departed?.Invoke(counter.Target) == true)
                group.ReserveUse(effect, static () => { });
            else if (used.TryGetValue((i, default, 0), out var spent))
            {
                if (effect.OneShot) group.ReserveUse(effect, static () => { });
                else if (FiniteShield(effect) is { } shield) group.ReservePrevention(shield, spent);
                else if (CounterPrevention(effect) is { } counters && counters.RequiresCounter
                    && counters.Target.Counters.Count(counters.Counter) <= (counterAtStart?.GetValueOrDefault((i, default, 0)) ?? spent))
                    group.ReserveUse(effect, static () => { });
            }
        }

        return hit with { Group = group };
    }

    private (ImmutableSortedDictionary<DamageResource, int> Used, IReplaceableEvent? Aftermath)? DamageOrderResources(
        DamageIntent hit, ReplacementOrder<DamageIntent> order, ImmutableSortedDictionary<DamageResource, int> used,
        ImmutableSortedDictionary<DamageResource, int>? counterAtStart = null)
    {
        if (!order.Effects.Any(IsSpendable)) return (used, null);

        IReplaceableEvent? aftermath = null;
        DamageIntent? current = hit;
        var history = new List<object>();
        foreach (var effect in order.Effects)
        {
            if (current is null) break;
            var index = _effects.IndexOf(effect);
            if (effect is ShieldCounter.DamagePrevention { Bearer: var target })
            {
                var resource = ShieldResource(target);
                var spent = used.GetValueOrDefault(resource);
                if (counterAtStart is null || counterAtStart.GetValueOrDefault(resource) == spent)
                    used = used.SetItem(resource, spent + 1);
            }
            else if (index >= 0)
            {
                DamageResource resource = (index, default, 0);
                var spent = used.GetValueOrDefault(resource);
                var consumed = effect.OneShot ? 1 : FiniteShield(effect) is { } shield
                    ? current.PreventionAmount(shield) : CounterPrevention(effect) is { } counters
                    ? counters.RemovePerPoint ? current.Amount
                    : counterAtStart is null || counterAtStart.GetValueOrDefault(resource) == spent ? 1 : 0
                    : 0;
                if (consumed > 0) used = used.SetItem(resource, spent + consumed);
            }
            if (PreventionShield(effect) is { } prevention)
            {
                // An arbitrary callback has no side-effect-free declaration.
                if (prevention.OnPrevent is not null) return null;
                aftermath = prevention.AftermathFor(current);
            }
            current = PreviewEffect(effect, current, history);
            history.Add(HistoryKey(effect));
        }
        return (used, aftermath);
    }

    private static IIndependentDamagePrevention? IndependentPrevention(object effect) =>
        (effect is Definitions.FaceReplacement<DamageIntent> face ? face.Inner : effect) as IIndependentDamagePrevention;

    private bool ApplyIndependentPrevention(object effect, object intent)
    {
        if (intent is not DamageIntent hit || IndependentPrevention(effect) is not { } rider || !CantBePrevented(hit))
            return false;
        rider.ApplyRider(hit);
        return true;
    }

    private TIntent? PreviewEffect<TIntent>(IReplacementEffect<TIntent> effect, TIntent intent, IReadOnlyList<object> history)
        where TIntent : class => intent is DamageIntent hit && IndependentPrevention(effect) is not null && CantBePrevented(hit)
            ? intent : effect.Preview(intent, history);

    private static CounterDamagePrevention? CounterPrevention(object effect) =>
        (effect is Definitions.FaceReplacement<DamageIntent> face ? face.Inner : effect) as CounterDamagePrevention;

    // CR 122.1c, 400.7. The intrinsic rule has no registration index and spends the recipient's counter.
    internal static DamageResource ShieldResource(Permanent target) => (-1, target.Ref.CardId, target.Ref.Incarnation);

    private static bool IsSpendable(IReplacementEffect<DamageIntent> effect) =>
        effect is ShieldCounter.DamagePrevention || effect.OneShot || FiniteShield(effect) is not null
        || PreventionShield(effect) is not null || CounterPrevention(effect) is not null;

    private static PreventNextDamageFromChosenSourceShield? PreventionShield(IReplacementEffect<DamageIntent> effect) =>
        (effect is Definitions.FaceReplacement<DamageIntent> face ? face.Inner : effect) as PreventNextDamageFromChosenSourceShield;

    private static IFiniteDamagePrevention? FiniteShield(IReplacementEffect<DamageIntent> effect) =>
        (effect is Definitions.FaceReplacement<DamageIntent> face ? face.Inner : effect) as IFiniteDamagePrevention;

    internal static int? PaymentLifeLost(DamageIntent hit, Player payer) =>
        ReferenceEquals(hit.TargetPlayer, payer) && hit.SourceInfo?.PoisonToPlayers != true ? Math.Max(0, hit.Amount) : 0;

    private int? PreviewDamageLife(DamageIntent? hit, Player payer)
    {
        if (hit is not { Amount: > 0 }) return 0;
        var loss = PaymentLifeLost(hit, payer) ?? 0;
        if (loss > 0 && Has<LifeLossIntent>())
        {
            var (orders, complete) = PreviewOrders(new LifeLossIntent(payer, loss), Array.Empty<object>(), maxOrders: 120);
            if (!complete || orders.Count == 0) return null;
            loss = orders.Max(order => Math.Max(0, order.Result?.Amount ?? 0));
        }
        if (hit.SourceInfo is { Lifelink: true, Controller: { } controller } && ReferenceEquals(controller, payer))
        {
            if (MinimumLifeGain(new LifeGainIntent(payer, hit.Amount)) is not { } gain) return null;
            loss -= gain;
        }
        return loss;
    }

    private int? MinimumLifeGain(LifeGainIntent gain) => PreviewLifeGain(gain.Target, gain.Amount, minimum: true);

    private (IReadOnlyList<ReplacementOrder<TIntent>> Orders, bool Complete) PreviewOrders<TIntent>(
        TIntent intent, IReadOnlyList<object> prior, int? maxOrders, bool preserveUseOrder = false,
        Services.EntryBatch? stateCheck = null, Predicate<TIntent?>? best = null) where TIntent : class
    {
        var orders = new List<ReplacementOrder<TIntent>>();
        var path = new List<IReplacementEffect<TIntent>>();
        var besides = new List<string>();
        var history = new List<object>(prior);
        var used = prior.Distinct().ToList();
        Dictionary<object, int>? indexed = null;
        BloodthirstReplacement.Entry? bloodthirst = null;
        var reached = new HashSet<(IReplacementEffect<TIntent>? First, string Used, object? RepeatableLast, TIntent Event)>();
        var complete = true;

        string UsedKey()
        {
            var keys = history.Select(h => indexed is null ? used.IndexOf(h) : indexed[h]);
            return string.Join(',', preserveUseOrder ? keys : keys.Order()) + "|" + string.Join('|', besides.Order(StringComparer.Ordinal));
        }

        void Add(TIntent? result)
        {
            orders.Add(new ReplacementOrder<TIntent>(path.ToList(), result) { Instead = besides.ToList() });
            if (best?.Invoke(result) == true) maxOrders = orders.Count;
        }

        void Walk(TIntent current)
        {
            if (orders.Count >= maxOrders || preserveUseOrder && path.Count >= StepsPerEvent)
            {
                complete = false;
                return;
            }
            var last = path.Count > 0 && path[^1].MayApplyMoreThanOnce ? history[^1] : null;
            var first = path.Count > 0 ? path[0] : null;
            var hasBloodthirst = bloodthirst is not null;
            if (!hasBloodthirst && !reached.Add((first, UsedKey(), last, current))) return;
            object? entryKeywords = bloodthirst;
            var applicable = ApplicableNow(current, history, ref entryKeywords, stateCheck);
            bloodthirst = BloodthirstEntry(entryKeywords);
            if (hasBloodthirst && applicable is not [BloodthirstReplacement]
                && !reached.Add((first, UsedKey(), last, current))) return;
            if (applicable is null)
            {
                Add(current);
                return;
            }

            if (applicable.Any(effect => effect.RequiresChoice || effect.Step == ReplacementStep.EnterAsCopy))
            {
                complete = false;
                if (path.Count > 0)
                {
                    var rider = applicable.Where(effect => effect.RequiresChoice)
                        .Select(effect => effect.Instead(current)).FirstOrDefault(text => text != null);
                    if (rider is not null) besides.Add(rider);
                    Add(current);
                    if (rider is not null) besides.RemoveAt(besides.Count - 1);
                }
                return;
            }

            foreach (var eff in applicable)
            {
                if (orders.Count >= maxOrders)
                {
                    complete = false;
                    return;
                }
                var instead = eff.Instead(current);
                var next = PreviewEffect(eff, current, history);
                var tag = HistoryKey(eff);
                // A chain of Bloodthirst additions can have many more keys than ordinary preview orders.
                if (eff is BloodthirstReplacement && indexed is null)
                    indexed = used.Select((key, index) => (key, index)).ToDictionary(x => x.key, x => x.index);
                if (indexed is not null) indexed.TryAdd(tag, indexed.Count);
                else if (!used.Contains(tag)) used.Add(tag);
                history.Add(tag);
                path.Add(eff);
                if (instead != null) besides.Add(instead);
                if (next == null || eff.IsProhibition) Add(next);
                else Walk(next);
                if (instead != null) besides.RemoveAt(besides.Count - 1);
                path.RemoveAt(path.Count - 1);
                history.RemoveAt(history.Count - 1);
            }
        }

        Walk(intent);
        return (orders, complete);
    }
}

/// <summary>
/// #4425 — CR 616.1: one order in which replacement effects can be applied to
/// an event, and the event it ends as (null: cancelled). Listed by
/// <see cref="ReplacementBus.Orders{TIntent}"/>.
/// </summary>
public sealed record ReplacementOrder<TIntent>(
    IReadOnlyList<IReplacementEffect<TIntent>> Effects,
    TIntent? Result)
    where TIntent : class
{
    /// <summary>What the replacements on the way do besides changing the event
    /// (<see cref="IReplacementEffect{TIntent}.Instead"/>).</summary>
    public IReadOnlyList<string> Instead { get; init; } = Array.Empty<string>();
}

/// <summary>CR 616.1 — one order the affected player can pick: what they read,
/// and the replacements in that order.</summary>
public sealed record ReplacementChoice<TIntent>(
    string Label,
    IReadOnlyList<IReplacementEffect<TIntent>> Effects)
    where TIntent : class;
