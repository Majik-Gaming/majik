using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class SublimeArchangelInAGameTests
{
    private const string Angel = "Sublime Archangel";
    private const string Bears = "Grizzly Bears";

    [Fact]
    [Validates(Angel, 1)]
    [Validates(Angel, 2)]
    public async Task ArchangelFliesAndItsOwnExaltedFiresOnce()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Angel]), new Seat(Battlefield: [Bears, "Storm Crow"]));
        using var facade = table.Facade;
        var angel = Find(table, table.Alice, Angel);
        var ground = Find(table, table.Bob, Bears);
        var flyer = Find(table, table.Bob, "Storm Crow");
        var firings = ExaltedFirings(facade);
        table.Attack.Add(angel.InstanceId);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal([(angel, table.Alice)], firings);
        Assert.Equal(15, table.Bob.LifeTotal);
        var blockers = Assert.Single(table.Prompts, p => p.PlayerId == table.Bob.Id
            && p.ExpectedKinds.Contains(nameof(DeclareBlockersCommand))).BlockOptions!;
        Assert.DoesNotContain(blockers, b => b.BlockerId == ground.InstanceId && b.AttackerIds.Contains(angel.InstanceId));
        Assert.Contains(blockers, b => b.BlockerId == flyer.InstanceId && b.AttackerIds.Contains(angel.InstanceId));
    }

    [Fact]
    [Validates(Angel, 3)]
    public async Task OneAttackerGetsBothExaltedBonuses()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Angel, Bears]), new Seat(Battlefield: [Bears]));
        using var facade = table.Facade;
        var angel = Find(table, table.Alice, Angel);
        var bears = Find(table, table.Alice, Bears);
        var firings = ExaltedFirings(facade);
        table.Attack.Add(bears.InstanceId);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(16, table.Bob.LifeTotal);
        Assert.Equal(2, firings.Count);
        Assert.Contains((angel, table.Alice), firings);
        Assert.Contains((bears, table.Alice), firings);
        Assert.Equal(2, Assert.IsType<Creature>(bears).Power);
    }

    [Fact]
    public async Task BothArchangelsGrantExaltedWhenOneIsACopy()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Angel, Bears, "Memnite"]), new Seat());
        using var facade = table.Facade;
        var angel = Find(table, table.Alice, Angel);
        var copy = Find(table, table.Alice, Bears);
        var memnite = Find(table, table.Alice, "Memnite");
        var firings = ExaltedFirings(facade);
        CopyEffects.RegisterCopy(facade.Game.Services.Effects, copy, angel);
        table.Attack.Add(memnite.InstanceId);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(Angel, copy.GetEffectiveName());
        Assert.Equal(6, firings.Count);
        foreach (var bearer in new[] { angel, copy, memnite })
            Assert.Equal(2, firings.Count(f => f == (bearer, table.Alice)));
        Assert.Equal(13, table.Bob.LifeTotal);
    }

    [Fact]
    public async Task OpponentsCreatureGetsNoExaltedOnTheirTurn()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Angel]), new Seat(Battlefield: [Bears]));
        using var facade = table.Facade;
        var bears = Find(table, table.Bob, Bears);
        var firings = ExaltedFirings(facade);
        table.BobAttacks.Add((bears.InstanceId, () => table.Alice.Id));

        await table.RunAsync(_ => null, maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.Empty(firings);
        Assert.Equal(18, table.Alice.LifeTotal);
    }

    [Fact]
    public async Task TwoAttackersProduceNoExaltedTriggers()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Angel, Bears]), new Seat());
        using var facade = table.Facade;
        var firings = ExaltedFirings(facade);
        table.Attack.AddRange([Find(table, table.Alice, Angel).InstanceId, Find(table, table.Alice, Bears).InstanceId]);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Empty(firings);
        Assert.Equal(14, table.Bob.LifeTotal);
    }

    [Fact]
    public async Task StolenCreatureRetainsItsQueuedBonusWhenTheArchangelLeaves()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Angel]), new Seat(Battlefield: [Bears]), new Seat());
        using var facade = table.Facade;
        var angel = Find(table, table.Alice, Angel);
        var bears = Find(table, table.Bob, Bears);
        var firings = ExaltedFirings(facade);
        facade.Game.Services.Effects.Register(ControlEffects.Gain(bears, table.Alice));
        table.AttackAnswer = p => p.PlayerId == table.Alice.Id
            ? new DeclareAttackersCommand([new AttackerDeclarationDto(bears.InstanceId, table.Carol.Id)])
            : null;
        var removed = false;

        await table.RunAsync(_ =>
        {
            if (removed || firings.Count == 0 || table.StackCount == 0) return null;
            removed = true;
            facade.Zones.MoveCardTo(angel, ZoneType.Graveyard);
            return null;
        }, maxTurns: 4);

        Assert.Empty(table.Problems);
        Assert.True(removed);
        Assert.Same(table.Bob, bears.Owner);
        Assert.Equal(2, firings.Count);
        Assert.Contains((angel, table.Alice), firings);
        Assert.Contains((bears, table.Alice), firings);
        Assert.Equal(14, table.Carol.LifeTotal);
    }

    private static Permanent Find(LiveTable table, Player player, string name) =>
        (Permanent)table.In(player, ZoneType.Battlefield, name);

    private static List<(Permanent Source, Player Controller)> ExaltedFirings(GameFacade facade)
    {
        var firings = new List<(Permanent, Player)>();
        facade.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility { KeywordName: "Exalted" })
                firings.Add(((Permanent)e.Ability.Source, e.Ability.Controller));
        });
        return firings;
    }
}
