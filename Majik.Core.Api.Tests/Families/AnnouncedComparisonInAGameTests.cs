using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AnnouncedComparisonInAGameTests
{
    // CR 601.2b–c: X must leave a legal creature to name and a total the caster can pay.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DisembowelCanOnlyBeginWithAPayableTarget(int seats)
    {
        using var game = NewGame(seats);
        var victim = game.Place(game.Bob, DefinitionBuild.Build(
            CardDefinition.Creature("Four mana creature", "{3}{G}", 2, 3).Build(), game.Bob));
        var spell = game.Place(game.Alice, "Disembowel", ZoneType.Hand);
        game.AddMana(game.Alice, "3B");

        var legal = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
        Assert.DoesNotContain(spell.InstanceId, legal.CastableCardIds);

        var small = game.Place(game.Bob, "Llanowar Elves");
        game.AddMana(game.Alice, "2");
        var payable = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
        Assert.Contains(spell.InstanceId, payable.CastableCardIds);
        game.Script(game.Alice).QueueX(4);
        Assert.True(await game.CastAsync(game.Alice, spell, victim), string.Join("; ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.Equal(ZoneType.Battlefield, small.Zone);
        Assert.Equal(1, game.Alice.ManaPool.Total);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KillingGlareUsesPowerInsteadOfToughness(int seats)
    {
        using var game = NewGame(seats);
        var legal = game.Place(game.Bob, DefinitionBuild.Build(
            CardDefinition.Creature("Low power", "{2}{G}", 2, 3).Build(), game.Bob));
        var illegal = game.Place(game.Bob, DefinitionBuild.Build(
            CardDefinition.Creature("Low toughness", "{2}{G}", 3, 2).Build(), game.Bob));
        var spell = game.Place(game.Alice, "Killing Glare", ZoneType.Hand);
        game.AddMana(game.Alice, "2B");
        game.Script(game.Alice).QueueX(2);
        Assert.True(await game.CastAsync(game.Alice, spell, legal));
        Assert.Same(legal, Assert.Single(game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, legal.Zone);
        Assert.Equal(ZoneType.Battlefield, illegal.Zone);
    }

    [Fact]
    public async Task NumberPromptRejectsAGapBeforeAskingForTargets()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Disembowel"], Battlefield: ["Swamp", "Swamp", "Swamp", "Swamp", "Swamp", "Swamp"]),
            new Seat(Battlefield: ["Llanowar Elves", "Giant Spider"]), new Seat(), new Seat());
        using var game = table.Facade;
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var watching = game.SubscribePrompts(prompt => queue.Writer.TryWrite(prompt));
        var card = table.In(table.Alice, ZoneType.Hand, "Disembowel");
        var victim = table.In(table.Bob, ZoneType.Battlefield, "Giant Spider");
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1);
        var prompt = await Next();
        while (prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) != true)
            prompt = await Answer(prompt, SnapshotReplayTests.NextCommand(game, prompt));
        var ask = await Answer(prompt, LiveTable.Cast(card));
        Assert.Contains(nameof(ChooseXCommand), ask.ExpectedKinds);
        Assert.Equal(1, ask.MinX);
        Assert.Equal(4, ask.MaxX);
        Assert.Equal("Choose X (1, 4)", ask.Label);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            game.SubmitAsync(new ChooseXCommand(2) { PlayerId = ask.PlayerId }).WaitAsync(HangGuard.Bound));
        Assert.Contains("that amount is not payable", refused.Message);
        var targets = await Answer(ask, new ChooseXCommand(4));
        Assert.Contains(nameof(ChooseTargetsCommand), targets.ExpectedKinds);
        Assert.Equal(victim.InstanceId, Assert.Single(targets.Candidates!).InstanceId);
        prompt = await Answer(targets, new ChooseTargetsCommand([victim.InstanceId]));
        if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) prompt = await Answer(prompt, new ChooseManaCommand([]));
        while (victim.Zone == ZoneType.Battlefield)
            prompt = await Answer(prompt, SnapshotReplayTests.NextCommand(game, prompt));
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.Equal(ZoneType.Battlefield, table.In(table.Bob, ZoneType.Battlefield, "Llanowar Elves").Zone);

        Task<PromptDto> Next() => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        async Task<PromptDto> Answer(PromptDto current, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next();
        }
    }

    // CR 107.3a: the two {X} in this cost both use the same value.
    [Theory]
    [InlineData(2, 0, 1)]
    [InlineData(2, 1, 3)]
    [InlineData(2, 2, 5)]
    [InlineData(4, 0, 1)]
    [InlineData(4, 1, 3)]
    [InlineData(4, 2, 5)]
    public async Task GorillaShamanPaysForBothSymbols(int seats, int x, int mana)
    {
        using var game = NewGame(seats);
        var shaman = (Permanent)game.Place(game.Alice, "Gorilla Shaman");
        var artifacts = new[] { "Seat of the Synod", "Sol Ring", "Howling Mine" }
            .Select(name => game.Place(game.Bob, name)).ToArray();
        var creature = game.Place(game.Bob, "Ornithopter");
        var ability = Assert.Single(shaman.Abilities.OfType<ActivatedAbility>());
        game.AddMana(game.Alice, mana.ToString());
        game.Script(game.Alice).QueueX(x);

        Assert.True(await game.ActivateAsync(game.Alice, ability, artifacts[x]));
        Assert.DoesNotContain(creature, game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates);
        Assert.Equal(0, game.Alice.ManaPool.Total);
        await game.ResolveAsync();
        for (var i = 0; i < artifacts.Length; i++)
            Assert.Equal(i == x ? ZoneType.Graveyard : ZoneType.Battlefield, artifacts[i].Zone);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HearthKamiChoosesAnAffordableArtifactBeforeItIsSacrificed(int seats)
    {
        using var game = NewGame(seats);
        var kami = (Permanent)game.Place(game.Alice, "Hearth Kami");
        var cheap = game.Place(game.Bob, "Sol Ring");
        var expensive = game.Place(game.Bob, "Jayemdae Tome");
        var ability = Assert.Single(kami.Abilities.OfType<ActivatedAbility>());
        game.AddMana(game.Alice, "4");
        game.Script(game.Alice).QueueX(2);
        game.Script(game.Alice).QueueX(4);

        Assert.True(await game.ActivateAsync(game.Alice, ability, expensive));
        Assert.Equal(ZoneType.Graveyard, kami.Zone);
        var candidates = game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates;
        Assert.Same(expensive, Assert.Single(candidates));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, expensive.Zone);
        Assert.Equal(ZoneType.Battlefield, cheap.Zone);
    }

    // CR 608.2b: power is checked again at resolution, with the same announced X.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task MinamoSightbenderMeasuresCurrentPower(int seats, bool pump)
    {
        using var game = NewGame(seats);
        var mage = (Permanent)game.Place(game.Alice, "Minamo Sightbender");
        mage.ClearSummoningSickness();
        var runner = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Runner", "{2}{G}", 3, 2), game.Alice));
        var ability = Assert.Single(mage.Abilities.OfType<ActivatedAbility>());
        game.AddMana(game.Alice, "2");
        game.Script(game.Alice).QueueX(2);
        Assert.True(await game.ActivateAsync(game.Alice, ability, mage));
        Assert.DoesNotContain(runner, game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates);
        await game.ResolveAsync();

        mage.Untap();
        game.AddMana(game.Alice, "3");
        game.Script(game.Alice).QueueX(3);
        Assert.True(await game.ActivateAsync(game.Alice, ability, runner));
        if (pump) game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(runner, 1, 0));
        await game.ResolveAsync();
        Assert.Equal(!pump, game.Services.Effects.HasRestriction(runner, CombatRestriction.CannotBeBlocked));
    }

    [Theory]
    [InlineData(2, false, 1073, true)]
    [InlineData(2, true, 6012, false)]
    [InlineData(4, true, 6082, true)]
    [InlineData(4, false, 6022, true)]
    [InlineData(4, true, 7021, false)]
    public async Task BotsUseTheCheapestWorthwhileComparison(int seats, bool shipped, int seed, bool enemyTarget)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        using var game = new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null,
            seed: seed, playersGame: true);
        var caster = game.Alice;
        game.SetAgent(caster, shipped
            ? new BotPlayerAgent(caster, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        game.SetTurn(game.Bob, StepStateType.End);
        var card = game.Place(caster, "Disembowel", ZoneType.Hand);
        var own = game.Place(caster, "Llanowar Elves");
        var closest = game.Place(enemyTarget ? game.Bob : caster, "Wall of Wood");
        var expensive = game.Place(game.Bob, "Giant Spider");
        game.AddMana(caster, enemyTarget ? "4B" : "2B");
        var casts = game.Record<SpellCastEvent>();
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Equal(ZoneType.Battlefield, expensive.Zone);
        Assert.Equal(enemyTarget ? ZoneType.Graveyard : ZoneType.Battlefield, closest.Zone);
        if (enemyTarget)
            Assert.Equal(2, Assert.IsAssignableFrom<Spells.Spell>(
                Assert.Single(casts, cast => cast.Spell.Card == card).Spell).TotalManaSpentThisCast);
        else
            Assert.DoesNotContain(casts, cast => cast.Spell.Card == card);
    }

    private static TestGame NewGame(int seats)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray());
        return new TestGame(deck, deck, seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
    }
}
