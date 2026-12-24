using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class SpellCastDrawInAGameTests
{
    // CR 601.2i, 603.2, 707.10. Only a spell actually cast by the ability's controller fires it.
    [Fact]
    public async Task OnlyTheFourthSeatsActualCreatureCastDraws()
    {
        var deck = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(alice: deck, bob: deck, carol: deck, dave: deck);
        var caster = game.Players[3];
        var draws = game.Record<CardDrawnEvent>();

        game.SetTurn(caster);
        var beast = game.Place(caster, "Beast Whisperer", ZoneType.Hand);
        game.AddMana(caster, "2GG");
        (await game.CastAsync(caster, beast)).Should().BeTrue();
        await game.ResolveAsync();
        beast.Zone.Should().Be(ZoneType.Battlefield);
        draws.Should().BeEmpty("the source was still a spell when it was cast");

        var ring = game.Place(caster, "Sol Ring", ZoneType.Hand);
        game.AddMana(caster, "1");
        (await game.CastAsync(caster, ring)).Should().BeTrue();
        await game.ResolveAsync();
        game.Enter(caster, "Grizzly Bears");
        TokenFactory.CreateOnBattlefield(new(1, 1, [CardSubtype.Soldier], Named: "Soldier"), caster, game.Services.Zones);
        await game.ResolveAsync();
        draws.Should().BeEmpty();

        game.SetTurn(game.Alice);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, (Spell)game.Services.Stack.Top!, caster);
        ((Spell)game.Services.Stack.Top!).IsCopy.Should().BeTrue();
        await game.ResolveAsync();
        draws.Should().BeEmpty();

        game.SetTurn(caster);
        var top = caster.Zones.Library.CardsView.First();
        var artifactCreature = game.Place(caster, "Ornithopter", ZoneType.Hand);
        (await game.CastAsync(caster, artifactCreature)).Should().BeTrue();
        await game.ResolveAsync();
        draws.Should().ContainSingle().Which.Card.Should().BeSameAs(top);
        draws.Single().Player.Should().BeSameAs(caster);
    }

    // CR 702.37c, 708.2. As cast, this is a creature spell with no other card types.
    [Fact]
    public async Task TheFaceDownArtifactDrawsForItsCreatureTypeAlone()
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var caster = game.Alice;
        game.Place(caster, "Beast Whisperer");
        game.Place(caster, "Vedalken Archmage");
        var stone = (Permanent)game.Place(caster, "Mind Stone", ZoneType.Hand);
        var morph = new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{3}"));
        stone.AddAbility(morph.CreateAbility(stone, caster));
        game.AddMana(caster, "3");
        var cast = OfferedPriorityActions.For(game.Context(caster)).OfType<PriorityAction.CastSpell>()
            .Single(option => option.Card == stone && option.AlternativeCost is FaceDownCastCost);
        var draws = game.Record<CardDrawnEvent>();

        (await game.ActAsync(caster, cast)).Should().BeTrue();
        stone.IsFaceDown.Should().BeTrue();
        await game.ResolveAsync();

        draws.Should().ContainSingle().Which.Player.Should().BeSameAs(caster);
    }

    // CR 712.4, 712.7. The back-face artifact has no creature type.
    [Theory]
    [InlineData(false, "2R", 1)]
    [InlineData(true, "4R", 0)]
    public async Task TheChosenModalFaceDeterminesWhetherTheTriggerDraws(bool back, string mana, int expected)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var caster = game.Alice;
        game.Place(caster, "Beast Whisperer");
        var birgi = game.Place(caster, "Birgi, God of Storytelling", ZoneType.Hand);
        game.AddMana(caster, mana);
        var draws = game.Record<CardDrawnEvent>();
        var cast = new PriorityAction.CastSpell(birgi, [], MdfcBackFace: back);

        (await game.ActAsync(caster, cast)).Should().BeTrue();
        ((Spell)game.Services.Stack.Top!).Card.Name.Should().Be(back ? "Harnfel, Horn of Bounty" : "Birgi, God of Storytelling");
        await game.ResolveAsync();
        draws.Should().HaveCount(expected);
    }
}
