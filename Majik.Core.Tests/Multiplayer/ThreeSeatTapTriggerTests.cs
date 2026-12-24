using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>"tap target creature an opponent controls" as a trigger, at three seats (CR 102.2, 603.3d, 701.26a): the third
/// seat's creature may be chosen and is the only one tapped.</summary>
public class ThreeSeatTapTriggerTests
{
    private const OpponentWordings An = OpponentWordings.AnOpponent;

    public enum Sets { Itself, Enchantment, WhiteCreature, HistoricSpell, Land, Attack, EquippedAttack }

    [Theory]
    [ThreeSeatCase("Captivating Unicorn", 1, An, Sets.Enchantment)]
    [ThreeSeatCase("Chrome Prowler", 2, An, Sets.Itself)]
    [ThreeSeatCase("Court Street Denizen", 1, An, Sets.WhiteCreature)]
    [ThreeSeatCase("D'Avenant Trapper", 1, An, Sets.HistoricSpell)]
    [ThreeSeatCase("Heavy Infantry", 1, An, Sets.Itself)]
    [ThreeSeatCase("Kapsho Kitefins", 2, An, Sets.Itself)]
    [ThreeSeatCase("Kor Entanglers", 1, An, Sets.Itself)]
    [ThreeSeatCase("Lossarnach Captain", 2, An, Sets.Itself)]
    [ThreeSeatCase("Makindi Ox", 1, An, Sets.Land)]
    [ThreeSeatCase("Nebelgast Herald", 3, An, Sets.Itself)]
    [ThreeSeatCase("Rhox Veteran", 2, An, Sets.Attack)]
    [ThreeSeatCase("Rimefur Reindeer", 1, An, Sets.Enchantment)]
    [ThreeSeatCase("Territorial Hammerskull", 1, An, Sets.Attack)]
    [ThreeSeatCase("Tidus, Blitzball Star", 2, An, Sets.Attack)]
    [ThreeSeatCase("Vexing Drone", 1, An, Sets.Itself)]
    [ThreeSeatCase("Web-Shooters", 1, An, Sets.EquippedAttack)]
    public async Task TheTriggerTapsTheThirdSeatsCreatureAlone(string name, Sets sets)
    {
        using var game = new TestGame(carol: new());
        var (you, bob, carol) = (game.Alice, game.Bob, game.Carol);
        game.SetTurn(you);
        var source = sets == Sets.Itself ? null : (Permanent)game.Place(you, name);
        var mine = (Permanent)game.Place(you, "Grizzly Bears");
        var theirs = (Permanent)game.Place(bob, "Grizzly Bears");
        var chosen = (Permanent)game.Place(carol, "Grizzly Bears");
        game.Script(you).QueueTargets([chosen]);

        switch (sets)
        {
            case Sets.Itself: game.Enter(you, name); break;
            case Sets.Enchantment: game.Enter(you, "Ghostly Prison"); break;
            case Sets.WhiteCreature: game.Enter(you, "Savannah Lions"); break;
            case Sets.Land: game.Enter(you, "Forest"); break;
            case Sets.HistoricSpell:
                (await game.CastAsync(you, (Card)game.Place(you, "Ornithopter", ZoneType.Hand))).Should().BeTrue();
                break;
            case Sets.Attack: game.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)source!, carol)); break;
            case Sets.EquippedAttack:
                // CR 301.5: the granted ability is the bearer's.
                using (game.Game.EnterScope()) source!.AttachTo(mine);
                game.Services.EventBus.Publish(new CreatureAttacksEvent((Creature)mine, carol));
                break;
        }
        await game.ResolveAsync();

        game.Script(you).TargetRequestsSeen.Should().ContainSingle()
            .Which.LegalCandidates.Should().Contain([theirs, chosen]).And.NotContain(mine);
        (chosen.IsTapped, theirs.IsTapped, mine.IsTapped).Should().Be((true, false, false));
    }
}
