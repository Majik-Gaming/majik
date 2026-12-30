using Majik.Core.Api.Tests.NodePilot;
using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of <see cref="GraveyardExileReplacementFamily"/> (CR 614.1a, 614.6): with a claimed card on the battlefield,
/// cards and tokens of both players head to a graveyard from the battlefield, the hand and the stack, and each goes where
/// the printed words say. Once the source has left, everything goes to the graveyard again.
/// </summary>
[PlaysFamily(GraveyardExileReplacementFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class GraveyardExileReplacementGames
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    private static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(GraveyardExileReplacementFamily.FamilyName);

    public static TheoryData<string> Cards() => Family.Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(Play);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimedCard_ExilesExactlyWhatItsWordsName(string name) => Play(name);

    private static async Task Play(string name)
    {
        using var game = Table.New();
        var (you, foe) = (game.Alice, game.Bob);
        game.SetTurn(you);
        var reading = Family.LinesOf(name).Single().Reading;
        var said = (GraveyardExileDef)Family.Define(reading)!.Value.Single();
        var source = (Permanent)game.Place(you, name);

        foreach (var owner in new[] { you, foe })
        {
            foreach (var creature in new[] { "Grizzly Bears", "Savannah Lions", "Walking Corpse" })
            {
                var dying = game.Place(owner, creature);
                game.Leave(dying, ZoneType.Graveyard);
                dying.Zone.Should().Be(Where(said, you, dying, ZoneType.Battlefield),
                    $"{name}: {owner.Name}'s {creature} dies");

                var held = game.Place(owner, creature, ZoneType.Hand);
                Move(game, held, ZoneType.Hand);
                held.Zone.Should().Be(Where(said, you, held, ZoneType.Hand), $"{name}: {owner.Name} discards {creature}");
            }

            var held2 = game.Place(owner, "Shock", ZoneType.Hand);
            Move(game, held2, ZoneType.Hand);
            held2.Zone.Should().Be(Where(said, you, held2, ZoneType.Hand), $"{name}: {owner.Name} discards an instant");
        }

        var spell = await ScenarioKit.Cast(game, you, "Raise the Alarm", "1W");
        await game.ResolveAsync();
        spell.Zone.Should().Be(Where(said, you, spell, ZoneType.Stack), $"{name}: a resolved instant");
        foreach (var token in you.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken).ToList())
        {
            var expected = Where(said, you, token, ZoneType.Battlefield);
            game.Leave(token, ZoneType.Graveyard);
            token.Zone.Should().Be(expected, $"{name}: a token dies");
        }

        game.Leave(source, ZoneType.Exile);
        var after = game.Place(foe, "Grizzly Bears");
        game.Leave(after, ZoneType.Graveyard);
        after.Zone.Should().Be(ZoneType.Graveyard, $"{name} has left the battlefield (CR 614.12)");
    }

    private static void Move(TestGame game, ICard card, ZoneType from)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, from, ZoneType.Graveyard);
    }

    // The printed words, read a second time: whose graveyard, and which objects (CR 108.2b, 110.1, 111.1).
    private static ZoneType Where(GraveyardExileDef said, Player you, ICard card, ZoneType from)
    {
        var owner = said.Scope switch
        {
            GraveyardScope.Yours => ReferenceEquals(card.Owner, you),
            GraveyardScope.Opponents => !ReferenceEquals(card.Owner, you),
            _ => true,
        };
        var token = card is Permanent { IsToken: true };
        var named = said.What switch
        {
            GraveyardExiled.CardOrToken => true,
            GraveyardExiled.Card => !token,
            GraveyardExiled.Permanent => from == ZoneType.Battlefield,
            GraveyardExiled.InstantOrSorceryCard => !token && (card.HasType(CardType.Instant) || card.HasType(CardType.Sorcery)),
            _ => from != ZoneType.Battlefield || card is Permanent
                ? said.Colors.Any(color => ManaColor.White == color
                    ? card.Name is "Savannah Lions" or "Raise the Alarm" || token
                    : color == ManaColor.Black ? card.Name is "Walking Corpse"
                    : color == ManaColor.Red ? card.Name is "Shock"
                    : color == ManaColor.Green && card.Name is "Grizzly Bears")
                : false,
        };
        return owner && named ? ZoneType.Exile : ZoneType.Graveyard;
    }
}
