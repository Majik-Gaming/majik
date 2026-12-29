using Majik.Bot;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RequiredCastCostInAGameTests
{
    [Theory]
    [InlineData(924, false)]
    [InlineData(925, true)]
    public async Task FourBotsFinishAGameAndPayForTheirSpells(int seed, bool client)
    {
        string[] spells = ["Altar's Reap", "Bone Splinters", "Lethal Sting"];
        var deck = Enumerable.Repeat("Swamp", 24)
            .Concat(new[] { "Walking Corpse", "Child of Night", "Banehound", "Sengir Vampire", "Scathe Zombies", "Giant Scorpion" }
                .Concat(spells).SelectMany(card => Enumerable.Repeat(card, 4))).ToArray();
        var seat = new TestSeat(Deck: deck);
        using var game = new TestGame(seat, seat, seat, seed: seed, dave: seat);
        foreach (var player in game.Players)
            game.SetAgent(player, client ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: seed))
                : new HeuristicBotAgent());

        var paid = new List<(string Spell, ObjectCostAction[] Actions)>();
        game.Services.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell is StackSpell spell && spells.Contains(spell.Card.Name))
                paid.Add((spell.Card.Name, spell.PaidObjects.Select(part => part.Action).ToArray()));
        });

        var result = await game.PlayFromStartAsync(turns: 160).WaitAsync(HangGuard.Bound);

        Assert.NotNull(result.Winner);
        Assert.Contains(paid, cast => cast.Spell is "Altar's Reap" or "Bone Splinters");
        Assert.All(paid, cast => Assert.Equal(
            [cast.Spell == "Lethal Sting" ? ObjectCostAction.Counter : ObjectCostAction.Sacrifice], cast.Actions));
    }
}
