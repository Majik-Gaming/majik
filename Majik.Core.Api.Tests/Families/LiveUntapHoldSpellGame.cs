using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LiveUntapHoldSpellGame : BoardSpellGame
{
    internal override string Row => "live-untap-hold";
    internal override string Words => "lands you control don't untap during your next untap step";
    internal override IEnumerable<string> OtherWords => ["lands you control untap during your next untap step"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        ArrangeLands(game, casters);

    internal static Board ArrangeLands(TestGame game, IReadOnlyList<Player> casters)
    {
        var lands = game.Players.ToDictionary(player => player, player => (Permanent)Put(game, player, "Island"));
        var later = game.Players.ToDictionary(player => player,
            player => (Permanent)game.Place(player, "Forest", ZoneType.Hand));
        return new(() => string.Join(" ", game.Players.Select(player =>
            (lands[player].IsTapped, later[player].IsTapped))),
            string.Join(" ", game.Players.Select(player => (casters.Contains(player), casters.Contains(player)))))
        {
            Then = async () =>
            {
                foreach (var player in game.Players)
                {
                    game.MoveOntoBattlefield(player, later[player]);
                    if (!lands[player].IsTapped) lands[player].Tap();
                    later[player].Tap();
                }
                for (var i = 0; i < game.Players.Count; i++)
                    await game.RunTurnAsync(game.Players[i], i + 2);
            },
        };
    }
}

public sealed partial class InstructionRowProofTests
{
    private const string LiveUntapHold = "live-untap-hold";

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = LiveUntapHold)]
    public Task LiveUntapHold_Baseline() => Baseline(LiveUntapHold);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = LiveUntapHold)]
    public Task LiveUntapHold_ControlChange() => PlayLiveUntapHold(Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = LiveUntapHold)]
    public Task LiveUntapHold_ThreeSeats() => PlayLiveUntapHold(Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = LiveUntapHold)]
    public Task LiveUntapHold_Copy() => PlayLiveUntapHold(Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = LiveUntapHold)]
    public Task LiveUntapHold_Countered() => PlayLiveUntapHold(countered: true);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = LiveUntapHold)]
    public Task LiveUntapHold_RestInPeace() => PlayLiveUntapHold(replaced: true);

    private static async Task PlayLiveUntapHold(Variant variant = Variant.Plain, bool countered = false, bool replaced = false)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var caster = variant == Variant.Copy ? table.Owner : table.You;
        game.SetTurn(caster);
        var words = Game(LiveUntapHold).Words;
        var frame = Assert.IsType<SpellDef>(new InstructionSpellFamily().DefineSpell(
            new LineReading(InstructionSpellFamily.FamilyName, $"{LiveUntapHold};{words}")));
        var definition = CardDefinition.Sorcery("Fixture Live Hold", "{0}").Spell(static _ => { }, frame.Effect).Build();
        var card = (Card)game.Place(table.Owner, DefinitionBuild.Build(definition, table.Owner), ZoneType.Hand);
        if (replaced)
        {
            await game.EnterAsync(caster, "Rest in Peace");
            await game.ResolveAsync();
            game.SetTurn(caster);
        }
        var board = LiveUntapHoldSpellGame.ArrangeLands(game, variant == Variant.Copy ? [caster, table.You] : [caster]);

        var original = await SelfCastEventGame.Cast(game, caster, card);
        if (countered)
        {
            await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
            await game.ResolveAsync();
            using (game.Game.EnterScope())
            {
                var land = (Permanent)caster.Zones.Battlefield.GetCards().Single(land => land.Name == "Island");
                Assert.False(UntapStepRestrictions.ShouldSkipUntap(land, caster));
                game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Hand, table.Owner);
            }
            await SelfCastEventGame.Cast(game, caster, card);
        }
        if (variant == Variant.Copy)
            using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, table.You);
        await game.ResolveAsync();
        if (replaced) Assert.Equal(ZoneType.Exile, card.Zone);

        await board.Then();
        Assert.Equal(board.Expected, board.Observe());
    }
}
