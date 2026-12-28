using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupRemovalTriggerCardsInAGameTests
{
    [Theory]
    [InlineData(typeof(SelfEntryEventGame))]
    [InlineData(typeof(SelfDeathEventGame))]
    [InlineData(typeof(SelfAttackEventGame))]
    [InlineData(typeof(YourStepEventGame))]
    [InlineData(typeof(WatchedDepartureEventGame))]
    [InlineData(typeof(SelfCyclesEventGame))]
    [InlineData(typeof(AnyAttackEventGame))]
    [InlineData(typeof(WatchedCombatDamageEventGame))]
    public async Task TheGroupRowPlaysAcrossWatchedEvents(Type eventType)
    {
        var pairs = TriggerProductGame.Candidates().Where(pair => pair.Event.GetType() == eventType
            && pair.Instruction is DestroyKindsInstructionGame && TriggerProductGame.Allowed(pair.Head, pair.Words)).ToArray();
        Assert.NotEmpty(pairs);
        foreach (var (at, then, head, words) in pairs)
        for (var half = 0; half < at.Halves; half++)
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Table(seats);
            var controller = seats == 4 && at is not SelfCyclesEventGame ? game.Bob : game.Alice;
            await TriggerProductGame.Play(game, game.Alice, controller, at, head, then, words, half: half);
        }
    }

    [Theory]
    [InlineData("if you cast it from your hand, destroy all artifacts")]
    [InlineData("exile all artifacts until another creature leaves the battlefield")]
    [InlineData("destroy all creatures. You gain 1 life for each creature destroyed this way")]
    [InlineData("destroy all artifacts and create a Treasure token")]
    [InlineData("exile all cards from your graveyard")]
    [InlineData("exile all cards from your hand")]
    public void AGroupRemovalInstructionByItselfClaimsNoAdditionalClause(string words)
    {
        var frame = TriggerProductGame.TryFrame("When this creature enters", words);
        Assert.False(frame is not null && TriggerProduct.InstructionOf(frame.Effect) is GroupRemovalRow
            && TriggeredLineFamily.ProofOf(frame) is not null);
    }

    [Fact]
    public async Task AnAnnouncedEntryValueBoundsTheGroupInsteadOfTheCardsName()
    {
        const string words = "exile each creature with mana value X or less";
        var frame = TriggerProductGame.Frame("When this creature enters", words);
        Assert.True(TriggerProductGame.Allowed(frame));
        Assert.False(TriggerProductGame.Allowed("When this creature dies", words));
        using var game = new TestGame();
        var you = game.Alice;
        var target = Put(game, game.Bob, "Grizzly Bears");
        var higher = Put(game, game.Bob, "Hill Giant");
        var source = (Card)DefinitionBuild.Build(CardDefinition.Creature("Sweep test vessel", "{X}", 1, 3)
            .WithAbility(frame).Build(), you);
        game.Place(you, source, ZoneType.Hand);
        game.AddMana(you, "2");
        game.Script(you).QueueX(2);

        Assert.True(await game.CastAsync(you, source));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, target.Zone);
        Assert.Equal(ZoneType.Battlefield, higher.Zone);
    }

    [Fact]
    public async Task AnEntryCanExileAllArtifactsUntilTheCreatureLeaves()
    {
        using var game = new TestGame();
        var rock = game.Place(game.Bob, "Sol Ring");
        var frame = TriggerProductGame.Frame("When this creature enters", "exile all artifacts until this creature leaves the battlefield");
        var source = game.Enter(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Holder", "", 3, 3).WithAbility(frame).Build(), game.Alice));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, rock.Zone);
        game.Leave(source, ZoneType.Hand);
        Assert.Equal(ZoneType.Battlefield, rock.Zone);
    }
}
