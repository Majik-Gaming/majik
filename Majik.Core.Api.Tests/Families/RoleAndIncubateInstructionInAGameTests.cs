using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Checks the order and interaction of multiple printed effects, including targets and token entry, at two and four seats.")]
public sealed partial class RoleAndIncubateInstructionInAGameTests
{
    // CR 603.10a, 608.2h, 701.53a: use the creature's last power, including its counters.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task IncubatingForThePowerOfTheCreatureThatDied(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var printed = EmbeddedCardRepository.Shared.GetByName("Furnace Gremlin")!;
        var line = PrintedLines.Of(printed).Single(line => line.Text.Contains("incubate", StringComparison.Ordinal));
        var body = CardDefinition.Creature("Incubate fixture", "{R}", 2, 2);
        if (new TriggeredLineFamily().Read(printed, line) is { } read
            && TriggeredLineFamily.Frame(read) is TriggeredAbilityDef trigger)
            body.WithAbility(trigger);
        var creature = game.Enter(game.Alice, (Permanent)DefinitionBuild.Build(body.Build(), game.Alice));
        CountersService.Add(creature, CounterType.PlusOnePlusOne);
        game.Leave(creature, ZoneType.Graveyard);
        await game.ResolveAsync();

        var incubator = Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsToken);
        Assert.Equal("Incubator Token", incubator.Name);
        Assert.Equal(3, incubator.Counters.Count(CounterType.PlusOnePlusOne));
    }

    internal static bool IsIncubationFixture(string text) =>
        text.Contains("incubate X", StringComparison.Ordinal)
        || text.Contains("another Phyrexian you control enters, incubate", StringComparison.Ordinal)
        || text.EndsWith("you gain 5 life and incubate 5.", StringComparison.Ordinal);

    internal static async Task IncubationFixture(TestGame game, string printed, TriggeredAbilityDef? trigger,
        bool doubled = false, bool sourceLeaves = false, bool deathReplaced = false)
    {
        var body = CardDefinition.Creature("Incubation fixture", "{2}", 2, 2);
        if (trigger is not null) body.WithAbility(trigger);
        var source = game.Enter(game.Alice, (Permanent)DefinitionBuild.Build(body.Build(), game.Alice));
        game.SetTurn(game.Alice);
        var life = game.Alice.LifeTotal;
        var count = 1;
        var copies = doubled ? 2 : 1;
        int amount;
        if (printed.Contains(" dies,", StringComparison.Ordinal))
        {
            if (deathReplaced) await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
            CountersService.Add(source, CounterType.PlusOnePlusOne);
            game.Leave(source, ZoneType.Graveyard);
            Assert.Equal(deathReplaced ? ZoneType.Exile : ZoneType.Graveyard, source.Zone);
            count = deathReplaced ? 0 : 1;
            amount = 2 + copies;
        }
        else if (printed.Contains("cast a noncreature spell", StringComparison.Ordinal))
        {
            game.AddMana(game.Alice, "2R");
            Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Act of Treason", ZoneType.Hand), source));
            amount = 3;
        }
        else if (printed.Contains("another Phyrexian", StringComparison.Ordinal))
        {
            game.Enter(game.Alice, "Grizzly Bears");
            await game.ResolveAsync();
            Assert.Equal(copies, Tokens(game, "Incubator Token").Length);
            game.Enter(game.Bob, "Ichor Drinker");
            await game.ResolveAsync();
            Assert.Equal(copies, Tokens(game, "Incubator Token").Length);
            game.Enter(game.Alice, "Ichor Drinker");
            count = 2;
            amount = 2;
        }
        else
        {
            amount = 5;
        }
        if (sourceLeaves && source.IsPresentOnBattlefield) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();
        var incubators = Tokens(game, "Incubator Token");
        Assert.Equal(count * copies, incubators.Length);
        Assert.All(incubators, token => Assert.Equal(amount * copies, token.Counters.Count(CounterType.PlusOnePlusOne)));
        if (amount == 5) Assert.Equal(life + 5, game.Alice.LifeTotal);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Bloated Processor")]
    [InlineData("Chrome Host Seedshark")]
    [InlineData("Essence of Orthodoxy")]
    [InlineData("Furnace Gremlin")]
    [InlineData("Tangled Skyline")]
    [Validates("Bloated Processor", 1), Validates("Bloated Processor", 2)]
    [Validates("Chrome Host Seedshark", 1), Validates("Chrome Host Seedshark", 2)]
    [Validates("Essence of Orthodoxy", 1), Validates("Essence of Orthodoxy", 2)]
    [Validates("Furnace Gremlin", 1), Validates("Furnace Gremlin", 2)]
    [Validates("Tangled Skyline", 1), Validates("Tangled Skyline", 2)]
    public async Task TriggeredCardsUseTheRightEventAndQuantity(string name)
    {
        await PlayTriggered(name, 2);
        await PlayTriggered(name, 4);
    }

    internal static async Task PlayTriggered(string name, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        Table.Count();
        game.SetTurn(game.Alice, turn: 2);
        var source = (Permanent)game.Enter(game.Alice, name);
        var phyrexian = "Ichor Drinker";
        var power = source.GetEffectivePower();
        var count = 1;
        var amount = 0;
        switch (name)
        {
            case "Bloated Processor":
                var fodder = game.Place(game.Alice, phyrexian);
                game.Script(game.Alice).QueueChoice(legal => [Assert.Single(legal, choice => choice == fodder)]);
                Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
                await game.ResolveAsync();
                Assert.Equal(ZoneType.Graveyard, fodder.Zone);
                Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
                amount = power + 1;
                game.Leave(source, ZoneType.Graveyard);
                break;
            case "Chrome Host Seedshark":
                Assert.True(source.HasEffectiveKeyword("Flying"));
                game.AddMana(game.Alice, "GG");
                var creature = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
                Assert.True(await game.CastAsync(game.Alice, creature));
                await game.ResolveAsync();
                Assert.Empty(Tokens(game, "Incubator Token"));
                game.AddMana(game.Alice, "R");
                var spell = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
                Assert.True(await game.CastAsync(game.Alice, spell, game.Bob));
                amount = 1;
                break;
            case "Essence of Orthodoxy":
                Assert.True(source.HasEffectiveKeyword("Flying"));
                game.Enter(game.Bob, phyrexian);
                game.Enter(game.Alice, "Grizzly Bears");
                game.Enter(game.Alice, phyrexian);
                count = 2;
                amount = 2;
                break;
            case "Furnace Gremlin":
                game.AddMana(game.Alice, "{1}{R}");
                Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
                await game.ResolveAsync();
                Assert.Equal(power + 1, source.GetEffectivePower());
                amount = power + 1;
                game.Leave(source, ZoneType.Graveyard);
                break;
            case "Tangled Skyline":
                var before = game.Alice.LifeTotal;
                var friend = (Permanent)game.Place(game.Alice, phyrexian);
                var enemy = (Permanent)game.Place(game.Bob, phyrexian);
                Assert.True(friend.HasEffectiveKeyword("Reach"));
                Assert.False(enemy.HasEffectiveKeyword("Reach"));
                await game.ResolveAsync();
                Assert.Equal(before + 5, game.Alice.LifeTotal);
                amount = 5;
                break;
        }
        await game.ResolveAsync();
        var tokens = Tokens(game, "Incubator Token");
        Assert.Equal(count, tokens.Length);
        Assert.All(tokens, token => Assert.Equal(amount, token.Counters.Count(CounterType.PlusOnePlusOne)));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Compleated Huntmaster")]
    [InlineData("Embereth Veteran")]
    [InlineData("Living Lectern")]
    [Validates("Compleated Huntmaster", 1)]
    [Validates("Embereth Veteran", 1)]
    [Validates("Living Lectern", 1)]
    public async Task PaidAbilitiesCreateTheirTokens(string name)
    {
        await PlayActivation(name, 2);
        await PlayActivation(name, 4);
    }

    internal static async Task PlayActivation(string name, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(playersGame: true);
        Table.Count();
        game.SetTurn(game.Alice, turn: 2);
        var source = (Permanent)game.Place(game.Alice, name);
        var host = game.Place(game.Alice, "Grizzly Bears");
        var draw = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.AddMana(game.Alice, "{1}");
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        if (name == "Compleated Huntmaster")
        {
            game.Script(game.Alice).QueueChoice(legal => [Assert.Single(legal, choice => choice == host)]);
            Assert.True(await game.ActivateAsync(game.Alice, ability));
            Assert.True(source.IsTapped);
            Assert.Equal(ZoneType.Graveyard, host.Zone);
            await game.ResolveAsync();
            Assert.Equal(3, Assert.Single(Tokens(game, "Incubator Token")).Counters.Count(CounterType.PlusOnePlusOne));
            return;
        }
        Assert.True(await game.ActivateAsync(game.Alice, ability, host));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        await game.ResolveAsync();
        var role = name == "Living Lectern" ? "Sorcerer" : "Young Hero";
        Assert.Same(host, Assert.Single(Tokens(game, role)).AttachedTo);
        if (name == "Living Lectern") Assert.Equal(ZoneType.Hand, draw.Zone);
    }
}
