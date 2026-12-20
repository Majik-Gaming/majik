using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class PredationDepartureTests
{
    public enum Interruption
    {
        None,
        ReplacementControl,
        RedirectedControl,
        FirstPairing,
        LaterPairing,
        CasterPairing,
        AffectedSeatAtReplacement,
        OtherSeatAtReplacement,
    }

    [Theory]
    [InlineData(Interruption.None)]
    [InlineData(Interruption.ReplacementControl)]
    [InlineData(Interruption.RedirectedControl)]
    [InlineData(Interruption.FirstPairing)]
    [InlineData(Interruption.LaterPairing)]
    [InlineData(Interruption.CasterPairing)]
    [InlineData(Interruption.AffectedSeatAtReplacement)]
    [InlineData(Interruption.OtherSeatAtReplacement)]
    public async Task PairingAndDamageSurviveMultiplayerInterruptionsAndReplay(Interruption scenario)
    {
        var (table, observed, baloth) = Position(scenario);
        using var game = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, EzurisPredationInAGameTests.Predation);
        var redirected = RedirectsTokens(scenario);
        var control = scenario is Interruption.None or Interruption.ReplacementControl or Interruption.RedirectedControl;
        var leaver = scenario == Interruption.CasterPairing ? table.Alice : table.Bob;
        var expectedFightCount = control || scenario is Interruption.CasterPairing or Interruption.LaterPairing ? 2 : 1;
        var pairingPrompts = new List<PromptDto>();
        var attemptsBeforeDeparture = 0;
        Task? departure = null;
        GameSnapshot? saved = null;
        string? state = null;
        table.PreferTargets.Add(baloth.InstanceId);
        table.CancelPrompt = prompt =>
        {
            var pairing = IsPairing(prompt);
            if (pairing) pairingPrompts.Add(prompt);
            if (control || departure is not null) return false;

            var interrupt = scenario switch
            {
                Interruption.LaterPairing => pairing && pairingPrompts.Count == 2,
                Interruption.AffectedSeatAtReplacement => IsReplacementOrder(prompt) && prompt.PlayerId == table.Bob.Id,
                Interruption.OtherSeatAtReplacement => IsReplacementOrder(prompt) && prompt.PlayerId == table.Alice.Id,
                _ => pairing,
            };
            if (!interrupt) return false;
            attemptsBeforeDeparture = pairingPrompts.Count;
            departure = game.ConcedeAsync(leaver.Id);
            return true; // The next answer goes to the fresh offer.
        };
        table.Observe = prompt =>
        {
            if (!control && saved is null && observed.Trace.Any(item => item.Kind == "lost")
                && observed.Fights.Count == expectedFightCount && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
            {
                state = Fingerprint(game);
                saved = game.SaveSnapshot();
            }
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        Assert.Empty(table.Problems);
        Assert.NotEmpty(pairingPrompts);
        Assert.Equal(scenario == Interruption.LaterPairing ? 3 : 2, observed.Tokens.Count);
        Assert.All(observed.Tokens, token => Assert.Same(redirected ? table.Carol : table.Alice, token.Owner));
        Assert.Equal(expectedFightCount, observed.Fights.Count);
        Assert.Equal(2 * expectedFightCount, observed.Damage.Count);
        Assert.All(observed.Fights.GroupBy(fight => fight.Objects[0].InstanceId), group => Assert.Single(group));
        Assert.All(observed.Fights.GroupBy(fight => fight.Objects[1].InstanceId), group => Assert.Single(group));
        if (control) return;

        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.True(leaver.HasLost);
        Assert.Equal("lost", observed.Trace[0].Kind);
        if (scenario == Interruption.CasterPairing)
        {
            var reoffers = pairingPrompts.Skip(attemptsBeforeDeparture).ToArray();
            Assert.NotEmpty(reoffers);
            Assert.All(reoffers, offer => Assert.Equal(table.Carol.Id, offer.PlayerId));
        }
        else
        {
            Assert.DoesNotContain(observed.Fights, fight => ReferenceEquals(fight.Objects[1], baloth));
            Assert.DoesNotContain(observed.Damage, hit => hit.SourceCard == baloth || hit.TargetCard == baloth);
            Assert.All(pairingPrompts.Skip(attemptsBeforeDeparture), offer =>
                Assert.DoesNotContain(offer.Candidates!, candidate => candidate.InstanceId == baloth.InstanceId));
        }

        Assert.NotNull(saved);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        Observation? replayed = null;
        using var replay = await GameFacade.FromSnapshot(snapshot, () =>
        {
            var (restored, record, _) = Position(scenario);
            replayed = record;
            return restored.Facade;
        }).WaitAsync(HangGuard.Bound);
        Assert.Equal(state, Fingerprint(replay));
        Assert.Equal(observed.Trace, replayed!.Trace);
    }

    private static (LiveTable Table, Observation Record, Permanent Baloth) Position(Interruption scenario)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(348921392));
        var furnace = scenario is Interruption.ReplacementControl
            or Interruption.AffectedSeatAtReplacement or Interruption.OtherSeatAtReplacement;
        var battlefield = Enumerable.Repeat("Forest", 8).ToList();
        if (furnace) battlefield.Add("Furnace of Rath");
        var table = LiveTable.Create(
            new Seat(Hand: [EzurisPredationInAGameTests.Predation], Battlefield: battlefield.ToArray()),
            new Seat(Battlefield: ["Leatherback Baloth"]),
            new Seat(Battlefield: scenario == Interruption.LaterPairing ? ["Grizzly Bears", "Hill Giant"] : ["Grizzly Bears"]));
        table.KeepOpeningHands = true;
        var baloth = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Leatherback Baloth");
        var bus = table.Facade.Game.Services.Replacements;
        if (RedirectsTokens(scenario))
            bus.Register(new LambdaReplacement<TokenCreationIntent>((_, _) => true,
                (intent, _) => intent with { Controller = table.Carol }));
        if (furnace && scenario != Interruption.OtherSeatAtReplacement)
            bus.Register(new PreventNextNDamageToCreatureShield(baloth, 1));
        var record = new Observation();
        var events = table.Facade.EventBus;
        events.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone != ZoneType.Battlefield || move.ArrivedCard is not Permanent { IsToken: true } token) return;
            record.Tokens.Add(token);
            if (scenario == Interruption.OtherSeatAtReplacement && record.Tokens.Count == 1)
                bus.Register(new PreventNextNDamageToCreatureShield(token, 1));
        });
        events.Subscribe<KeywordActionEvent>(fight =>
        {
            record.Fights.Add(fight);
            record.Trace.Add(new("fight", fight.Objects[0].InstanceId, fight.Objects[1].InstanceId, 0));
        });
        events.Subscribe<DamageDealtEvent>(damage =>
        {
            record.Damage.Add(damage);
            record.Trace.Add(new("damage", damage.SourceCard?.InstanceId, damage.TargetCard?.InstanceId, damage.Amount));
        });
        events.Subscribe<PlayerLostEvent>(loss => record.Trace.Add(new("lost", loss.Player.Id, null, 0)));
        return (table, record, baloth);
    }

    private static bool RedirectsTokens(Interruption scenario) =>
        scenario is Interruption.CasterPairing or Interruption.RedirectedControl;

    private static bool IsPairing(PromptDto prompt) => prompt.ChoiceView is { Kind: "PickOne" }
        && prompt.ExpectedKinds.Contains(nameof(ChoiceCommand)) && prompt.Candidates is { Count: >= 2 };

    private static bool IsReplacementOrder(PromptDto prompt) =>
        prompt.ModeOptions is { Count: >= 2 } && prompt.ExpectedKinds.Contains(nameof(ChooseModeCommand));

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private sealed class Observation
    {
        public List<Permanent> Tokens { get; } = [];
        public List<KeywordActionEvent> Fights { get; } = [];
        public List<DamageDealtEvent> Damage { get; } = [];
        public List<Recorded> Trace { get; } = [];
    }

    private sealed record Recorded(string Kind, Guid? First, Guid? Second, int Amount);
}
