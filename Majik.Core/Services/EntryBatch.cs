using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Rules.Sba;
using Majik.Core.Zones;

namespace Majik.Core.Services;

/// <summary>Choices and payments prepared for one simultaneous move (CR 101.4, 614.12b).</summary>
/// <param name="given">The answers of this event's choosers, kept while the board it enters changes.</param>
/// <param name="stateCheck">The pass that owns rediscovery for a state-based event.</param>
internal sealed class EntryBatch(EntryAnswers given, SbaPass? stateCheck = null)
{
    private readonly List<(Player Chooser, string Label)> _publicAnswers = [];
    private readonly Dictionary<Player, int> _reservedLife = [];
    internal readonly record struct Position(int Instruction, int Contribution);
    private readonly record struct Payment(Position Owner, Player Player, Action Commit, int Life = 0, bool Suspended = false);
    private readonly List<Payment> _payments = [];
    internal Position Preparing { get; set; }
    internal SbaPass? StateCheck => stateCheck;
    private Dictionary<object, Action>? _replacementUses;

    // CR 614.5. Reserve while preparing the event. Abandoning the batch leaves
    // every effect registered and lets rediscovery consider it again.
    internal bool HasReservedReplacement(object effect) => _replacementUses?.ContainsKey(effect) == true;
    internal void ReserveReplacement(object effect, Action spend) =>
        (_replacementUses ??= new(ReferenceEqualityComparer.Instance)).Add(effect, spend);

    internal void SpendReplacements()
    {
        if (_replacementUses is null) return;
        foreach (var spend in _replacementUses.Values) spend();
    }

    private EntryAnswers Given => given;

    // CR 614.5, 616.1. A completed one-shot step has changed this event, even if an
    // unrelated entry later loses its chooser. Resume from that step on a retry.
    internal sealed record ReplacementResult(object? Event, IReadOnlyList<object> Applied, Action<EntryBatch>? Replay,
        Action? RestoreCopy, bool Prohibited);

    // A checkpoint includes the earlier steps of the same replacement chain. Their
    // contributions and deferred payments must survive along with the modified intent.
    internal void RejoinMoves() => Given.RejoinMoves?.Invoke();

    internal int AddContributions(int parent, int count, bool synchronous, IReadOnlyCollection<Player>? faceDownLookers) =>
        Given.AddContributions(parent, count, synchronous, Recording?.MoveClaim, faceDownLookers);

    internal void ValidateContribution(ICard physical)
    {
        if (physical.Zone == ZoneType.None) return; // A fresh object has no existing zone move to compete with.
        Recording?.MoveClaim?.Validate(physical);
        Given.ValidateDescendant(Preparing.Contribution, physical);
    }

    internal bool UsesSynchronousChoices => Given.UsesSynchronousChoices(Preparing.Contribution);
    internal IReadOnlyCollection<Player>? FaceDownLookers => Given.FaceDownLookers(Preparing.Contribution);
    internal int Compare(Position a, Position b) => a.Instruction != b.Instruction
        ? a.Instruction.CompareTo(b.Instruction) : Given.CompareContributions(a.Contribution, b.Contribution);

    internal sealed class MoveContributionClaim(Effects.ZoneMoveIntent original, Func<Effects.ZoneMoveIntent, ICard, bool> claim,
        MoveContributionClaim? enclosing)
    {
        internal void Validate(ICard physical)
        {
            if (!claim(original, physical))
                throw new InvalidOperationException(
                    $"A replacement for {original.Card.Name} contributed an undeclared move of {physical.Name} (CR 614.6).");
            enclosing?.Validate(physical);
        }
    }

    internal sealed class ReplacementChain(EntryBatch batch, object intent, ReplacementResult? earlier) : IDisposable
    {
        private readonly ReplacementChain? _parent = batch.Recording;
        private Action<EntryBatch>? _replay = earlier?.Replay;
        private Action? _retain;
        private MoveContributionClaim? _moveClaim;
        internal MoveContributionClaim? MoveClaim => _moveClaim ?? _parent?.MoveClaim;

        internal void BeginStep<TIntent>(Effects.IReplacementEffect<TIntent> effect) where TIntent : class
        {
            if (effect is Effects.IReplacementEffect<Effects.ZoneMoveIntent> { ExistingMoveContributionClaim: { } claim }
                && intent is Effects.ZoneMoveIntent original)
                _moveClaim = new(original, claim, _parent?.MoveClaim);
        }

        internal void EndStep() => _moveClaim = null;

        // A contributed entrant can itself receive a one-shot replacement. Keep the
        // original entrant and its identity across retries of the enclosing event.
        public bool HasContributions => _retain is not null;

        public void Record(Action<EntryBatch> replay)
        {
            _replay += replay;
            _parent?.Record(replay);
        }

        // A completed replacement added this move to the event. It stands even if
        // the original card belongs to a player who leaves before the retry.
        public void RecordMove(Action rejoin, Action? retain = null)
        {
            bool saved = false;
            void Keep()
            {
                if (saved) return;
                saved = true;
                retain?.Invoke();
                batch.Given.RejoinMoves += rejoin;
            }
            for (var chain = this; chain is not null; chain = chain._parent)
                chain._retain += Keep;
        }

        public void Save(object? result, IReadOnlyList<object> history, object tag, bool prohibited)
        {
            _retain?.Invoke();
            _retain = null;
            batch.Given.Replacements ??= [];
            var restore = result is Effects.ZoneMoveIntent { ToZone: ZoneType.Battlefield, Card: Permanent entrant }
                ? Effects.CopyGifts.RestoreEntryOnRetry(entrant) : null;
            batch.Given.Replacements[(batch.Preparing, intent)] = new(result, [.. history, tag], _replay, restore, prohibited);
        }

        public void Dispose() => batch.Recording = _parent;
    }

    internal ReplacementChain? Recording { get; private set; }

    internal ReplacementResult? Resume(object intent)
    {
        var saved = Given.Replacements?.GetValueOrDefault((Preparing, intent));
        saved?.RestoreCopy?.Invoke();
        saved?.Replay?.Invoke(this);
        return saved;
    }

    internal ReplacementChain StartChain(object intent, ReplacementResult? earlier) =>
        Recording = new ReplacementChain(this, intent, earlier);

    public static IDecisions ForDecision(EntryBatch? batch, IDecisions decisions, ICard entrant) =>
        new DuringPreparation(batch, decisions, entrant);

    // Two instances of an entry ability can ask identical questions for the same card.
    internal static Task<TAnswer> Ask<TAnswer>(IDecisions decisions, Decision<TAnswer> decision, object occurrence,
        CancellationToken ct) => decisions is DuringPreparation entry
            ? entry.Ask(decision, occurrence, ct)
            : decisions.Ask(decision, ct);

    public bool CanPayLife(Player player, int amount) =>
        Rules.LifePayment.CanPay(player, amount + _reservedLife.GetValueOrDefault(player));

    public void ReserveLife(Player player, int amount)
    {
        _reservedLife[player] = _reservedLife.GetValueOrDefault(player) + amount;
        _payments.Add(new(Preparing, player, () => Primitives.Fx.PayLife(player, amount), amount));
        Recording?.Record(batch => batch.ReserveLife(player, amount));
    }

    public void Defer(Player player, Action commit)
    {
        _payments.Add(new(Preparing, player, commit));
        Recording?.Record(batch => batch.Defer(player, commit));
    }

    // CR 614.12. An already prepared entry can still lose to an earlier proposal
    // for the same physical card. Hold its payment only while that entry can win.
    public void SuspendPayments(Position owner, bool suspended)
    {
        for (var i = 0; i < _payments.Count; i++)
        {
            var payment = _payments[i];
            if (payment.Owner != owner || payment.Suspended == suspended) continue;
            if (payment.Life != 0) _reservedLife[payment.Player] += suspended ? -payment.Life : payment.Life;
            _payments[i] = payment with { Suspended = suspended };
        }
    }

    public void DropPayments(Position owner)
    {
        SuspendPayments(owner, suspended: true);
        for (var i = _payments.Count - 1; i >= 0; i--)
            if (_payments[i].Owner == owner) _payments.RemoveAt(i);
    }

    public ValueTask ApplyPaymentsAsync(CancellationToken ct) =>
        _payments.Count == 0 ? ValueTask.CompletedTask : ApplyPendingPaymentsAsync(ct);

    private async ValueTask ApplyPendingPaymentsAsync(CancellationToken ct)
    {
        foreach (var payment in _payments)
        {
            ct.ThrowIfCancellationRequested();
            if (payment.Suspended || payment.Player.HasLost) continue;
            payment.Commit();
            if (payment.Player.Game is { } game)
                await game.Services.Triggers.DrainReturnsAsync(ct: ct).ConfigureAwait(false);
        }
    }

    private sealed class DuringPreparation(EntryBatch? batch, IDecisions decisions, ICard entrant) : IDecisions
    {
        public bool IsSeated(Player player) => decisions.IsSeated(player);

        public Task<TAnswer> Ask<TAnswer>(Decision<TAnswer> decision, CancellationToken ct = default) =>
            Ask(decision, null, ct);

        public async Task<TAnswer> Ask<TAnswer>(Decision<TAnswer> decision, object? occurrence, CancellationToken ct)
        {
            var chooser = decision.For;
            var earlier = batch?._publicAnswers.Where(answer => !ReferenceEquals(answer.Chooser, chooser)
                && !answer.Chooser.HasLost).Select(answer => answer.Label).ToArray() ?? [];
            var offered = decision with
            {
                Context = decision.Context with
                {
                    Entering = batch?.StateCheck is not null ? decision.Context.Entering : entrant,
                    View = decision.Context.View?.AsSeenBy(chooser),
                    EarlierEntryChoices = earlier.Length == 0 ? null : $"Earlier choices: {string.Join("; ", earlier)}",
                },
            };
            if (offered is DeclarativeChoice declared)
                offered = (Decision<TAnswer>)(Decision)(declared with
                {
                    Request = declared.Request with { Description = offered.Context.Prompt },
                });
            // A choice already made for this event stands while it is still legal.
            TAnswer response;
            if (batch?.StateCheck is { } pass)
                response = await pass.AnswerReplacement(entrant, decision, offered, occurrence, decisions, ct).ConfigureAwait(false);
            else if (batch is null || !batch.Given.TryKeep(batch.Preparing, decision, entrant, occurrence, out response))
            {
                var game = chooser.Game;
                if (game?.PendingCheckpoint(Game.DepartureBoundary.Entry) is { } before)
                    throw await RestartAsync(game, before, ct).ConfigureAwait(false);

                try { response = await decisions.Ask(offered, ct).ConfigureAwait(false); }
                catch (DecisionInterrupted) when (game is not null)
                {
                    if (game.PendingCheckpoint(Game.DepartureBoundary.Entry) is not { } interrupted) throw;
                    throw await RestartAsync(game, interrupted, ct).ConfigureAwait(false);
                }

                // An answer accepted before a departure still belongs to the
                // event. Keep it on the retry if its choice remains legal.
                if (batch is not null) batch.Given.Note(batch.Preparing, decision, entrant, occurrence, response);
                if (game?.PendingCheckpoint(Game.DepartureBoundary.Entry, answered: true) is { } after)
                    throw await RestartAsync(game, after, ct).ConfigureAwait(false);
            }
            if (batch is not null && PublicAnswer(decision, response) is { } label)
            {
                var answer = (chooser, $"{chooser.Name} {label}");
                batch._publicAnswers.Add(answer);
                batch.Recording?.Record(retry => retry._publicAnswers.Add(answer));
            }
            return response;
        }

        private static async Task<EntryBoardChanged> RestartAsync(Game.Game game, Game.DeparturePoint point, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            await game.Services.Zones.TakeUpEntryConcessionsAsync(game, point, ct).ConfigureAwait(false);
            return new EntryBoardChanged();
        }

        // Rule 101.4b. A later chooser knows every public choice made before: what was
        // chosen for a public object, and an action everybody sees (life paid, a card
        // revealed) also for an object whose identity is still hidden (101.4a).
        private string? PublicAnswer(Decision decision, object? response)
        {
            if (PublicAction(decision, response) is { } action)
                return $"chose {action} for {(IsPublic(entrant) ? entrant.Name : "a hidden card")}";
            if (!IsPublic(entrant)) return null;
            return Chosen(decision, response) is { } label ? $"chose {label} for {entrant.Name}" : null;
        }

        private string Public(string prompt) => IsPublic(entrant) ? prompt : prompt.Replace(entrant.Name, "it");

        private string? PublicAction(Decision decision, object? response) => (decision, response) switch
        {
            (YesNo { Context.HiddenWithEntrant: true }, _) => null,
            (YesNo { Offer: not null } or YesNo { Context.Reason: DecisionReason.AsEnters or DecisionReason.PayCost }, bool yes) =>
                $"{(yes ? "yes" : "no")} to \"{Public(decision.Context.Prompt)}\"",
            (ChooseOne<ICard> { Context.Reason: DecisionReason.RevealFromHand }, ICard card) => $"to reveal {card.Name}",
            (ChooseOne<ICard> { Context.Reason: DecisionReason.RevealFromHand }, null) => "not to reveal a card",
            _ => null,
        };

        private static string? Chosen(Decision decision, object? response) => (decision, response) switch
        {
            (ChooseOne<ICard> pick, ICard card)
                when pick.Context.Reason == DecisionReason.FromPile && IsPublic(card) => card.Name,
            (ChooseOne<ICard> pick, null) when pick.Context.Reason == DecisionReason.FromPile
                && pick.Options.All(IsPublic) => "no card",
            (YesNo, bool yes) => $"{(yes ? "yes" : "no")} to \"{decision.Context.Prompt}\"",
            (ChooseOne<Player>, Player player) => player.Name,
            (ChooseOption options, IReadOnlyList<int> indexes) => string.Join(", ", indexes.Select(index => options.Options[index])),
            (ChooseNumber, int number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            (ChooseName, string name) => name,
            (ChooseOne<Majik.Core.ValueObjects.ManaColor>, Majik.Core.ValueObjects.ManaColor color) => color.ToString(),
            (DeclarativeChoice, IReadOnlyList<object> { Count: 1 } picks) =>
                picks[0] is Effects.CreatureTypeOption or int ? picks[0].ToString() : null,
            _ => null,
        };

        private static bool IsPublic(ICard card) =>
            (card.Zone is ZoneType.Battlefield or ZoneType.Graveyard or ZoneType.Stack or ZoneType.Command or ZoneType.Exile)
            && card is not Card { IsExiledFaceDown: true } and not Permanent { IsFaceDown: true };
    }
}

/// <summary>
/// The answers given while one event is being prepared. Nothing prepared is final
/// until the event commits: when a player leaves during a question, every entry of the
/// event is prepared again against the new board, an answer that is still legal there is
/// taken again and only the others are asked (CR 614.12, 800.4).
/// </summary>
internal sealed class EntryAnswers
{
    private sealed record Given(EntryBatch.Position Proposal, Player Chooser, ICard Entrant, Type Kind, DecisionReason Reason, object? Source,
        object? Answer, IReadOnlyList<string>? Options);

    internal Action? RejoinMoves { get; set; }
    // Equal intents from two distinct proposals can both need preparation. Only a
    // retry of the same proposal can use its completed replacements and answers.
    internal Dictionary<(EntryBatch.Position Proposal, object Intent), EntryBatch.ReplacementResult>? Replacements { get; set; }
    private List<(int Parent, int Depth, bool Synchronous, IReadOnlyCollection<Player>? FaceDownLookers)>? _contributions;
    private Dictionary<int, EntryBatch.MoveContributionClaim>? _moveClaims;

    internal int AddContributions(int parent, int count, bool synchronous, EntryBatch.MoveContributionClaim? claim,
        IReadOnlyCollection<Player>? faceDownLookers)
    {
        // Member IDs preserve creation order among siblings. Retained replacements
        // rejoin with those same IDs and ancestor links when entry preparation retries.
        var nodes = _contributions ??= [(0, 0, false, null)];
        var first = nodes.Count;
        var depth = nodes[parent].Depth + 1;
        if (depth > Effects.ReplacementBus.MaxNestedReplacements)
            throw new Effects.ReplacementLoopException(
                $"More than {Effects.ReplacementBus.MaxNestedReplacements} nested move contributions (CR 614.5, 104.4b).");
        for (var i = 0; i < count; i++)
        {
            if (claim is not null) (_moveClaims ??= [])[nodes.Count] = claim;
            nodes.Add((parent, depth, synchronous, faceDownLookers));
        }
        return first;
    }

    // The node IDs and the claims of the steps that produced them survive a retry.
    internal void ValidateDescendant(int contribution, ICard physical)
    {
        if (_moveClaims is not { } claims) return;
        for (; contribution != 0; contribution = _contributions![contribution].Parent)
            if (claims.TryGetValue(contribution, out var claim)) claim.Validate(physical);
    }

    internal bool UsesSynchronousChoices(int contribution) =>
        contribution != 0 && _contributions![contribution].Synchronous;

    internal IReadOnlyCollection<Player>? FaceDownLookers(int contribution) => _contributions?[contribution].FaceDownLookers;

    internal int CompareContributions(int a, int b)
    {
        if (a == b || a == 0 || b == 0) return a.CompareTo(b);
        var nodes = _contributions!;
        var depthA = nodes[a].Depth;
        var depthB = nodes[b].Depth;
        var depthOrder = depthA.CompareTo(depthB);
        for (; depthA > depthB; depthA--) a = nodes[a].Parent;
        for (; depthB > depthA; depthB--) b = nodes[b].Parent;
        if (a == b) return depthOrder;
        while (nodes[a].Parent != nodes[b].Parent)
        {
            a = nodes[a].Parent;
            b = nodes[b].Parent;
        }
        return a.CompareTo(b);
    }

    private List<Given> _earlier = [];
    private List<Given> _given = [];

    /// <summary>The event is prepared again: its answers so far are offered first.</summary>
    public void PrepareAgain()
    {
        _given.AddRange(_earlier);
        _earlier = _given;
        _given = [];
    }

    public void Note(EntryBatch.Position proposal, Decision decision, ICard entrant, object? occurrence, object? answer) =>
        _given.Add(new(proposal, decision.For, entrant, decision.GetType(), decision.Context.Reason,
            occurrence ?? decision.Context.SourceName, answer, (decision as ChooseOption)?.Options));

    public bool TryKeep<T>(EntryBatch.Position proposal, Decision<T> decision, ICard entrant, object? occurrence, out T answer)
    {
        answer = default!;
        var source = occurrence ?? decision.Context.SourceName;
        var index = _earlier.FindIndex(given => given.Proposal == proposal && ReferenceEquals(given.Chooser, decision.For)
            && ReferenceEquals(given.Entrant, entrant) && given.Kind == decision.GetType()
            && given.Reason == decision.Context.Reason && Equals(given.Source, source));
        if (index < 0) return false;
        var kept = _earlier[index];
        _earlier.RemoveAt(index);
        // An option is the thing it names, not its place in a list that may have changed.
        var value = kept.Options is { } before && (Decision)decision is ChooseOption now
            ? ((IReadOnlyList<int>)kept.Answer!).Select(i => now.Options.ToList().IndexOf(before[i])).ToList()
            : kept.Answer;
        if (value is not T && value is not null || !decision.Check((T)value!).IsLegal) return false;
        answer = (T)value!;
        _given.Add(kept with { Answer = value, Options = (decision as ChooseOption)?.Options });
        return true;
    }
}

internal sealed class EntryBoardChanged : Exception;
