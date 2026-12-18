using FluentAssertions;
using Majik.Core.Api;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 605.2, 106.5 — a mana ability whose set is empty is offered and taken through
/// <see cref="ActivateManaAbilityCommand"/>: "" when it is the permanent's only one, "0" beside
/// its other mana abilities; and a recorded one replays into the same game (#6520).
/// </summary>
public sealed class EmptyManaSetFacadeTests
{
    private sealed record Outcome(bool Listed, bool Tapped, int Pool, List<string> Problems);

    private static async Task<Outcome> Submit(string color, params string[] battlefield)
    {
        var t = LiveTable.Create(new Seat(Battlefield: battlefield), new Seat());
        var source = (Permanent)t.In(t.Alice, ZoneType.Battlefield, battlefield[0]);
        bool listed = false, sent = false, tapped = false;
        var pool = -1;

        await t.RunAsync(p =>
        {
            if (!t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
            if (!sent)
            {
                sent = true;
                listed = p.LegalActions?.ActivatableAbilities.Any(a =>
                    a.PermanentInstanceId == source.InstanceId && a.Kind == PriorityLegalActions.ManaKind) == true;
                return new ActivateManaAbilityCommand(source.InstanceId, color);
            }

            if (pool < 0)
            {
                tapped = source.IsTapped;
                pool = t.Alice.ManaPool.Total;
            }

            return null;
        }, maxTurns: 1);

        return new(listed, tapped, pool, t.Problems);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    public async Task ALoneOrchardWithAnEmptySet_IsTappedForNothing(string color)
    {
        var outcome = await Submit(color, "Exotic Orchard");

        outcome.Listed.Should().BeTrue("CR 605.2 — it is still a mana ability");
        outcome.Tapped.Should().BeTrue();
        outcome.Pool.Should().Be(0);
        outcome.Problems.Should().BeEmpty();
    }

    // Chromatic Lantern gives the Orchard "{T}: Add one mana of any color" beside its own line.
    [Theory]
    [InlineData("0", true, 0)]
    [InlineData("B", true, 1)]
    public async Task BesideAnotherManaAbility_ZeroNamesTheOneThatAddsNothing(string color, bool tapped, int pool)
    {
        var outcome = await Submit(color, "Exotic Orchard", "Chromatic Lantern");

        outcome.Tapped.Should().Be(tapped);
        outcome.Pool.Should().Be(pool);
        outcome.Problems.Should().BeEmpty();
    }

    [Theory]
    [InlineData("", "Exotic Orchard", "Chromatic Lantern")]
    [InlineData("0", "Forest", null)]
    public async Task AColorThatNamesNoOneAbility_IsRefused(string color, string source, string? other)
    {
        var outcome = await Submit(color, other is null ? [source] : [source, other]);

        outcome.Tapped.Should().BeFalse();
        outcome.Problems.Should().ContainSingle(s => s.Contains(nameof(ActivateManaAbilityCommand)));
    }

    [Fact]
    public async Task ARecordedTapForNothing_IsReplayedIntoTheSameGame()
    {
        var script = new List<BotDecisionRecord>();
        string recorded;
        using (DeterministicIdScope.Push(new DeterministicIdSource(6520)))
        {
            using var live = new TestGame(alice: new(Deck: ["Island", "Island"]), bob: new(Deck: ["Island", "Island"]));
            var orchard = (Permanent)live.Place(live.Alice, "Exotic Orchard");
            var agent = new ScriptedAgent { PlainAnswers = true };
            agent.QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.ActivateManaAbility(
                orchard, orchard.Abilities.OfType<Majik.Core.Abilities.ManaAbility>().Single(a => a.CanActivate())));
            live.SetAgent(live.Alice, new RecordingPlayerAgent(agent, record =>
            {
                script.Add(record);
                return Task.CompletedTask;
            }));
            await live.PlayOnAsync(live.Alice, turn: 1, lastTurn: 1);
            orchard.IsTapped.Should().BeTrue();
            recorded = Fingerprint(live);
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6520));
        using var replayed = new TestGame(alice: new(Deck: ["Island", "Island"]), bob: new(Deck: ["Island", "Island"]));
        var again = (Permanent)replayed.Place(replayed.Alice, "Exotic Orchard");
        var reader = new ScriptedPlayerAgent(script);
        replayed.SetAgent(replayed.Alice, reader);
        await replayed.PlayOnAsync(replayed.Alice, turn: 1, lastTurn: 1);

        reader.Consumed.Should().Be(script.Count);
        again.IsTapped.Should().BeTrue();
        Fingerprint(replayed).Should().Be(recorded);
    }

    private static string Fingerprint(TestGame game) => StateFingerprint.Of(
        game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
}
