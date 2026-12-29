using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Play the printed creation event and use the quoted ability on the resulting token.")]
public sealed partial class QuotedTokenInAGameTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Basilica Shepherd", false, 2)]
    [InlineData("Basilica Shepherd", false, 4)]
    [InlineData("Crawling Chorus", true, 2)]
    [InlineData("Crawling Chorus", true, 4)]
    [InlineData("Stinging Hivemaster", true, 2)]
    [InlineData("Stinging Hivemaster", true, 4)]
    public async Task TheCreatedMiteHasToxicAndCannotBlock(string name, bool dies, int seats)
    {
        using var game = Table(seats, name);
        var source = game.Enter(game.Alice, name);
        await game.ResolveAsync();
        if (dies)
        {
            Assert.Empty(Tokens(game));
            game.Leave(source, ZoneType.Graveyard);
            await game.ResolveAsync();
        }

        var mites = Tokens(game).ToArray();
        Assert.Equal(dies ? 1 : 2, mites.Length);
        Assert.All(mites, mite => Assert.True(mite.HasEffectiveKeyword(CombatAbilities.CantBlock)));
        var miteCopy = await Copy(game, mites[0]);
        Assert.True(miteCopy.HasEffectiveKeyword(CombatAbilities.CantBlock));
        miteCopy.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(miteCopy, game.Alice)]));

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(1, game.Alice.PoisonCounters);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Prickly Pair", false, 2)]
    [InlineData("Prickly Pair", false, 4)]
    [InlineData("Nezumi Linkbreaker", true, 2)]
    [InlineData("Nezumi Linkbreaker", true, 4)]
    [InlineData("Wanted Griffin", true, 2)]
    [InlineData("Wanted Griffin", true, 4)]
    public async Task AStolenMercenaryCanPumpOnlyAtSorcerySpeed(string name, bool dies, int seats)
    {
        using var game = Table(seats, name);
        var source = game.Enter(game.Alice, name);
        await game.ResolveAsync();
        if (dies)
        {
            Assert.Empty(Tokens(game));
            game.Leave(source, ZoneType.Graveyard);
            await game.ResolveAsync();
        }

        var mercenary = Assert.Single(Tokens(game));
        var recipient = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(mercenary, game.Bob));
        var activation = Assert.Single(mercenary.EffectiveAbilities.OfType<ActivatedAbility>());
        game.SetTurn(game.Bob);
        Assert.False(await game.ActivateAsync(game.Bob, activation, recipient));
        mercenary.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        Assert.False(await game.ActivateAsync(game.Bob, activation, recipient));
        game.SetTurn(game.Bob);

        Assert.True(await game.ActivateAsync(game.Bob, activation, recipient));
        await game.ResolveAsync();

        Assert.True(mercenary.IsTapped);
        Assert.Equal((3, 2), (recipient.GetEffectivePower(), recipient.GetEffectiveToughness()));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Dance with Devils", 2, 2)]
    [InlineData("Dance with Devils", 2, 4)]
    [InlineData("Devils' Playground", 4, 2)]
    [InlineData("Devils' Playground", 4, 4)]
    public async Task DevilsCanAimTheirDamageAfterTheirCreatorLosesControl(string name, int count, int seats)
    {
        using var game = Table(seats, name);
        game.SetTurn(game.Alice);
        var spell = SpellLines.InHandWithItsMana(game, EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(await game.CastAsync(game.Alice, spell), string.Join("; ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();
        var devils = Tokens(game).ToArray();
        Assert.Equal(count, devils.Length);
        game.Services.Effects.Register(ControlEffects.Gain(devils[0], game.Bob));
        game.Script(game.Bob).QueueTargets([game.Alice]);
        var previousLife = game.Alice.LifeTotal;

        game.Leave(devils[0], ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(previousLife - 1, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData("Gysahl Greens", 2)]
    [InlineData("Gysahl Greens", 4)]
    [InlineData("Chocobo Racetrack", 2)]
    [InlineData("Chocobo Racetrack", 4)]
    public async Task AStolenBirdGetsStrongerWhenItsNewControllerPlaysALand(string name, int seats)
    {
        using var game = Table(seats, name);
        if (name == "Chocobo Racetrack")
        {
            game.Place(game.Alice, name);
            game.Enter(game.Alice, "Forest");
        }
        else
        {
            game.SetTurn(game.Alice);
            var spell = SpellLines.InHandWithItsMana(game, EmbeddedCardRepository.Shared.GetByName(name)!);
            Assert.True(await game.CastAsync(game.Alice, spell));
        }
        await game.ResolveAsync();
        var bird = Assert.Single(Tokens(game));
        game.Services.Effects.Register(ControlEffects.Gain(bird, game.Bob));

        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        Assert.Equal(2, bird.GetEffectivePower());

        game.Enter(game.Bob, "Forest");
        await game.ResolveAsync();
        Assert.Equal(3, bird.GetEffectivePower());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenPestGivesLifeToItsAttackingController(int seats)
    {
        const string name = "Pestbrood Sloth";
        using var game = Table(seats, name);
        var sloth = game.Place(game.Alice, name);
        game.Leave(sloth, ZoneType.Graveyard);
        await game.ResolveAsync();
        var pest = Tokens(game).First();
        game.Services.Effects.Register(ControlEffects.Gain(pest, game.Bob));
        pest.ClearSummoningSickness();
        var bobLife = game.Bob.LifeTotal;
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(pest, game.Alice)]));

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(bobLife + 1, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task BothBotsSpendTheSpawnOnlyWhenTheyNeedIt(bool shipped, bool freeMana)
    {
        using var game = Table(4, "Dread Drone");
        var you = game.Alice;
        game.Enter(you, "Dread Drone");
        await game.ResolveAsync();
        var spawns = Tokens(game).ToArray();
        if (freeMana) game.Place(you, "Wastes");
        else foreach (var spawn in spawns) spawn.Tap();
        game.SetAgent(you, shipped ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent());
        game.SetTurn(you);
        game.AddMana(you, "G");
        var bears = game.Place(you, "Grizzly Bears", ZoneType.Hand);

        Assert.True(await game.CastAsync(you, bears));
        await game.ResolveAsync();

        Assert.True(bears.IsPresentOnBattlefield);
        Assert.Equal(freeMana ? 2 : 1, spawns.Count(spawn => spawn.IsPresentOnBattlefield));
    }

    // {3}{R}: the Mountain, both Wastes and one Spawn, whatever entered first.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Emrakul's Hatcher", true, true)]
    [InlineData("Emrakul's Hatcher", true, false)]
    [InlineData("Emrakul's Hatcher", false, true)]
    [InlineData("Emrakul's Hatcher", false, false)]
    public async Task BothBotsGiveUpOneSpawnBesideTheirLands(string name, bool shipped, bool landsFirst)
    {
        using var game = Table(4, name);
        var you = game.Alice;
        void Lands()
        {
            foreach (var land in new[] { "Mountain", "Wastes", "Wastes" }) game.Place(you, land);
        }

        if (landsFirst) Lands();
        game.Enter(you, name);
        await game.ResolveAsync();
        if (!landsFirst) Lands();
        var spawns = Tokens(game).ToArray();
        game.SetAgent(you, shipped ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent());
        game.SetTurn(you);
        var giant = game.Place(you, "Hill Giant", ZoneType.Hand);

        Assert.True(await game.CastAsync(you, giant));

        Assert.Equal(2, spawns.Count(spawn => spawn.IsPresentOnBattlefield));
    }

    // CR 702.30a: Acridian's echo is {1}{G}. The Spawns entered first and only fill what the lands lack.
    [Theory]
    [InlineData(true, 2, 3)]
    [InlineData(true, 1, 2)]
    [InlineData(false, 2, 3)]
    [InlineData(false, 1, 2)]
    public async Task BothBotsPayEchoFromTheirLandsFirst(bool shipped, int forests, int spawnsLeft)
    {
        using var game = Table(4, "Emrakul's Hatcher");
        var you = game.Alice;
        game.Enter(you, "Emrakul's Hatcher");
        await game.ResolveAsync();
        var spawns = Tokens(game).ToArray();
        for (var i = 0; i < forests; i++) game.Place(you, "Forest");
        var acridian = game.Place(you, "Acridian");
        game.SetAgent(you, shipped ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent());
        game.SetTurn(you);

        await game.BeginStepAsync(StepStateType.Upkeep);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, acridian.Zone);
        Assert.Equal(spawnsLeft, spawns.Count(spawn => spawn.IsPresentOnBattlefield));
        Assert.All(you.Zones.Battlefield.CardsView.OfType<Land>(), land => Assert.True(land.IsTapped));
    }

    // CR 605.3a: the Spawn's ability has no {T}, so a tapped one counts when the bot looks for what it can cast.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothBotsFindTheSpellTheirTappedSpawnsPay(bool shipped)
    {
        using var game = Table(4, "Dread Drone");
        var you = game.Alice;
        game.Enter(you, "Dread Drone");
        await game.ResolveAsync();
        foreach (var spawn in Tokens(game)) spawn.Tap();
        game.Place(you, "Forest");
        var bears = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.SetTurn(you);

        var action = await bot.ChoosePriorityActionAsync(game.Context(you));

        Assert.Same(bears, Assert.IsType<PriorityAction.CastSpell>(action).Card);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothBotsKnowThatTheRatCannotBlock(bool shipped)
    {
        using var game = Table(4, "Edgewall Pack");
        var pack = (Permanent)game.Enter(game.Alice, "Edgewall Pack");
        await game.ResolveAsync();
        pack.Tap();
        var rat = Assert.Single(Tokens(game));
        game.SetAgent(game.Alice, shipped ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        attacker.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(17, game.Alice.LifeTotal);
        Assert.True(rat.IsPresentOnBattlefield);
    }

    [Fact]
    public async Task TheNextBatchDoesNotInheritTheQuote()
    {
        var row = new CardEntity
        {
            Name = "Token batch fixture",
            TypeLine = "Sorcery",
            Layout = "normal",
            ManaCost = "{1}",
            OracleText = "Create a 1/1 black Rat creature token with \"This token can't block.\", then create a Treasure token.",
        };
        var result = DefinitionGenerator.Generate(row);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        using var game = new TestGame();
        var card = game.Place(game.Alice, Definitions.DefinitionBuild.Build(result.Card!.Definition, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "1");
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();

        var tokens = Tokens(game).ToArray();
        var rat = Assert.Single(tokens, token => token.Name == "Rat Token");
        var treasure = Assert.Single(tokens, token => token.Name == "Treasure Token");
        Assert.True(rat.HasEffectiveKeyword(CombatAbilities.CantBlock));
        Assert.False(treasure.HasEffectiveKeyword(CombatAbilities.CantBlock));
    }
}
