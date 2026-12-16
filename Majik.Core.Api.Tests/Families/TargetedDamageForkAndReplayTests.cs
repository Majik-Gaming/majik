using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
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

    // A spell and its copy, made by the other player, wait on the stack under a doubler and a prevention pool of 2. The copy
    // resolves first and the order of prevention and doubling is asked of the creature's controller; the original has no
    // question left. The fork answers one way and the live game the other: each is its own.
    [Fact]
    public async Task ASpellAndItsCopy_ResolveIndependentlyInTheSandbox_WithTheirOwnShieldPool()
    {
        using var live = new TestGame();
        live.Place(live.Alice, "Furnace of Rath");
        var myr = (Permanent)live.Place(live.Bob, "Darksteel Myr");
        var shield = new PreventNextNDamageToCreatureShield(myr, 2);
        live.Services.Replacements.Register(shield);
        var spell = live.Place(live.Alice, Spell, ZoneType.Hand);
        live.AddMana(live.Alice, "{2}{R}");
        (await live.CastAsync(live.Alice, spell, myr)).Should().BeTrue();
        SpellCopier.PushCopyOfTopSpell(live.Services.Stack, live.Services.Stack.Top!, live.Bob);
        live.Services.Stack.GetAll().Should().HaveCount(2);

        var fork = SandboxGame.From(live.Players, new GameRandom(Seed), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueReplacementOrder(0);
            return script;
        }, live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue("the spell and its copy are rebuilt from their definitions");
        var forkMyr = (Permanent)fork.State.CardMap[myr.InstanceId];
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        live.Services.Stack.GetAll().Should().HaveCount(2, "the live stack is untouched");
        (myr.MarkedDamage, shield.RemainingPool).Should().Be((0, 2), "nothing of the fork reached the live creature or its shield");
        // The copy is the first hit (4: prevent 2, then double 2), the original the second (the shield is spent: doubled 8).
        forkMyr.MarkedDamage.Should().Be(12);

        live.Script(live.Bob).QueueReplacementOrder(1);
        var hits = live.Record<DamageDealtEvent>();
        await live.ResolveAsync();

        // Doubling first, then prevention: 8 - 2 = 6, then 8.
        hits.Select(h => h.Amount).Should().Equal(6, 8);
        myr.MarkedDamage.Should().Be(14);
        shield.RemainingPool.Should().Be(0);
        forkMyr.MarkedDamage.Should().Be(12, "the live resolution did not change the fork");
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
        restored.ExpectedKinds.Should().Equal(prompt.ExpectedKinds);
        restored.ModeOptions.Should().BeEquivalentTo(prompt.ModeOptions);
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
            hits.Should().ContainSingle("the spell resolved exactly once").Which.Amount.Should().Be(damage);
            Wall(game).MarkedDamage.Should().Be(damage);
        }
        Fingerprint(live.Game).Should().Be(Fingerprint(replay.Game));
    }
}
