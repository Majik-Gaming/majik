using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Mana;

internal sealed record ManaSelection(ObjectRef Source, Player Chooser, ManaCost Output, int? ReplacementOrder = null);
internal sealed record ManaBundle(IReadOnlyList<ManaUnit> Units, IReadOnlyList<ManaSelection> Choices, IReadOnlyList<Card>? DamageSources = null)
{
    internal ManaCost Output(ManaSpendContext? spend) => ManaCost.FromPool(Counts(spend));

    /// <summary>The usable mana, with which of it is snow mana (an amount
    /// written as a <see cref="ManaCost"/> does not say).</summary>
    internal ManaCounts Counts(ManaSpendContext? spend) =>
        ManaPool.CountOf(Units.Where(u => spend is null || u.CanSpendOn(spend.Value)));
}

/// <summary>CR 605.1b, 605.4a. Both the dry run and the live activation
/// use the same firings. Only the live path asks players or applies effects.</summary>
internal static class TriggeredMana
{
    internal static ManaAddedEvent Added(Player player, object? source, ManaCost mana, ObjectRef? producingObject = null)
    {
        var reference = producingObject ?? ManaUnit.SourceOf(source);
        var counts = new ManaCounts(mana.White, mana.Blue, mana.Black, mana.Red, mana.Green, mana.Generic);
        // CR 608.2h. A land can sacrifice itself to make mana. The ability still
        // belongs to the object that paid the cost, with its types as it left.
        if (source is Card card && card.Ref != reference || source is null && reference != default)
        {
            var last = player.Game?.LastKnown(reference);
            return new(player.Id, reference, last?.Controller?.Id,
                last?.DamageCharacteristics?.Types.Contains(Cards.Types.CardType.Land) == true, counts);
        }
        return new(player.Id, reference, source is Spells.ISpell spell ? spell.Controller.Id : (source as ICard)?.Controller?.Id,
            source is ICard c && CurrentCharacteristics.HasType(c, Cards.Types.CardType.Land), counts);
    }

    internal static IReadOnlyList<ManaFiring> OnAdded(Player player, object? source, ManaCost mana, TriggerManager? manager = null,
        ObjectRef? producingObject = null)
    {
        manager ??= player.Game?.Services.Triggers;
        return manager?.HasManaAdded == true && !mana.IsZero ? manager.ManaFirings(Added(player, source, mana, producingObject)) : [];
    }

    internal static IReadOnlyList<ManaFiring> ForProduction(IManaAbility ability, Player player, ManaCost mana, TriggerManager? manager = null,
        ObjectRef? tapped = null)
    {
        manager ??= player.Game?.Services.Triggers;
        if (mana.IsZero || manager == null) return [];
        var tap = ability.TapsAsCost ? manager.ManaFirings(new ManaProduction(player, ability.Source, mana, ability, tapped)) : [];
        return manager.HasManaAdded ? [..OnAdded(player, ability.Source, mana, manager, tapped), ..tap] : tap;
    }

    internal static int MaximumTotal(IManaAbility ability) =>
        Project(ability, compact: true).Select(b => b.Units.Count).DefaultIfEmpty().Max();

    internal static IEnumerable<ManaBundle> Project(IManaAbility ability, bool compact, int demand = 1, ManaCost? production = null)
    {
        var player = ability.Controller;
        var raw = Effects.DampingSphereCappedManaAbility.ApplyReplacement(ability, production ?? ability.ManaGenerated);
        var services = player.Game?.Services;
        var readerLive = services?.Effects.ManaReaderRevision != null;
        // With a live comparison even a simple activation could give a source a new type.
        // The player can float the mana, then cast using the actual pool. No projection
        // across an unverified change of characteristics can become an automatic proposal.
        var conditional = services?.Triggers.HasManaAdded == true && readerLive;
        var orders = ManaEventGraph.Outcomes(player, ability.Source, raw);
        for (var i = 0; i < orders.Count; i++)
        {
            var mana = orders[i].Final;
            var choices = orders.Count == 1 ? Array.Empty<ManaSelection>() :
                [new ManaSelection(ManaUnit.SourceOf(ability), player, mana, i)];
            var firings = ForProduction(ability, player, mana);
            var damageSources = firings.Where(firing => firing.DealsDamageToPayer).Select(firing => firing.Card!).ToArray();
            var initial = new ManaBundle(Services.ManaAbilityActivator.UnitsOf(ability, mana), choices, damageSources);
            if (firings.Count == 0)
            {
                // A previously nonland source could be a land after the deposit. Only
                // claim the output across a threshold if even that event has no listener.
                var possible = conditional && !mana.IsZero &&
                    services!.Triggers.CouldStartManaChain(ManaCounts.Of(mana), ability.TapsAsCost);
                if (!possible) yield return initial;
                continue;
            }
            // A live reader can change land types or trigger ownership during the chain. Only
            // offer floating mana and independent sources; manual activation still resolves in full.
            if (services?.Triggers.HasManaAdded == true && readerLive) continue;
            if (services != null && (services.Triggers.HasManaAdded || services.Replacements.Has<Effects.ManaAddition>()))
            {
                // A later filter activation may need some of the same mana before the final payment.
                var fees = player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => !p.IsTapped)
                    .Sum(p => p.Abilities.OfType<IManaAbility>().Select(a => a.ExtraCost?.Mana?.MaximumManaPayment ?? 0).DefaultIfEmpty().Max());
                foreach (var bonus in new ManaEventGraph(firings).Payments(player, Math.Max(1, demand + fees)))
                    yield return new ManaBundle([..initial.Units, ..bonus.Units], [..choices, ..bonus.Choices], damageSources);
                continue;
            }
            foreach (var bundle in TapOutputs(ability, compact, initial, firings)) yield return bundle;
        }
    }

    private static IEnumerable<ManaBundle> TapOutputs(IManaAbility ability, bool compact, ManaBundle initial,
        IReadOnlyList<ManaFiring> firings)
    {
        var previous = new int[firings.Count];
        Array.Fill(previous, -1);
        for (var i = 0; compact && i < firings.Count; ++i)
        {
            if (firings[i].Options.Count == 1 || firings[i].HasSideEffect) continue;
            for (var j = i - 1; j >= 0; j--)
                if (Interchangeable(firings[i], firings[j])) { previous[i] = j; break; }
        }
        var selected = new int[firings.Count];
        var prefixes = new ManaBundle[firings.Count + 1];
        prefixes[0] = initial;
        int depth = 0;
        while (depth >= 0)
        {
            if (depth == firings.Count)
            {
                yield return prefixes[depth];
                --depth;
                ++selected[depth];
                continue;
            }
            var firing = firings[depth];
            if (selected[depth] >= firing.Options.Count)
            {
                if (--depth >= 0) ++selected[depth];
                continue;
            }
            var output = firing.Options[selected[depth]];
            var prefix = prefixes[depth];
            prefixes[++depth] = new ManaBundle(firing.Recipient == ability.Controller
                ? [..prefix.Units, ..firing.Units(output)] : prefix.Units, firing.Options.Count == 1
                ? prefix.Choices : [..prefix.Choices, new ManaSelection(firing.Source, firing.Chooser, output)],
                prefix.DamageSources);
            if (depth < selected.Length) selected[depth] = previous[depth] < 0 ? 0 : selected[previous[depth]];
        }
    }

    private static bool Interchangeable(ManaFiring a, ManaFiring b) =>
        !b.HasSideEffect && a.Card?.Name == b.Card?.Name && a.Recipient == b.Recipient && a.Chooser == b.Chooser
        && a.Restriction == b.Restriction && a.Duration == b.Duration && a.Options.SequenceEqual(b.Options);

    private static IReadOnlyList<ManaFiring> AfterAddition(ManaFiring firing, ManaCost output) =>
        output.IsZero ? [] : OnAdded(firing.Recipient, firing.Card, output, producingObject: firing.Source);

    internal static ValueTask ResolveAddedAsync(Player player, object? source, ManaCost mana, ObjectRef producingObject,
        Queue<ManaSelection>? choices = null, GameContext? view = null, CancellationToken ct = default) =>
        mana.IsZero ? ValueTask.CompletedTask : ResolveAsync(OnAdded(player, source, mana, producingObject: producingObject), choices, view, ct);

    internal static async ValueTask ResolveAsync(IReadOnlyList<ManaFiring> firings, Queue<ManaSelection>? choices,
        GameContext? view, CancellationToken ct, Player? payer = null, Action? retain = null)
    {
        if (firings.Count == 0) return;
        var pending = new Resolution(firings);
        while (pending.Next(out var firing))
        {
            ct.ThrowIfCancellationRequested();
            var output = firing.Options[0];
            if (firing.Options.Count > 1)
            {
                var planned = Planned(firing, choices);
                if (planned is not null && ReferenceEquals(firing.Chooser, payer))
                    output = planned;
                else if (view is not null && firing.Chooser.Game is { } game)
                {
                    output = await ChooseAsync(firing, view, game.Services.Decisions, ct).ConfigureAwait(false);
                }
                else if (firing.Chooser.Game?.Services.Triggers.ChooseManaForSynchronousEffect is { } choose)
                    output = choose(firing);
                else if (planned is not null)
                    output = planned;
            }

            var liveGame = firing.Recipient.Game;
            if (liveGame is not null)
                await liveGame.TakeUpConcessionsAsync(DepartureBoundary.Mana, ct).ConfigureAwait(false);
            pending.ApplyOutput(firing, output, retain, choices);
            if (liveGame is not null)
                await liveGame.Services.Triggers.DrainReturnsAsync(ct: ct).ConfigureAwait(false);
        }
    }

    internal static void ResolveNow(IReadOnlyList<ManaFiring> firings)
    {
        if (firings.Count == 0) return;
        var pending = new Resolution(firings);
        while (pending.Next(out var firing))
        {
            var output = firing.Options.Count > 1
                ? firing.Chooser.Game?.Services.Triggers.ChooseManaForSynchronousEffect?.Invoke(firing) ?? firing.Options[0]
                : firing.Options[0];
            pending.ApplyOutput(firing, output, null);
        }
    }

    private sealed class Resolution
    {
        private readonly Stack<(ManaFiring Firing, Dictionary<ManaAddedEvent, Visit>? Ancestors, bool Repeated, object? Choices)> pending = new();
        private Dictionary<ManaAddedEvent, Visit>? ancestors;

        private sealed record Visit(long? ReaderRevision, object? LastChoice, long? Remaining);
        private object? lastChoice;
        private bool repeated;

        internal Resolution(IReadOnlyList<ManaFiring> roots) => Push(roots, null, false);

        internal bool Next(out ManaFiring firing)
        {
            while (pending.TryPop(out var entry))
            {
                (firing, ancestors, repeated, lastChoice) = entry;
                if (firing.Recipient.HasLost || firing.Controller.HasLost) continue;
                return true;
            }
            firing = null!;
            return false;
        }

        internal void ApplyOutput(ManaFiring firing, ManaCost output, Action? retain, Queue<ManaSelection>? plan = null)
        {
            var orders = ManaEventGraph.Outcomes(firing.Recipient, firing.Card, output, firing.Controller);
            var game = firing.Recipient.Game;
            var bot = game?.Services.Decisions.KindOf(firing.Recipient) == SeatKind.Bot;
            var graph = bot && repeated && orders.Count > 1 ? new ManaEventGraph([firing]) : null;
            if (orders.Count > 1 || firing.Options.Count > 1) lastChoice = new object();
            if (graph != null && plan is not { Count: > 0 } && graph.Roots[0].Edges.All(e => graph.Distance(e) == null))
            {
                // A bot has repeated its own choice with no known exit. Leave through the
                // ordinary on-game-flow concession, including multiplayer seating/standings.
                game!.Leave(firing.Recipient, LeaveReason.Conceded);
                pending.Clear();
                return;
            }
            var index = ManaEventGraph.ChooseOrder(firing.Recipient, orders, plan, firing.Source, graph != null,
                e => e.Final.IsZero ? System.Numerics.BigInteger.Zero : graph!.Distance(e with { Next = Added(firing.Recipient, firing.Card, e.Final, firing.Source) }));
            if (firing.Recipient.HasLost || firing.Controller.HasLost) return;
            output = ManaEventGraph.Commit(firing.Recipient, firing.Card, orders[index], firing.Controller);
            var children = Apply(firing, output, retain);
            if (children.Count == 0) return;
            var addition = Added(firing.Recipient, firing.Card, output, firing.Source);
            Visit? prior = null;
            var seen = ancestors?.TryGetValue(addition, out prior) == true;
            var revision = game?.Services.Effects.ManaReaderRevision;
            long? remaining = null;
            if (revision != null && seen && prior!.ReaderRevision == revision && prior.LastChoice == lastChoice)
            {
                // Start measuring only at a deterministic recurrence. A board
                // mutation or intervening choice discards this event's window.
                remaining = prior.Remaining is long n ? Math.Max(0, n - 1)
                    : ManaPoolReaders.ObservationCycles(game!.Players, game.Services.Effects);
            }
            if (seen && (revision == null || remaining == 0) && game != null)
            {
                var continuation = new ManaEventGraph(children);
                if (continuation.Roots.Any(f => f.Edges.All(e => continuation.Distance(e) == null))
                    && (prior!.LastChoice == lastChoice || continuation.AllChoicesReturnTo(addition)))
                {
                    pending.Clear();
                    LoopSafetyNet.EndAsDraw(game.Players, game.Services.EventBus, $"turn {game.TurnNumber}",
                        $"triggered mana from {firing.Card?.Name} repeated with no finite resolution",
                        0, game.Services.Stack.Count);
                    return;
                }
            }
            var path = ancestors == null ? new Dictionary<ManaAddedEvent, Visit>() : new(ancestors);
            path[addition] = new Visit(revision, lastChoice, remaining);
            Push(children, path, seen || repeated);
        }

        private void Push(IReadOnlyList<ManaFiring> children, Dictionary<ManaAddedEvent, Visit>? path, bool seen)
        {
            for (var i = children.Count - 1; i >= 0; i--) pending.Push((children[i], path, seen, lastChoice));
        }
    }

    internal static async Task<ManaCost> ChooseAsync(ManaFiring firing, GameContext view, IDecisions decisions,
        CancellationToken ct)
    {
        var answer = await decisions.Ask(new ChooseOption(firing.Chooser,
            new DecisionContext(DecisionReason.Modes, "Choose mana to add")
            {
                View = view.AsSeenBy(firing.Chooser),
                Source = firing.Card,
            },
            firing.Options.Select(m => m.IsZero ? "Don't add mana" : $"Add {m.ToBraceString()}").ToArray()), ct)
            .ConfigureAwait(false);
        return firing.Options[answer[0]];
    }

    private static IReadOnlyList<ManaFiring> Apply(ManaFiring firing, ManaCost output, Action? retain)
    {
        firing.Recipient.DepositMana(output, firing.Source, firing.Duration, firing.Restriction,
            snow: ManaUnit.IsSnowSource(firing.Card, firing.Recipient.Game, firing.Source),
            treasure: ManaUnit.IsTreasureSource(firing.Card, firing.Source), producer: firing.Card);
        var added = AfterAddition(firing, output);
        if (firing.Damage is { } damage)
        {
            // CR 605.4a: damage is part of this resolution. A replacement can change
            // the result beyond what cancelling the payment can restore.
            var replacements = firing.Recipient.Game?.Services.Replacements;
            var mayReplaceDamage = replacements is not null && (replacements.Has<Effects.DamageIntent>()
                || replacements.Has<Effects.LifeLossIntent>() || replacements.Has<Effects.LifeGainIntent>()
                || replacements.Has<Effects.PlayerCounterAddIntent>());
            Primitives.Fx.DealDamageFrom(damage.Source, firing.Recipient, damage.Amount);
            if (mayReplaceDamage) retain?.Invoke();
        }
        if (firing.Rider?.Invoke() == false) retain?.Invoke();
        return added;
    }

    private static ManaCost? Planned(ManaFiring firing, Queue<ManaSelection>? choices) =>
        choices is not null && choices.TryPeek(out var choice) && choice.Source == firing.Source
            && choice.ReplacementOrder == null && ReferenceEquals(choice.Chooser, firing.Chooser) && firing.Options.Contains(choice.Output)
            ? choices.Dequeue().Output : null;
}
