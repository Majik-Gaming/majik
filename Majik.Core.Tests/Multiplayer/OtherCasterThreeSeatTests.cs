using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

[Trait("NotAGuard", "plays the named triggers at three seats")]
public sealed class OtherCasterThreeSeatTests
{
    private const OpponentWordings Opponent = OpponentWordings.AnOpponent;

    [Theory]
    [ThreeSeatCase("Aether Sting", 1, Opponent, "Grizzly Bears", 0, 1, 0, 0, "")]
    [ThreeSeatCase("Citanul Druid", 1, Opponent, "Sol Ring", 0, 0, 1, 0, "")]
    [ThreeSeatCase("Dragonlair Spider", 2, Opponent, "Grizzly Bears", 0, 0, 0, 0, "Insect")]
    [ThreeSeatCase("Havoc", 1, Opponent, "Savannah Lions", 0, 2, 0, 0, "")]
    [ThreeSeatCase("Ishai, Ojutai Dragonspeaker", 2, Opponent, "Grizzly Bears", 0, 0, 1, 0, "")]
    [ThreeSeatCase("Ishi-Ishi, Akki Crackshot", 1, Opponent, "Kami of Ancient Law", 0, 2, 0, 0, "")]
    [ThreeSeatCase("Mogg Sentry", 1, Opponent, "Grizzly Bears", 0, 0, 0, 2, "")]
    [ThreeSeatCase("Rewards of Diversity", 1, Opponent, "Qasali Pridemage", 4, 0, 0, 0, "")]
    [ThreeSeatCase("Sam Kirk, Xenoanthropologist", 1, Opponent, "Grizzly Bears", 0, 0, 0, 0, "Clue")]
    [ThreeSeatCase("Sunscorch Regent", 2, Opponent, "Grizzly Bears", 1, 0, 1, 0, "")]
    [ThreeSeatCase("Warmth", 1, Opponent, "Raging Goblin", 2, 0, 0, 0, "")]
    [ThreeSeatCase("Yawgmoth's Edict", 1, Opponent, "Savannah Lions", 1, 1, 0, 0, "")]
    public async Task EachOpponentsCastTriggersOnce(string name, string spell, int gain, int loss, int counters,
        int pump, string token)
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var source = (Permanent)game.Place(you, name);
        foreach (var caster in game.Players)
        {
            var fires = caster != you ? 1 : 0;
            game.SetTurn(caster);
            var before = game.Players.Select(seat => (Seat: seat, Life: seat.LifeTotal, Tokens: Tokens(seat, token))).ToArray();
            var oldCounters = source.Counters.Count(CounterType.PlusOnePlusOne);
            var oldPower = source.GetEffectivePower();
            var card = game.Place(caster, spell, ZoneType.Hand);
            game.AddMana(caster, card.ManaCost);
            (await game.CastAsync(caster, card)).Should().BeTrue();
            await game.ResolveAsync();

            foreach (var (seat, life, tokens) in before)
            {
                var expectedLife = life + fires * (seat == you ? gain : seat == caster ? -loss : 0);
                seat.LifeTotal.Should().Be(expectedLife);
                Tokens(seat, token).Should().Be(tokens + (seat == you && token.Length > 0 ? fires : 0));
            }
            source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(oldCounters + fires * counters);
            source.GetEffectivePower().Should().Be(oldPower + fires * (pump + counters));
        }
    }

    private static int Tokens(Player seat, string kind) => Enum.TryParse<CardSubtype>(kind, out var subtype)
        ? seat.Zones.Battlefield.CardsView.Count(c => c is Permanent { IsToken: true } && c.HasSubtype(subtype))
        : 0;
}
