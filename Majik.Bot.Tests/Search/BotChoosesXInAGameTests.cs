using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>
/// The bot's one choice of X, in real games: the smallest X that does the job,
/// never one it cannot pay, none that only empties its own side, and no cast
/// when no X is worth the card. Draw and damage aimed at one object still use
/// all the mana.
/// </summary>
[Trait("NotAGuard", "plays real games; one reads the pool for the cards to play")]
public sealed class BotChoosesXInAGameTests
{
    private const string Bears = "Grizzly Bears";

    private static (TestGame Game, BotPlayerAgent Bot) NewGame(int life = 20, string[]? deck = null)
    {
        var game = new TestGame(alice: new(Life: life, Deck: deck));
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));
        game.SetAgent(game.Alice, bot);
        return (game, bot);
    }

    private static void Lands(TestGame game, params (string Name, int Count)[] lands)
    {
        foreach (var (name, count) in lands)
            for (var i = 0; i < count; i++) game.Place(game.Alice, name);
    }

    /// <summary>The bot takes its priority; true when it cast or activated
    /// something of <paramref name="source"/>, which is then resolved.</summary>
    private static async Task<bool> BotUses(TestGame game, BotPlayerAgent bot, ICard source)
    {
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        var uses = action switch
        {
            PriorityAction.CastSpell cast => ReferenceEquals(cast.Card, source),
            PriorityAction.ActivateAbility activate => ReferenceEquals(activate.Ability.Source, source),
            _ => false,
        };
        if (!uses) return false;
        (await game.ActAsync(game.Alice, action)).Should().BeTrue("the X the bot chose can be paid");
        await game.ResolveAsync();
        return true;
    }

    private static int OnBattlefield(Player player, string name) =>
        player.Zones.Battlefield.GetCards().Count(c => c.Name == name);

    [Fact]
    public async Task ToxicDelugeAgainstALoneBear_PaysTwoLife()
    {
        var (game, bot) = NewGame();
        using var open = game;
        Lands(game, ("Swamp", 8));
        game.Place(game.Bob, Bears);
        var deluge = game.Place(game.Alice, "Toxic Deluge", ZoneType.Hand);

        (await BotUses(game, bot, deluge)).Should().BeTrue();

        OnBattlefield(game.Bob, Bears).Should().Be(0);
        game.Alice.LifeTotal.Should().Be(18);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(2, false)]
    public async Task ToxicDelugeAtLowLife_IsCastOnlyWhenTheLifeCanBeSpared(int life, bool casts)
    {
        var (game, bot) = NewGame(life);
        using var open = game;
        Lands(game, ("Swamp", 8));
        for (var i = 0; i < 3; i++) game.Place(game.Bob, Bears);
        var deluge = game.Place(game.Alice, "Toxic Deluge", ZoneType.Hand);

        (await BotUses(game, bot, deluge)).Should().Be(casts);

        game.Alice.LifeTotal.Should().Be(casts ? 1 : 2);
        OnBattlefield(game.Bob, Bears).Should().Be(casts ? 0 : 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ToxicDelugeWithNothingWorthKilling_StaysInHand(bool ownBear)
    {
        var (game, bot) = NewGame();
        using var open = game;
        Lands(game, ("Swamp", 8));
        if (ownBear) game.Place(game.Alice, Bears);
        var deluge = game.Place(game.Alice, "Toxic Deluge", ZoneType.Hand);

        (await BotUses(game, bot, deluge)).Should().BeFalse();

        game.Alice.LifeTotal.Should().Be(20);
    }

    public static TheoryData<string, int> OwnSideOnly()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in new[] { "Gaze of Granite", "Meltdown", "Forced March", "Displacement Wave", "Earthquake" })
        {
            data.Add(name, 2);
            data.Add(name, 4);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(OwnSideOnly))]
    public async Task ASweeperThatWouldOnlyTakeTheBotsOwn_StaysInHand(string name, int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        var (game, bot) = NewGame();
        using var open = game;
        Lands(game, ("Swamp", 5), ("Forest", 2), ("Mountain", 2), ("Island", 2));
        foreach (var own in new[] { Bears, "Bone Saw", "Ornithopter", "Azorius Signet" })
            game.Place(game.Alice, own);
        var sweeper = game.Place(game.Alice, name, ZoneType.Hand);

        (await BotUses(game, bot, sweeper)).Should().BeFalse();
    }

    [Theory]
    [InlineData("Gaze of Granite")]
    [InlineData("Forced March")]
    [InlineData("Displacement Wave")]
    public async Task ASweeperByManaValue_TakesTheSmallestXThatDoesTheJob(string name)
    {
        var (game, bot) = NewGame();
        using var open = game;
        Lands(game, ("Swamp", 6), ("Forest", 2), ("Island", 3));
        game.Place(game.Bob, Bears);
        game.Place(game.Bob, Bears);
        game.Place(game.Alice, "Hill Giant"); // mana value 4: kept by X = 2
        var sweeper = game.Place(game.Alice, name, ZoneType.Hand);

        (await BotUses(game, bot, sweeper)).Should().BeTrue();

        OnBattlefield(game.Bob, Bears).Should().Be(0);
        OnBattlefield(game.Alice, "Hill Giant").Should().Be(1);
    }

    [Fact]
    public async Task ADamageSweeper_LeavesTheBiggerCreatureOfItsOwn()
    {
        var (game, bot) = NewGame();
        using var open = game;
        Lands(game, ("Mountain", 8));
        game.Place(game.Bob, Bears);
        game.Place(game.Bob, Bears);
        game.Place(game.Alice, "Hill Giant"); // 3/3
        var quake = game.Place(game.Alice, "Earthquake", ZoneType.Hand);

        (await BotUses(game, bot, quake)).Should().BeTrue();

        OnBattlefield(game.Bob, Bears).Should().Be(0);
        OnBattlefield(game.Alice, "Hill Giant").Should().Be(1);
        game.Bob.LifeTotal.Should().Be(18);
    }

    [Fact]
    public async Task ADamageSweeperThatKillsThePlayer_TakesTheSmallestLethalX()
    {
        var game = new TestGame(bob: new(Life: 3));
        using var open = game;
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));
        game.SetAgent(game.Alice, bot);
        Lands(game, ("Mountain", 8));
        var quake = game.Place(game.Alice, "Earthquake", ZoneType.Hand);

        (await BotUses(game, bot, quake)).Should().BeTrue();

        game.Bob.LifeTotal.Should().BeLessThanOrEqualTo(0);
        game.Alice.LifeTotal.Should().Be(17);
    }

    [Fact]
    public async Task XDamageAimedAtOneThing_UsesAllTheMana()
    {
        var (game, bot) = NewGame();
        using var open = game;
        Lands(game, ("Mountain", 6));
        var blaze = game.Place(game.Alice, "Blaze", ZoneType.Hand);

        (await BotUses(game, bot, blaze)).Should().BeTrue();

        game.Bob.LifeTotal.Should().Be(15);
    }

    [Fact]
    public async Task XCardsDrawn_UseAllTheMana()
    {
        var (game, bot) = NewGame(deck: Enumerable.Repeat("Island", 20).ToArray());
        using var open = game;
        Lands(game, ("Island", 6));
        var spring = game.Place(game.Alice, "Mind Spring", ZoneType.Hand);

        (await BotUses(game, bot, spring)).Should().BeTrue();

        game.Alice.Zones.Library.GetCards().Count().Should().Be(16, "six lands pay X = 4");
    }

    [Fact]
    public async Task PerniciousDeed_IsNotActivatedOntoOnlyItsOwn()
    {
        var (game, bot) = NewGame();
        using var open = game;
        Lands(game, ("Swamp", 8));
        game.Place(game.Alice, Bears);
        var deed = game.Place(game.Alice, "Pernicious Deed");

        (await BotUses(game, bot, deed)).Should().BeFalse();
    }

    [Fact]
    public async Task PerniciousDeed_TakesTheSmallestXThatDoesTheJob()
    {
        var (game, bot) = NewGame();
        using var open = game;
        Lands(game, ("Swamp", 8));
        game.Place(game.Bob, Bears);
        game.Place(game.Bob, Bears);
        game.Place(game.Alice, "Hill Giant");
        var deed = game.Place(game.Alice, "Pernicious Deed");

        (await BotUses(game, bot, deed)).Should().BeTrue();

        OnBattlefield(game.Bob, Bears).Should().Be(0);
        OnBattlefield(game.Alice, "Hill Giant").Should().Be(1);
    }

    [Fact]
    public async Task TreasureVaultsTwoXSymbols_AreNeverChosenPastWhatCanBePaid()
    {
        var (game, bot) = NewGame();
        using var open = game;
        Lands(game, ("Swamp", 6));
        var vault = game.Place(game.Alice, "Treasure Vault");
        var x = await bot.ChooseXAsync(game.Context(game.Alice), vault);

        x.Should().Be(3, "{X}{X} with six other lands pays X = 3");
    }

    /// <summary>Every playable spell with an announced X whose effect takes a
    /// group off the battlefield, read from its definition: with only the bot's
    /// own permanents in the group, the bot does not propose it.</summary>
    [Fact]
    public async Task NoPlayableSweeperWithAnAnnouncedX_IsProposedOntoOnlyTheBotsOwn()
    {
        var swept = new List<string>();
        var proposed = new List<string>();
        foreach (var row in EmbeddedCardRepository.Shared.Search("", false, 100000))
        {
            var oracle = row.OracleText ?? "";
            if (!(row.ManaCost ?? "").Contains("{X}", StringComparison.Ordinal)
                && !oracle.Contains("pay X life", StringComparison.Ordinal)) continue;
            if (!CardImplementation.IsPlayable(row.Name, out _)) continue;

            var (game, bot) = NewGame();
            using var open = game;
            Lands(game, ("Swamp", 5), ("Forest", 3), ("Mountain", 3), ("Island", 3), ("Plains", 3));
            var card = game.Place(game.Alice, row.Name, ZoneType.Hand);
            var definition = game.Context(game.Alice).SpellDefinitions?.Invoke(card, game.Alice);
            if (definition is not { HasVariableX: true } || !SweepsAGroup(definition.Effect)) continue;
            foreach (var own in new[] { Bears, "Ornithopter", "Bone Saw" }) game.Place(game.Alice, own);
            swept.Add(row.Name);
            // A cast only: cycling the card away (Starstorm) is not casting it.
            if (await bot.ChoosePriorityActionAsync(game.Context(game.Alice)) is PriorityAction.CastSpell cast
                && ReferenceEquals(cast.Card, card)) proposed.Add(row.Name);
        }

        swept.Should().Contain(new[] { "Gaze of Granite", "Forced March", "Displacement Wave" });
        swept.Count.Should().BeGreaterThanOrEqualTo(10);
        proposed.Should().BeEmpty();
    }

    private static bool SweepsAGroup(Majik.Core.Definitions.EffectDef? effect) => effect is
        Majik.Core.Definitions.EffectDef.Destroy { Who: Majik.Core.Definitions.Affected.Each }
        or Majik.Core.Definitions.EffectDef.ReturnToOwnersHand { Who: Majik.Core.Definitions.Affected.Each }
        or Majik.Core.Definitions.EffectDef.DealDamage { Recipient: Majik.Core.Definitions.Affected.Each }
        or Majik.Core.Definitions.EffectDef.ModifyPt { Who: Majik.Core.Definitions.Affected.Each,
            Toughness: Majik.Core.Definitions.QuantityDef.Negated };
}
