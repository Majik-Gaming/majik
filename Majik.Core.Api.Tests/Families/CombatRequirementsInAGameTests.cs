using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CombatRequirementsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SirenRequiresAttackingThePlayer(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var siren = game.Place(game.Alice, (Permanent)Build("Alluring Siren", game.Alice));
        siren.ClearSummoningSickness();
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        var walker = game.Place(game.Alice, new Planeswalker("Walker", "{1}", 3));
        game.SetTurn(game.Bob);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(siren.Abilities.OfType<IActivatedAbility>()), attacker));
        await game.ResolveAsync();
        var request = AttackEachCombatInAGameTests.Request(game, game.Bob);
        AttackEachCombatInAGameTests.Required(request, attacker, game.Alice);
        Assert.NotNull(request.Check(new CombatPlan([new(attacker, walker)])));
        Assert.Equal(0, request.RequirementsObeyed(attacker, walker));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HuntDownRequiresOnlyTheNamedLegalPair(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Hill Giant");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, Build("Hunt Down", game.Alice), ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueTargets([blocker]);
        game.Script(game.Alice).QueueTargets([attacker]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));
        await game.ResolveAsync();

        var request = new BlockRequest(game.Bob, [attacker, second], [blocker], game.Services.Effects,
            game.Services.AttackRestrictions);
        Assert.Equal(1, request.RequirementsToObey);
        Assert.NotNull(request.Check(BlockPlan.None));
        Assert.NotNull(request.Check(new BlockPlan([new(blocker, second)])));
        Assert.Equal(new BlockerDeclaration(blocker, attacker), Assert.Single(request.Repair(BlockPlan.None).Blockers));

        blocker.Tap();
        request = new BlockRequest(game.Bob, [attacker, second], [blocker], game.Services.Effects,
            game.Services.AttackRestrictions);
        Assert.Null(request.Check(BlockPlan.None));
    }

    private static ICard Build(string name, Majik.Core.Players.Player owner)
    {
        var read = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(read.Card is not null, string.Join("; ", read.Refusals));
        return DefinitionBuild.Build(read.Card.Definition, owner);
    }
}
