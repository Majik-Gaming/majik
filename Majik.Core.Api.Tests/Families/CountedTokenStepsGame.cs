using System.Globalization;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Checks the objects seen by a counted token instruction before or after another printed step (CR 608.2c, 608.2h).</summary>
internal sealed record CountedTokenStepsGame(TokenBatchWords Batch, int? DestroyAtPower, TokenWords? Creatures, int? Scry = null)
{
    private const string Sweep = "Destroy all creatures with power ";
    private const string Threshold = " or greater";
    private const string Protection = "creatures you control gain indestructible until end of turn";

    internal static CountedTokenStepsGame? Read(string words)
    {
        if (words.TrimEnd('.').Split(". ", 2) is not [var first, var second]) return null;
        const string scry = "Scry ";
        if (second.StartsWith(scry, StringComparison.Ordinal)
            && int.TryParse(second[scry.Length..], CultureInfo.InvariantCulture, out var looked)
            && TokenBatchWords.Read(first) is { Count: not null } beforeScry
            && TokenWords.Of("Create three " + beforeScry.Body) is { } created)
            return new(beforeScry, null, created, looked);

        const string then = "Then ";
        if (!second.StartsWith(then, StringComparison.Ordinal)) return null;
        second = second[then.Length..];
        const string owned = " for each creature you control";
        if (first.StartsWith(Sweep, StringComparison.Ordinal) && first.EndsWith(Threshold, StringComparison.Ordinal)
            && int.TryParse(first[Sweep.Length..^Threshold.Length], CultureInfo.InvariantCulture, out var power)
            && second.EndsWith(owned, StringComparison.Ordinal)
            && TokenBatchWords.Read(second) is { Count: not null } after
            && PredefinedTokenWords.Read("Create a " + after.Body) is not null)
            return new(after, power, null);

        return second == Protection && first.StartsWith("For each creature you control, ", StringComparison.Ordinal)
            && TokenBatchWords.Read(first) is { Count: not null } before
            && TokenWords.Of("Create three " + before.Body) is { } creature ? new(before, null, creature) : null;
    }

    internal async Task Play(string name, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);

        if (DestroyAtPower is { } threshold)
        {
            var survivors = game.Players.SelectMany((seat, index) =>
                Enumerable.Range(0, index + 1).Select(i => Body(seat, threshold - 1, i))).ToArray();
            var swept = game.Players.Select(seat => Body(seat, threshold, 0)).ToArray();
            var tokenWords = PredefinedTokenWords.Read("Create a " + Batch.Body)!;
            var check = tokenWords.Watch(game, you, Batch.Each);
            var moves = game.Record<CardMovedEvent>();
            await Cast();

            Assert.All(swept, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
            Assert.All(survivors, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
            check(survivors.Count(card => card.Controller == you));
            var firstToken = moves.FindIndex(move => tokenWords.Tokens(you).Contains(move.Card));
            Assert.True(firstToken >= 0);
            Assert.All(swept, card => Assert.Contains(moves.Take(firstToken),
                move => move.Card == card && move.ToZone == ZoneType.Graveyard));
            return;
        }

        if (Scry is { } number)
        {
            Batch.Count!.Arrange(game);
            var expected = Batch.Count.Count(game, you, null) * Batch.Each;
            var scries = new List<(KeywordActionEvent Action, int Tokens)>();
            game.Services.EventBus.Subscribe<KeywordActionEvent>(action =>
            {
                if (action.Action == KeywordActionFamilies.Scry)
                    scries.Add((action, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken)));
            });
            await Cast();

            var scry = Assert.Single(scries);
            Assert.Same(you, scry.Action.Player);
            Assert.Equal(number, scry.Action.Amount);
            Assert.Equal(expected, scry.Tokens);
            CheckCreated(expected);
            return;
        }

        var owned = new[] { Body(you, 2, 0), Body(you, 3, 1) };
        var foes = game.Players.Where(seat => seat != you).Select(seat => Body(seat, 2, 0)).ToArray();
        await Cast();

        var made = CheckCreated(owned.Length * Batch.Each);
        Assert.All(owned.Concat(made), card => Assert.True(card.HasEffectiveKeyword("Indestructible")));
        Assert.All(foes, card => Assert.False(card.HasEffectiveKeyword("Indestructible")));

        Permanent[] CheckCreated(int expected)
        {
            var created = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>())
                .Where(card => card.IsToken).ToArray();
            Assert.Equal(expected, created.Length);
            Assert.All(created, token =>
            {
                Assert.Same(you, token.Controller);
                Assert.Same(you, token.Owner);
                Creatures!.Check(token, name);
            });
            return created;
        }

        Permanent Body(Majik.Core.Players.Player player, int power, int number) =>
            (Permanent)game.Place(player, new Creature($"Fixture body {power}/{number}", "", power, 4));

        async Task Cast()
        {
            var row = EmbeddedCardRepository.Shared.GetByName(name)!;
            await ScenarioKit.Cast(game, you, name, SpellLines.Mana(row.ManaCost));
            await game.ResolveAsync();
        }
    }
}
