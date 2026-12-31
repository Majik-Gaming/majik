using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class DamageCInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ReleaseCohortPassesDeckAdmission(int seats)
    {
        var names = Ratchet.Rows(Ratchet.Working.Read(
            "Majik.Core.Api.Tests/Definitions/released-cards/prevent-damage-this-turn.txt")).Select(row => row[0]).ToArray();
        Assert.Empty(CardPlayability.NotPlayableIn(names, EmbeddedCardRepository.Shared, seats));
    }

    [Fact]
    public void FendOffNamesOneSourceOfCombatDamage()
    {
        const string line = "Prevent all combat damage that would be dealt by target creature this turn.";
        var card = new CardEntity { Name = "Fend Off", TypeLine = "Instant", OracleText = line + "\nCycling {2}" };
        Assert.Single(DefinitionGenerator.Readers, reader => reader.Read(card, line) is not null);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FendOffStopsOnlyTheNamedObjectThroughCleanup(int seats)
    {
        using var game = Table.New(atLeast: seats);
        var foe = game.Players[^1];
        using var scope = game.Game.EnterScope();
        var chosen = (Permanent)game.Place(foe, "Hill Giant");
        var unchosen = (Permanent)game.Place(foe, "Grizzly Bears");
        var blocker = (Permanent)game.Place(game.Alice, "Wall of Stone");
        await Cast(game, "Fend Off", "CW", chosen);
        Assert.Equal(0, DamageFunnel.Deal(blocker, 1, chosen, combat: true));
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, chosen, combat: true));
        Assert.Equal(1, DamageFunnel.Deal(blocker, 1, chosen));
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, unchosen, combat: true));
        chosen.ChangeController(game.Alice);
        Assert.Equal(0, DamageFunnel.Deal(foe, 1, chosen, combat: true));
        game.Leave(chosen, ZoneType.Exile);
        game.Place(foe, chosen, ZoneType.Battlefield);
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, chosen, combat: true));
        await Cast(game, "Fend Off", "CW", chosen);
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, chosen, combat: true));
        game.Services.Replacements.ExpireEndOfTurn();
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, chosen, combat: true));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndureFollowsCurrentControlAndProtectsNoncreaturePermanents(int seats)
    {
        using var game = Table.New(atLeast: seats);
        using var scope = game.Game.EnterScope();
        var foe = game.Players[^1];
        var dealer = (Permanent)game.Place(foe, "Hill Giant");
        var retained = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var traded = (Permanent)game.Place(game.Alice, "Centaur Courser");
        await Cast(game, "Endure", "CCCWW");
        var arrived = game.Place(game.Alice, new Planeswalker("Defending walker", "", 4));
        Assert.Equal(0, DamageFunnel.Deal(arrived, 1, dealer));
        Assert.Equal(0, DamageFunnel.Deal(retained, 1, dealer));
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, dealer));
        Assert.Equal(1, DamageFunnel.Deal(foe, 1, dealer));
        traded.ChangeController(foe);
        Assert.Equal(1, DamageFunnel.Deal(traded, 1, dealer));
        traded.ChangeController(game.Alice);
        Assert.Equal(0, DamageFunnel.Deal(traded, 1, dealer));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task VineSnareReadsPowerAtTheHit(int seats)
    {
        using var game = Table.New(atLeast: seats);
        using var scope = game.Game.EnterScope();
        var foe = game.Players[^1];
        var small = (Permanent)game.Place(foe, "Rumbling Baloth");
        var large = (Permanent)game.Place(foe, "Stampeding Rhino");
        await Cast(game, "Vine Snare", "CCG");
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, small, combat: true));
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, large, combat: true));
        CountersService.Add(large, CounterType.PlusOnePlusOne, 1, game.Services.Replacements);
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, large, combat: true));
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, small));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SoulParryKeepsOnlyTheSelectionsStillLegal(bool bothLeave)
    {
        using var game = Table.New(atLeast: 4);
        using var scope = game.Game.EnterScope();
        var foe = game.Players[^1];
        var first = (Permanent)game.Place(foe, "Hill Giant");
        var second = (Permanent)game.Place(foe, "Grizzly Bears");
        var spell = InHand(game, "Soul Parry");
        game.AddMana(game.Alice, "CW");
        game.Script(game.Alice).QueueTargets([first, second]);
        Assert.True(await game.CastAsync(game.Alice, spell));
        game.Leave(first, ZoneType.Exile);
        game.Place(foe, first, ZoneType.Battlefield);
        if (bothLeave)
        {
            game.Leave(second, ZoneType.Exile);
            game.Place(foe, second, ZoneType.Battlefield);
        }
        await game.ResolveAsync();
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, first));
        Assert.Equal(bothLeave ? 1 : 0, DamageFunnel.Deal(game.Alice, 1, second));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AChosenSourceDoesNotTargetAndCannotPreventUnpreventableDamage(int seats)
    {
        using var game = Table.New(atLeast: seats);
        using var scope = game.Game.EnterScope();
        var foe = game.Players[^1];
        var chosen = (Permanent)game.Place(foe, "Hill Giant");
        var other = (Permanent)game.Place(foe, "Grizzly Bears");
        game.Script(game.Alice).QueueFromPile(chosen);
        await Cast(game, "Pay No Heed", "W");
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, chosen));
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, chosen, combat: true));
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, other));
        game.Services.Replacements.RegisterSuppressor(new DamageCantBePreventedThisTurn());
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, chosen));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SoulParryRemembersTheSourceOfAnAbilityAfterItLeaves(int seats)
    {
        using var game = Table.New(atLeast: seats);
        using var scope = game.Game.EnterScope();
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(foe, "Prodigal Pyromancer");
        source.ClearSummoningSickness();
        await Cast(game, "Soul Parry", "CW", source);
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        Assert.True(await game.ActivateAsync(foe, ability, game.Alice));
        game.Leave(source, ZoneType.Exile);
        game.Place(foe, source);
        var life = game.Alice.LifeTotal;
        await game.ResolveAsync();
        Assert.Equal(life, game.Alice.LifeTotal);
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, source));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASpellCopyPreventsDamageFromItsOwnTarget(int seats)
    {
        using var game = Table.New(atLeast: seats);
        using var scope = game.Game.EnterScope();
        var foe = game.Players[^1];
        var first = (Permanent)game.Place(foe, "Hill Giant");
        var second = (Permanent)game.Place(foe, "Grizzly Bears");
        var original = await CannotBeCounteredGames.Cast(game, game.Alice, InHand(game, "Fend Off"), "CW", first);
        await ScenarioKit.Cast(game, foe, "Twincast", "UU", original);
        game.Script(foe).QueueTargets([second]);
        await CounterAbilityGame.ResolveTop(game);
        Assert.True(Assert.IsType<Spell>(game.Services.Stack.Top).IsCopy);

        await CounterAbilityGame.ResolveTop(game);
        Assert.Equal(1, DamageFunnel.Deal(game.Alice, 1, first, combat: true));
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, second, combat: true));

        await game.ResolveAsync();
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, first, combat: true));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SoulParryCopyKeepsOrChangesTargetsWithinTheSameRequest(int seats, bool changeFirst)
    {
        using var game = Table.New(atLeast: seats);
        using var scope = game.Game.EnterScope();
        var copier = game.Players[^1];
        var first = (Permanent)game.Place(copier, "Hill Giant");
        var second = (Permanent)game.Place(copier, "Grizzly Bears");
        var replacement = (Permanent)game.Place(copier, "Rumbling Baloth");
        game.AddMana(game.Alice, "CW");
        game.Script(game.Alice).QueueTargets([first, second]);
        Assert.True(await game.CastAsync(game.Alice, InHand(game, "Soul Parry")));

        await ScenarioKit.Cast(game, copier, "Twincast", "UU", game.Services.Stack.Top!);
        game.Script(copier).QueueTargets(changeFirst ? [replacement] : []);
        game.Script(copier).QueueTargets([]);
        await CounterAbilityGame.ResolveTop(game);
        Assert.True(Assert.IsType<Spell>(game.Services.Stack.Top).IsCopy);
        await CounterAbilityGame.ResolveTop(game);

        Assert.Equal(changeFirst ? 1 : 0, DamageFunnel.Deal(game.Alice, 1, first));
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, second));
        Assert.Equal(changeFirst ? 0 : 1, DamageFunnel.Deal(game.Alice, 1, replacement));

        await game.ResolveAsync();
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, first));
        Assert.Equal(0, DamageFunnel.Deal(game.Alice, 1, second));
        Assert.Equal(changeFirst ? 0 : 1, DamageFunnel.Deal(game.Alice, 1, replacement));
    }

    private static async Task Cast(TestGame game, string name, string mana, params object[] targets)
    {
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, InHand(game, name), targets));
        await game.ResolveAsync();
    }

    private static Card InHand(TestGame game, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = DefinitionGenerator.GenerateReplacing(row);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        return game.Place(game.Alice, (Card)DefinitionBuild.Build(generated.Card.Definition, game.Alice), ZoneType.Hand);
    }
}
