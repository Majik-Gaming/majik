using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The fixed creature-damage spell built from its definition, by name, in a game that is forked or saved and replayed
/// (#6121; CR 400.7, 608.2b, 616, 707). A fork resolves the stack it was made from independently of the live game: the marks,
/// the controller of each hit, the history and a finite prevention pool are the fork's own. A snapshot taken at the target
/// prompt and at the replacement question resumes exactly once with the same prompts, objects and outcome.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TargetedDamageForkAndReplayTests
{
    private const int Seed = 6121;
    private const string Spell = "Bathe in Dragonfire";
    private const string Odd = "Repulsor Rays";

    private static string Fingerprint(Majik.Core.Game.Game game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

    // The other player retargets the copy to the creature with a prevention pool. Its controller orders prevention and
    // doubling differently in the two branches. The original hits its own target for eight in both branches (CR 707.10c).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASpellAndItsCopy_ResolveIndependentlyInTheSandbox_WithTheirOwnShieldPool(bool combat)
    {
        using var live = new TestGame();
        live.Place(live.Alice, "Furnace of Rath");
        var originalTarget = (Permanent)live.Place(live.Bob, "Darksteel Myr");
        var myr = (Permanent)live.Place(live.Bob, "Darksteel Myr");
        var pool = combat ? 1 : 2;
        var shield = new PreventNextNDamageToCreatureShield(myr, pool);
        live.Services.Replacements.Register(shield);
        if (combat) LiveAttack.Declare(live.Bob, live.Alice, originalTarget, myr);
        var spell = live.Place(live.Alice, combat ? "Righteous Blow" : Spell, ZoneType.Hand);
        var amount = combat ? 2 : 4;
        live.AddMana(live.Alice, combat ? "W" : "{2}{R}");
        (await live.CastAsync(live.Alice, spell, originalTarget)).Should().BeTrue();
        var source = spell.Ref;
        live.Script(live.Bob).QueueTargets([myr]);
        await SpellCopier.PushCopyOfTopSpellAsync(live.Services.Stack, live.Services.Stack.Top!,
            AgentDecisions.Of(live.Script(live.Bob)), live.Context(live.Bob), live.Bob);
        live.Services.Stack.GetAll().Should().HaveCount(2);

        var fork = SandboxGame.From(live.Players, new GameRandom(Seed), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueReplacementOrder(0);
            return script;
        }, live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue("the spell and its copy are rebuilt from their definitions");
        var forkStack = fork.State.Stack!;
        forkStack.GetAll().OfType<StackSpell>().Select(s => s.Controller.Name).Should().Equal("Alice", "Bob");
        forkStack.Top!.Controller.Name.Should().Be("Bob");
        var forkOriginalTarget = (Permanent)fork.State.CardMap[originalTarget.InstanceId];
        var forkMyr = (Permanent)fork.State.CardMap[myr.InstanceId];
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        live.Services.Stack.GetAll().Should().HaveCount(2, "the live stack is untouched");
        (myr.MarkedDamage, shield.RemainingPool).Should().Be((0, pool), "nothing of the fork reached the live creature or its shield");
        (forkMyr.MarkedDamage, forkOriginalTarget.MarkedDamage).Should().Be(((amount - pool) * 2, amount * 2));
        live.Services.TurnState.DamageCount.Should().Be(0);
        fork.Game.Services.TurnState.DamageCount.Should().Be(2);

        live.Script(live.Bob).QueueReplacementOrder(1);
        var hits = live.Record<DamageDealtEvent>();
        await live.ResolveAsync();

        // Doubling first, then prevention.
        hits.Select(h => (h.TargetCard, h.Amount)).Should().Equal((myr, amount * 2 - pool), (originalTarget, amount * 2));
        (myr.MarkedDamage, originalTarget.MarkedDamage).Should().Be((amount * 2 - pool, amount * 2));
        live.Services.TurnState.DamageCount.Should().Be(2);
        live.Services.TurnState.WasDealtDamageBy(originalTarget.Ref, source, combat: false).Should().BeTrue();
        shield.RemainingPool.Should().Be(0);
        (forkMyr.MarkedDamage, forkOriginalTarget.MarkedDamage).Should().Be(((amount - pool) * 2, amount * 2),
            "the live resolution did not change the fork");
    }

    private static GameFacade Position()
    {
        var table = LiveTable.Create(new Seat(Hand: [Odd], Battlefield: ["Mountain", "Furnace of Rath"]),
            new Seat(Battlefield: ["Gisela, Blade of Goldnight", "Wall of Stone"]));
        return table.Facade;
    }

    private static Permanent Wall(GameFacade game) =>
        (Permanent)game.Bob.Zones.Battlefield.GetCards().Single(c => c.Name == "Wall of Stone");

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    // Saving at the target prompt and at the replacement question: the restored game asks the same thing of the same seat, and
    // each branch resolves the spell exactly once with the same events and marks. Against Furnace of Rath's doubling and Gisela's
    // halving, rounded down, a spell of 3 deals 2 when halved first and 3 when doubled first (CR 616.1).
    [Theory]
    [InlineData(false, 0, 2)]
    [InlineData(false, 1, 3)]
    [InlineData(true, 0, 2)]
    [InlineData(true, 1, 3)]
    public async Task SavingAtThePromptsResumesExactlyOnce(bool atTheReplacementQuestion, int answer, int damage)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var spell = live.Alice.Zones.Hand.GetCards().Single();
        var wall = Wall(live);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));

        PromptDto prompt;
        while (true)
        {
            prompt = await Next(prompts);
            if (atTheReplacementQuestion ? prompt.ModeOptions is not null : prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) break;
            GameCommand command = prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell)
                : prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? new ChooseTargetsCommand([wall.InstanceId])
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, prompt);
            await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await Next(replayPrompts); }
        while (atTheReplacementQuestion ? restored.ModeOptions is null : !restored.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        restored.PlayerId.Should().Be(atTheReplacementQuestion ? replay.Bob.Id : replay.Alice.Id);
        restored.PlayerId.Should().Be(prompt.PlayerId);
        restored.ExpectedKinds.Should().Equal(prompt.ExpectedKinds);
        restored.ModeOptions.Should().BeEquivalentTo(prompt.ModeOptions, options => options.WithStrictOrdering());
        (restored.Candidates ?? []).Select(c => c.InstanceId).Should().BeEquivalentTo((prompt.Candidates ?? []).Select(c => c.InstanceId));
        Wall(live).MarkedDamage.Should().Be(0, "nothing is dealt before the prompt is answered");
        Fingerprint(live.Game).Should().Be(Fingerprint(replay.Game));

        foreach (var (game, queue) in new[] { (live, prompts), (replay, replayPrompts) })
        {
            var hits = new List<DamageDealtEvent>();
            game.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
            GameCommand first = atTheReplacementQuestion
                ? new ChooseModeCommand(answer) { PlayerId = game.Bob.Id }
                : new ChooseTargetsCommand([Wall(game).InstanceId]) { PlayerId = game.Alice.Id };
            await game.SubmitAsync(first).WaitAsync(HangGuard.Bound);
            for (var step = 0; hits.Count == 0 && step < 20; step++)
            {
                var next = await Next(queue);
                GameCommand command = next.ModeOptions is not null ? new ChooseModeCommand(answer)
                    : next.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                    : SnapshotReplayTests.NextCommand(game, next);
                await game.SubmitAsync(command with { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
            }
            var hit = hits.Should().ContainSingle("the spell resolved exactly once").Which;
            (hit.SourceInstanceId, hit.TargetInstanceId, hit.Amount, hit.DamageType)
                .Should().Be((spell.InstanceId, wall.InstanceId, damage, DamageType.Spell));
            Wall(game).MarkedDamage.Should().Be(damage);
        }
        Fingerprint(live.Game).Should().Be(Fingerprint(replay.Game));
    }
}
