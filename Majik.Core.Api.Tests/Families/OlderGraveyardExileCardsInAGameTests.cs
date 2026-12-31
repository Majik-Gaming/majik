using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The three cards that had their own code before graveyard exile was one instruction: Bojuka Bog, Nihil Spellbomb and
/// Tormod's Crypt keep what they did.</summary>
public sealed class OlderGraveyardExileCardsInAGameTests
{
    private static TestGame Four() => new(carol: new(), dave: new());

    private static ActivatedAbility Exile(ICard card) => card.Abilities.OfType<ActivatedAbility>().Single();

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    public async Task BojukaBogEntersTappedAndExilesOneGraveyardHoweverItArrives(bool played, int cards)
    {
        using var game = Four();
        var bog = game.Place(game.Alice, "Bojuka Bog", ZoneType.Hand);
        var gone = Enumerable.Range(0, cards).Select(_ => game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard)).ToArray();
        var kept = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        game.Script(game.Alice).QueueTargets([game.Carol]);

        if (played) Assert.True(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(bog)));
        else game.MoveOntoBattlefield(game.Alice, bog);
        await game.ResolveAsync();

        Assert.True(((Permanent)bog).IsTapped);
        Assert.All(gone, card => Assert.Equal(ZoneType.Exile, card.Zone));
        Assert.Empty(game.Carol.Zones.Graveyard.CardsView);
        Assert.Equal(ZoneType.Graveyard, kept.Zone);
        Assert.Equal(1, Assert.Single(((ICard)bog).Abilities.OfType<ManaAbility>()).ManaGenerated.TotalValue);
    }

    /// <summary>CR 603.6c, 603.12: "you may pay {B}" is asked however it reaches the graveyard, and the card comes only when paid.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task NihilSpellbombDrawsOnlyWhenItsOwnerPays(bool sacrificed, bool mana, bool wants)
    {
        using var game = Four();
        var bomb = game.Place(game.Alice, "Nihil Spellbomb");
        var gone = game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard);
        var top = game.Place(game.Alice, "Island", ZoneType.Library);
        if (mana) game.AddMana(game.Alice, "B");
        game.Script(game.Alice).QueueYesNo(wants);

        if (sacrificed) Assert.True(await game.ActivateAsync(game.Alice, Exile(bomb), game.Carol));
        else
        {
            var shatter = game.Place(game.Bob, "Shatter", ZoneType.Hand);
            game.AddMana(game.Bob, "1R");
            Assert.True(await game.CastAsync(game.Bob, shatter, bomb));
        }
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, bomb.Zone);
        Assert.Equal(sacrificed ? ZoneType.Exile : ZoneType.Graveyard, gone.Zone);
        Assert.Equal(mana && wants ? ZoneType.Hand : ZoneType.Library, top.Zone);
    }

    /// <summary>CR 608.2b: activated in answer, Tormod's Crypt takes the target of a reanimation spell, which then does nothing.</summary>
    [Theory]
    [InlineData("Tormod's Crypt")]
    [InlineData("Nihil Spellbomb")]
    public async Task AnActivationInAnswerTakesTheTargetOfAReanimationSpell(string name)
    {
        using var game = Four();
        var hate = game.Place(game.Bob, name);
        var target = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var own = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var spell = game.Place(game.Alice, "Zombify", ZoneType.Hand);
        game.AddMana(game.Alice, "3B");
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        Assert.True(await game.ActivateAsync(game.Bob, Exile(hate), game.Alice));

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, target.Zone);
        Assert.Equal((ZoneType.Graveyard, ZoneType.Graveyard, ZoneType.Graveyard), (spell.Zone, hate.Zone, own.Zone));
    }
}
