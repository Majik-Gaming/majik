using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntryEndStepInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheSameRiderWorksFromAnActivationOrASpell(int seats, bool spell)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var entrant = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var words = SliceInfo.Sentence(Entry + Rider) + ".";
        game.Script(you).QueueFromHand(entrant);
        game.AddMana(you, "R");
        if (spell)
        {
            var family = new InstructionSpellFamily();
            var row = new CardEntity { Name = "Delayed Entry Spell", TypeLine = "Instant", ManaCost = "{R}", OracleText = words };
            var reading = Assert.IsType<LineReading>(family.Read(row, words));
            var frame = Assert.IsType<SpellDef>(family.DefineSpell(reading));
            var built = DefinitionBuild.Build(CardDefinition.Instant(row.Name, "{R}").WithSpell(frame).Build(), you);
            Assert.True(await game.CastAsync(you, game.Place(you, built, ZoneType.Hand)));
        }
        else
        {
            var family = new SimpleActivationFamily();
            var line = "{R}: " + words;
            var row = new CardEntity { Name = "Delayed Entry Activation", TypeLine = "Enchantment", OracleText = line };
            var reading = Assert.IsType<LineReading>(family.Read(row, line));
            var frame = Assert.IsType<ActivatedAbilityDef>(family.From(reading));
            var definition = CardDefinition.Enchantment(row.Name, "{1}").WithAbility(frame).Build();
            var source = game.Place(you, DefinitionBuild.Build(definition, you));
            Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        }

        await game.ResolveAsync();
        Assert.True(entrant.IsPresentOnBattlefield);
        var top = you.Zones.Library.CardsView[0];
        await game.BeginStepAsync(StepStateType.End);
        Assert.Same(entrant, you.Zones.Library.CardsView[^1]);
        Assert.Equal(ZoneType.Hand, top.Zone);
    }

    [Theory]
    [InlineData("you may put up to two creature cards from your hand onto the battlefield")]
    [InlineData("you may put a creature card from your hand onto the battlefield tapped and attacking")]
    public void TheRiderRefusesEntriesWithoutOneReportedObject(string entry) =>
        Assert.Null(HandEntryEndStepWords.Read(entry + Rider));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task OneEndStepFiringAndDrawPerCommittedEntry(int count)
    {
        using var game = Open(2);
        var you = game.Alice;
        PlaceWatcher(game);
        var entrants = new ICard[count];
        for (var i = 0; i < count; i++)
        {
            game.Place(you, "Island", ZoneType.Library);
            entrants[i] = game.Place(you, "Grizzly Bears", ZoneType.Hand);
            game.Script(you).QueueFromHand(entrants[i]);
            game.Enter(you, "Forest");
            await game.ResolveAsync();
        }

        Assert.Equal(count, game.Services.Triggers.WaitingOrDelayed.Count());
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        var draws = game.Record<CardDrawnEvent>();
        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        Assert.Equal(count, firings.Count(firing => firing.Ability is DelayedTriggeredAbility));
        Assert.Equal(count, draws.Count);
        Assert.All(entrants, entrant => Assert.Equal(ZoneType.Library, entrant.Zone));
    }
}
