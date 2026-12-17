using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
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
/// The signed creature pumps built from their definitions, by name (#6423): what the printed numbers do to toughness and
/// lethal damage, how they sit in the layers, and what happens to the target, the spell and its copies before and after it
/// resolves (CR 400.7, 514.2, 608.2b, 611.2a, 613.4, 704.5f, 707.10, 800.4a). The values and the targets offered for every
/// card of the family are covered by <see cref="TargetCreatureGetsLinesInAGameTests"/>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class TargetCreatureGetsDefinitionInAGameTests
{
    private const int Seed = 6423;

    private static async Task<Card> Cast(TestGame game, string name, Permanent target)
    {
        var card = SpellLines.InHandWithItsMana(game, EmbeddedCardRepository.Shared.GetByName(name)!);
        (await game.CastAsync(game.Alice, card, target)).Should().BeTrue($"{name} is cast on a creature");
        return card;
    }

    private static (int, int) Stats(Permanent creature) => (creature.GetEffectivePower(), creature.GetEffectiveToughness());

    [Fact]
    public async Task Shrink_TakesPowerBelowZero_AndKillsNothing()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");

        await Cast(game, "Shrink", bears);
        await game.ResolveAsync();

        (bears.Zone, Stats(bears)).Should().Be((ZoneType.Battlefield, (-3, 2)), "toughness is untouched (CR 704.5f, 107.1b)");
    }

    [Theory]
    [InlineData("Serra Angel", ZoneType.Graveyard)]   // 4/4: toughness 0
    [InlineData("Scaled Wurm", ZoneType.Battlefield)] // 7/6: toughness 2
    public async Task DarkDeed_KillsByZeroToughness_WithoutDamageOrDestruction(string name, ZoneType zone)
    {
        using var game = new TestGame();
        var creature = (Permanent)game.Place(game.Bob, name);
        Majik.Core.Definitions.EffectDef.GrantKeywords.GrantTo(creature, "indestructible"); // CR 702.12b
        var damage = game.Record<DamageDealtEvent>();

        await Cast(game, "Dark Deed", creature);
        await game.ResolveAsync();

        creature.Zone.Should().Be(zone);
        damage.Should().BeEmpty();
    }

    [Fact]
    public async Task DarkDeed_KillsByZeroToughness_ThroughARegenerationShield()
    {
        using var game = new TestGame();
        var angel = (Permanent)game.Place(game.Bob, "Serra Angel");
        angel.AddRegenerationShield();

        await Cast(game, "Dark Deed", angel);
        await game.ResolveAsync();

        angel.Zone.Should().Be(ZoneType.Graveyard, "regeneration only replaces destruction (CR 704.5f, 701.19a)");
        angel.IsTapped.Should().BeFalse();
    }

    // +4/+0 and +4/+4 differ only in what damage can do.
    [Theory]
    [InlineData("Howling Fury", ZoneType.Graveyard)]
    [InlineData("Wielding the Green Dragon", ZoneType.Battlefield)]
    [InlineData("Iron Will", ZoneType.Battlefield)]
    [InlineData("Qilin's Blessing", ZoneType.Battlefield)]
    public async Task OnlyAToughnessChange_SavesA1Slash1FromTwoDamage(string name, ZoneType zone)
    {
        using var game = new TestGame();
        var memnite = (Permanent)game.Place(game.Alice, "Memnite");
        var shock = game.Place(game.Bob, "Shock", ZoneType.Hand);
        game.AddMana(game.Bob, "R");

        await Cast(game, name, memnite);
        await game.ResolveAsync();
        (await game.CastAsync(game.Bob, shock, memnite)).Should().BeTrue();
        await game.ResolveAsync();

        memnite.Zone.Should().Be(zone);
    }

    // CR 514.2: marked damage and "until end of turn" end together, so the creature does not die as the pump ends.
    [Fact]
    public async Task DamageTheExtraToughnessHeld_IsRemovedAsThePumpEnds()
    {
        using var game = new TestGame(alice: new(Deck: KeywordLines.Library), bob: new(Deck: KeywordLines.Library));
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var shock = game.Place(game.Bob, "Shock", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        await Cast(game, "Iron Will", bears);
        await game.ResolveAsync();
        (await game.CastAsync(game.Bob, shock, bears)).Should().BeTrue();
        await game.ResolveAsync();
        (bears.Zone, bears.MarkedDamage).Should().Be((ZoneType.Battlefield, 2));

        await game.RunTurnAsync(game.Bob);

        (bears.Zone, bears.MarkedDamage, Stats(bears)).Should().Be((ZoneType.Battlefield, 0, (2, 2)));
    }

    // CR 613.4: a base toughness (7b) is applied under the pump (7c) even when it starts later.
    [Fact]
    public async Task ThePumpAppliesAboveABaseToughnessThatArrivesLater_AndBesideCounters()
    {
        using var game = new TestGame();
        var wurm = (Permanent)game.Place(game.Bob, "Scaled Wurm");
        using (game.Game.EnterScope()) CountersService.Add((Creature)wurm, CounterType.PlusOnePlusOne, 1);

        await Cast(game, "Iron Will", wurm);
        await game.ResolveAsync();
        Stats(wurm).Should().Be((8, 11));

        var later = (Permanent)game.Place(game.Alice, "Memnite");
        game.Services.Effects.Register(PtEffects.SetBaseToughness(later, baseToughness: 1, opponentsOnly: true));

        Stats(wurm).Should().Be((8, 6), "base toughness 1, then +1 from the counter and +4 from the pump");
    }

    [Fact]
    public async Task IronWill_NeedsACreatureToBeCast_ButNotToBeCycled()
    {
        using var game = new TestGame(alice: new(Deck: KeywordLines.Library), bob: new(Deck: KeywordLines.Library));
        var card = game.Place(game.Alice, "Iron Will", ZoneType.Hand);
        game.AddMana(game.Alice, "WWW");
        var drawn = game.Record<CardDrawnEvent>();

        (await game.CastAsync(game.Alice, card)).Should().BeFalse("no creature is on the battlefield (CR 601.2c)");
        card.Zone.Should().Be(ZoneType.Hand);

        var cycling = card.Abilities.OfType<IActivatedAbility>().Should().ContainSingle().Subject;
        (await game.ActivateAsync(game.Alice, cycling)).Should().BeTrue("cycling has no target (CR 702.29a)");
        card.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();

        drawn.Should().ContainSingle();
    }

    // CR 608.2b, 400.7: blinked before the spell resolves, the creature is a new object the spell does not target; blinked
    // after, the new object has none of the change.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABlinkedTarget_HasItsPrintedPowerAndToughness(bool inResponse)
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var shift = game.Place(game.Bob, "Cloudshift", ZoneType.Hand);
        game.AddMana(game.Bob, "W");

        var pump = await Cast(game, "Feral Ferocity", bears);
        if (!inResponse) await game.ResolveAsync();
        (await game.CastAsync(game.Bob, shift, bears)).Should().BeTrue();
        await game.ResolveAsync();

        pump.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Battlefield, "Cloudshift returned it");
        Stats(bears).Should().Be((2, 2));
    }

    [Fact]
    public async Task ATargetThatGainsHexproof_IsRecheckedWithoutChangingZones()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var defense = game.Place(game.Bob, "Blossoming Defense", ZoneType.Hand);
        game.AddMana(game.Bob, "G");

        await Cast(game, "Dark Deed", bears);
        (await game.CastAsync(game.Bob, defense, bears)).Should().BeTrue();
        await game.ResolveAsync();

        (bears.Zone, Stats(bears)).Should().Be((ZoneType.Battlefield, (4, 4)),
            "hexproof makes the target illegal for Dark Deed (CR 608.2b, 702.11b)");
    }

    // CR 608.2b: "target creature" does not ask whose it is.
    [Fact]
    public async Task ATargetThatChangesController_IsStillChanged()
    {
        using var game = new TestGame(carol: new());
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");

        await Cast(game, "Feral Ferocity", bears);
        bears.ChangeController(game.Carol);
        await game.ResolveAsync();

        bears.Controller.Should().BeSameAs(game.Carol);
        Stats(bears).Should().Be((6, 6));
    }

    // CR 800.4a: the departed player's creature or spell leaves. A change already made to another player's creature lasts.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConcessionBeforeResolution_LeavesNoChange(bool targetsControllerLeaves)
    {
        using var game = new TestGame(carol: new());
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var pump = await Cast(game, "Feral Ferocity", bears);

        _ = game.Game.ConcedeWhenNextChecked(targetsControllerLeaves ? game.Bob : game.Alice);
        await game.ResolveAsync();

        game.Services.Stack.GetAll().Should().BeEmpty();
        if (targetsControllerLeaves)
        {
            bears.Zone.Should().NotBe(ZoneType.Battlefield);
            pump.Zone.Should().Be(ZoneType.Graveyard, "its only target is gone (CR 608.2b)");
        }
        else
        {
            (bears.Zone, Stats(bears)).Should().Be((ZoneType.Battlefield, (2, 2)));
        }
    }

    [Fact]
    public async Task AChangeAlreadyMade_OutlastsTheCastersConcession()
    {
        using var game = new TestGame(carol: new());
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await Cast(game, "Feral Ferocity", bears);
        await game.ResolveAsync();

        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();

        Stats(bears).Should().Be((6, 6), "the effect gave nobody control of anything (CR 800.4a, 611.2a)");
    }

    // CR 707.10c, and a fork of a fork: each game resolves the spell and its retargeted copy for itself.
    [Fact]
    public async Task ASpellAndItsCopy_ResolveIndependentlyInTwoForks()
    {
        using var live = new TestGame();
        var bears = (Permanent)live.Place(live.Bob, "Grizzly Bears");
        var wurm = (Permanent)live.Place(live.Bob, "Scaled Wurm");
        await Cast(live, "Shrink", bears);
        live.Script(live.Bob).QueueTargets([wurm]);
        await SpellCopier.PushCopyOfTopSpellAsync(live.Services.Stack, live.Services.Stack.Top!,
            AgentDecisions.Of(live.Script(live.Bob)), live.Context(live.Bob), live.Bob);

        SandboxGame Fork(IReadOnlyList<Majik.Core.Players.Player> players, Majik.Core.Stack.Stack stack, Majik.Core.Game.TurnState turn) =>
            SandboxGame.From(players, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
                stack, turn, EmbeddedCardRepository.Shared);

        var fork = Fork(live.Players, live.Services.Stack, live.Services.TurnState);
        fork.State.IsComplete.Should().BeTrue("the spell and its copy are rebuilt from their definition");
        var nested = Fork(fork.Game.Players, fork.State.Stack!, fork.Game.Services.TurnState);
        nested.State.IsComplete.Should().BeTrue();
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();

        Permanent In(SandboxGame game, Permanent original) => (Permanent)game.State.CardMap[original.InstanceId];
        var forkBears = In(fork, bears);
        var nestedBears = (Permanent)nested.State.CardMap[forkBears.InstanceId];
        var nestedWurm = (Permanent)nested.State.CardMap[In(fork, wurm).InstanceId];
        (Stats(nestedBears), Stats(nestedWurm)).Should().Be(((-3, 2), (2, 6)));
        (Stats(forkBears), Stats(In(fork, wurm))).Should().Be(((2, 2), (7, 6)), "the fork it was forked from is untouched");
        fork.State.Stack!.GetAll().OfType<StackSpell>().Should().HaveCount(2);
        (Stats(bears), Stats(wurm)).Should().Be(((2, 2), (7, 6)));
        live.Services.Stack.GetAll().Should().HaveCount(2);

        await live.ResolveAsync();

        (Stats(bears), Stats(wurm)).Should().Be(((-3, 2), (2, 6)));
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Hand: ["Dark Deed"], Battlefield: ["Swamp", "Swamp"]),
        new Seat(Battlefield: ["Serra Angel", "Scaled Wurm"])).Facade;

    private static Permanent Angel(GameFacade game) =>
        (Permanent)game.Bob.Zones.Battlefield.GetCards().Single(c => c.Name == "Serra Angel");

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    [Fact]
    public async Task SavingAtTheTargetPrompt_ResumesExactlyOnce()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var spell = live.Alice.Zones.Hand.GetCards().Single();
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));

        PromptDto prompt;
        while (true)
        {
            prompt = await Next(prompts);
            if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) break;
            GameCommand command = prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell)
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
        while (!restored.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        restored.PlayerId.Should().Be(prompt.PlayerId);
        (restored.Candidates ?? []).Select(c => c.InstanceId).Should()
            .BeEquivalentTo((prompt.Candidates ?? []).Select(c => c.InstanceId));

        foreach (var (game, queue) in new[] { (live, prompts), (replay, replayPrompts) })
        {
            var angel = Angel(game);
            await game.SubmitAsync(new ChooseTargetsCommand([angel.InstanceId]) { PlayerId = game.Alice.Id }).WaitAsync(HangGuard.Bound);
            for (var step = 0; angel.Zone == ZoneType.Battlefield && step < 20; step++)
            {
                var next = await Next(queue);
                GameCommand command = next.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                    ? new ChooseManaCommand([])
                    : SnapshotReplayTests.NextCommand(game, next);
                await game.SubmitAsync(command with { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
            }
            angel.Zone.Should().Be(ZoneType.Graveyard);
        }
        StateFingerprint.Of(live.Game.Players, live.Game.Services.Stack, live.Game.Services.Triggers.PendingCount, includeStackIdentity: true)
            .Should().Be(StateFingerprint.Of(replay.Game.Players, replay.Game.Services.Stack,
                replay.Game.Services.Triggers.PendingCount, includeStackIdentity: true));
    }

    // One chosen target among a hundred: every creature is offered and only the chosen one changes (CR 115.1, 611.2c).
    [Fact]
    public async Task AHundredCreatures_AreOffered_AndOnlyTheChosenOneChanges()
    {
        using var game = new TestGame();
        var creatures = Enumerable.Range(0, 100).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToList();
        var card = SpellLines.InHandWithItsMana(game, EmbeddedCardRepository.Shared.GetByName("Qilin's Blessing")!);

        var offered = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, card, creatures[57]));
        offered.Should().HaveCount(100);
        await game.ResolveAsync();

        creatures.Where(c => Stats(c) != (2, 2)).Should().ContainSingle().Which.Should().BeSameAs(creatures[57]);
    }
}
