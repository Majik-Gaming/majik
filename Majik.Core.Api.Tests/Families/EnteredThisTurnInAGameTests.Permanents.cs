using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EnteredThisTurnInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheVastwoodUsesCurrentColorAndTypeForEverySeat(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var older = (Permanent)game.Place(foe, "Grizzly Bears");
        var changed = (Permanent)await game.EnterAsync(foe, "Air Elemental");
        var land = (Permanent)await game.EnterAsync(you, "Forest");
        var blue = (Permanent)await game.EnterAsync(you, "Merfolk of the Pearl Trident");
        var source = game.Place(you, Build(game, "Oran-Rief, the Vastwood"));
        var activation = Assert.Single(source.Abilities.OfType<IActivatedAbility>());

        Assert.True(await game.ActivateAsync(you, activation));
        game.Services.Effects.Register(ColorEffects.BecomesColors(changed, [ManaColor.Green]));
        game.Services.Effects.Register(ColorEffects.BecomesColors(land, [ManaColor.Green]));
        game.Services.Effects.Register(TypeEffects.AddType(land, CardType.Creature));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(land, 2, 2));
        await game.ResolveAsync();

        Assert.Equal(1, CountersOn(changed));
        Assert.Equal(1, CountersOn(land));
        Assert.Equal(0, CountersOn(blue));
        Assert.Equal(0, CountersOn(older));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheVillageUsesCurrentSubtypeAndController(int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var frog = (Permanent)await game.EnterAsync(foe, "Grizzly Bears");
        var theirFrog = (Permanent)await game.EnterAsync(foe, "Grizzly Bears");
        var older = (Permanent)game.Place(you, "Grizzly Bears");
        var printed = EmbeddedCardRepository.Shared.GetByName("Oakhollow Village")!;
        var family = new PutCountersActivationFamily();
        var line = PrintedLines.Of(printed).Single(paragraph => paragraph.RecordText.Contains("each Frog", StringComparison.Ordinal));
        var reading = Assert.IsType<LineReading>(family.Read(printed, line));
        var ability = Assert.Single(family.Define(reading)!.Value);
        var body = CardDefinition.Land("Village Activation Fixture").WithAbility(ability).Build();
        var village = game.Place(you, (Permanent)DefinitionBuild.Build(body, you));
        var activation = Assert.Single(village.Abilities.OfType<IActivatedAbility>());
        game.AddMana(you, "G");

        Assert.True(await game.ActivateAsync(you, activation));
        game.Services.Effects.Register(ControlEffects.Gain(frog, you));
        foreach (var bear in new[] { frog, theirFrog, older })
            game.Services.Effects.Register(TypeEffects.AddSubtype(bear, CardSubtype.Frog));
        await game.ResolveAsync();

        Assert.Equal(1, CountersOn(frog));
        Assert.Equal(0, CountersOn(theirFrog));
        Assert.Equal(0, CountersOn(older));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStaticSourceSeesItsOwnEntryAndLosesTheBonusNextTurn(int seats)
    {
        using var game = NewGame(seats);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var captain = Build(game, "Crew Captain");

        await game.EnterAsync(game.Alice, captain);
        Assert.True(captain.HasEffectiveKeyword("indestructible"));

        await game.RunTurnAsync(game.Alice);
        Assert.True(captain.IsPresentOnBattlefield);
        Assert.False(captain.HasEffectiveKeyword("indestructible"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStaticGroupIncludesCreaturesFromBeforeAndAfterItsSourceArrived(int seats)
    {
        using var game = NewGame(seats);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var older = (Permanent)game.Place(game.Alice, "Hill Giant");
        var first = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        var source = Build(game, "Deathleaper, Terror Weapon");
        await game.EnterAsync(game.Alice, source);
        var last = (Permanent)await game.EnterAsync(game.Alice, "Air Elemental");

        Assert.False(older.HasEffectiveKeyword("double strike"));
        Assert.True(first.HasEffectiveKeyword("double strike"));
        Assert.True(source.HasEffectiveKeyword("double strike"));
        Assert.True(last.HasEffectiveKeyword("double strike"));

        await game.RunTurnAsync(game.Alice);
        Assert.False(first.HasEffectiveKeyword("double strike"));
        Assert.False(last.HasEffectiveKeyword("double strike"));
    }

    [Fact]
    public async Task ARecentEntrantOwnedByAPlayerWhoLeavesDoesNotReceiveCounters()
    {
        using var game = NewGame(4);
        var you = game.Alice;
        var leaving = game.Players[^1];
        var departed = (Permanent)await game.EnterAsync(leaving, "Grizzly Bears");
        var remaining = (Permanent)await game.EnterAsync(game.Bob, "Llanowar Elves");
        game.Services.Effects.Register(ControlEffects.Gain(departed, you));
        var source = game.Place(you, Build(game, "Oran-Rief, the Vastwood"));
        var activation = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        var placements = game.Record<CounterAddedEvent>();

        Assert.True(await game.ActivateAsync(you, activation));
        var concession = game.Game.ConcedeWhenNextChecked(leaving);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        Assert.True(leaving.HasLost);
        Assert.False(departed.IsPresentOnBattlefield);
        Assert.Equal(0, CountersOn(departed));
        Assert.Equal(1, CountersOn(remaining));
        Assert.Single(placements);
    }

    internal static TestGame NewGame(int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        NodePilot.Table.Count();
        return new TestGame(carol: extra, dave: extra);
    }

    internal static Permanent Build(TestGame game, string name)
    {
        var card = Assert.IsAssignableFrom<Permanent>(game.Game.CreateCard(game.Alice, name));
        Assert.NotNull(card.Definition);
        return card;
    }

    private static int CountersOn(Permanent permanent) => permanent.Counters.Count(CounterType.PlusOnePlusOne);
}
