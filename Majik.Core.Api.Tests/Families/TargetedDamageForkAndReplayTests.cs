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
/// A creature-damage spell built from its definition, by name, in a game that is forked or saved and replayed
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
    private const string Drain = "Tendrils of Corruption";

    private static string Fingerprint(Majik.Core.Game.Game game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

    // The other player retargets the copy to the creature with a prevention pool. Its controller orders prevention and
    // doubling differently in the two branches. The original hits its own target for eight in both branches (CR 707.10c).
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ASpellAndItsCopy_ResolveIndependentlyInTheSandbox_WithTheirOwnShieldPool(bool combat, bool counted)
    {
        using var live = new TestGame();
        live.Place(live.Alice, "Furnace of Rath");
        var originalTarget = (Permanent)live.Place(live.Bob, "Darksteel Myr");
        var myr = (Permanent)live.Place(live.Bob, "Darksteel Myr");
        var pool = combat ? 1 : 2;
        var shield = new PreventNextNDamageToCreatureShield(myr, pool);
        live.Services.Replacements.Register(shield);
        if (combat) LiveAttack.Declare(live.Bob, live.Alice, originalTarget, myr);
        if (counted)
        {
            for (var i = 0; i < 4; i++) live.Place(live.Alice, "Swamp");
            for (var i = 0; i < 3; i++) live.Place(live.Bob, "Swamp");
        }
        var spell = live.Place(live.Alice, combat ? "Righteous Blow" : counted ? Drain : Spell, ZoneType.Hand);
        var amount = combat ? 2 : 4;
        var copyAmount = counted ? 3 : amount;
        live.AddMana(live.Alice, combat ? "W" : counted ? "{3}{B}" : "{2}{R}");
        (await live.CastAsync(live.Alice, spell, originalTarget)).Should().BeTrue();
        var source = spell.Ref;
        live.Script(live.Bob).QueueTargets([myr]);
        await SpellCopier.PushCopyOfTopSpellAsync(live.Services.Stack, live.Services.Stack.Top!,
            AgentDecisions.Of(live.Script(live.Bob)), live.Context(live.Bob), live.Bob);
        live.Services.Stack.GetAll().Should().HaveCount(2);

        static SandboxGame Fork(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(Seed), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueReplacementOrder(0);
            return script;
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var fork = Fork(live.Game);
        var descendant = counted ? Fork(fork.Game) : null;
        fork.State.IsComplete.Should().BeTrue("the spell and its copy are rebuilt from their definitions");
        var forkStack = fork.State.Stack!;
        forkStack.GetAll().OfType<StackSpell>().Select(s => s.Controller.Name).Should().Equal("Alice", "Bob");
        forkStack.Top!.Controller.Name.Should().Be("Bob");
        var forkOriginalTarget = (Permanent)fork.State.CardMap[originalTarget.InstanceId];
        var forkMyr = (Permanent)fork.State.CardMap[myr.InstanceId];
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        live.Services.Stack.GetAll().Should().HaveCount(2, "the live stack is untouched");
        (myr.MarkedDamage, shield.RemainingPool).Should().Be((0, pool), "nothing of the fork reached the live creature or its shield");
        var forkDamage = ((copyAmount - pool) * 2, amount * 2);
        (forkMyr.MarkedDamage, forkOriginalTarget.MarkedDamage).Should().Be(forkDamage);
        live.Services.TurnState.DamageCount.Should().Be(0);
        fork.Game.Services.TurnState.DamageCount.Should().Be(2);
        if (descendant is not null)
        {
            using (descendant.Driver.Open()) await descendant.Driver.PriorityRoundAsync();
            Fingerprint(descendant.Game).Should().Be(Fingerprint(fork.Game));
            fork.Game.Players.Select(p => p.LifeTotal).Should().Equal(24, 23);
            live.Players.Select(p => p.LifeTotal).Should().Equal(20, 20);
        }

        live.Script(live.Bob).QueueReplacementOrder(1);
        var hits = live.Record<DamageDealtEvent>();
        await live.ResolveAsync();

        // Doubling first, then prevention.
        hits.Select(h => (h.TargetCard, h.Amount)).Should().Equal((myr, copyAmount * 2 - pool), (originalTarget, amount * 2));
        (myr.MarkedDamage, originalTarget.MarkedDamage).Should().Be((copyAmount * 2 - pool, amount * 2));
        live.Services.TurnState.DamageCount.Should().Be(2);
        live.Services.TurnState.WasDealtDamageBy(originalTarget.Ref, source, combat: false).Should().BeTrue();
        shield.RemainingPool.Should().Be(0);
        if (counted) live.Players.Select(p => p.LifeTotal).Should().Equal(24, 23);
        (forkMyr.MarkedDamage, forkOriginalTarget.MarkedDamage).Should().Be(forkDamage,
            "the live resolution did not change the fork");
    }

    private static GameFacade Position(bool counted)
    {
        var table = LiveTable.Create(counted
                ? new Seat(Hand: [Drain], Battlefield: ["Swamp", "Swamp", "Swamp", "Wastes", "Furnace of Rath"])
                : new Seat(Hand: [Odd], Battlefield: ["Mountain", "Furnace of Rath"]),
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
    [InlineData(false, 0, 2, false)]
    [InlineData(false, 1, 3, false)]
    [InlineData(true, 0, 2, false)]
    [InlineData(true, 1, 3, false)]
    [InlineData(false, 0, 2, true)]
    [InlineData(true, 1, 3, true)]
    public async Task SavingAtThePromptsResumesExactlyOnce(bool atTheReplacementQuestion, int answer, int damage, bool counted)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(counted);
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

        if (counted && !atTheReplacementQuestion)
            prompt.Label.Should().Contain("where X is the number of Swamps you control");

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position(counted),
            onFacadeCreated: f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await Next(replayPrompts); }
        while (atTheReplacementQuestion ? restored.ModeOptions is null : !restored.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        restored.PlayerId.Should().Be(atTheReplacementQuestion ? replay.Bob.Id : replay.Alice.Id);
        restored.PlayerId.Should().Be(prompt.PlayerId);
        restored.ExpectedKinds.Should().Equal(prompt.ExpectedKinds);
        restored.Label.Should().Be(prompt.Label);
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
            if (counted) game.Alice.LifeTotal.Should().Be(23);
        }
        Fingerprint(live.Game).Should().Be(Fingerprint(replay.Game));
    }
}
