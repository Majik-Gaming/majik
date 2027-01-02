using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string BecomeForm = "become-form";

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = BecomeForm)]
    public Task ANewFormUnderAnotherController() => Sweep(BecomeForm, Variant.ControlChange);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = BecomeForm)]
    public Task ANewFormAtThreeSeats() => Sweep(BecomeForm, Variant.ThreeSeats);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = BecomeForm)]
    public Task ACopyTakesItsOwnNewForm() => Sweep(BecomeForm, Variant.Copy);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FinkChecksForOkoWhenItActivatesAndKeepsItsCounter(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var fink = (Permanent)game.Place(you, "Bramblefort Fink");
        var ability = fink.Abilities.OfType<ActivatedAbility>().Single();
        game.SetTurn(you);
        game.AddMana(you, "8");
        game.Place(game.Players[^1], "Oko, Thief of Crowns");
        Assert.False(await game.ActivateAsync(you, ability));
        var oko = (Permanent)game.Place(you, "Oko, Thief of Crowns");
        using (game.Game.EnterScope()) fink.Counters.Add(CounterType.PlusOnePlusOne);
        Assert.True(await game.ActivateAsync(you, ability));
        game.Leave(oko, ZoneType.Exile);
        await game.ResolveAsync();

        // CR 602.5b and 613.4b–c: the restriction has been met, and the counter applies after base size.
        Assert.Equal((11, 11), (fink.GetEffectivePower(), fink.GetEffectiveToughness()));
    }

    [Fact]
    public async Task FigureOfDestinyKeepsEachNewFormThroughCleanup()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var figure = (Permanent)game.Place(you, "Figure of Destiny");
        var abilities = figure.Abilities.OfType<ActivatedAbility>().ToArray();

        await TakesForm(0, "R", 2, [CardSubtype.Kithkin, CardSubtype.Spirit]);
        await TakesForm(1, "RRR", 4, [CardSubtype.Kithkin, CardSubtype.Spirit, CardSubtype.Warrior]);
        await TakesForm(2, "RRRRRR", 8, [CardSubtype.Kithkin, CardSubtype.Spirit, CardSubtype.Warrior, CardSubtype.Avatar]);
        Assert.True(figure.HasEffectiveKeyword("Flying"));
        Assert.True(figure.HasEffectiveKeyword("First strike"));

        async Task TakesForm(int index, string mana, int size, CardSubtype[] types)
        {
            game.AddMana(you, mana);
            Assert.True(await game.ActivateAsync(you, abilities[index]));
            await game.ResolveAsync();
            CheckForm();
            game.Place(you, "Mountain", ZoneType.Library);
            await game.RunTurnAsync(you);
            CheckForm();

            void CheckForm()
            {
                Assert.Equal((size, size), (figure.GetEffectivePower(), figure.GetEffectiveToughness()));
                Assert.Equal(types.Order(), figure.GetEffectiveSubtypes().Order());
            }
        }
    }

    // CR 113.7a, 400.7: the ability resolves after its source left, and the card that returns is another object.
    [Fact]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = BecomeForm)]
    public async Task ASourceThatLeftAndReturnedIsNotChanged()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Opal Acrolith");
        InstructionGame.Wake(game, source);
        Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single()));

        game.Leave(source, ZoneType.Exile);
        var returned = (Permanent)game.Place(game.Alice, "Opal Acrolith");
        InstructionGame.Wake(game, returned);
        await game.ResolveAsync();

        Assert.Equal([CardType.Creature], CurrentCharacteristics.Types(returned));
    }
}
