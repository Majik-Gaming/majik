using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ReturnHostInstructionGame : TriggerInstructionGame
{
    internal const string Instruction = "return enchanted creature and all Auras attached to that creature to their owners' hands";
    internal const string Upkeep = "At the beginning of your upkeep";
    private readonly PerGame<(Permanent Host, Permanent Aura, Permanent Equipment, Permanent Other)> _board = new();

    internal override string Id => "return-host";
    internal override IReadOnlyList<string> Words => [Instruction];
    internal override bool Hosted(string words) => true;
    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        at is YourStepEventGame ? [Upkeep] : [];

    internal static Task PlayFixture(TestGame game, TriggeredAbilityDef? frame)
    {
        var you = game.Alice;
        var fixture = CardDefinition.Enchantment("Fixture Source", "").WithSubtype(CardSubtype.Aura)
            .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef());
        if (frame is not null) fixture.WithAbility(frame);
        var source = (Permanent)game.Place(you, (Card)DefinitionBuild.Build(fixture.Build(), you));
        var witness = new ReturnHostInstructionGame();
        witness.Arrange(game, you, source, Upkeep, Instruction);
        return YourStepEventGame.AtStep(game, you, StepStateType.Upkeep,
            () => witness.Watch(game, you, source, Instruction));
    }

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var foe = Opponents(game, you)[0];
        var host = (Permanent)game.Place(foe, "Grizzly Bears");
        var aura = (Permanent)game.Place(foe, "Pacifism");
        var equipment = (Permanent)game.Place(foe, "Bonesplitter");
        var other = (Permanent)game.Place(you, "Hill Giant");
        source.AttachTo(host);
        aura.AttachTo(host);
        equipment.AttachTo(host);
        _board[game] = (host, aura, equipment, other);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var (host, aura, equipment, other) = _board[game];
        var sourcePresent = source.Zone == ZoneType.Battlefield;
        return times =>
        {
            if (times == 0)
            {
                Assert.Equal(ZoneType.Battlefield, host.Zone);
                Assert.Equal(ZoneType.Battlefield, aura.Zone);
                return;
            }
            Assert.Contains(host, host.Owner!.Zones.Hand.GetCards());
            Assert.Contains(aura, aura.Owner!.Zones.Hand.GetCards());
            if (sourcePresent && !source.IsToken)
                Assert.Contains(source, source.Owner!.Zones.Hand.GetCards());
            Assert.Equal(ZoneType.Battlefield, equipment.Zone);
            Assert.Null(equipment.AttachedTo);
            Assert.Equal(ZoneType.Battlefield, other.Zone);
        };
    }
}
