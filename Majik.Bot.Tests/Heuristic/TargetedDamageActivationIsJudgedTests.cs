using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>The bots do not deal damage to their own permanents or themselves, or sacrifice a source for nothing, with an
/// activated ability (CR 115.4, 602.2b), while the offer a person gets stays as the rules have it (CR 602.2).</summary>
public sealed class TargetedDamageActivationIsJudgedTests
{
    private static Permanent Put(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static ActivatedAbility Damage(Permanent source) => source.Abilities.OfType<ActivatedAbility>()
        .Single(a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.DealDamage });

    private static bool Searches(TestGame game, Permanent source) =>
        LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice).OfType<PriorityAction.ActivateAbility>()
            .Any(action => ReferenceEquals(action.Ability, Damage(source)));

    private static async Task<bool> EngineBotActivates(TestGame game, Permanent source) =>
        await new HeuristicBotAgent().ChoosePriorityActionAsync(game.Context(game.Alice), default)
            is PriorityAction.ActivateAbility chosen && ReferenceEquals(chosen.Ability, Damage(source));

    private static async Task Judged(TestGame game, Permanent source, bool activates, string why)
    {
        Searches(game, source).Should().Be(activates, why);
        (await EngineBotActivates(game, source)).Should().Be(activates, why);
    }

    [Theory]
    [InlineData("Nightscape Master", "RR", "Ornithopter")]
    [InlineData("Centaur Archer", "", "Birds of Paradise")]
    public async Task WithOnlyItsOwnCreatures_ItIsLeftAlone(string name, string mana, string falls)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = Put(game, game.Alice, name);
        Put(game, game.Alice, "Serra Angel");
        if (mana.Length > 0) game.AddMana(game.Alice, mana);

        await Judged(game, source, false, "only its own creatures could be dealt damage");

        Put(game, game.Bob, falls);

        await Judged(game, source, true, "the opponent has one that falls");
    }

    /// <summary>A source sacrificed for damage must take something with it.</summary>
    [Fact]
    public async Task ASacrificedSource_IsNotGivenUpForOneDamage()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var fanatic = Put(game, game.Alice, "Mogg Fanatic");
        Put(game, game.Bob, "Hill Giant");

        await Judged(game, fanatic, false, "one damage fells neither the player nor the Giant");

        Put(game, game.Bob, "Llanowar Elves");

        await Judged(game, fanatic, true, "one damage fells the Elves");
    }

    [Fact]
    public async Task ASacrificedSource_IsGivenUpToWin()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var fanatic = Put(game, game.Alice, "Mogg Fanatic");
        game.Bob.LifeTotal = 1;

        await Judged(game, fanatic, true, "one damage takes the opponent out");
    }

    /// <summary>A card discarded for damage must take something with it, unless it is a land the hand does not need.</summary>
    [Fact]
    public async Task ADiscardedCard_IsNotGivenUpForOneDamage()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var mage = Put(game, game.Alice, "Kris Mage");
        game.AddMana(game.Alice, "R");
        var spell = game.Place(game.Alice, "Serra Angel", ZoneType.Hand);
        Put(game, game.Bob, "Hill Giant");

        await Judged(game, mage, false, "one damage takes nothing with it");

        var elves = Put(game, game.Bob, "Llanowar Elves");

        await Judged(game, mage, true, "one damage fells the Elves");

        game.Leave(elves, ZoneType.Exile);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Hand, ZoneType.Exile);
        for (var i = 0; i < 6; i++) Put(game, game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain", ZoneType.Hand);

        Searches(game, mage).Should().BeTrue("the hand does not need the land");
    }

    /// <summary>The bot aims at an opponent, never at itself.</summary>
    [Theory]
    [InlineData("Prodigal Sorcerer")]
    [InlineData("Shivan Hellkite")]
    public async Task TheBotAimsAtTheOpponent(string name)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var source = Put(game, game.Alice, name);
        if (name == "Shivan Hellkite") game.AddMana(game.Alice, "1R");
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 7)));
        var (own, theirs) = (game.Alice.LifeTotal, game.Bob.LifeTotal);

        (await game.ActivateAsync(game.Alice, Damage(source))).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(own);
        game.Bob.LifeTotal.Should().Be(theirs - 1);
    }

    /// <summary>CR 602.2: the engine offers a person the activation whatever the bot thinks of it.</summary>
    [Fact]
    public async Task APersonMayStillHitTheirOwn()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var fanatic = Put(game, game.Alice, "Mogg Fanatic");

        (await game.ActivateAsync(game.Alice, Damage(fanatic), game.Alice)).Should().BeTrue();
    }
}
