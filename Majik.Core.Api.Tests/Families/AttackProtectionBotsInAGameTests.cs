using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttackProtectionBotsInAGameTests
{
    private const string Shield = "Until your next turn, creatures can't attack you.";
    private const string Fixture = "Attack Shield Fixture";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TheBotsUseAShieldBeforeAttackersOnlyWhenThereIsAThreat(bool client, bool threatened)
    {
        using var game = new TestGame();
        var enemy = threatened ? (Permanent)game.Place(game.Bob, "Colossal Dreadmaw") : null;
        enemy?.ClearSummoningSickness();
        var generated = DefinitionGenerator.Generate(new()
        {
            Name = Fixture, TypeLine = "Instant", Layout = "normal", ManaCost = "{W}", Cmc = 1,
            Colors = "[\"W\"]", OracleText = Shield,
        });
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        var spell = game.Place(game.Alice, DefinitionBuild.Build(generated.Card!.Definition, game.Alice), ZoneType.Hand);
        game.Place(game.Alice, "Plains");
        game.SetTurn(game.Bob, StepStateType.BeginningOfCombat);
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        await game.ResolveAsync();
        Assert.Equal(threatened ? ZoneType.Graveyard : ZoneType.Hand, spell.Zone);
        if (enemy is not null) Assert.NotNull(game.Services.Effects.ForbiddenAttack(enemy, game.Alice));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TheBotsPutTheAuraOnTheLargestThreat(bool client, bool threatened)
    {
        using var game = new TestGame();
        var large = threatened ? (Permanent)game.Place(game.Bob, "Colossal Dreadmaw") : null;
        if (threatened) game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Colossal Dreadmaw");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
        var aura = (Permanent)game.Place(game.Alice, "Vow of Flight", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        await game.ResolveAsync();
        Assert.Same(large, aura.AttachedTo);
        Assert.Equal(threatened ? ZoneType.Battlefield : ZoneType.Hand, aura.Zone);
        if (large is not null) Assert.NotNull(game.Services.Effects.ForbiddenAttack(large, game.Alice));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotsValueTheSameShieldAsAMode(bool client)
    {
        var generated = DefinitionGenerator.Generate(new()
        {
            Name = "Shield Modes", TypeLine = "Instant", Layout = "normal", ManaCost = "{W}", Cmc = 1,
            Colors = "[\"W\"]", OracleText = $"Choose one —\n• You gain 1 life.\n• {Shield}",
        });
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        var definition = generated.Card!.Definition;
        using var game = new TestGame();
        var enemy = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        enemy.ClearSummoningSickness();
        var spell = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.Place(game.Alice, "Plains");
        game.SetTurn(game.Bob, StepStateType.BeginningOfCombat);
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.NotNull(game.Services.Effects.ForbiddenAttack(enemy, game.Alice));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsDeclareAnAttackAgainstAnUnprotectedSeat(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var creature = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        game.Place(game.Alice, "Blazing Archon");
        creature.ClearSummoningSickness();
        Assert.NotNull(game.Services.Effects.ForbiddenAttack(creature, game.Alice));
        game.SetAgent(game.Bob, Bot(game.Bob, client));
        var declarations = game.Record<CreatureAttacksEvent>();
        await game.PlayOnAsync(game.Bob, 5, 5);
        var attack = Assert.Single(declarations);
        Assert.Same(creature, attack.Attacker);
        Assert.NotSame(game.Alice, attack.DefendingPlayer);
    }

    /// <summary>The only blocker of a player at 3 life stays home while the creature that would kill them can attack again
    /// next turn (CR 514.2), and attacks when it can't.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TheBotsKeepABlockerForACreatureThatCantAttackOnlyThisTurn(bool client, bool lasts)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Wastes", 5)]);
        using var game = new TestGame(deck with { Life = 3 }, deck, deck, dave: deck);
        var foe = (Permanent)game.Place(game.Bob, "Hill Giant");
        ((Permanent)game.Place(game.Alice, "Giant Spider")).ClearSummoningSickness();
        game.Services.Effects.Register(RuleEffects.Cant(CombatRestriction.CannotAttack, foe, untilEndOfTurn: !lasts));
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        var declarations = game.Record<CreatureAttacksEvent>();
        await game.PlayOnAsync(game.Alice, 5, 5);
        Assert.Equal(lasts ? 1 : 0, declarations.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotsKeepABlockerForACreatureThatIsTappedNow(bool client)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Wastes", 5)]);
        using var game = new TestGame(deck with { Life = 3 }, deck, deck, dave: deck);
        ((Permanent)game.Place(game.Bob, "Hill Giant")).Tap();
        ((Permanent)game.Place(game.Alice, "Giant Spider")).ClearSummoningSickness();
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        var declarations = game.Record<CreatureAttacksEvent>();
        await game.PlayOnAsync(game.Alice, 5, 5);
        Assert.Empty(declarations);
    }

    private static IPlayerAgent Bot(Player player, bool client) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 37))
        : new HeuristicBotAgent();
}
