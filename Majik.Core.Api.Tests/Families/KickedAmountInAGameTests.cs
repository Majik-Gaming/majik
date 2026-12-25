using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[OwnCardRows("the amounts, target kinds and paid costs of the kicked spell paragraphs")]
public sealed class KickedAmountInAGameTests
{
    // CR 608.2c, 702.33e: one instruction, one damage event from the spell.
    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    public async Task BurstLightningHitsAFourFourOnce(bool kicked, int amount)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Rumbling Baloth", ZoneType.Battlefield);
        var card = game.Place(game.Alice, "Burst Lightning", ZoneType.Hand);
        CardImplementation.RefusalOf(card).Should().BeNull();
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, kicked ? "4R" : "R");
        game.Script(game.Alice).QueueTargets([target]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AdditionalCosts: kicked ? [PrintedCastCosts.Kicker(card)!] : []))).Should().BeTrue();
        await game.ResolveAsync();

        var hit = hits.Should().ContainSingle().Which;
        hit.Amount.Should().Be(amount);
        hit.SourceCard.Should().BeSameAs(card);
        hit.TargetCard.Should().BeSameAs(target);
        target.Zone.Should().Be(kicked ? ZoneType.Graveyard : ZoneType.Battlefield);
    }

    // CR 601.2b-c, 700.2c, 702.33g: a kicked response and a modal spell keep separate choices and targets.
    [Fact]
    public async Task AKickedResponseLeavesTheChosenModeIntact()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Card Read(string name)
        {
            var generated = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
            Assert.Empty(generated.Refusals);
            return (Card)game.Place(game.Alice, DefinitionBuild.Build(generated.Card!.Definition, game.Alice), ZoneType.Hand);
        }

        var modal = Read("Rip Apart");
        var response = Read("Burst Lightning");
        var ring = game.Place(game.Bob, "Sol Ring");
        var baloth = game.Place(game.Bob, "Rumbling Baloth");
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "RW");
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueTargets([ring]);
        Assert.True(await game.CastAsync(game.Alice, modal));
        game.AddMana(game.Alice, "4R");
        game.Script(game.Alice).QueueTargets([baloth]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(response, [],
            AdditionalCosts: [PrintedCastCosts.Kicker(response)!])));
        game.Services.Stack.GetAll().Should().HaveCount(2);
        await game.ResolveAsync();

        var hit = Assert.Single(hits);
        Assert.Same(response, hit.SourceCard);
        Assert.Same(baloth, hit.TargetCard);
        Assert.Equal(4, hit.Amount);
        Assert.Equal(ZoneType.Graveyard, baloth.Zone);
        Assert.Equal(ZoneType.Graveyard, ring.Zone);
    }

    [Theory]
    [InlineData("Burst Lightning")]
    [InlineData("Roil Eruption")]
    [InlineData("Shivan Fire")]
    [InlineData("Firebending Lesson")]
    [InlineData("Cinderclasm")]
    [InlineData("Canopy Surge")]
    [InlineData("Breath of Darigaaz")]
    [InlineData("Explosive Growth")]
    [InlineData("Might of Murasa")]
    [InlineData("Colossal Growth")]
    [InlineData("Dauntless Unity")]
    [InlineData("Bold Defense")]
    [InlineData("Saproling Migration")]
    [InlineData("Rite of Replication")]
    public async Task BothAmountsAtTwoAndFourSeats(string name)
    {
        Assert.Null(CardImplementation.RefusalOf(name));
        foreach (var seats in new[] { 2, 4 })
            await new KickedSpellGame().PlayCard(name, Variant.Plain, seats);
    }

    // CR 608.2b, 800.4a: the only target or the caster leaves before resolution.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConcessionLeavesNoCopies(bool casterLeaves)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var target = game.Place(game.Bob, "Hill Giant");
        var rite = game.Place(game.Alice, "Rite of Replication", ZoneType.Hand);
        game.AddMana(game.Alice, "7UU");
        game.Script(game.Alice).QueueTargets([target]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(rite, [],
            AdditionalCosts: [PrintedCastCosts.Kicker(rite)!])));
        var leaving = game.Game.ConcedeWhenNextChecked(casterLeaves ? game.Alice : game.Bob);
        await game.ResolveAsync();
        await leaving;
        Assert.True(game.Services.Stack.IsEmpty);
        Assert.Empty(game.Alice.Zones.Battlefield.GetCards());
    }

    [Fact(Skip = "Blocked by https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=342911328")]
    public async Task LifelinkGivenToTheSpellUsesTheDamageDealt()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Burst Lightning", ZoneType.Hand);
        var before = game.Alice.LifeTotal;
        game.AddMana(game.Alice, "4R");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [],
            AdditionalCosts: [PrintedCastCosts.Kicker(spell)!])));
        spell.AddAbility(new KeywordAbility("Lifelink", spell, game.Alice));
        await game.ResolveAsync();
        Assert.Equal(before + 4, game.Alice.LifeTotal);
    }

    // CR 120.7, 615.1, 702.16e: the same red source deals the kicked amount to each unprotected recipient.
    [Fact]
    public async Task ProtectionAndPreventionSeeTheKickedSource()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var knight = game.Place(game.Bob, "Kor Firewalker");
        game.Script(game.Bob).QueueYesNo(false); // Decline the Firewalker’s life gain.
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var spell = game.Place(game.Alice, "Breath of Darigaaz", ZoneType.Hand);
        game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(wall, 1));
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "3R");
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [],
            AdditionalCosts: [PrintedCastCosts.Kicker(spell)!])));
        await game.ResolveAsync();
        Assert.DoesNotContain(hits, h => h.TargetCard == knight);
        Assert.Equal(3, Assert.Single(hits, h => h.TargetCard == wall).Amount);
        Assert.Equal(4, Assert.Single(hits, h => h.TargetPlayer == game.Bob).Amount);
        Assert.All(hits, hit => Assert.Same(spell, hit.SourceCard));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ForkAndOriginalResolveTheKickedAmountIndependently(int seats, bool copy)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var live = new TestGame();
        live.SetTurn(live.Alice);
        var wall = (Permanent)live.Place(live.Players[^1], "Wall of Stone");
        var other = (Permanent)live.Place(live.Alice, "Colossal Dreadmaw");
        var card = live.Place(live.Alice, "Burst Lightning", ZoneType.Hand);
        live.AddMana(live.Alice, "4R");
        live.Script(live.Alice).QueueTargets([wall]);
        Assert.True(await live.ActAsync(live.Alice, new PriorityAction.CastSpell(card, [],
            AdditionalCosts: [PrintedCastCosts.Kicker(card)!])));
        if (copy)
        {
            live.Script(live.Bob).QueueTargets([other]);
            await SpellCopier.PushCopyOfTopSpellAsync(live.Services.Stack, live.Services.Stack.Top!,
                AgentDecisions.Of(live.Script(live.Bob)), live.Context(live.Bob), live.Bob);
        }
        var fork = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(4, ((Permanent)fork.State.CardMap[wall.InstanceId]).MarkedDamage);
        Assert.Equal(copy ? 4 : 0, ((Permanent)fork.State.CardMap[other.InstanceId]).MarkedDamage);
        Assert.Equal(0, other.MarkedDamage);
        Assert.Equal(0, wall.MarkedDamage);
        await live.ResolveAsync();
        Assert.Equal(4, wall.MarkedDamage);
        Assert.Equal(copy ? 4 : 0, other.MarkedDamage);
    }

    [Theory]
    [InlineData("Example deals 2 damage to any target. If this spell was kicked, it deals 4 damage to that creature instead.")]
    [InlineData("Example deals 1 damage to each creature. If it was kicked, it deals 2 damage to each player instead.")]
    [InlineData("Example deals 2 damage to target creature. If this spell was kicked, it deals 4 damage.")]
    [InlineData("Example deals 5 damage to target creature. If this spell was kicked, it deals 10 damage divided as you choose among any number of targets instead.")]
    [InlineData("Target creature gets +2/+2 until end of turn. If this spell was kicked, those creatures get +4/+4 until end of turn instead.")]
    [InlineData("Create a token that's a copy of target creature. If this spell was kicked, create five of those tokens instead of one.")]
    [InlineData("Draw a card. If this spell was kicked, create five of those tokens instead.")]
    public void AShortClauseMustNameTheSameInstruction(string words)
    {
        var card = new CardEntity { Name = "Example", TypeLine = "Instant", Layout = "normal", ManaCost = "{R}",
            OracleText = "Kicker {4}\n" + words };
        Assert.Null(new InstructionSpellFamily().Read(card, PrintedLines.Of(card).Single(line => line.Number == 2)));
    }
}
