using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "You may play an additional land on each of your turns." (CR 305.2a): its controller, and no other seat, gets one more
/// land play while the permanent is there, under the controller it has now (CR 108.3, 109.5) and on each copy of it
/// (CR 707.2). The plays are made through the facade's commands.
/// </summary>
[PlaysFamily(AdditionalLandPlayStaticFamily.FamilyName)]
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class AdditionalLandPlayLineInAGameTests
{
    private const string Line = "You may play an additional land on each of your turns.";

    public static IPlaysLine LineGame => CardLineGame.OfCard(Play);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    // On a declared permanent the same game plays this line alongside any
    // sibling abilities. The siblings must have their own proofs for admission.
    public static bool Selects(CardEntity card) => card.OracleText == Line || card.Name == "Loot, Exuberant Explorer"
        || StandingZonePlayFamilyGames.Selects(card)
        || NamedCardFactory.DeclaredDefinitionOf(card.Name) is { } declared
            && (declared.Faces[0].Abilities.Any(ability => ability is StaticAdditionalLandPlayDef)
                || PrintedLines.Of(card).Any(printed => printed.Text == Line));

    [Theory]
    [InlineData("Exploration", 2)]
    [InlineData("Exploration", 4)]
    public async Task TheCardGivesOneMoreLandPlay(string card, int seats)
    {
        using var floor = Table.SeatAtLeast(seats);
        await Play(card);
    }

    private static async Task Play(string name)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = Table.Of(game).You;
        var drops = game.Services.LandDrops;
        var source = (Permanent)game.Place(you, name);
        var lands = Enumerable.Range(0, 3).Select(_ => game.Place(you, "Forest", ZoneType.Hand)).ToArray();

        var mayDraw = NamedCardFactory.DeclaredDefinitionOf(name)?.Faces[0].Abilities
            .OfType<TriggeredAbilityDef>().Any(trigger => trigger.When == TriggerDef.ObjectEnters.Landfall
                && trigger is { Optional: true, Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } } }) == true;
        for (var index = 0; index < 2; index++)
        {
            if (mayDraw) game.Script(you).QueueYesNo(index == 0);
            Assert.True(await Land(game, you, lands[index]));
            await game.ResolveAsync();
        }
        if (mayDraw) Assert.Single(you.Zones.Hand.GetCards(), card => !lands.Contains(card));
        Assert.False(await Land(game, you, lands[2]));
        Assert.All(game.Players.Where(seat => seat != you),
            seat => Assert.Equal(1, drops.EffectiveMaxLandDropsThisTurn(seat)));

        // The permission is of the permanent: it follows control and ends with it.
        var taker = game.Players.Last();
        game.Services.Effects.Register(ControlEffects.Gain(source, taker));
        Assert.Equal(1, drops.EffectiveMaxLandDropsThisTurn(you));
        Assert.Equal(2, drops.EffectiveMaxLandDropsThisTurn(taker));

        Permanent copy;
        using (game.Game.EnterScope())
            copy = TokenFactory.CreateCopies(source, you, zones: game.Services.Zones).Single();
        Assert.Equal(2, drops.EffectiveMaxLandDropsThisTurn(you));
        game.Leave(copy, ZoneType.Exile);
        game.Leave(source, ZoneType.Graveyard);
        Assert.All(game.Players, seat => Assert.Equal(1, drops.EffectiveMaxLandDropsThisTurn(seat)));
    }

    private static Task<bool> Land(TestGame game, Player player, ICard land) =>
        game.ActAsync(player, new PriorityAction.PlayLand(land));
}
