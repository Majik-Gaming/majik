using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Majik.Core.Api;
using Majik.Core.Api.Commands;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using System.Text.Json;
using Majik.Core.Players;
using Majik.Core.Spells;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Wire coverage for the stack-target overhaul: a targets prompt whose legal
/// pool includes a SPELL on the stack (counterspell "target spell") must ship
/// that spell on the new <c>PromptPayload.StackCandidates</c>
/// (id/cardName/controllerId) — the post-#3005 snapshot only carried
/// <c>OfType&lt;ICard&gt;()</c> + <c>OfType&lt;Player&gt;()</c>, silently
/// dropping stack spells, so the portal could never render a stack spell as a
/// clickable target. Inbound still resolves the spell's id
/// (CandidateMatchesId now matches <c>ISpell.Id</c>), so submitting the spell's
/// id resolves to the Spell object.
/// </summary>
public sealed class StackTargetCandidateWireTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TargetsPrompt_with_stack_spell_ships_StackCandidates(bool kicked)
    {
        using var game = new TestGame(bob: new(Life: 17));
        var alice = game.Alice;
        var bob = game.Bob;
        const string name = "Orim's Chant";
        var chant = game.Place(bob, name, ZoneType.Hand);
        game.SetTurn(bob);
        game.AddMana(bob, kicked ? "{W}{W}" : "{W}");
        game.Script(bob).QueueTargets([alice]);
        IAdditionalCost[] additional = kicked ? [Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(chant))] : [];
        Assert.True(await game.ActAsync(bob, new PriorityAction.CastSpell(chant, [], AdditionalCosts: additional)));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);

        var snapshot = StateSnapshotter.SnapshotStackObjectCore(spell, alice);
        Assert.Equal(name, snapshot.Description);
        Assert.Equal(kicked ? "Kicker {W}" : null, snapshot.KickerAnnouncement);
        var snapshotJson = JsonSerializer.SerializeToElement(snapshot);
        Assert.Equal(kicked, snapshotJson.TryGetProperty("KickerAnnouncement", out _));
        foreach (var viewer in new[] { alice, bob })
        {
            var payload = EventPayloadBuilder.Build(new SpellCastEvent(spell), viewer);
            Assert.Equal(name, payload.GetProperty("description").GetString());
            Assert.Equal(kicked, payload.TryGetProperty("kickerAnnouncement", out var announcement));
            if (kicked) Assert.Equal("Kicker {W}", announcement.GetString());
        }

        var lookup = new Dictionary<Guid, ICard>();
        var players = new Dictionary<Guid, Player> { [alice.Id] = alice, [bob.Id] = bob };
        var agent = new RemoteAgent(
            alice,
            id => lookup.GetValueOrDefault(id),
            id => players.GetValueOrDefault(id));

        var req = new Majik.Core.Players.Agents.TargetRequest(
            Description: "target spell",
            MinTargets: 1, MaxTargets: 1,
            LegalCandidates: new object[] { spell });

        var stack = game.Services.Stack;
        var ctx = new Majik.Core.Game.GameContext(
            alice, new[] { alice, bob }, alice, 1,
            Majik.Core.StateMachine.StepStateType.PreCombatMain, stack);

        Majik.Core.Api.PromptPayload? payloadAtPromptTime = null;
        agent.PromptRequested += _ => payloadAtPromptTime = agent.PendingPayload;

        var task = agent.ChooseTargetsAsync(ctx, req);

        payloadAtPromptTime.Should().NotBeNull();
        payloadAtPromptTime!.StackCandidates.Should().NotBeNull(
            "a targets prompt whose pool includes a stack spell ships StackCandidates");
        var sc = payloadAtPromptTime.StackCandidates!.Single();
        sc.Id.Should().Be(spell.Id);
        sc.CardName.Should().Be(name);
        sc.ControllerId.Should().Be(bob.Id);

        // No cards / players in the pool → those payloads stay null.
        payloadAtPromptTime.Candidates.Should().BeNull();
        payloadAtPromptTime.PlayerCandidates.Should().BeNull();

        // Cleanup the pending prompt.
        agent.Submit(new ChooseTargetsCommand(new[] { spell.Id }) { PlayerId = alice.Id });
        await task;
    }

    [Fact]
    public void AConcealedSpellOmitsTheKickerAnnouncement()
    {
        using var game = new TestGame();
        var card = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Willbender", ZoneType.Hand));
        var spell = new Spell(card, game.Bob) { Kicks = new(1) };
        Assert.Null(StateSnapshotter.SnapshotStackObjectCore(spell, game.Alice).KickerAnnouncement);

        using var scope = game.Game.EnterScope();
        card.MarkFaceDown();
        game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Stack, game.Bob);
        Assert.Null(StateSnapshotter.SnapshotStackObjectCore(spell, game.Bob).KickerAnnouncement);
        Assert.False(EventPayloadBuilder.Build(new SpellCastEvent(spell), game.Alice)
            .TryGetProperty("kickerAnnouncement", out _));
    }

    [Fact]
    public async Task TargetsPrompt_accepts_spell_id_inbound()
    {
        var game = new TestGame(bob: new(Life: 17));
        var alice = game.Alice;
        var bob = game.Bob;

        var bolt = new Instant("Lightning Bolt", "R") { Owner = bob, Controller = bob };
        var spell = new Spell(bolt, bob);

        var lookup = new Dictionary<Guid, ICard>();
        var players = new Dictionary<Guid, Player> { [alice.Id] = alice, [bob.Id] = bob };
        var agent = new RemoteAgent(
            alice,
            id => lookup.GetValueOrDefault(id),
            id => players.GetValueOrDefault(id));

        var req = new Majik.Core.Players.Agents.TargetRequest(
            Description: "target spell",
            MinTargets: 1, MaxTargets: 1,
            LegalCandidates: new object[] { spell });

        var stack = game.Services.Stack;
        var ctx = new Majik.Core.Game.GameContext(
            alice, new[] { alice, bob }, alice, 1,
            Majik.Core.StateMachine.StepStateType.PreCombatMain, stack);

        var task = agent.ChooseTargetsAsync(ctx, req);
        agent.Submit(new ChooseTargetsCommand(new[] { spell.Id }) { PlayerId = alice.Id });

        var chosen = await task;
        chosen.Should().ContainSingle().Which.Should().BeSameAs(spell,
            "submitting the spell's id resolves to the Spell (CandidateMatchesId matches ISpell.Id)");
    }
}
