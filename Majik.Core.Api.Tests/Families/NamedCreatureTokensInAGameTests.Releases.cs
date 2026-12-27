using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class NamedCreatureTokensInAGameTests
{
    internal const string Apprentice = "Loyal Apprentice";
    internal const string Tuktuk = "Tuktuk the Explorer";
    internal const string RedCommander = "Rorix Bladewing";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task LieutenantGrantsTemporaryHasteToBothThoptersAfterTheSourceLeaves(int seats)
    {
        var seat = new TestSeat(Commanders: [RedCommander]);
        var opponent = new TestSeat(Commanders: ["Yargle, Glutton of Urborg"]);
        using var game = new TestGame(seat, opponent, seats == 4 ? seat : null,
            format: GameFormat.Commander, dave: seats == 4 ? seat : null);
        game.Services.Replacements.Register(TokenDoublerReplacement.ForController(game.Alice));
        var source = await ScenarioKit.Cast(game, game.Alice, Apprentice, "1R");
        await game.ResolveAsync();
        Assert.True(Assert.IsAssignableFrom<Permanent>(source).HasEffectiveKeyword("Haste"));
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Empty(Tokens(game.Alice));

        var commander = game.CommandersOf(game.Alice)[0];
        game.Enter(game.Alice, commander);
        var removal = game.Place(game.Bob, "Doom Blade", ZoneType.Hand);
        game.Script(game.Bob).QueueTargets([source]);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            game.AddMana(game.Bob, "1B");
            return new PriorityAction.CastSpell(removal, []);
        });
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        var thopters = Tokens(game.Alice).ToArray();
        Assert.Equal(2, thopters.Length);
        Assert.All(thopters, token =>
        {
            Assert.Equal("Thopter Token", token.Name);
            Assert.True(token.HasType(CardType.Artifact));
            Assert.True(token.HasEffectiveKeyword("Flying"));
            Assert.True(token.HasEffectiveKeyword("Haste"));
        });
        game.SetTurn(game.Alice);
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        Assert.All(thopters, token =>
        {
            Assert.True(token.HasEffectiveKeyword("Flying"));
            Assert.False(token.HasEffectiveKeyword("Haste"));
        });
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TuktukDiesIntoALegendAndTheOtherPlayerCanKeepACopy(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var source = await ScenarioKit.Cast(game, game.Alice, Tuktuk, "2R");
        await game.ResolveAsync();
        Assert.True(Assert.IsAssignableFrom<Permanent>(source).HasEffectiveKeyword("Haste"));
        await ScenarioKit.Cast(game, game.Bob, "Doom Blade", "1B", source);
        await game.ResolveAsync();

        var original = Assert.Single(Tokens(game.Alice));
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Rite of Replication", "2UU", original);
        await game.ResolveAsync();
        foreach (var token in new[] { original, Assert.Single(Tokens(game.Bob)) })
        {
            Assert.Equal("Tuktuk the Returned", token.Name);
            Assert.True(token.HasEffectiveSupertype(CardSupertype.Legendary));
            Assert.True(token.HasType(CardType.Artifact));
            Assert.Equal((5, 5), (token.GetEffectivePower(), token.GetEffectiveToughness()));
            Assert.Empty(token.GetEffectiveColors());
            Assert.Equal(new[] { CardSubtype.Goblin, CardSubtype.Golem }, token.GetEffectiveSubtypes().Order());
            Assert.False(token.HasEffectiveKeyword("Haste"));
        }
    }
}
