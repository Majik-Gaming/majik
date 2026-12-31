using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class FiniteDamageShieldBotTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotSavesShieldPointsForTheLethalSource(bool client)
    {
        var seat = new TestSeat(Deck: ["Plains", "Mountain"]);
        using var game = new TestGame(seat with { Life = 3 }, seat, seed: 1);
        var bot = client
            ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Damage", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        var first = new FiniteDamageShield(game.Alice, 3);
        var second = new FiniteDamageShield(game.Alice, 1);
        game.Services.Replacements.Register(first);
        game.Services.Replacements.Register(second);
        var early = game.Place(game.Bob, "Grizzly Bears");
        var late = game.Place(game.Bob, "Hill Giant");

        using var scope = game.Game.EnterScope();
        var dealt = game.Record<CombatDamageDealtEvent>();
        await DamageFunnel.DealTogetherAsync([new(game.Alice, 2, early, early.Ref), new(game.Alice, 3, late, late.Ref)],
            ResolutionContext.For(game.Bob, null, game.Context(), null), game.Services.EventBus, combat: true);

        var hit = Assert.Single(dealt);
        Assert.Same(early, hit.SourceCard);
        Assert.Equal(1, hit.Amount);
        Assert.Equal(0, first.RemainingPool);
        Assert.Equal(0, second.RemainingPool);
    }

    [Theory]
    [InlineData("Shield of the Ages", false)]
    [InlineData("Shield of the Ages", true)]
    [InlineData("Combat Medic", false)]
    [InlineData("Combat Medic", true)]
    [InlineData("Revered Elder", false)]
    [InlineData("Revered Elder", true)]
    public async Task TheBotKeepsActivatingUntilTheDamageIsCovered(string name, bool client)
    {
        var seat = new TestSeat(Deck: ["Plains", "Mountain"]);
        using var game = new TestGame(seat with { Life = 1 }, seat, seat, dave: seat, seed: 1);
        var bot = client
            ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        var shield = (Permanent)game.Place(game.Alice, name);
        var protectsSelf = name == "Revered Elder";
        if (protectsSelf) shield.MarkDamage(1);
        game.SetTurn(game.Bob, turn: 8);
        game.AddMana(game.Alice, "WWWWWCCCCC");
        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        Assert.True(await game.CastAsync(game.Bob, bolt, protectsSelf ? (object)shield : game.Alice));
        game.SetAgent(game.Alice, bot);
        for (var activation = 0; activation < 3; activation++)
        {
            var context = game.Context(game.Alice);
            var response = await bot.ChoosePriorityActionAsync(context);
            var ability = Assert.Single(shield.EffectiveAbilities.OfType<ActivatedAbility>());
            Assert.True(response is PriorityAction.ActivateAbility,
                $"Activation {activation + 1} with {game.Alice.ManaPool.Total} mana had value {InstructionWorth.ActivationGain(ability, context)}.");
            Assert.True(await game.ActAsync(game.Alice, response));
            using var scope = game.Game.EnterScope();
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
            game.CheckStateBasedActions();
        }
        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        await game.ResolveAsync();

        Assert.Equal(1, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, shield.Zone);
        Assert.Equal(protectsSelf ? 1 : 0, shield.MarkedDamage);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    public async Task TwoHybridPaymentsCanSaveTheBotWhenItHasOnlyTwoMatchingMana(bool client, int life)
    {
        var seat = new TestSeat(Deck: ["Plains", "Mountain"]);
        using var game = new TestGame(seat with { Life = life }, seat, seed: 1);
        var bot = client
            ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        var effect = new EffectDef.PreventDamage(null, QuantityDef.Of(1), DamagedPlayers.You);
        var ability = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{1}{W/U}")), default, effect, TimingDef.AnyTime);
        var definition = CardDefinition.Artifact("Hybrid shield", "").WithAbility(ability).Build();
        game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
        game.SetTurn(game.Bob, turn: 8);
        game.AddMana(game.Alice, "WUCCCCCC");
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        Assert.True(await game.CastAsync(game.Bob, bolt, game.Alice));

        var response = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (life == 1)
        {
            Assert.Equal(PriorityAction.Pass, response);
            Assert.Equal(8, game.Alice.ManaPool.Total);
            return;
        }

        game.SetAgent(game.Alice, bot);
        for (var use = 0; use < 2; use++)
        {
            Assert.IsType<PriorityAction.ActivateAbility>(response);
            Assert.True(await game.ActAsync(game.Alice, response));
            using var scope = game.Game.EnterScope();
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
            game.CheckStateBasedActions();
            response = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        }
        Assert.Equal(PriorityAction.Pass, response);
        Assert.Equal(4, game.Alice.ManaPool.Total);
        await game.ResolveAsync();
        Assert.Equal(1, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData("Mending Hands", false)]
    [InlineData("Mending Hands", true)]
    [InlineData("Shieldmate's Blessing", false)]
    [InlineData("Shieldmate's Blessing", true)]
    [InlineData("Hold at Bay", false)]
    [InlineData("Hold at Bay", true)]
    public async Task TheBotKeepsTheShieldUntilItCanStopLethalBurn(string name, bool client)
    {
        var seat = new TestSeat(Deck: ["Plains", "Mountain"]);
        using var game = new TestGame(seat with { Life = 3 }, seat, seat, dave: seat, seed: 1);
        var bot = client
            ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        var shield = game.Place(game.Alice, name, ZoneType.Hand);
        var protectsCreature = name == "Hold at Bay";
        var creature = protectsCreature ? (Creature)game.Place(game.Alice, "Grizzly Bears") : null;
        game.SetTurn(game.Bob, turn: 8);
        game.AddMana(game.Alice, protectsCreature ? "CW" : "W");
        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        Assert.True(await game.CastAsync(game.Bob, bolt, (object?)creature ?? game.Alice));
        var response = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.NotEqual(PriorityAction.Pass, response);
        game.SetAgent(game.Alice, bot);
        Assert.True(await game.ActAsync(game.Alice, response));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, shield.Zone);
        Assert.Equal(3, game.Alice.LifeTotal);
        if (creature is not null) Assert.Equal(ZoneType.Battlefield, creature.Zone);
    }

    /// <summary>A shield that waits on the stack protects already (CR 615.7), so no second price is paid for it.
    /// Damage put on the stack above it comes first and needs another.</summary>
    [Theory]
    [InlineData("Troubled Healer", true, false)]
    [InlineData("Troubled Healer", true, true)]
    [InlineData("Troubled Healer", false, false)]
    [InlineData("Troubled Healer", false, true)]
    [InlineData("Combat Medic", true, false)]
    [InlineData("Combat Medic", true, true)]
    [InlineData("Combat Medic", false, false)]
    [InlineData("Combat Medic", false, true)]
    public async Task TheBotCountsAShieldThatWaitsOnTheStack(string name, bool atCreature, bool client)
    {
        var seat = new TestSeat(Deck: ["Plains", "Mountain"]);
        using var game = new TestGame(seat with { Life = 1 }, seat, seat, dave: seat, seed: 1);
        var bot = client
            ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        game.Place(game.Alice, name);
        var lands = Enumerable.Range(0, 5).Select(_ => (Permanent)game.Place(game.Alice, "Plains")).ToList();
        lands.ForEach(land => land.Tap());
        var creature = (Creature)game.Place(game.Alice, "Hill Giant");
        creature.MarkDamage(creature.Toughness - 1);
        object recipient = atCreature ? creature : game.Alice;
        game.SetTurn(game.Bob, turn: 8);
        if (name == "Combat Medic") game.AddMana(game.Alice, "WWWWWWWW");
        game.SetAgent(game.Alice, bot);

        for (var pings = 1; pings <= 2; pings++)
        {
            var pinger = (Permanent)game.Place(game.Bob, "Prodigal Sorcerer");
            pinger.ClearSummoningSickness();
            Assert.True(await game.ActivateAsync(game.Bob, Assert.Single(pinger.Abilities.OfType<ActivatedAbility>()), recipient));
            var response = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
            Assert.IsType<PriorityAction.ActivateAbility>(response);
            Assert.True(await game.ActAsync(game.Alice, response));
            Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        }
        await game.ResolveAsync();

        Assert.Equal(1, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Equal(name == "Troubled Healer" ? 3 : 5, lands.Count(land => land.IsPresentOnBattlefield));
    }

    /// <summary>The shield is one step of a draw spell, or one mode beside a life gain.</summary>
    [Theory]
    [InlineData("Bandage", "W")]
    [InlineData("Withstand", "2W")]
    [InlineData("Healing Salve", "W")]
    [InlineData("Healing Leaves", "G")]
    [InlineData("Abuna's Chant", "3W")]
    [InlineData("Recuperate", "3W")]
    public async Task TheBotSavesItsCreatureWithAJoinedOrModalShield(string name, string mana)
    {
        foreach (var client in new[] { false, true })
        {
            var seat = new TestSeat(Deck: ["Plains", "Mountain", "Plains"]);
            using var game = new TestGame(seat, seat, seat, dave: seat, seed: 1);
            var bot = client
                ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false))
                : new HeuristicBotAgent();
            game.Place(game.Alice, name, ZoneType.Hand);
            var creature = (Creature)game.Place(game.Alice, "Hill Giant");
            game.SetTurn(game.Bob, turn: 8);
            game.AddMana(game.Alice, mana);
            var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
            game.AddMana(game.Bob, "R");
            Assert.True(await game.CastAsync(game.Bob, bolt, creature));
            game.SetAgent(game.Alice, bot);
            Assert.True(await game.ActAsync(game.Alice, await bot.ChoosePriorityActionAsync(game.Context(game.Alice))));
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, creature.Zone);
            Assert.Equal(game.Bob.LifeTotal, game.Alice.LifeTotal);
        }
    }
}
