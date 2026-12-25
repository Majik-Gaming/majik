using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 603.3d, 603.4: the bot and the newly read "when this enters, if ..., ..." lines. It holds a creature only while
/// the condition holds and the ability could only hurt its own side, and it aims the ability at an opponent.</summary>
public sealed class BotConditionalEntryTests
{
    // The return is mandatory: with nothing of an opponent's to take, the bot's own permanent goes back to hand (CR 400.3).
    [Theory]
    [InlineData("Sedraxis Alchemist", "Fugitive Wizard", 1, false, false)]
    [InlineData("Sedraxis Alchemist", "Fugitive Wizard", 1, true, true)]
    [InlineData("Sedraxis Alchemist", "Grizzly Bears", 1, false, true)]
    [InlineData("Lumengrid Drake", "Darksteel Relic", 3, false, false)]
    [InlineData("Lumengrid Drake", "Darksteel Relic", 3, true, true)]
    [InlineData("Lumengrid Drake", "Darksteel Relic", 2, false, true)]
    public void AReturnThatCouldOnlyTakeItsOwnIsHeldOnlyWhileItsConditionHolds(string name, string held, int count,
        bool theyHaveACreature, bool proposed)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Table(seats);
            for (var i = 0; i < 4; i++) game.Place(game.Alice, name == "Lumengrid Drake" ? "Island" : "Swamp");
            for (var i = 0; i < count; i++) game.Place(game.Alice, held);
            if (theyHaveACreature) game.Place(game.Players[^1], "Hill Giant");
            var card = game.Place(game.Alice, name, ZoneType.Hand);
            game.SetTurn(game.Alice);

            EntryReturnPolicy.WorthCasting(card, game.Alice, game.Context(game.Alice)).Should().Be(proposed);
            LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice).OfType<PriorityAction.CastSpell>()
                .Any(cast => ReferenceEquals(cast.Card, card)).Should().Be(proposed);
        }
    }

    // Every new entry with a target, its condition true: nothing of the bot's own is returned, tapped, shrunk or damaged.
    [Theory]
    [InlineData("Sedraxis Alchemist", "Fugitive Wizard", 1)]
    [InlineData("Lumengrid Drake", "Darksteel Relic", 3)]
    [InlineData("Moonlit Scavengers", "Darksteel Relic", 1)]
    [InlineData("Ubul Sar Gatekeepers", "Azorius Guildgate", 2)]
    [InlineData("Dreamcaller Siren", "Siren Lookout", 1)]
    [InlineData("Noggle Hedge-Mage", "Island", 2)]
    [InlineData("Noggle Hedge-Mage", "Mountain", 2)]
    public async Task ItAimsAtAnOpponent(string name, string held, int count)
    {
        foreach (var strategy in new[] { "heuristic", "mcts" })
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Table(seats);
            game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, strategy));
            for (var i = 0; i < count; i++) game.Place(game.Alice, held);
            var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            var theirs = game.Players.Skip(1).SelectMany(seat => new[]
                { (Permanent)game.Place(seat, "Hill Giant"), (Permanent)game.Place(seat, "Runeclaw Bear") }).ToArray();
            game.SetTurn(game.Alice);
            var life = game.Players.Sum(seat => seat.LifeTotal);

            var source = (Permanent)game.Enter(game.Alice, name);
            await game.ResolveAsync();

            source.Zone.Should().Be(ZoneType.Battlefield, $"{name}, {seats} seats, {strategy}");
            var own = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().ToArray();
            own.Should().Contain(mine).And.HaveCount(count + 2);
            own.Should().OnlyContain(card => !card.IsTapped && card.MarkedDamage == 0);
            game.Alice.LifeTotal.Should().Be(20);
            (theirs.Any(card => card.Zone != ZoneType.Battlefield || card.IsTapped || card.GetEffectivePower() < (card.Name == "Hill Giant" ? 3 : 2))
                || game.Players.Sum(seat => seat.LifeTotal) < life).Should().BeTrue($"{name} did something at {seats} seats, {strategy}");
        }
    }

    // The new lines at a step or an attack, their conditions true, over a whole turn of the bot: the turn ends, and nothing of
    // the bot's own is hurt.
    [Theory]
    [InlineData("Belligerent of the Ball", "Grizzly Bears")]
    [InlineData("Exuberant Firestoker", "Craw Wurm")]
    [InlineData("Drumhunter", "Craw Wurm")]
    [InlineData("Karplusan Hound", "Chandra Nalaar")]
    [InlineData("Mirror-Sigil Sergeant", "Fugitive Wizard")]
    [InlineData("Shoreline Salvager", "Island")]
    [InlineData("Stampeding Elk Herd", "Craw Wurm")]
    public async Task ItsTurnWithTheConditionMetEndsAndHurtsNothingOfItsOwn(string name, string held)
    {
        foreach (var strategy in new[] { "heuristic", "mcts" })
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Table(seats);
            game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, strategy));
            var own = new[] { name, held }.Select(card => (Permanent)game.Place(game.Alice, card)).ToArray();
            foreach (var card in own) card.ClearSummoningSickness();
            if (held == "Chandra Nalaar")
                using (game.Game.EnterScope()) own[1].Counters.Add(Majik.Core.Counters.CounterType.Loyalty, 6);
            if (name == "Belligerent of the Ball")
                for (var i = 0; i < 2; i++) game.Enter(game.Alice, "Darksteel Relic");
            var library = game.Alice.Zones.Library.GetCards().Count();
            var life = game.Players.Skip(1).Sum(seat => seat.LifeTotal);

            await game.RunTurnAsync(game.Alice);

            var where = $"{name}, {seats} seats, {strategy}";
            game.Alice.LifeTotal.Should().Be(20, where);
            own.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield && card.MarkedDamage == 0, where);
            if (name is "Drumhunter" or "Shoreline Salvager")
                (library - game.Alice.Zones.Library.GetCards().Count()).Should().Be(2, $"the turn's draw and its own: {where}");
            else if (name == "Mirror-Sigil Sergeant")
                game.Alice.Zones.Battlefield.GetCards().Count(card => card.Name == name).Should().Be(2, where);
            else
                game.Players.Skip(1).Sum(seat => seat.LifeTotal).Should().BeLessThan(life, where);
        }
    }

    // Two targets are required (CR 603.3d), and "you may" is asked as the ability resolves (CR 603.5): with nothing of an
    // opponent's to tap, the bot taps nothing.
    [Theory]
    [InlineData("heuristic", "Noggle Hedge-Mage")]
    [InlineData("mcts", "Noggle Hedge-Mage")]
    [InlineData("heuristic", "Kitsune Dawnblade")]
    [InlineData("mcts", "Kitsune Dawnblade")]
    public async Task ATapThatCouldOnlyTapItsOwnIsDeclined(string strategy, string name)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Table(seats);
            game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, strategy));
            for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island");
            game.SetTurn(game.Alice);

            game.Enter(game.Alice, name);
            await game.ResolveAsync();

            game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(card => !card.IsTapped);
        }
    }

    private static TestGame Table(int seats)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Island", 40)]);
        return seats == 2 ? new TestGame(Seat(), Seat()) : new TestGame(Seat(), Seat(), Seat(), dave: Seat());
    }
}
