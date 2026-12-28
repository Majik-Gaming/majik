using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Dungeons;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Proposals;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Rules.Sba.Checks;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Rules.Sba;

// CR 400.7: offers and instructions name an object of this pass, not a later incarnation of its card.
internal readonly record struct SbaObject(ICard Card)
{
    public ObjectRef? Reference { get; } = (Card as Card)?.Ref;
    public ZoneType Zone { get; } = Card.Zone;
    public string Name { get; } = Card.Name;
    public Player? Controller { get; } = Card.Controller;
    public Player? Owner { get; } = Card.Owner;
    public Permanent Permanent => (Permanent)Card;
    public bool IsCurrent => Card.Zone == Zone && Card.Controller == Controller && Card.Owner == Owner
        && (Card is not Card concrete || concrete.Ref == Reference && !concrete.HasLeftTheGame);
}

[Flags]
internal enum LossCause { None = 0, Life = 1, Draw = 2, Poison = 4, CommanderDamage = 8 }

internal abstract record SbaAction;
internal abstract record SbaChoice(Player? Chooser) : SbaAction;
internal sealed record LoseSeat(Player Player, LossCause Causes) : SbaAction;
internal sealed record SendToGraveyard(SbaObject Object, string Report, bool Destroy = false, bool Sacrifice = false) : SbaAction;
internal sealed record ReturnCommander(SbaObject Object, Player Owner, CommanderState Commanders) : SbaChoice(Owner);
internal sealed record ChooseProtector(SbaObject Battle, Player Controller, IReadOnlyList<Player> Candidates) : SbaChoice(Controller)
{
    public long Timestamp { get; } = Battle.Permanent.Timestamp.Order;
}
internal sealed record ChooseLegend(Player? Controller, LegendConflictOffer Offer, IReadOnlyList<SbaObject> Candidates) : SbaChoice(Controller);
internal sealed record ReplaceStateCheckMove(SbaObject Object, Decision Question, object? Occurrence) : SbaChoice(Question.For);
internal sealed record CancelCounters(SbaObject Object, int Plus, int Minus) : SbaAction;
internal sealed record CeaseObject(SbaObject Object, IZone Zone, string Report) : SbaAction;
internal sealed record DetachPermanent(SbaObject Object, string? Report = null) : SbaAction;
internal sealed record CompleteDungeon(Player Owner, Dungeon Dungeon) : SbaAction;
internal sealed record StartSpeed(Player Player) : SbaAction;

/// <summary>CR 704.3: gather the choices, then commit everything found in discovery as one event.</summary>
internal sealed class SbaPass(SbaContext context, List<SbaPass.Answer>? earlierAnswers = null)
{
    internal enum Result { Quiet, Performed, Rediscover }
    internal sealed record Answer(SbaChoice Offer, Player Decider, object? Value);
    internal readonly record struct Move(SbaObject Source, ZoneType To, bool Destroy = false,
        bool Independent = true, bool Sacrificed = false);
    internal List<Answer>? Answers { get; private set; } = earlierAnswers;
    internal IReadOnlyList<Player> Players => context.Players;

    private readonly int _earlierAnswerCount = earlierAnswers?.Count ?? 0;
    private readonly Dictionary<ICard, List<SendToGraveyard>> _graveyard = new(ReferenceEqualityComparer.Instance);
    private readonly List<ReturnCommander> _returns = [];
    private readonly List<ReturnCommander> _declined = [];
    private readonly List<(ChooseProtector Offer, Player Protector)> _protectors = [];
    private readonly Dictionary<Player, LossCause> _losses = new();
    private readonly List<(SbaObject Object, bool Stored, bool Regenerates, bool ClearsDamage)> _replacedDestruction = [];
    private HashSet<int>? _reusedReplacements;
    private Dictionary<ObjectRef, (ZoneType Destination, string Text)>? _moveReports;
    private readonly List<Action> _finish = [];
    private readonly List<Action> _notify = [];
    private bool _performed;
    private IReadOnlyDictionary<Player, PlayerLostEvent>? _lossEvents;

    public async ValueTask<Result> ResolveAsync(CancellationToken ct)
    {
        List<SbaChoice>? offers = null;
        foreach (var action in context.Actions!)
        {
            if (action is LoseSeat loss)
                _losses[loss.Player] = _losses.GetValueOrDefault(loss.Player) | loss.Causes;
            else if (action is SbaChoice offer)
                (offers ??= []).Add(offer);
        }

        if (offers is not null && !await AnswerChoices(offers, ct).ConfigureAwait(false))
            return Result.Rediscover;

        foreach (var action in context.Actions!)
            if (action is SendToGraveyard graveyard) AddMove(graveyard);
        ct.ThrowIfCancellationRequested();
        var moves = PlanMoves();
        if (context.Zones is { } zones && moves.Count != 0)
        {
            try
            {
                await zones.MoveForStateCheckAsync(moves, this, ct).ConfigureAwait(false);
            }
            catch (EntryBoardChanged) { return Result.Rediscover; }
        }
        else
        {
            CaptureLosses();
            var moved = false;
            foreach (var move in moves)
            {
                var destroyed = move.Destroy && await PrepareDestructionAsync(move.Source, ResolutionContext.Legacy).ConfigureAwait(false);
                if (!destroyed && !move.Independent) continue;
                ZoneService.PutDetachedInGraveyard(move.Source.Card);
                moved = true;
                var text = GraveyardReport(move with { Destroy = destroyed });
                if (text.Length != 0) Announce(new StateBasedActionExecutedEvent(text));
            }
            CommitWrites(moved);
            Finish([]);
        }
        return _performed ? Result.Performed : Result.Quiet;
    }

    // The questions of the replacements read the game as the active player sees it (CR 101.4).
    internal ResolutionContext ReplacementContext(IReadOnlyList<Move> moves, CancellationToken ct)
    {
        var seat = ApnapOrdering.ActiveAmong(context.Players) ?? moves[0].Source.Controller ?? moves[0].Source.Owner;
        return seat is null ? ResolutionContext.Legacy with { Ct = ct }
            : ResolutionContext.For(seat, null, seat.Game?.Services.Triggers.ReturnView?.Invoke(seat), null, ct);
    }

    // CR 614.1, 701.19a. Whether anything can replace this destruction as the check finds it.
    internal bool ReplacesDestruction(SbaObject target) => target.Permanent.HasRegenerationShield
        || context.Replacements is { } replacements && replacements.Has<DestroyIntent>()
            && replacements.AppliesTo(new DestroyIntent(target.Permanent));

    internal void CaptureLosses()
    {
        if (_losses.Count != 0) _lossEvents = Game.Game.CaptureStateBasedLosses(_losses.Keys);
    }

    // CR 101.4, 704.3: finish one seat's choices before asking the next. The
    // context already has the seats in APNAP order. Every offer was discovered
    // on that same board. No move scope is open while any question is pending.
    private async ValueTask<bool> AnswerChoices(List<SbaChoice> offers, CancellationToken ct)
    {
        IEnumerable<SbaChoice> byRule = offers.Count == 1 ? offers : offers.OrderBy(static offer => offer switch
        {
            ReturnCommander => (0, 0L),
            ChooseProtector battle => (1, battle.Timestamp),
            _ => (2, 0L),
        });
        var ordered = ApnapOrdering.By(byRule, static offer => offer.Chooser, context.Players, activePlayer: null);
        foreach (var offer in ordered)
        {
            var current = await (offer switch
            {
                ReturnCommander commander => AnswerCommander(commander, ct),
                ChooseProtector battle => AnswerProtector(battle, ct),
                ChooseLegend legend => AnswerLegends(legend, ct),
                _ => throw new InvalidOperationException("Unrecognized state-based action choice."),
            }).ConfigureAwait(false);
            if (!current) return false;
        }
        return true;
    }

    private void AddMove(SendToGraveyard action)
    {
        var card = action.Object.Card;
        if (!_graveyard.TryGetValue(card, out var instructions)) _graveyard.Add(card, instructions = []);
        instructions.Add(action);
    }

    private async ValueTask<bool> AnswerCommander(ReturnCommander arrival, CancellationToken ct)
    {
        if (!arrival.Object.IsCurrent || arrival.Owner.HasLost) return false;
        if (WillLeave(arrival.Owner) || EndsGame(arrival.Owner)) return true;
        var card = arrival.Object.Card;
        var (current, answer) = await Ask(arrival, arrival.Owner, () => CommandZoneReturn.AskOwnerAsync(arrival.Owner, card,
            CommandZoneReturn.QuestionFrom(card.Name, arrival.Object.Zone), ct), ct).ConfigureAwait(false);
        if (!current || !arrival.Object.IsCurrent || arrival.Owner.HasLost) return false;
        (answer ? _returns : _declined).Add(arrival);
        return true;
    }

    private async ValueTask<bool> AnswerProtector(ChooseProtector offer, CancellationToken ct)
    {
        if (!offer.Battle.IsCurrent || offer.Controller.HasLost) return false;
        Player? answer = null;
        if (!EndsGame(offer.Controller) && !WillLeave(offer.Battle.Owner))
        {
            var (current, chosen) = await Ask<Player?>(offer, offer.Controller, async () =>
                await PlayerDecisions.Of(offer.Controller).ChooseOpponent(offer.Controller, offer.Candidates,
                    BattleProtection.Question(offer.Battle.Card), source: offer.Battle.Card, ct: ct).ConfigureAwait(false), ct).ConfigureAwait(false);
            if (!current || !offer.Battle.IsCurrent || offer.Controller.HasLost || chosen?.HasLost == true) return false;
            answer = chosen;
        }
        else if (offer.Candidates.Count != 0) return true;
        if (answer is null)
            AddMove(new(offer.Battle, $"Battle {offer.Battle.Card.Name} put into graveyard (no legal protector)"));
        else _protectors.Add((offer, answer));
        return true;
    }

    private async ValueTask<bool> AnswerLegends(ChooseLegend legends, CancellationToken ct)
    {
        if (legends.Controller?.HasLost == true || legends.Candidates.Any(candidate => !candidate.IsCurrent)) return false;
        IReadOnlyList<object> answer;
        // CR 603.10a, 704.3, 704.5j: the choice stands even when the controller or the owner of every candidate
        // loses in this check. An ability of a player who stays can read which of the legends died.
        if (legends.Controller is { } controller && !EndsGame(controller)
            && PlayerDecisions.Of(controller) is { } decisions && decisions.IsSeated(controller))
        {
            var (current, chosen) = await Ask<IReadOnlyList<object>>(legends, controller, async () => await decisions.Ask(
                DeclarativeChoice.Of(controller, null, legends.Offer.Choice()), ct).ConfigureAwait(false), ct).ConfigureAwait(false);
            if (!current || controller.HasLost || legends.Candidates.Any(candidate => !candidate.IsCurrent)) return false;
            answer = chosen;
        }
        else answer = legends.Offer.RankedAnswer();
        foreach (var candidate in legends.Candidates)
            if (!answer.Contains(candidate.Card))
                AddMove(new(candidate,
                    $"Legend rule: {candidate.Card.Name} put into graveyard (controlled by {legends.Controller?.Name})"));
        return true;
    }

    // CR 104.1, 104.2a, 104.4a and 800.4a: nobody answers once the losses end the game. A commander
    // or battle that leaves with its owner needs no answer either: nothing can read what was chosen.
    private bool WillLeave(Player? player) => player is not null && _losses.ContainsKey(player);
    private bool EndsGame(Player player) => _losses.Count != 0 && player.Game is { } game
        && game.Players.Count(p => !p.HasLost && !WillLeave(p)) < 2;

    internal async Task<T> AnswerReplacement<T>(ICard card, Decision<T> question, Decision<T> presented, object? occurrence,
        IDecisions decisions, CancellationToken ct)
    {
        // CR 104.1: nobody answers once the losses of this check end the game.
        if (EndsGame(question.For)) return question.Fallback;
        var offer = new ReplaceStateCheckMove(new(card), question, occurrence);
        var (current, answer) = await Ask(offer, question.For,
            async () => await decisions.Ask(presented, ct).ConfigureAwait(false), ct, question).ConfigureAwait(false);
        if (!current) throw new EntryBoardChanged();
        return answer;
    }

    private async ValueTask<(bool Current, T Value)> Ask<T>(SbaChoice offer, Player chooser, Func<ValueTask<T>> ask,
        CancellationToken ct, Decision<T>? replacement = null)
    {
        var decider = chooser.Game?.Services.Decisions.EffectiveFor(chooser) ?? chooser;
        for (var i = _earlierAnswerCount - 1; i >= 0; i--)
        {
            var answer = Answers![i];
            if (answer.Decider == decider && !decider.HasLost && answer.Value is not Player { HasLost: true }
                && SameOffer(answer.Offer, offer))
            {
                if (replacement is not null && (!replacement.Check((T)answer.Value!).IsLegal
                    || !(_reusedReplacements ??= []).Add(i))) continue;
                return (true, (T)answer.Value!);
            }
        }

        var departures = chooser.Game?.DepartureCount;
        T value = default!;
        var answered = false;
        try
        {
            using var scope = new ProposalPipeline.ChoiceScope(chooser, DepartureBoundary.StateCheck);
            value = await ask().ConfigureAwait(false);
            // A separate concession can interrupt a later question. Retain this answer
            // across rediscovery as long as the objects, options and decider are still the same.
            (Answers ??= []).Add(new(offer, decider, value));
            answered = true;
        }
        catch (DecisionInterrupted) { }

        if (chooser.Game is { Players.Count: > 2 } game
            && game.PendingCheckpoint(DepartureBoundary.StateCheck, answered) is { } checkpoint)
        {
            if (replacement is not null && context.Zones is { } zones)
                await zones.TakeUpEntryConcessionsAsync(game, checkpoint, ct).ConfigureAwait(false);
            else await game.DrainDeparturesAsync(checkpoint, ct).ConfigureAwait(false);
            return (false, value);
        }
        return (answered && departures == chooser.Game?.DepartureCount, value);
    }

    private static bool SameOffer(SbaChoice previous, SbaChoice current) => (previous, current) switch
    {
        (ReturnCommander a, ReturnCommander b) => a == b,
        (ChooseProtector a, ChooseProtector b) => a.Battle == b.Battle && a.Controller == b.Controller
            && SameCandidates(a.Candidates, b.Candidates),
        (ChooseLegend a, ChooseLegend b) => a.Controller == b.Controller && SameCandidates(a.Candidates, b.Candidates)
            && a.Offer.Pairs.Count == b.Offer.Pairs.Count && a.Offer.Pairs.All(left => b.Offer.Pairs.Any(right =>
                left == right || left.First == right.Second && left.Second == right.First)),
        (ReplaceStateCheckMove a, ReplaceStateCheckMove b) => a.Object == b.Object && a.Chooser == b.Chooser
            && a.Question.GetType() == b.Question.GetType() && a.Question.Context.Reason == b.Question.Context.Reason
            && a.Question.Context.Prompt == b.Question.Context.Prompt
            && SameOccurrence(a.Occurrence, b.Occurrence)
            && (a.Question is not ChooseOption options || b.Question is ChooseOption other
                && options.Options.SequenceEqual(other.Options)),
        _ => false,
    };

    private static bool SameOccurrence(object? previous, object? current) =>
        previous is IReadOnlyList<object> before && current is IReadOnlyList<object> after
            ? before.SequenceEqual(after) : Equals(previous, current);

    private static bool SameCandidates<T>(IReadOnlyList<T> previous, IReadOnlyList<T> current) =>
        previous.Count == current.Count && previous.All(current.Contains);

    private List<Move> PlanMoves()
    {
        var moves = new List<Move>(_returns.Count + _graveyard.Count);
        foreach (var arrival in _returns)
            moves.Add(new(arrival.Object, ZoneType.Command));

        foreach (var (_, instructions) in _graveyard)
        {
            var target = instructions[0].Object;
            if (!target.IsCurrent) continue;
            var destroy = instructions.Any(instruction => instruction.Destroy);
            var direct = instructions.Any(instruction => !instruction.Destroy && !instruction.Sacrifice);
            var sacrificed = instructions.Any(instruction => instruction.Sacrifice)
                && Primitives.SacrificeChoice.CanSacrifice(target.Controller ?? target.Owner, target.Card, default);
            if (destroy || direct || sacrificed)
                moves.Add(new(target, ZoneType.Graveyard, destroy, direct || sacrificed, sacrificed));
        }
        return moves;
    }

    internal async ValueTask<bool> PrepareDestructionAsync(SbaObject target, ResolutionContext ctx)
    {
        var permanent = target.Permanent;
        // CR 701.19a, 704.7: a shield replaces only the destruction, once.
        var storedShield = permanent.HasRegenerationShield;
        if (!storedShield && context.Replacements?.Has<DestroyIntent>() != true) return true;
        var regenerated = false;
        var usedStoredShield = storedShield;
        var clearsDamage = false;
        if (context.Replacements is { } replacements)
        {
            var intent = new DestroyIntent(permanent)
            {
                StoredShield = storedShield ? new RegenerationShieldEffect(permanent, stored: true) : null,
                StageRegeneration = stored => { regenerated = true; usedStoredShield = stored; },
                StageDamageRemoval = () => clearsDamage = true,
            };
            if (await replacements.ApplyAsync(intent, ctx).ConfigureAwait(false) is not null) return true;
        }
        else regenerated = storedShield;
        _replacedDestruction.Add((target, usedStoredShield, regenerated, clearsDamage));
        return false;
    }

    internal void CommitWrites(bool movesCommitted)
    {
        _performed |= movesCommitted;
        // CR 704.8: departure matching and LKI have already read the old board.
        foreach (var action in context.Actions!)
        {
            switch (action)
            {
                case CancelCounters cancellation:
                    Cancel(cancellation);
                    break;
                case CeaseObject cease when cease.Object.IsCurrent:
                    cease.Zone.RemoveCard(cease.Object.Card);
                    if (cease.Object.Card is Card ended) ended.EndZoneRegistrations();
                    Record(cease.Report);
                    break;
                case DetachPermanent detach when detach.Object.IsCurrent:
                    detach.Object.Permanent.Unattach();
                    if (detach.Report is { } report) Record(report);
                    _performed = true;
                    break;
                case CompleteDungeon complete when complete.Owner.Venture.Current == complete.Dungeon:
                    Announce(complete.Owner.Game!.CompleteDungeon(complete.Owner, complete.Dungeon));
                    Record($"{complete.Owner.Name} completed {complete.Dungeon.Definition.Name}");
                    break;
                case StartSpeed speed when speed.Player.Speed == 0:
                    SpeedRules.Change(speed.Player, 1);
                    Record($"{speed.Player.Name}'s speed becomes 1.");
                    break;
            }
        }
        foreach (var (offer, protector) in _protectors)
        {
            if (!offer.Battle.IsCurrent) continue;
            if (offer.Battle.Permanent.BattleProtectorId == protector.Id) continue;
            offer.Battle.Permanent.BattleProtectorId = protector.Id;
            _performed = true;
        }
        foreach (var arrival in _declined)
            if (arrival.Object.IsCurrent) arrival.Commanders.NoteOwnerLeftItThere(arrival.Object.Card);

        using var destructionWrites = _replacedDestruction.Count > 0
            ? context.Zones?.Triggers?.Layers?.ChangeTogether() : null;
        foreach (var (target, stored, regenerates, clearsDamage) in _replacedDestruction)
        {
            if (!target.IsCurrent) continue;
            var permanent = target.Permanent;
            if (regenerates)
            {
                permanent.RegenerateForStateCheck(stored, _notify);
                _performed = true;
            }
            else if (clearsDamage && permanent.MarkedDamage != 0)
            {
                permanent.ClearMarkedDamage();
                _performed = true;
            }
            if (permanent.MarkedForDestructionByDeathtouch)
            {
                permanent.MarkedForDestructionByDeathtouch = false;
                _performed = true;
            }
        }

        if (_losses.Count == 0) return;
        // CR 104.4a, 704.3: one loss cohort. Leave cleanup follows announcement of the captured moves.
        Game.Game.LeaveTheirGame(_losses.Keys.ToArray(), LeaveReason.Lost, context.EventBus, _finish, _lossEvents);
        _performed = true;
    }

    internal void PrepareReport(Move move)
    {
        if (context.EventBus is null || move.Source.Reference is not { } reference) return;
        var text = move.To == ZoneType.Graveyard ? GraveyardReport(move)
            : $"{move.Source.Name} put into the command zone from {move.Source.Zone.ToString().ToLowerInvariant()} by its owner (CR 903.9a)";
        if (text.Length != 0) (_moveReports ??= [])[reference] = (move.To, text);
    }

    internal void Finish(IReadOnlyList<CommittedZoneMove> committed)
    {
        foreach (var notify in _notify) notify();
        foreach (var move in committed)
            if (_moveReports?.TryGetValue(move.Original, out var report) == true && report.Destination == move.To)
                context.EventBus?.Publish(new StateBasedActionExecutedEvent(report.Text));
        foreach (var finish in _finish) finish();
        foreach (var (seat, causes) in _losses) context.EventBus?.Publish(new StateBasedActionExecutedEvent(LossReport(seat, causes)));
    }

    private string GraveyardReport(Move move) => string.Join("; ", _graveyard[move.Source.Card]
        .Where(instruction => instruction.Destroy ? move.Destroy : !instruction.Sacrifice || move.Sacrificed)
        .Select(instruction => instruction.Report).Distinct());

    private void Cancel(CancelCounters cancellation)
    {
        var (objectAtCheck, plus, minus) = cancellation;
        var permanent = objectAtCheck.Permanent;
        var paired = Math.Min(plus, minus);
        CountersService.CancelOpposed(permanent, objectAtCheck.Reference!.Value, objectAtCheck.IsCurrent,
            plus, minus, context.EventBus, _notify);
        Record($"{objectAtCheck.Name}: {paired} +1/+1 cancelled with {paired} -1/-1");
    }

    private void Record(string report)
    {
        _performed = true;
        Announce(new StateBasedActionExecutedEvent(report));
    }

    private void Announce<T>(T e) where T : GameEvent
    {
        if (context.EventBus is { } bus) _notify.Add(() => bus.Publish(e));
    }

    private static string LossReport(Player seat, LossCause causes)
    {
        var reasons = new List<string>(4);
        if (causes.HasFlag(LossCause.Life)) reasons.Add("0 or less life (CR 704.5a)");
        if (causes.HasFlag(LossCause.Draw)) reasons.Add("tried to draw from empty library (CR 704.5b)");
        if (causes.HasFlag(LossCause.Poison)) reasons.Add("10+ poison counters (CR 704.5c)");
        if (causes.HasFlag(LossCause.CommanderDamage))
            reasons.Add($"{CommanderState.LethalCombatDamage}+ combat damage from one commander (CR 704.6c)");
        return $"{seat.Name} lost: {string.Join(", ", reasons)}";
    }
}
