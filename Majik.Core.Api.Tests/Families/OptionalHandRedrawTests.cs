using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OptionalHandRedrawTests
{
    private const string Words = "Each player may discard their hand and draw five cards";

    [Fact]
    public async Task JeskaiMode_EmptyHandMayAcceptAndOnlyOptedInPlayersRedraw()
    {
        var host = EmbeddedCardRepository.Shared.GetByName("Will of the Jeskai")!;
        var read = OneLineSpell.Read(Words, host);
        Assert.NotNull(read);
        var (reading, spell) = read.Value;
        var family = new InstructionSpellFamily();
        family.TryRender(reading).Should().Be(Words + ".");
        var emitted = ((IAbilitySourceWriter)family).TryWriteSpell(spell, host.Name);
        Assert.NotNull(emitted);
        emitted.Value.Call.Should().Contain("new EffectDef.OptionalHandRedraw(5)");

        using var game = new TestGame(carol: new(), dave: new());
        var alice = game.Alice;
        var bob = game.Bob;
        var carol = game.Carol!;
        var dave = game.Players[3];
        foreach (var player in new[] { alice, bob, carol, dave })
        {
            for (var i = 0; i < 6; i++) game.Place(player, "Plains", ZoneType.Library);
            if (player != alice) game.Place(player, "Island", ZoneType.Hand);
        }

        var fixture = CardDefinition.Sorcery("Optional hand redraw fixture", "{R}").WithSpell(spell).Build();
        var card = game.Place(alice, DefinitionBuild.Build(fixture, alice), ZoneType.Hand);
        game.AddMana(alice, "R");
        game.Script(alice).QueueYesNo(true);
        game.Script(bob).QueueYesNo(false);
        game.Script(carol).QueueYesNo(true);
        game.Script(dave).QueueYesNo(false);
        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();

        (await game.CastAsync(alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        discards.Select(e => e.Player).Should().Equal(carol);
        draws.Select(e => e.Player).Should().Equal(Enumerable.Repeat(alice, 5).Concat(Enumerable.Repeat(carol, 5)));
        new[] { alice, bob, carol, dave }.Select(p => p.Zones.Hand.GetCards().Count()).Should().Equal(5, 1, 5, 1);
    }
}
