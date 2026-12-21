using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.PrintedOffspringInAGameTests;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed partial class GeneratedOffspringCardsInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates(Bandit, 0)]
    [Validates(Bandit, 3)]
    public async Task BanditAndItsOffspringDealSeparateFirstStrikeHits(bool pay)
    {
        using var game = new TestGame(new(Deck: [Bandit, .. ScenarioKit.Library]));
        var parent = Assert.IsAssignableFrom<Permanent>(game.Alice.Zones.Library.GetCards().Single(card => card.Name == Bandit));
        game.Services.Zones.MoveCard(parent, ZoneType.Library, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "RRRR");
        var prices = CastOptions.Candidates(game.Alice, game.Context()).Where(option => option.Card == parent);
        Assert.Equal(["{2}{R}", "{3}{R}"], prices.Select(option => CastOptions.Braces(option.ManaCost)));
        AssertBandit(parent, size: 2);

        await Cast(game, game.Alice, parent, pay);
        Assert.Equal(pay ? 0 : 1, game.Alice.ManaPool.Units.Count());
        await Enter(game);
        Assert.Equal(pay ? 1 : 0, game.Services.Triggers.PendingCount);
        Assert.Empty(Children(game.Alice, Bandit));
        await game.ResolveAsync();

        var attackers = new List<Permanent> { parent };
        if (pay)
        {
            var child = Assert.Single(Children(game.Alice, Bandit));
            AssertBandit(child, size: 1);
            Assert.False(child.WasOffspringPaid);
            attackers.Add(child);
        }
        Assert.All(attackers, card => card.ClearSummoningSickness());
        game.Script(game.Alice).QueueAttackers(new CombatPlan([.. attackers.Select(card => new AttackerDeclaration(card, game.Bob))]));
        var hits = game.Record<CombatDamageDealtEvent>();
        var moves = game.Record<CardMovedEvent>();
        SandboxGame? fork = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            Assert.Empty(Children(game.Alice, PredefinedToken.Treasure.TokenName));
            var stack = game.Services.Stack.TargetableEntries().OfType<Majik.Core.Stack.StackEntry>().Select(entry => entry.Object)
                .OfType<TriggeredAbility>().ToArray();
            Assert.Equal(attackers.Count, stack.Length);
            foreach (var card in attackers)
            {
                var receipt = Assert.Single(stack, trigger => trigger.SourceObject == card.Ref);
                Assert.Equal(card.GetEffectivePower(), receipt.TriggeringAmount);
                Assert.Same(game.Alice, receipt.Controller);
            }
            fork = Fork(game);
            Assert.Equal(stack.Select(trigger => (trigger.SourceObject, trigger.TriggeringAmount)),
                fork.Game.Services.Stack.TargetableEntries().OfType<Majik.Core.Stack.StackEntry>()
                    .Select(entry => entry.Object).OfType<TriggeredAbility>()
                    .Select(trigger => (trigger.SourceObject, trigger.TriggeringAmount)));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(attackers.Select(card => card.GetEffectivePower()).Order(), hits.Select(hit => hit.Amount).Order());
        Assert.All(hits, hit => Assert.True(hit.IsFirstStrike));
        Assert.Equal(pay ? 17 : 18, game.Bob.LifeTotal);
        var creations = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.Card.Name == PredefinedToken.Treasure.TokenName)
            .GroupBy(move => (object?)move.Simultaneous ?? move).Select(batch => batch.Count());
        Assert.Equal(pay ? [1, 2] : new[] { 2 }, creations.Order());
        var treasures = Children(game.Alice, PredefinedToken.Treasure.TokenName);
        Assert.Equal(pay ? 3 : 2, treasures.Length);
        Assert.All(treasures, token => Assert.True(token.IsTapped));
        var branched = Assert.IsType<SandboxGame>(fork);
        await Resolve(branched);
        var copiedTreasures = Children(branched.Game.Players[0], PredefinedToken.Treasure.TokenName);
        Assert.Equal(treasures.Length, copiedTreasures.Length);
        Assert.All(copiedTreasures, token => Assert.True(token.IsTapped));
    }

    [Theory]
    [InlineData("unblocked", 1)]
    [InlineData("blocked", 0)]
    [InlineData("prevented", 0)]
    public async Task EachBanditKeepsItsReceiptWhenAttackingSeparateDefenders(string childCombat, int childDamage)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new());
        var parent = (Permanent)game.Place(game.Alice, Bandit, ZoneType.Hand);
        game.AddMana(game.Alice, "RRRR");
        await Cast(game, game.Alice, parent, pay: true);
        await game.ResolveAsync();
        var child = Assert.Single(Children(game.Alice, Bandit));
        if (childCombat == "blocked")
        {
            var blocker = (Permanent)game.Place(game.Carol, "Grizzly Bears");
            game.Script(game.Carol).QueueBlockers(new BlockPlan([new(blocker, child)]));
        }
        if (childCombat == "prevented")
            game.Services.Replacements.Register(new PreventNextDamageFromChosenSourceShield(game.Carol));

        parent.ClearSummoningSickness();
        child.ClearSummoningSickness();
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(parent, 1, 0));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(parent, game.Bob), new(child, game.Carol)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var receipts = game.Services.Stack.TargetableEntries().OfType<Majik.Core.Stack.StackEntry>()
                .Select(entry => entry.Object).OfType<TriggeredAbility>().ToArray();
            Assert.Equal(1 + childDamage, receipts.Length);
            Assert.Contains(receipts, receipt => receipt.SourceObject == parent.Ref
                && receipt.TriggeringPlayer == game.Bob && receipt.TriggeringAmount == 3);
            if (childDamage != 0)
                Assert.Contains(receipts, receipt => receipt.SourceObject == child.Ref
                    && receipt.TriggeringPlayer == game.Carol && receipt.TriggeringAmount == childDamage);
            game.Leave(parent, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(20 - childDamage, game.Carol.LifeTotal);
        var treasures = Children(game.Alice, PredefinedToken.Treasure.TokenName);
        Assert.Equal(3 + childDamage, treasures.Length);
        Assert.All(treasures, token => Assert.True(token.IsTapped));
    }

    [Theory]
    [InlineData("Intrepid Rabbit", "WWWW", "{2}{W}", CardSubtype.Rabbit, CardSubtype.Soldier, 3, ManaColor.White)]
    [InlineData("Finch Formation", "UUUUUU", "{2}{U}", CardSubtype.Bird, CardSubtype.Scout, 2, ManaColor.Blue)]
    [Validates("Intrepid Rabbit", 0)]
    [Validates("Finch Formation", 0)]
    public async Task TwoEntrantsChooseTwoSeparateTargets(string name, string mana, string price,
        CardSubtype first, CardSubtype second, int power, ManaColor color)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        AssertPrinted(source, name, price, (power, 2), color, first, second);
        var targets = new[] { (Permanent)game.Place(game.Alice, "Grizzly Bears"), (Permanent)game.Place(game.Alice, "Hill Giant") };
        var opponent = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var next = 0;
        game.Script(game.Alice).OtherTargets = request =>
        {
            var target = targets[next++];
            Assert.Contains(target, request.LegalCandidates);
            Assert.DoesNotContain(opponent, request.LegalCandidates);
            return [target];
        };

        game.AddMana(game.Alice, mana);
        await Cast(game, game.Alice, source, pay: true);
        await game.ResolveAsync();

        var child = Assert.Single(Children(game.Alice, name));
        Assert.False(child.WasOffspringPaid);
        AssertPrinted(child, name, price, (1, 1), color, first, second);
        if (name == "Intrepid Rabbit")
        {
            Assert.Equal((3, 3), Stats(targets[0]));
            Assert.Equal((4, 4), Stats(targets[1]));
        }
        else
        {
            Assert.True(source.HasEffectiveKeyword("Flying"));
            Assert.True(child.HasEffectiveKeyword("Flying"));
            Assert.All(targets, target => Assert.True(target.HasEffectiveKeyword("Flying")));
        }
    }

    [Fact]
    [Validates("Rust-Shield Rampager", 0)]
    public async Task BothRampagersRejectPowerTwoBlockersButCanBeBlockedByPowerThree()
    {
        const string name = "Rust-Shield Rampager";
        using var game = new TestGame();
        var parent = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        AssertPrinted(parent, name, "{3}{G}", (4, 4), ManaColor.Green, CardSubtype.Raccoon, CardSubtype.Warrior);
        game.AddMana(game.Alice, "GGGGGG");
        await Cast(game, game.Alice, parent, pay: true);
        await game.ResolveAsync();
        var child = Assert.Single(Children(game.Alice, name));
        AssertPrinted(child, name, "{3}{G}", (1, 1), ManaColor.Green, CardSubtype.Raccoon, CardSubtype.Warrior);
        var two = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var three = (Permanent)game.Place(game.Bob, "Hill Giant");
        foreach (var attacker in new[] { parent, child })
        {
            Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, two));
            Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, three));
        }
    }

    private static void AssertBandit(Permanent card, int size)
    {
        AssertPrinted(card, Bandit, "{2}{R}", (size, size), ManaColor.Red, CardSubtype.Raccoon, CardSubtype.Rogue);
        Assert.True(card.HasEffectiveKeyword("First strike"));
        Assert.True(card.HasEffectiveKeyword("Offspring"));
    }

    private static void AssertPrinted(Permanent card, string name, string price, (int, int) stats,
        ManaColor color, CardSubtype first, CardSubtype second)
    {
        Assert.Equal(name, card.Name);
        Assert.Equal(price, card.ManaCost);
        Assert.Equal(ManaCost.Parse(price).TotalValue, SpellManaValue.Of(card));
        Assert.Equal(CardType.Creature, Assert.Single(card.CardTypes));
        Assert.Equal(new[] { first, second }.Order(), card.GetEffectiveSubtypes().Order());
        Assert.Equal(color, Assert.Single(CardColors.GetColors(card)));
        Assert.Equal(stats, Stats(card));
    }
}
