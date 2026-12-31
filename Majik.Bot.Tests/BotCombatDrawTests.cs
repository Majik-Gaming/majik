using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class BotCombatDrawTests
{
    public static TheoryData<string, string, int, int, bool> Attacks()
    {
        var rows = new TheoryData<string, string, int, int, bool>();
        foreach (var (card, draw) in new[]
        {
            ("Curious Altisaur", 3), ("Research Thief", 3), ("Keeper of Fables", 1),
            ("Professor Hulk", 6), ("Starship Enterprise", 4),
        })
            foreach (var strategy in new[] { "heuristic", "mcts" })
                foreach (var seats in new[] { 2, 4 })
                    foreach (var library in new[] { 1, 2, 4, 20 })
                        rows.Add(card, strategy, seats, library, library > draw);
        return rows;
    }

    [Theory]
    [MemberData(nameof(Attacks))]
    public async Task KeepsACardForTheNextDraw(string card, string strategy, int seats, int library, bool attackIfSafe)
    {
        using var game = Seated(seats, library + 1, strategy);
        var copies = card is "Curious Altisaur" or "Research Thief" ? 3 : 1;
        for (var i = 0; i < copies; i++)
            Ready(game, card);
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        game.Alice.HasLost.Should().BeFalse();
        game.Alice.Zones.Library.Count.Should().BePositive();
        if (!attackIfSafe) attacks.Should().BeEmpty();
        else attacks.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData(2, 1, false)]
    [InlineData(4, 1, false)]
    [InlineData(2, 2, false)]
    [InlineData(4, 2, false)]
    [InlineData(2, 4, false)]
    [InlineData(4, 4, false)]
    [InlineData(2, 20, false)]
    [InlineData(4, 20, false)]
    [InlineData(2, 0, true)]
    [InlineData(4, 0, true)]
    public async Task PaysForEyeOnlyIfItCanAffordTheDraw(int seats, int library, bool maniac)
    {
        using var game = Seated(seats, library);
        game.Place(game.Alice, "Eye of Vecna");
        if (maniac) game.Place(game.Alice, "Laboratory Maniac");
        var draws = game.Record<CardDrawnEvent>();
        var steps = game.Record<StepStartedEvent>();

        await game.RunTurnAsync(game.Alice);

        game.Alice.HasLost.Should().BeFalse();
        if (maniac)
        {
            game.Players.Skip(1).Should().OnlyContain(p => p.HasLost);
            steps.Should().NotContain(step => step.StepType == StepStateType.Draw);
        }
        else draws.Should().HaveCount(library == 1 ? 1 : 2);
    }


    [Theory]
    [InlineData(2, "heuristic", 2)]
    [InlineData(4, "heuristic", 2)]
    [InlineData(2, "mcts", 2)]
    [InlineData(4, "mcts", 2)]
    [InlineData(2, "heuristic", 3)]
    [InlineData(4, "heuristic", 3)]
    public async Task CountsATriggerThatWatchesEnteringOrAttacking(int seats, string strategy, int library)
    {
        // It draws two as it attacks, and its condition watches a type both events share (CR 508.3a, 603.2).
        using var game = Seated(seats, library + 1, strategy);
        Ready(game, "All-Seeing Arbiter");
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        attacks.Should().HaveCount(library == 2 ? 0 : 1);
        game.Alice.Zones.Library.Count.Should().BePositive();
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(4, 2)]
    [InlineData(2, 6)]
    [InlineData(4, 6)]
    public async Task AttacksWhenAnotherModeNeedNotDraw(int seats, int library)
    {
        using var game = Seated(seats, library);
        Ready(game, "Elder Gargaroth");
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        attacks.Should().ContainSingle();
        game.Alice.Zones.Library.Count.Should().Be(library - 1);
        game.Alice.Zones.Battlefield.CardsView.Should().Contain(card => card.Name == "Beast Token");
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 2)]
    public async Task CountsAnAttackTriggerBeforeDamage(int seats, int library)
    {
        using var game = Seated(seats, library + 1);
        var source = CardDefinition.Artifact("Attack listener", "").WithAbility(
            new TriggeredAbilityDef(new TriggerDef.PlayerAttacks(), new EffectDef.Draw(QuantityDef.Of(1)))).Build();
        game.Place(game.Alice, (Card)DefinitionBuild.Build(source, game.Alice));
        Ready(game, "Grizzly Bears");
        Ready(game, "Grizzly Bears");
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        attacks.Should().HaveCount(library == 1 ? 0 : 2);
        game.Alice.Zones.Library.Count.Should().Be(1);
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    [InlineData(4, 2)]
    [InlineData(4, 3)]
    public async Task CountsBothStrikesOfACreatureControlledByTheBot(int seats, int library)
    {
        using var game = Seated(seats, library + 1);
        var keeper = (Permanent)game.Place(game.Bob, "Keeper of Fables");
        keeper.ChangeController(game.Alice);
        game.Services.Effects.Register(AbilityEffects.Grant(keeper, "Defender"));
        var striker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        striker.ChangeController(game.Alice);
        striker.ClearSummoningSickness();
        game.Services.Effects.Register(AbilityEffects.Grant(striker, "Double strike"));
        var attacks = game.Record<CreatureAttacksEvent>();
        var hits = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        attacks.Should().HaveCount(library == 2 ? 0 : 1);
        hits.Should().HaveCount(library == 2 ? 0 : 2);
        game.Alice.Zones.Library.Count.Should().BePositive();
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task CountsOneGroupHitPerDefendingPlayer(int seats, bool split)
    {
        using var game = Seated(seats, 2);
        game.Place(game.Alice, "Keeper of Fables");
        var first = Ready(game, "Grizzly Bears");
        var second = Ready(game, "Grizzly Bears");
        var script = game.Script(game.Alice);
        game.SetAgent(game.Alice, script);
        game.SetTurn(game.Alice);
        var plan = new CombatPlan([new(first, game.Bob), new(second, split ? game.Players[3] : game.Bob)]);
        script.QueueAttackers(Majik.Bot.Combat.LegalAttacks.Ensure(game.Context(), plan));
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        attacks.Should().HaveCount(split ? 1 : 2);
        game.Alice.Zones.Library.Count.Should().Be(1);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task CountsCombatDamageAfterDoublingOrPrevention(int seats, bool prevent)
    {
        // With twelve damage prevented there is no reason to attack, even with room to draw twelve.
        // Without prevention the bot must keep the Hulk home to avoid drawing more than seven.
        var library = prevent ? 13 : 7;
        using var game = Seated(seats, library + 1);
        Ready(game, "Professor Hulk");
        game.Place(game.Bob, "Furnace of Rath");
        if (prevent) game.Bob.Replacements!.Register(new TurnDamageShield());
        var attacks = game.Record<CreatureAttacksEvent>();
        var hits = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        attacks.Should().BeEmpty();
        hits.Should().BeEmpty();
        game.Alice.Zones.Library.Count.Should().Be(library);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CountsOnlyUnpreventedDamageForTheDraw(int seats)
    {
        // CR 615.6, 603.2. After the draw step there is room for three cards, but not six.
        using var game = Seated(seats, 5);
        Ready(game, "Professor Hulk");
        foreach (var defender in game.Players.Skip(1))
            defender.Replacements!.Register(new FiniteDamageShield(defender, 3));
        var attacks = game.Record<CreatureAttacksEvent>();
        var hits = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        attacks.Should().ContainSingle();
        hits.Should().ContainSingle().Which.Amount.Should().Be(3);
        game.Alice.Zones.Library.Count.Should().Be(1);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DoesNotSpendTheSamePreventionOnEachStrike(int seats)
    {
        using var game = Seated(seats, 9);
        var striker = Ready(game, "Professor Hulk");
        game.Services.Effects.Register(AbilityEffects.Grant(striker, "Double strike"));
        game.Bob.Replacements!.Register(new FiniteDamageShield(game.Bob, 3));
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        attacks.Should().BeEmpty();
        game.Alice.Zones.Library.Count.Should().Be(8);
    }

    [Fact]
    public async Task ABlockCanTurnLethalDamageIntoALosingDraw()
    {
        // If Bob takes six he loses before the hit can draw. If he blocks, four trample
        // damage leave him alive and the Hulk takes the last four cards (CR 702.19b).
        using var game = Seated(2, 5, opposingLife: 6);
        Ready(game, "Professor Hulk");
        game.Place(game.Bob, "Grizzly Bears");
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        attacks.Should().BeEmpty();
        game.Alice.Zones.Library.Count.Should().Be(4);
    }

    [Fact]
    public async Task TakesASafeAttackWhenTheBlockerMustSoakTrampleDamage()
    {
        using var game = Seated(2, 6);
        var hulk = Ready(game, "Professor Hulk");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(hulk, "MustBeBlockedByAllAble"));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, hulk)]));
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        attacks.Should().ContainSingle();
        game.Bob.LifeTotal.Should().Be(16);
        game.Alice.Zones.Library.Count.Should().Be(1);
    }

    [Fact]
    public async Task TakesALethalAttackBeforeItsHitCouldDraw()
    {
        using var game = Seated(2, 2, opposingLife: 6);
        Ready(game, "Professor Hulk");

        await game.RunTurnAsync(game.Alice);

        game.Bob.HasLost.Should().BeTrue();
        game.Alice.HasLost.Should().BeFalse();
    }

    [Fact]
    public async Task TakesAHitWhenItWouldLoseAtItsNextDrawAnyway()
    {
        using var game = Seated(2, 2);
        var attacker = Ready(game, "Keeper of Fables");
        game.Services.Effects.Register(AbilityEffects.Grant(attacker, "Double strike"));
        game.Place(game.Alice, "Staff of Nin");
        game.Place(game.Alice, "Phyrexian Arena");
        // Enter at main phase so the two upkeep commitments are for the next turn.
        var attacks = game.Record<CreatureAttacksEvent>();
        game.SetTurn(game.Alice);

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        attacks.Should().ContainSingle();
        game.Alice.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LetsTheHumanPayForTheLastCard(int seats)
    {
        using var game = Seated(seats, 1);
        game.Place(game.Alice, "Eye of Vecna");
        game.SetAgent(game.Alice, game.Script(game.Alice));
        game.Script(game.Alice).QueueYesNo(true);

        await game.RunTurnAsync(game.Alice);

        game.Alice.HasLost.Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PaysWhenTheDrawKillsTheRemainingOpponentFirst(int seats)
    {
        using var game = Seated(seats, 1, opposingLife: 1);
        game.Place(game.Alice, "Eye of Vecna");
        var watcher = CardDefinition.Artifact("Draw listener", "").WithAbility(
            new TriggeredAbilityDef(new TriggerDef.PlayerDraws(TriggerPlayer.You), new EffectDef.LoseLife(LifeLosers.EachOpponent, QuantityDef.Of(1)))).Build();
        game.Place(game.Alice, (Card)DefinitionBuild.Build(watcher, game.Alice));

        await game.RunTurnAsync(game.Alice);

        game.Players.Skip(1).Should().OnlyContain(p => p.HasLost);
        game.Alice.HasLost.Should().BeFalse();
    }

    private static TestGame Seated(int seats, int library, string strategy = "heuristic", int? opposingLife = null)
    {
        var opponent = new TestSeat(opposingLife, Deck: [.. Enumerable.Repeat("Forest", 20)]);
        var game = new TestGame(alice: new(Deck: [.. Enumerable.Repeat("Swamp", library)]),
            bob: opponent, carol: seats == 4 ? opponent : null, dave: seats == 4 ? opponent : null);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice,
            new BotConfig("Default", RandomSeed: 1, Strategy: strategy, MaxMctsIterations: 8)));
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Swamp");
        return game;
    }

    private static Permanent Ready(TestGame game, string card)
    {
        var source = (Permanent)game.Place(game.Alice, card);
        if (card == "Starship Enterprise") source.Counters.Add(CounterType.Charge, 16);
        source.ClearSummoningSickness();
        return source;
    }
}
