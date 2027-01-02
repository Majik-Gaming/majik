using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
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

    internal static bool Plays(TriggeredAbilityDef? frame) =>
        frame is { When: TriggerDef.YourStep { Step: StepStateType.Upkeep }, Effect: var effect }
        && ReturnToOwnersHandEffectFamily.ReturnsHostAndAttachments(effect);

    internal static Task PlayFixture(TestGame game, TriggeredAbilityDef? frame, bool sourceLeaves = false, bool replace = false)
    {
        var you = game.Alice;
        var fixture = CardDefinition.Enchantment("Fixture Source", "").WithSubtype(CardSubtype.Aura)
            .WithAbility(new EnchantCreatureFamily.EnchantCreatureDef());
        if (frame is not null) fixture.WithAbility(frame);
        var source = (Permanent)game.Place(you, (Card)DefinitionBuild.Build(fixture.Build(), you));
        var witness = new ReturnHostInstructionGame();
        witness.Arrange(game, you, source, Upkeep, Instruction);
        if (replace)
        {
            var host = witness._board[game].Host;
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == host && move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Hand,
                (move, _) => move with { ToZone = ZoneType.Exile }));
        }
        return YourStepEventGame.AtStep(game, you, StepStateType.Upkeep, () =>
        {
            if (sourceLeaves)
            {
                // CR 113.7a, 608.2h: the waiting trigger can use the Aura's last known host.
                Assert.Single(game.Services.Stack.GetAll());
                game.Leave(source, ZoneType.Exile);
            }
            return witness.WatchReturn(game, source, replace ? ZoneType.Exile : ZoneType.Hand);
        });
    }

    internal static Task PlayCard(TestGame game, Table table, string card)
    {
        var host = (Permanent)game.Place(table.Foe, "Grizzly Bears");
        var source = AttachedCombatRestrictionInAGameTests.PlaceAura(game, table, card, host, textRoute: false);
        var witness = new ReturnHostInstructionGame();
        witness.ArrangeAttachments(game, table.You, host);
        return YourStepEventGame.AtStep(game, table.You, StepStateType.Upkeep,
            () => witness.Watch(game, table.You, source, Instruction));
    }

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var foe = Opponents(game, you)[0];
        var host = (Permanent)game.Place(foe, "Grizzly Bears");
        source.AttachTo(host);
        ArrangeAttachments(game, you, host);
    }

    private void ArrangeAttachments(TestGame game, Player you, Permanent host)
    {
        var foe = host.Owner!;
        var aura = (Permanent)game.Place(foe, "Pacifism");
        var equipment = (Permanent)game.Place(foe, "Bonesplitter");
        var other = (Permanent)game.Place(you, "Hill Giant");
        aura.AttachTo(host);
        equipment.AttachTo(host);
        _board[game] = (host, aura, equipment, other);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        WatchReturn(game, source, ZoneType.Hand);

    private Action<int> WatchReturn(TestGame game, Permanent source, ZoneType hostDestination)
    {
        var (host, aura, equipment, other) = _board[game];
        var sourceStart = source.Zone;
        return times =>
        {
            if (times == 0)
            {
                Assert.Equal(ZoneType.Battlefield, host.Zone);
                Assert.Equal(ZoneType.Battlefield, aura.Zone);
                return;
            }
            if (hostDestination == ZoneType.Hand) Assert.Contains(host, host.Owner!.Zones.Hand.GetCards());
            else Assert.Contains(host, host.Owner!.Zones.Exile.GetCards());
            Assert.Contains(aura, aura.Owner!.Zones.Hand.GetCards());
            if (sourceStart == ZoneType.Battlefield)
            {
                if (source.IsToken) Assert.False(source.IsPresentOnBattlefield);
                else Assert.Contains(source, source.Owner!.Zones.Hand.GetCards());
            }
            else Assert.Equal(sourceStart, source.Zone);
            Assert.Equal(ZoneType.Battlefield, equipment.Zone);
            Assert.Null(equipment.AttachedTo);
            Assert.Equal(ZoneType.Battlefield, other.Zone);
        };
    }
}
