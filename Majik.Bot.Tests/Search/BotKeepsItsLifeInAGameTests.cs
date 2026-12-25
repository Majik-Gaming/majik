using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>
/// The bot and its own life, in real games (CR 119.3, 704.5a): it does not cast what takes its last life by its own
/// effect, counts what waits on the stack, casts it as ever with life to spare, and still takes a win.
/// </summary>
[Trait("NotAGuard", "plays real games")]
public sealed class BotKeepsItsLifeInAGameTests
{
    private static (TestGame Game, BotPlayerAgent Bot) NewGame(int life, int opponents = 1, string strategy = "heuristic",
        int opponentLife = 20)
    {
        string[] deck = [.. Enumerable.Repeat("Island", 20)];
        var game = new TestGame(alice: new(Life: life, Deck: deck), bob: new(Life: opponentLife, Deck: deck),
            carol: opponents > 1 ? new(Life: opponentLife, Deck: deck) : null,
            dave: opponents > 2 ? new(Life: opponentLife, Deck: deck) : null);
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: strategy, RandomSeed: 1));
        game.SetAgent(game.Alice, bot);
        for (var i = 0; i < 10; i++) game.Place(game.Alice, "Swamp");
        return (game, bot);
    }

    private static async Task<bool> BotCasts(TestGame game, BotPlayerAgent bot, ICard card)
    {
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (action is not PriorityAction.CastSpell cast || !ReferenceEquals(cast.Card, card)) return false;
        (await game.ActAsync(game.Alice, action)).Should().BeTrue();
        await game.ResolveAsync();
        game.CheckStateBasedActions();
        return true;
    }

    [Theory]
    [InlineData("heuristic", 1, 2)]
    [InlineData("heuristic", 3, 2)]
    [InlineData("mcts", 1, 2)]
    [InlineData("mcts", 3, 2)]
    public async Task NightsWhisper_IsHeld_AtThatMuchLife(string strategy, int opponents, int life)
    {
        var (game, bot) = NewGame(life, opponents, strategy);
        using var open = game;
        var spell = game.Place(game.Alice, "Night's Whisper", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeFalse();
    }

    [Theory]
    [InlineData("heuristic", 1)]
    [InlineData("heuristic", 3)]
    public async Task NightsWhisper_IsCast_AtOneMore(string strategy, int opponents)
    {
        var (game, bot) = NewGame(3, opponents, strategy);
        using var open = game;
        var spell = game.Place(game.Alice, "Night's Whisper", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        game.Alice.LifeTotal.Should().Be(1);
    }

    [Theory]
    [InlineData(5, 1, false)]
    [InlineData(6, 1, true)]
    [InlineData(5, 3, false)]
    public async Task RecklessSpite_CountsItsFiveLife(int life, int opponents, bool casts)
    {
        var (game, bot) = NewGame(life, opponents);
        using var open = game;
        for (var i = 0; i < 2; i++) game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Reckless Spite", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().Be(casts);
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public async Task ABoltWaitingOnTheStack_IsCounted(int life, bool casts)
    {
        var (game, bot) = NewGame(life);
        using var open = game;
        game.Place(game.Bob, "Mountain");
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        (await game.CastAsync(game.Bob, bolt, game.Alice)).Should().BeTrue();
        var whisper = game.Place(game.Alice, "Night's Whisper", ZoneType.Hand);

        // A sorcery can't be cast over the bolt: the rule is asked directly, as an instant would reach it.
        Majik.Core.Players.Agents.LifeLossRule.RefusesCast(game.Context(game.Alice), game.Alice, whisper,
                game.Context(game.Alice).SpellDefinitions!(whisper, game.Alice), free: false)
            .Should().Be(!casts);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task AnEntersLifeLoss_IsNotCommittedToAtTheLastLife(int life, bool casts)
    {
        var (game, bot) = NewGame(life);
        using var open = game;
        var creature = game.Place(game.Alice, "Phyrexian Rager", ZoneType.Hand);

        (await BotCasts(game, bot, creature)).Should().Be(casts);

        game.Alice.HasLost.Should().BeFalse();
    }

    // Earthquake deals X to each player and each creature without flying.
    [Theory]
    [InlineData(10, 2, 1)]
    [InlineData(5, 2, 3)]
    public async Task Earthquake_ThatKillsEveryOpponentAndNotTheBot_IsCast(int life, int opponentLife, int opponents)
    {
        var (game, bot) = NewGame(life, opponents, opponentLife: opponentLife);
        using var open = game;
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain");
        var spell = game.Place(game.Alice, "Earthquake", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        game.Alice.HasLost.Should().BeFalse();
        game.Game.Players.Where(p => p != game.Alice).Should().OnlyContain(p => p.HasLost);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(2, 3)]
    public async Task Earthquake_NeverTakesTheBotsOwnLastLife(int life, int opponents)
    {
        var (game, bot) = NewGame(life, opponents);
        using var open = game;
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain");
        game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Earthquake", ZoneType.Hand);

        await BotCasts(game, bot, spell);

        game.Alice.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData("Draw a card and lose 2 life?", 2, false)]
    [InlineData("Draw a card and lose 2 life?", 3, true)]
    [InlineData("Have it deal 3 damage to you?", 3, false)]
    [InlineData("Have it deal 3 damage to you?", 4, true)]
    public void AnOfferThatTakesTheLastLife_IsDeclined(string question, int life, bool accepts)
    {
        var (game, _) = NewGame(life);
        using var open = game;

        Majik.Bot.Heuristic.YesNoPolicy.Accepts(game.Alice, game.Context(game.Alice), question,
            Majik.Core.Cards.BotIntent.Draw, null).Should().Be(accepts);
    }

    // No pool card's definition loses its controller life through an activated ability today: these are test
    // definitions under pool cards' names.
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void AnActivationThatTakesTheLastLife_IsNotOffered(int life, bool offered)
    {
        var definitions = new Dictionary<string, CardDefinition>(StringComparer.Ordinal)
        {
            ["Mind Stone"] = CardDefinition.Artifact("Mind Stone", "{2}")
                .Activated(c => c.Mana("{1}"), _ => { }, new EffectDef.Sequence(Seq.Of<EffectDef>(
                    new EffectDef.Draw(new QuantityDef.Fixed(1)),
                    new EffectDef.LoseLife(LifeLosers.You, new QuantityDef.Fixed(2)))))
                .Build(),
        };
        using var game = new TestGame(alice: new(Life: life, Deck: ["Island", "Island", "Island"]), definitions: definitions);
        var stone = game.Place(game.Alice, "Mind Stone");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Swamp");
        game.SetTurn(game.Alice);

        Majik.Bot.Search.LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.ActivateAbility>()
            .Any(a => ReferenceEquals(a.Ability.Source, stone) && a.Ability is Majik.Core.Abilities.ActivatedAbility)
            .Should().Be(offered);
    }

    // CR 704.3 — state-based actions wait for the whole spell, so what it gives back counts; CR 119.7 — unless
    // nothing can be gained.
    [Theory]
    [InlineData(1, false, false)]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    public async Task AGainBesideTheLoss_IsCounted_UnlessLifeCannotBeGained(int life, bool vortex, bool casts)
    {
        var definitions = new Dictionary<string, CardDefinition>(StringComparer.Ordinal)
        {
            ["Divination"] = CardDefinition.Sorcery("Divination", "{2}{U}")
                .Spell(_ => { }, new EffectDef.Sequence(Seq.Of<EffectDef>(
                    new EffectDef.GainLife(new QuantityDef.Fixed(3)),
                    new EffectDef.LoseLife(LifeLosers.You, new QuantityDef.Fixed(4)))))
                .Build(),
        };
        using var game = new TestGame(alice: new(Life: life), definitions: definitions);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
        if (vortex) await game.EnterAsync(game.Bob, "Rampaging Ferocidon");
        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 1));
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);

        (await BotCasts(game, bot, spell)).Should().Be(casts);

        game.Alice.HasLost.Should().BeFalse();
    }

    // An opponent who can't be targeted leaves the bot as the only player to name, not the only target.
    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task ABolt_WithOnlyTheBotAndACreatureToTake_IsCastAtTheCreature(string strategy)
    {
        var (game, bot) = NewGame(3, strategy: strategy);
        using var open = game;
        game.Place(game.Bob, "Leyline of Sanctity");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Alice, "Mountain");
        var spell = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeTrue();

        bears.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(3);
    }

    // Sign in Blood at 2 life: a target player draws two cards and loses 2 life.
    [Theory]
    [InlineData("heuristic", 1)]
    [InlineData("mcts", 3)]
    public async Task ALossForATargetPlayer_IsNotAimedAtTheBotItself(string strategy, int opponents)
    {
        var (game, bot) = NewGame(2, opponents, strategy);
        using var open = game;
        var spell = game.Place(game.Alice, "Sign in Blood", ZoneType.Hand);

        await BotCasts(game, bot, spell);

        game.Alice.LifeTotal.Should().Be(2);
    }

    // CR 104.4a — a draw is no better than living, and at a table the others would win.
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task ASpellThatKillsTheBotToo_IsHeld_WhileItCouldLive(int opponents)
    {
        var (game, bot) = NewGame(6, opponents, opponentLife: 6);
        using var open = game;
        if (opponents > 1) game.Game.Players[^1].LifeTotal = 20;
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain");
        var spell = game.Place(game.Alice, "Fire Tempest", ZoneType.Hand);

        (await BotCasts(game, bot, spell)).Should().BeFalse();
    }

    // What waits is read from the ability it was activated from: 1 damage, or the X announced.
    [Theory]
    [InlineData("Prodigal Sorcerer", 0, 3, true)]
    [InlineData("Prodigal Sorcerer", 0, 4, false)]
    [InlineData("Cinder Elemental", 2, 4, true)]
    [InlineData("Cinder Elemental", 2, 5, false)]
    public async Task AnAbilityWaitingOnTheStack_IsCounted(string name, int x, int life, bool held)
    {
        var (game, _) = NewGame(life);
        using var open = game;
        var pinger = game.Place(game.Bob, name);
        for (var i = 0; i < 1 + x; i++) game.Place(game.Bob, "Mountain");
        if (x > 0) game.Script(game.Bob).QueueX(x);
        var ability = pinger.Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>().Single();
        (await game.ActivateAsync(game.Bob, ability, game.Alice)).Should().BeTrue();
        var whisper = game.Place(game.Alice, "Night's Whisper", ZoneType.Hand);

        Majik.Core.Players.Agents.LifeLossRule.RefusesCast(game.Context(game.Alice), game.Alice, whisper,
            game.Context(game.Alice).SpellDefinitions!(whisper, game.Alice), free: false).Should().Be(held);
    }

    // "{X}: This deals X damage to each creature and each player", under a pool card's name.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(4, 3)]
    [InlineData(30, 5)]
    public void AnActivatedX_IsSizedBelowTheBotsLife(int life, int most)
    {
        var definitions = new Dictionary<string, CardDefinition>(StringComparer.Ordinal)
        {
            ["Mind Stone"] = CardDefinition.Artifact("Mind Stone", "{2}")
                .Activated(c => c.Mana("{X}"), _ => { },
                    new EffectDef.DealDamage(DamagedPlayers.Each, QuantityDef.AnnouncedX))
                .Build(),
        };
        using var game = new TestGame(alice: new(Life: life, Deck: ["Island", "Island", "Island"]), definitions: definitions);
        var stone = game.Place(game.Alice, "Mind Stone");
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Swamp");
        game.SetTurn(game.Alice);

        Majik.Bot.Search.XCastRule.ChooseXFor(game.Context(game.Alice), game.Alice, stone).Should().Be(most);
        Majik.Bot.Search.LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.ActivateAbility>()
            .Any(a => ReferenceEquals(a.Ability.Source, stone) && a.Ability is Majik.Core.Abilities.ActivatedAbility)
            .Should().Be(most > 0);
    }

    // Blinking it takes the life again.
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void AnEntersLifeLoss_IsNotUsedAgainAtTheLastLife(int life, bool worth)
    {
        var (game, _) = NewGame(life);
        using var open = game;
        var rager = (Majik.Core.Cards.Permanent)game.Place(game.Alice, "Phyrexian Rager");

        EntryReturnPolicy.WorthEnteringAgain(rager, game.Alice, game.Game.Players).Should().Be(worth);
    }
}
