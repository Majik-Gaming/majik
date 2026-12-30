using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticStatusInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CastleStopsProtectingACreatureWhenItTaps(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var row = EmbeddedCardRepository.Shared.GetByName("Castle")!;
        var result = DefinitionGenerator.Generate(row);
        Assert.Empty(result.Refusals);
        var castle = (Permanent)game.Place(game.Alice, (Permanent)DefinitionBuild.Build(result.Card!.Definition, game.Alice));

        Assert.Equal(4, bear.GetEffectiveToughness());
        bear.Tap();
        Assert.Equal(2, bear.GetEffectiveToughness());
        bear.Untap();
        Assert.Equal(4, bear.GetEffectiveToughness());

        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Alice);
        bear.ClearSummoningSickness();
        DamageFunnel.Deal(bear, 2, castle, events: game.Services.EventBus);
        game.CheckStateBasedActions();
        Assert.True(bear.IsPresentOnBattlefield);
        var combat = await KeywordLines.FightInCurrentTurn(game, game.Alice, [bear]);
        Assert.True(combat.Attacked(bear));
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
        Assert.Equal(0, combat.DealtBy(bear, game.Bob));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ACounterOrEquipmentModifiesButOnlyTheBearersControllersAuraDoes(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var spider = Build(game, "Skyward Spider");
        var auraDef = CardDefinition.Enchantment("Fixture Aura", "{1}").WithSubtypes(CardSubtype.Aura)
            .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef()).Build();
        var aura = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(auraDef, game.Bob));
        using var scope = game.Game.EnterScope();
        aura.AttachTo(spider);
        Assert.False(spider.HasEffectiveKeyword("Flying"));
        var control = ControlEffects.Gain(aura, game.Alice);
        game.Services.Effects.Register(control);
        Assert.True(spider.HasEffectiveKeyword("Flying"));
        game.Services.Effects.Unregister(control);
        Assert.False(spider.HasEffectiveKeyword("Flying"));
        var equipment = (Permanent)game.Place(game.Bob, "Bonesplitter");
        equipment.AttachTo(spider);
        Assert.True(spider.HasEffectiveKeyword("Flying"));
        game.Leave(equipment, ZoneType.Graveyard);
        Assert.False(spider.HasEffectiveKeyword("Flying"));
        spider.Counters.Add(CounterType.MinusOneMinusOne, 1);
        Assert.True(spider.HasEffectiveKeyword("Flying"));
        spider.Counters.Remove(CounterType.MinusOneMinusOne, 1);
        Assert.False(spider.HasEffectiveKeyword("Flying"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void CommanderStatusRemainsWithTheCardUnderAnotherPlayersControl(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var augmenter = Build(game, "Guardian Augmenter");
        var commander = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var vehicle = (Permanent)game.Place(game.Alice, "Weatherlight");
        game.Game.Commanders.Designate(commander, game.Bob, null);
        game.Game.Commanders.Designate(vehicle, game.Alice, null);
        var copy = Assert.Single(Majik.Core.Tokens.TokenFactory.CreateCopies(commander, game.Alice, zones: game.Services.Zones));
        Assert.False(copy.HasEffectiveKeyword("Hexproof"));
        Assert.False(commander.HasEffectiveKeyword("Hexproof"));
        var theft = ControlEffects.Gain(commander, game.Alice);
        game.Services.Effects.Register(theft);
        Assert.True(commander.HasEffectiveKeyword("Hexproof"));
        Assert.Equal(4, commander.GetEffectiveToughness());
        Assert.True(vehicle.HasEffectiveKeyword("Hexproof"));
        Assert.False(vehicle.IsEffectivelyCreature());
        game.Leave(augmenter, ZoneType.Graveyard);
        Assert.False(commander.HasEffectiveKeyword("Hexproof"));
        Assert.Equal(2, commander.GetEffectiveToughness());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChosenTypeIsPublicAndThePenaltyKillsEveryMatchingOneToughnessCreature(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var creatures = game.Players.Select(player => game.Place(player, new Creature("Fixture Scout", "", 1, 1,
            subtypes: [CardSubtype.Goblin]))).ToArray();
        StaticBonusGroupWorld.Choose(game, game.Alice);
        game.SetTurn(game.Alice);
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Engineered Plague", "2B");
        await game.ResolveAsync();
        Assert.Equal("Goblin", CreatureTypes.ChosenFor(source));
        Assert.All(creatures, creature => Assert.Equal(ZoneType.Graveyard, creature.Zone));
        game.Leave(source, ZoneType.Exile);
        game.Script(game.Alice).QueueChoice(options => [options.Single(option => option.ToString() == "Bear")]);
        game.Enter(game.Alice, source);
        Assert.Equal("Bear", CreatureTypes.ChosenFor(source));
    }

    [Theory]
    [InlineData("Modified creatures you control have haste until end of turn.")]
    [InlineData("Other tapped creatures you control have flying and draw a card.")]
    [InlineData("Each land gets +2/+2 as long as it's a creature with flying.")]
    [InlineData("Creatures you control that are enchanted or equipped or attacking have haste.")]
    public void UnreadRidersKeepTheWholeLineRefused(string text)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = "Enchantment", OracleText = text };
        Assert.Null(new StaticBonusFamily().Read(row, PrintedLines.Of(row)[1]));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task NeitherBotAttacksWhenTappingWouldKillItsCreature(int seats, bool clientBot)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var castle = Build(game, "Castle");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice, Majik.Core.StateMachine.StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();
        bear.ClearSummoningSickness();
        var request = new AttackRequest(game.Alice, [bear], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
        Assert.Single((await bot.DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), request.Eligible)).Attackers);
        DamageFunnel.Deal(bear, 2, castle, events: game.Services.EventBus);
        Assert.Empty((await bot.DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), request.Eligible)).Attackers);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheTypeBonusSurvivesBlessingAndOnlyTheCurrentControllerGetsVigilance(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var ours = game.Place(game.Alice, new Creature("Fixture Soldier", "", 2, 2, subtypes: [CardSubtype.Goblin]));
        var theirs = game.Place(game.Bob, new Creature("Opponent Soldier", "", 2, 2, subtypes: [CardSubtype.Goblin]));
        var bystander = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        StaticBonusGroupWorld.Choose(game, game.Alice);
        var source = (Permanent)game.Enter(game.Alice, "Radiant Destiny");
        Assert.Equal(3, ours.GetEffectiveToughness());
        Assert.False(ours.HasEffectiveKeyword("Vigilance"));
        while (game.Alice.Zones.Battlefield.Count < 10) game.Enter(game.Alice, "Plains");
        Assert.True(game.Alice.HasCitysBlessing);
        Assert.True(ours.HasEffectiveKeyword("Vigilance"));
        Assert.False(bystander.HasEffectiveKeyword("Vigilance"));
        Assert.Equal(2, bystander.GetEffectiveToughness());
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        Assert.Equal(2, ours.GetEffectiveToughness());
        Assert.False(ours.HasEffectiveKeyword("Vigilance"));
        Assert.Equal(3, theirs.GetEffectiveToughness());
        Assert.False(theirs.HasEffectiveKeyword("Vigilance"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void InPlaceCopyHasNoLinkedChoiceAndAnEnteringCopyMakesItsOwn(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        StaticBonusGroupWorld.Choose(game, game.Alice);
        var original = (Permanent)game.Enter(game.Alice, "Shared Triumph");
        var inPlace = (Permanent)game.Place(game.Alice, "Sol Ring");
        CopyEffects.RegisterCopy(game.Services.Effects, inPlace, original);
        Assert.Null(CreatureTypes.ChosenFor(inPlace));
        Assert.Equal(1, elf.GetEffectiveToughness());
        Assert.Equal(2, bear.GetEffectiveToughness());
        game.Script(game.Alice).QueueChoice(options => [options.Single(option => option.ToString() == "Bear")]);
        var token = Assert.Single(Majik.Core.Tokens.TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones));
        Assert.Equal("Bear", CreatureTypes.ChosenFor(token));
        Assert.Equal("Goblin", CreatureTypes.ChosenFor(original));
        Assert.Equal(3, bear.GetEffectiveToughness());
        game.Leave(token, ZoneType.Exile);
        Assert.Equal(2, bear.GetEffectiveToughness());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("The Seriema", 4)]
    public async Task StationProtectsOnlyOtherTappedLegendaryCreaturesItsControllerControls(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        using var scope = game.Game.EnterScope();
        var ship = (Permanent)game.Place(game.Alice, "The Seriema");
        var crew = game.Place(game.Alice, new Creature("Fixture Pilot", "", 1, 2, supertypes: [CardSupertype.Legendary]));
        ship.Counters.Add(CounterType.Charge, 6);
        game.SetTurn(game.Alice);
        var station = Assert.Single(ship.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, station));
        Assert.True(crew.IsTapped);
        Assert.False(crew.HasEffectiveKeyword("Indestructible"));
        await game.ResolveAsync();
        Assert.Equal(7, ship.Counters.Count(CounterType.Charge));

        var bystander = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var opponent = (Permanent)game.Place(game.Bob, "Isamaru, Hound of Konda");
        bystander.Tap();
        opponent.Tap();
        ship.Tap();
        Assert.False(bystander.HasEffectiveKeyword("Indestructible"));
        Assert.False(opponent.HasEffectiveKeyword("Indestructible"));
        Assert.False(ship.HasEffectiveKeyword("Indestructible"));
        Assert.True(crew.HasEffectiveKeyword("Indestructible"));

        var destroy = ResolutionContext.For(game.Bob, null, game.Context(game.Bob), null);
        await Fx.MoveToGraveyardAsync(crew, destroy);
        Assert.True(crew.IsPresentOnBattlefield);
        crew.Untap();
        Assert.False(crew.HasEffectiveKeyword("Indestructible"));
        crew.Tap();
        Assert.True(crew.HasEffectiveKeyword("Indestructible"));
        game.Leave(ship, ZoneType.Graveyard);
        Assert.False(crew.HasEffectiveKeyword("Indestructible"));
    }

    private static Permanent Build(TestGame game, string name)
    {
        var result = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.Empty(result.Refusals);
        var source = (Permanent)DefinitionBuild.Build(result.Card!.Definition, game.Alice);
        return game.Place(game.Alice, source);
    }
}
