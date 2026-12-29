using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game.Offering;
using Majik.Core.Layers.Legacy;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class FaceDownExilePoolGuardTests
{
    // CR 406.3a: a size or a price that moves with the kind of a hidden card tells the table what it is. A card that is given such
    // a count, by definition or by hand, is asked here as soon as the engine has it.
    [Fact]
    public void NoCardThatNamesExileCountsTheKindOfAHiddenCard()
    {
        string[] kinds = ["Sol Ring", "Air Elemental", "Pacifism", "Opt", "Forest", "Jace Beleren", "Divination",
            "Nameless Inversion", "Invasion of Zendikar"];
        var readers = new List<string>();
        foreach (var name in ImplementedCardNames.All)
        {
            if (EmbeddedCardRepository.Shared.GetByName(name)?.OracleText?.Contains("in exile", StringComparison.OrdinalIgnoreCase) != true)
                continue;
            using var game = new TestGame();
            var spell = game.Place(game.Alice, name, ZoneType.Hand);
            Card[] asked = spell is Permanent ? [spell, game.Place(game.Alice, name)] : [spell];
            var empty = Read();
            var exiled = game.Players.SelectMany(owner => kinds.Select(kind => game.Place(owner, kind, ZoneType.Exile))).ToArray();
            if (Read() != empty) readers.Add(name);
            foreach (var card in exiled)
            {
                game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Library);
                game.Services.Zones.ExileFaceDown(card, ZoneType.Library, []);
                Assert.True(card.IsExiledFaceDown);
            }
            Assert.True(Read() == empty, $"{name}: {Read()} beside cards exiled face down, {empty} without them");

            // Its size, live and projected, in hand and on the battlefield, and each price it is offered at.
            string Read()
            {
                var view = LegacyBoard.Capture(game.Game).Compute();
                return string.Join("; ", asked.OfType<Permanent>().Select(card =>
                        $"{card.GetEffectivePower()}/{card.GetEffectiveToughness()} {view[card.Ref].Power}/{view[card.Ref].Toughness}")
                    .Concat(CastOptions.Candidates(game.Alice, game.Context(game.Alice)).Where(way => way.Card == spell)
                        .Select(way => way.ManaCost.ToBraceString())));
            }
        }
        Assert.Contains("Crackling Drake", readers);
        Assert.Contains("Huskburster Swarm", readers);
    }
}
