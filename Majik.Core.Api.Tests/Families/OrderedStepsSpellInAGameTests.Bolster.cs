using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Services;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OrderedStepsSpellInAGameTests
{
    private static async Task PlayBolsterSteps(string name, string words, int seats)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        var creature = (Permanent)game.Place(you, "Grizzly Bears");
        var outsider = (Permanent)game.Place(game.Bob, "Ornithopter");
        var dies = words.StartsWith("Destroy ", StringComparison.Ordinal);
        var searches = words.StartsWith("Search ", StringComparison.Ordinal);
        var gainsLife = words.StartsWith("You gain ", StringComparison.Ordinal);
        var victim = dies ? (Permanent)game.Place(you, "Birds of Paradise") : null;
        if (victim is not null && words.Contains("attacking or blocking", StringComparison.Ordinal))
            await DefendingPlayerDamageInAGameTests.Declare(game, you, (victim, game.Bob));
        var land = searches ? game.Place(you, "Forest", ZoneType.Library) : null;
        if (land is not null) game.Script(you).QueueLibraryPick(choices => choices.Single(card => card == land));
        var amountWord = words[(words.IndexOf("bolster ", StringComparison.OrdinalIgnoreCase) + "bolster ".Length)..]
            .Split(['.', ',', ' '], StringSplitOptions.RemoveEmptyEntries)[0];
        var amount = amountWord == "X" ? 2 : int.Parse(amountWord, CultureInfo.InvariantCulture);
        Permanent? uncounted = null;
        if (amountWord == "X")
        {
            for (var i = 0; i < amount; i++) game.Place(you, "Mountain", ZoneType.Hand);
            CountersService.Add(outsider, CounterType.PlusOnePlusOne);
            uncounted = (Permanent)game.Place(you, "Hill Giant");
        }
        var life = you.LifeTotal;
        var stages = new List<(bool Removed, bool Found, int Gained)>();
        game.Services.EventBus.Subscribe<CounterAddedEvent>(placed =>
        {
            if (placed.CounterType == CounterType.PlusOnePlusOne)
                stages.Add((victim?.Zone == ZoneType.Graveyard,
                    land is Permanent { Zone: ZoneType.Battlefield, IsTapped: true }, you.LifeTotal - life));
        });

        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        await ScenarioKit.Cast(game, you, name, KeywordLines.Mana(row.ManaCost), victim is null ? [] : [victim]);
        await game.ResolveAsync();

        Assert.Equal((dies, searches, gainsLife ? 4 : 0), Assert.Single(stages));
        Assert.Equal(amount, creature.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(amountWord == "X" ? 1 : 0, outsider.Counters.Count(CounterType.PlusOnePlusOne));
        if (uncounted is not null)
        {
            Assert.True(creature.HasEffectiveKeyword("Trample"));
            Assert.False(uncounted.HasEffectiveKeyword("Trample"));
            Assert.False(outsider.HasEffectiveKeyword("Trample"));
        }
    }
}
