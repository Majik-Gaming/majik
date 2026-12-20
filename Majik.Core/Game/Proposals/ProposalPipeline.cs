using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Targeting;

namespace Majik.Core.Game.Proposals;

/// <summary>What a stage works with: the game, who answers, and the journal.</summary>
internal record StageContext(
    Majik.Core.Stack.Stack Stack,
    IEventBus Events,
    GameContext Game,
    IPlayerAgent Agent,
    ProposalJournal Journal)
{
    internal LibraryTopProposalVisibility.Scope LibraryTopSight { get; set; }
}

/// <summary>One lettered step of proposing a spell or an ability (CR 601.2,
/// 602.2).</summary>
internal interface IStage<TProposal, in TContext>
    where TContext : StageContext
{
    /// <summary>The rule the stage is, "601.2a" to "601.2i" or "602.2a".</summary>
    string Rule { get; }

    /// <summary>Does the step. Returns the proposal with the step's choices
    /// filled in; throws when the step cannot be completed
    /// (<see cref="CastCancelledException"/> when the player backed out).</summary>
    Task<TProposal> RunAsync(TProposal proposal, TContext context, CancellationToken ct);
}

// CR 601.2b. This step only collects choices and can be rebuilt before payment.
internal interface IAnnouncesProposal;

/// <summary>
/// CR 601.2, 602.2b — a spell is cast and an ability is activated by the same
/// procedure: the stages run in order, and one that cannot be completed
/// reverses the whole proposal from the journal (CR 732.1). The one runner of
/// both (<see cref="Casting.CastPipeline"/>,
/// <see cref="Activating.ActivationPipeline"/>).
/// </summary>
internal static class ProposalPipeline
{
    internal readonly struct ChoiceScope : IDisposable
    {
        private readonly DecisionChannel? _channel;
        private readonly DepartureBoundary? _previous;

        public ChoiceScope(Player player, DepartureBoundary boundary = DepartureBoundary.Proposal, bool enabled = true)
        {
            _channel = enabled && player.Game is { Players.Count: > 2 } game ? game.Services.Decisions : null;
            _previous = _channel?.UncommittedChoice;
            if (_channel is not null) _channel.UncommittedChoice = boundary;
        }

        public void Dispose()
        {
            if (_channel is not null) _channel.UncommittedChoice = _previous;
        }
    }

    internal static ValueTask<bool> RefreshAsync(Player player, bool answered, CancellationToken ct,
        IReadOnlyList<IReadOnlyList<object>>? targets = null, DeparturePoint? intake = null)
    {
        if (player.Game is not { Players.Count: > 2 } game
            || (intake ?? game.PendingCheckpoint(DepartureBoundary.Proposal, answered)) is not { } point)
            return new(false);
        return targets is not { Count: > 0 }
            ? game.DrainDeparturesAsync(point, ct)
            : RecheckTargetsAsync(game, point, HeldTargets.Take(targets), ct);
    }

    private static async ValueTask<bool> RecheckTargetsAsync(Game game, DeparturePoint point, HeldTargets held, CancellationToken ct)
    {
        if (!await game.DrainDeparturesAsync(point, ct).ConfigureAwait(false)) return false;
        var cards = game.IndexAnnouncementCards();
        if (held.Objects.Any(reference => !cards.ContainsKey(reference)))
            throw new InvalidOperationException("A target of the proposal changed zones (CR 400.7, 732.1).");
        RequireLiveTargets(held.Chosen, game.Services.Stack);
        return true;
    }

    internal static void RequireLivePlayer(Player player)
    {
        if (!player.HasLost)
        {
            if (player.Game is not { Players.Count: > 2, HasDepartures: true } game) return;
            for (var i = 0; i < game.Players.Count; i++)
                if (!ReferenceEquals(player, game.Players[i]) && !game.Players[i].HasLost) return;
        }
        throw new InvalidOperationException("The action cannot continue after a player leaves (CR 800.4a).");
    }

    internal static void RequireLiveProposal(IPayingProposal proposal)
    {
        RequireLivePlayer(proposal.PayingPlayer);
        // CR 113.7a, 601.5, 602.2b — once the activation was found legal
        // (601.2e) and its total is locked in (601.2f), it can continue after
        // its source leaves; a cost still needs whatever it asks the player to
        // pay. Before that the source must still be there to have the ability.
        // A spell always needs its card.
        var pastLegality = proposal is Activating.ActivationProposal { ToPay: not null };
        if (!pastLegality && proposal.Source is Card { HasLeftTheGame: true })
            throw new InvalidOperationException("The proposed action's source left the game (CR 800.4a, 732.1).");
    }

    internal static void RequireLiveTargets(IReadOnlyList<IReadOnlyList<object>> targets, Majik.Core.Stack.Stack stack)
    {
        foreach (var slot in targets)
        foreach (var target in slot)
            if (target is Card { HasLeftTheGame: true } or Player { HasLost: true }
                || target is Majik.Core.Stack.IStackObject entry && !stack.Contains(entry))
                throw new InvalidOperationException("A target of the proposal has left the game (CR 601.2c, 732.1).");
    }

    /// <summary>Why the proposal cannot be completed now, or null: every
    /// step's dry run, in order.</summary>
    public static string? DryRun<TProposal, TDry>(
        IReadOnlyList<IDryStage<TProposal, TDry>> stages, TProposal proposal, TDry context, int firstStage = 0)
    {
        for (var index = firstStage; index < stages.Count; index++)
        {
            var step = stages[index].DryRun(proposal, context);
            if (step.Refused is { } refused) return refused;
            proposal = step.Proposal;
        }
        return null;
    }

    /// <param name="happened">Whether the proposal has already happened (its
    /// object is on the stack): from then on nothing is reversed.</param>
    /// <param name="reversed">Told the proposal as far as it got, the rule of
    /// the stage that refused it, why, and what stays.</param>
    public static async Task<TProposal> RunAsync<TProposal, TContext>(
        IReadOnlyList<IStage<TProposal, TContext>> stages,
        TProposal proposal,
        TContext context,
        Func<bool> happened,
        Action<TProposal, string, Exception, IReadOnlyList<string>> reversed,
        CancellationToken ct)
        where TProposal : IPayingProposal
        where TContext : StageContext
    {
        var rule = stages[0].Rule;
        using var libraryTopSight = proposal.PayingPlayer.Game?.BeginLibraryTopProposal() ?? default;
        context.LibraryTopSight = libraryTopSight;
        try
        {
            foreach (var stage in stages)
            {
                rule = stage.Rule;
                if (stage is not IAnnouncesProposal)
                {
                    proposal = await stage.RunAsync(proposal, context, ct).ConfigureAwait(false);
                    continue;
                }

                // Nothing has been paid. Rebuild announcement choices at
                // their own step before targets and the locked total.
                var player = proposal.PayingPlayer;
                while (true)
                {
                    var answered = false;
                    TProposal announced = proposal;
                    try
                    {
                        using var choices = new ChoiceScope(player);
                        announced = await stage.RunAsync(proposal, context, ct).ConfigureAwait(false);
                        answered = true;
                    }
                    catch (DecisionInterrupted) { }

                    if (await RefreshAsync(player, answered, ct).ConfigureAwait(false))
                    {
                        RequireLiveProposal(proposal);
                        continue;
                    }
                    proposal = announced;
                    break;
                }
            }
        }
        catch (DecisionInterrupted) when (!happened())
        {
            var ex = new InvalidOperationException("The proposal could not continue after a player left (CR 732.1).");
            var kept = context.Journal.Reverse();
            libraryTopSight.Dispose();
            reversed(proposal, rule, ex, kept);
            throw ex;
        }
        catch (Exception ex) when (!happened())
        {
            var kept = context.Journal.Reverse();
            libraryTopSight.Dispose();
            reversed(proposal, rule, ex, kept);
            throw;
        }
        return proposal;
    }
}
