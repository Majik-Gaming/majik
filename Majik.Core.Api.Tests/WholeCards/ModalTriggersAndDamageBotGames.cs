using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

[Trait("NotAGuard", "plays the release cohort in seeded bot games")]
public sealed class ModalTriggersAndDamageBotGames
{
    private const string Cohort = "Majik.Core.Api.Tests/Definitions/released-cards/modal-triggers-and-damage.txt";
    private const string FollowUp = "Majik.Core.Api.Tests/Definitions/released-cards/raid-and-attack-triggers.txt";
    private static readonly string[] Basics = ["Plains", "Island", "Swamp", "Mountain", "Forest"];

    internal static IEnumerable<string> Names => Ratchet.Rows(Ratchet.Working.Read(Cohort)).Select(row => row[0]);

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothAgentsFinishSeededGamesWithRepeatedCopies(bool desktopFirst, int seats)
    {
        var names = Names.Concat(Ratchet.Rows(Ratchet.Working.Read(FollowUp)).Select(row => row[0])).ToArray();
        Assert.NotEmpty(names);
        foreach (var name in names)
        {
            var card = EmbeddedCardRepository.Shared.GetByName(name)!;
            Assert.True(CardImplementation.IsPlayable(card, out var refusal), $"{name}: {refusal}");
            await Play(name, desktopFirst, seats);
        }
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task ACreatureWithRaidWaitsUntilAfterAnAvailableAttack(bool desktop, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var spy = game.Place(you, "Storm Fleet Spy", ZoneType.Hand);
        game.Place(you, "Hill Giant");
        for (var i = 0; i < 4; i++) game.Place(you, "Island");
        game.SetAgent(you, desktop
            ? new BotPlayerAgent(you, new BotConfig("Release", RandomSeed: 7550, Strategy: "heuristic"))
            : new HeuristicBotAgent());
        var castSteps = new List<StepStateType?>();
        game.Services.EventBus.Subscribe<SpellCastEvent>(cast =>
        {
            if (cast.Spell.Card == spy) castSteps.Add(game.Game.CurrentStep);
        });
        var draws = game.Record<CardDrawnEvent>();

        await game.RunTurnAsync(you);

        Assert.Equal(StepStateType.PostCombatMain, Assert.Single(castSteps));
        Assert.Equal(2, draws.Count(draw => draw.Player == you));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void RaidTimingDoesNotAllocateWhenConsideringOtherCards(int otherCreatures)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        game.SetTurn(you);
        var card = game.Place(you, "Drossclaw", ZoneType.Hand);
        for (var index = 0; index < otherCreatures; index++) game.Place(you, "Grizzly Bears");
        var policy = new WaitForRaid();
        var question = new CastHoldQuestion(game.Context(you), you, card, alternative: null);

        Assert.False(policy.Holds(ref question));
        AllocationMeasurement.MeasureBytes(() => { _ = policy.Holds(ref question); })
            .AtMost(0, "a card without Raid skips the combat scan");
    }

    internal static async Task Play(string name, bool desktopFirst, int seats, bool includeColorless = false,
        Action<TestGame, Majik.Core.Players.Player>? arrange = null)
    {
        const int seed = 7550;
        var deck = new TestSeat(Deck: [.. Basics, .. Basics], Life: includeColorless ? 30 : 20);
        var extra = seats == 4 ? deck : null;
        using var game = new TestGame(deck, deck, extra, seed, dave: extra, playersGame: true);
        using var faults = EngineDiagnostics.Collect();
        var moves = game.Record<CardMovedEvent>();
        var casts = game.Record<SpellCastEvent>();
        var activations = game.Record<AbilityActivatedEvent>();
        var refused = new List<string>();
        game.Services.Decisions.Refused += answer => refused.Add(answer.Describe());
        for (var i = 0; i < seats; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == desktopFirst
                ? new BotPlayerAgent(player, new BotConfig("Release", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            foreach (var land in Basics.Concat(Basics).Append("Plains")) game.Place(player, land);
            if (includeColorless) game.Place(player, "Wastes");
            for (var copy = 0; copy < 3; copy++)
            {
                var card = game.Place(player, name, ZoneType.Hand);
                Assert.True(CardImplementation.IsPlayable(card, out var refusal), $"{name} at {seats} seats: {refusal}");
            }
            game.Place(player, "Grizzly Bears");
            if (i != 0) game.Place(player, "Hill Giant");
            arrange?.Invoke(game, player);
        }

        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 48).WaitAsync(HangGuard.Bound);
        Assert.True(result.Winner is not null, $"The game with {name} did not finish.");
        Assert.Equal(seats, result.Standing.Rows.Count);
        var played = casts.Any(cast => cast.Spell.Card.Name == name)
            || moves.Any(move => move.Card.Name == name
                && move.FromZone == ZoneType.Hand && move.ToZone is ZoneType.Battlefield or ZoneType.Stack)
            || activations.Any(activation => activation.Ability is ActivatedAbility
                { Definition: CyclingDef, Source: ICard source } && source.Name == name);
        Assert.True(refused.Count == 0, $"{name}: {string.Join(", ", refused)}");
        Assert.True(faults.Faults.Count == 0, $"{name}: {string.Join(", ", faults.Faults)}");
        Assert.True(played, $"Neither agent played {name}.");
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsSizeTheDevastationWithoutPayingTheirLastLife(bool desktop, int seats)
    {
        using var limit = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library, Life: 3), new TestSeat(), seed: 7550);
        var you = game.Alice;
        var spell = game.Place(you, "Terisiare's Devastation", ZoneType.Hand);
        game.Place(you, "Mind Stone");
        for (var land = 0; land < 9; land++) game.Place(you, "Swamp");
        foreach (var opponent in game.Players.Skip(1)) game.Place(opponent, "Grizzly Bears");
        game.SetAgent(you, desktop
            ? new BotPlayerAgent(you, new BotConfig("Release", RandomSeed: 7550, Strategy: "heuristic"))
            : new HeuristicBotAgent());

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.InRange(you.LifeTotal, 1, 2);
        Assert.Equal(3 - you.LifeTotal, you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Count(card => card.IsToken && card.HasSubtype(CardSubtype.Powerstone)));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task LifePaidShieldsCoverOnlyTheDamageNeededToSaveTheCreature(bool desktop, int seats)
    {
        foreach (var name in new[] { "Ethereal Champion", "Martyrs' Tomb" })
        foreach (var enoughLife in new[] { false, true })
        {
            var price = name == "Ethereal Champion" ? 1 : 2;
            var life = enoughLife ? 20 : price * 2;
            using var limit = TestGame.AtLeastSeats(seats);
            using var game = new TestGame(new TestSeat(Life: life), new TestSeat(), seed: 7550);
            var you = game.Alice;
            var bot = desktop
                ? (IPlayerAgent)new BotPlayerAgent(you, new BotConfig("Release", RandomSeed: 7550, PrioritySearchEnabled: false))
                : new HeuristicBotAgent();
            var source = (Permanent)game.Place(you, name);
            var recipient = name == "Ethereal Champion" ? source : (Permanent)game.Place(you, "Hill Giant");
            recipient.MarkDamage(recipient.GetEffectiveToughness() - 2);
            var foe = game.Players[^1];
            await ScenarioKit.Cast(game, foe, "Lightning Bolt", "R", recipient);
            game.SetAgent(you, bot);
            if (!enoughLife)
            {
                Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(you)));
                Assert.Equal(life, you.LifeTotal);
                continue;
            }

            for (var activation = 0; activation < 2; activation++)
            {
                var action = await bot.ChoosePriorityActionAsync(game.Context(you));
                Assert.IsType<PriorityAction.ActivateAbility>(action);
                Assert.True(await game.ActAsync(you, action));
            }
            Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(you)));
            await game.ResolveAsync();
            Assert.True(recipient.IsPresentOnBattlefield);
            Assert.Equal(life - 2 * price, you.LifeTotal);
        }
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task AnotherCreatureDoesNotTakeTheManaOfOneThatWaitsForTheAttack(bool desktop, int seats)
    {
        foreach (var enoughForBoth in new[] { false, true })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            var spy = game.Place(you, "Storm Fleet Spy", ZoneType.Hand);
            var bears = game.Place(you, "Grizzly Bears", ZoneType.Hand);
            game.Place(you, "Hill Giant");
            game.Place(you, "Forest");
            for (var i = 0; i < (enoughForBoth ? 4 : 2); i++) game.Place(you, "Island");
            game.SetAgent(you, desktop
                ? new BotPlayerAgent(you, new BotConfig("Release", RandomSeed: 7550, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            var casts = new List<(ICard, StepStateType?)>();
            game.Services.EventBus.Subscribe<SpellCastEvent>(cast => casts.Add((cast.Spell.Card, game.Game.CurrentStep)));

            await game.RunTurnAsync(you);

            Assert.Contains((spy, StepStateType.PostCombatMain), casts);
            Assert.Equal(enoughForBoth, casts.Contains((bears, StepStateType.PreCombatMain)));
        }
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task LifePaidShieldsLeaveEnoughLifeForTheRestOfTheAttack(bool desktop, int seats)
    {
        foreach (var name in new[] { "Ethereal Champion", "Martyrs' Tomb" })
        foreach (var attackerAtYou in new[] { "Hill Giant", "Grizzly Bears" })
        foreach (var enoughLife in new[] { false, true })
        {
            var price = name == "Ethereal Champion" ? 1 : 2;
            var damage = attackerAtYou == "Hill Giant" ? 3 : 2;
            var life = damage + price + (enoughLife ? 1 : 0);
            var deck = new TestSeat(Deck: ScenarioKit.Library);
            var extra = seats == 4 ? deck : null;
            using var game = new TestGame(deck with { Life = life }, deck, extra, 7550, dave: extra);
            var you = game.Alice;
            var foe = game.Players[^1];
            var source = (Permanent)game.Place(you, name);
            var blocker = name == "Ethereal Champion" ? source : (Permanent)game.Place(you, "Hill Giant");
            var blocked = (Permanent)game.Place(foe, "Hill Giant");
            var free = (Permanent)game.Place(foe, attackerAtYou);
            blocker.MarkDamage(blocker.GetEffectiveToughness() - 3);
            blocked.ClearSummoningSickness();
            free.ClearSummoningSickness();
            game.Script(foe).QueueAttackers(new CombatPlan([new(blocked, you), new(free, you)]));
            game.Script(you).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, blocked)]));
            game.Services.EventBus.Subscribe<BlockersDeclaredEvent>(_ => game.SetAgent(you, desktop
                ? new BotPlayerAgent(you, new BotConfig("Release", RandomSeed: 7550, Strategy: "heuristic"))
                : new HeuristicBotAgent()));

            await game.RunTurnAsync(foe).WaitAsync(HangGuard.Bound);

            Assert.False(you.HasLost, $"{name} against {attackerAtYou} at {life} life");
            Assert.Equal(enoughLife, blocker.IsPresentOnBattlefield);
            Assert.Equal(enoughLife ? 1 : price, you.LifeTotal);
        }
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheBotFindsAnEffectiveModeAmongAvailableChoices(bool desktop, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetAgent(you, desktop
            ? new BotPlayerAgent(you, new BotConfig("Release", RandomSeed: 7550, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        var anthem = game.Place(you, "Glorious Anthem");
        var before = you.LifeTotal;
        await game.EnterAsync(you, "Archive Arbiter");
        await game.ResolveAsync();
        Assert.Equal(before + 4, you.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, anthem.Zone);

        var ours = (Permanent)game.Place(you, "Hill Giant");
        var theirs = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        ours.Tap();
        theirs.Tap();
        game.Place(you, "Elven Raft-Steerer");
        await game.EnterAsync(you, "Forest");
        await game.ResolveAsync();
        Assert.False(ours.IsTapped);
        Assert.True(theirs.IsTapped);

        await game.EnterAsync(you, "Fangkeeper's Familiar");
        await game.ResolveAsync();
        Assert.Equal(before + 7, you.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, anthem.Zone);
    }
}
