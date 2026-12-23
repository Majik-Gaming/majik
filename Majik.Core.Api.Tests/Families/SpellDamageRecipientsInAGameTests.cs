using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Spells that deal fixed or announced-X damage to a wider recipient (CR 115.1a, 115.4, 601.2b, 601.2c),
/// cast by name in real games at two, three and four seats.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class SpellDamageRecipientsInAGameTests
{
    /// <summary>The cards this slice makes playable.</summary>
    public static readonly string[] Cards =
    [
        "Sear", "Strangle", "Thundering Rebuke", "Leaf Arrow", "Pierce the Sky", "Shredding Winds", "Lava Axe",
        "Burning Fields", "Searing Flesh", "Roast", "Strafe", "Sunlance", "Flame Jet", "Inferno Jet", "Lava Spike",
        "Blaze", "Volcanic Geyser", "Heat Ray",
    ];

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheCardsArePlayable(int seats) =>
        CardPlayability.RefusedIn(Cards, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    private static async Task<(Card Card, List<DamageDealtEvent> Hits)> CastBlaze(TestGame game, int x, object target)
    {
        var card = game.Place(game.Alice, "Blaze", ZoneType.Hand);
        game.Script(game.Alice).QueueX(x);
        game.AddMana(game.Alice, $"{{{x}}}{{R}}");
        var hits = game.Record<DamageDealtEvent>();
        (await game.CastAsync(game.Alice, card, target)).Should().BeTrue();
        return (card, hits);
    }

    [Fact]
    public async Task XOfZero_ResolvesAndDealsNoDamage()
    {
        using var game = new TestGame();
        var (card, hits) = await CastBlaze(game, 0, game.Bob);

        await game.ResolveAsync();

        hits.Should().BeEmpty("0 damage is not dealt (CR 120.8)");
        game.Bob.LifeTotal.Should().Be(20);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ARedSpell_CannotTargetProtectionFromRed_WithAnyTarget()
    {
        using var game = new TestGame();
        game.Script(game.Bob).QueueYesNo(false); // Kor Firewalker asks as the red spell is cast
        var walker = (Permanent)game.Place(game.Bob, "Kor Firewalker");
        var card = game.Place(game.Alice, "Blaze", ZoneType.Hand);
        game.Script(game.Alice).QueueX(2);
        game.AddMana(game.Alice, "{2}{R}");
        game.Script(game.Alice).QueueTargets([game.Bob]);

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should().NotContain(walker,
            "a red spell cannot target a creature with protection from red (CR 702.16b)");
        game.Bob.LifeTotal.Should().Be(18);
    }

    /// <summary>A creature that no longer fits the printed restriction as the spell resolves is an illegal target, and the
    /// spell does not resolve (CR 608.2b).</summary>
    [Theory]
    [InlineData("Roast", "{1}{R}")]
    [InlineData("Strafe", "{R}")]
    [InlineData("Sunlance", "{W}")]
    public async Task ACreatureThatStopsFittingTheRestriction_TakesNoDamage(string name, string mana)
    {
        using var game = new TestGame(carol: new());
        var creature = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        var hits = game.Record<DamageDealtEvent>();
        (await game.CastAsync(game.Alice, card, creature)).Should().BeTrue();

        if (name == "Roast") creature.AddAbility(new KeywordAbility("Flying", creature, game.Carol));
        else game.Services.Effects.Register(ColorEffects.SetColors(creature, Selector.Source,
            [name == "Strafe" ? ManaColor.Red : ManaColor.White]));
        await game.ResolveAsync();

        hits.Should().BeEmpty();
        creature.Zone.Should().Be(ZoneType.Battlefield);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task ACopyWithANewTarget_KeepsX()
    {
        using var game = new TestGame(carol: new(), dave: new());
        await CastBlaze(game, 4, game.Bob);
        var reverberate = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "{R}{R}");

        (await game.CastAsync(game.Bob, reverberate, game.Services.Stack.GetAll().Single(), game.Carol)).Should().BeTrue();
        await game.ResolveAsync();

        game.Players.Select(p => p.LifeTotal).Should().Equal([20, 16, 16, 20], "a copy has the X of its original (CR 707.10)");
    }

    [Fact]
    public async Task DamageThatCannotBePrevented_IsDealtThroughAShield()
    {
        using var game = new TestGame();
        var skullcrack = game.Place(game.Alice, "Skullcrack", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{R}");
        (await game.CastAsync(game.Alice, skullcrack, game.Alice)).Should().BeTrue();
        await game.ResolveAsync();
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(2));
        var (_, hits) = await CastBlaze(game, 5, game.Bob);

        await game.ResolveAsync();

        hits.Should().ContainSingle().Which.Amount.Should().Be(5, "CR 615.12");
    }

    [Theory]
    [InlineData("Invasion of Gobakhan // Lightshield Array")]
    public async Task AnyTargetWithX_RemovesDefenseCountersFromABattle(string name)
    {
        using var game = new TestGame(carol: new());
        var battle = (Permanent)await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();
        var defense = battle.Counters.Count(CounterType.Defense);
        var (_, hits) = await CastBlaze(game, 2, battle);

        await game.ResolveAsync();

        hits.Should().ContainSingle().Which.Amount.Should().Be(2);
        battle.Counters.Count(CounterType.Defense).Should().Be(defense - 2, "CR 120.3h");
    }

    [Theory]
    [InlineData(0, 6)]
    [InlineData(1, 8)]
    public async Task ADoublingEffectAndAShield_AreOrderedByTheAffectedPlayer(int order, int taken)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Furnace of Rath");
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(2));
        game.Script(game.Carol).QueueReplacementOrder(order);
        var (card, hits) = await CastBlaze(game, 5, game.Carol);

        await game.ResolveAsync();

        game.Script(game.Carol).ReplacementOrdersAsked.Should().ContainSingle("CR 616.1");
        var hit = hits.Should().ContainSingle().Subject;
        hit.SourceCard.Should().BeSameAs(card);
        hit.Amount.Should().Be(taken, "the shield before or after the doubling (CR 616.1, 615.7)");
        game.Carol.LifeTotal.Should().Be(20 - hit.Amount);
        game.Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task AForkAndANestedFork_ResolveTheSpellWithTheSameXEach()
    {
        using var game = new TestGame(carol: new());
        var wall = (Permanent)game.Place(game.Carol, "Wall of Stone");
        await CastBlaze(game, 3, wall);

        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        var forkWall = (Permanent)fork.State.CardMap[wall.InstanceId];
        var nestedWall = (Permanent)nested.State.CardMap[wall.InstanceId];
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();
        (wall.MarkedDamage, forkWall.MarkedDamage, nestedWall.MarkedDamage).Should().Be((0, 0, 3));
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        await game.ResolveAsync();
        (wall.MarkedDamage, forkWall.MarkedDamage, nestedWall.MarkedDamage).Should().Be((3, 3, 3));

        static SandboxGame Fork(Majik.Core.Game.Game parent)
        {
            var fork = SandboxGame.From(parent.Players, new GameRandom(6421), _ => new ScriptedAgent { PlainAnswers = true },
                parent.Services.Stack, parent.Services.TurnState, EmbeddedCardRepository.Shared);
            fork.State.IsComplete.Should().BeTrue();
            return fork;
        }
    }

    [Fact]
    public async Task ASavedGame_ReplaysTheSameXDamage()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Blaze"], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain"]),
            new Seat(), new Seat());

        var table = Position();
        table.XAnswer = 3;
        using var game = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, "Blaze");
        var hits = new List<DamageDealtEvent>();
        game.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
        GameSnapshot? saved = null;
        table.Observe = prompt =>
        {
            if (card.Zone == ZoneType.Graveyard && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                saved ??= game.SaveSnapshot();
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(card)));

        table.Problems.Should().BeEmpty();
        hits.Should().ContainSingle().Which.Amount.Should().Be(3);
        var life = (table.Alice.LifeTotal, table.Bob.LifeTotal, table.Carol.LifeTotal);
        (life.Item1 + life.Item2 + life.Item3).Should().Be(57);
        saved.Should().NotBeNull();
        using var restored = await GameFacade.FromSnapshot(saved!, () => Position().Facade).WaitAsync(HangGuard.Bound);
        (restored.Alice.LifeTotal, restored.Bob.LifeTotal, restored.Seats[2].LifeTotal).Should().Be(life);
    }

    [Theory]
    [InlineData("Lava Axe", "{4}{R}", 5)]
    [InlineData("Burning Fields", "{4}{R}", 5)]
    public async Task TheBotAimsAPlayerDamageSpellAtAnOpponent(string name, string mana, int amount)
    {
        using var game = new TestGame(carol: new());
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.SetAgent(game.Alice, new HeuristicBotAgent());

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        (game.Bob.LifeTotal + game.Carol.LifeTotal).Should().Be(40 - amount);
    }
}
