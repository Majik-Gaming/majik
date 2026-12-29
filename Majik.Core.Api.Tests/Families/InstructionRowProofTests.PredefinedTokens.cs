using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PredefinedTokensSpellGame : BoardSpellGame
{
    internal override string Row => "predefined-tokens";
    internal override string Words => "create five Treasure tokens";
    internal override IEnumerable<string> OtherWords => ["create five Treasure tokens and roll a die", "each player creates a Treasure token"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var tokens = PredefinedTokenWords.Read(words)!;
        return new(() => string.Join(",", game.Players.Select(player => tokens.Tokens(player).Count())),
            string.Join(",", game.Players.Select(player => tokens.Count * casters.Count(caster => caster == player))));
    }
}

public sealed partial class InstructionRowProofTests
{
    private const string PredefinedTokens = "predefined-tokens";

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = PredefinedTokens)]
    public Task PredefinedTokens_Baseline() => Baseline(PredefinedTokens);

    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = PredefinedTokens)]
    public Task PredefinedTokens_ControlChange() => PlayPredefinedTokens(Variant.ControlChange);

    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = PredefinedTokens)]
    public Task PredefinedTokens_ThreeSeats() => PlayPredefinedTokens(Variant.ThreeSeats);

    [Fact, ProvesFamily(F, Scenario.Copy, Partition = PredefinedTokens)]
    public Task PredefinedTokens_Copy() => PlayPredefinedTokens(Variant.Copy);

    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = PredefinedTokens)]
    public Task PredefinedTokens_Countered() => PlayPredefinedTokens(countered: true);

    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = PredefinedTokens)]
    public Task PredefinedTokens_Replaced() => PlayPredefinedTokens(doubled: true);

    private static async Task PlayPredefinedTokens(Variant variant = Variant.Plain, bool countered = false, bool doubled = false)
    {
        const string name = "Fixture Treasure Spell";
        using var game = Table.New(variant, ScenarioKit.Library);
        var (you, owner) = (Table.Of(game).You, Table.Of(game).Owner);
        var caster = variant == Variant.Copy ? owner : you;
        game.SetTurn(caster);
        var words = Game(PredefinedTokens).Words;
        var tokens = PredefinedTokenWords.Read(words)!;
        // Older single-paragraph spells still use their original reader. Play this row's own reading in every variant.
        var frame = Assert.IsType<SpellDef>(new InstructionSpellFamily().DefineSpell(
            new LineReading(InstructionSpellFamily.FamilyName, $"{PredefinedTokens};{words}")));
        var definition = CardDefinition.Sorcery(name, "{0}").Spell(static _ => { }, frame.Effect).Build();
        var card = (Card)game.Place(owner, DefinitionBuild.Build(definition, owner), ZoneType.Hand);
        if (doubled) await game.EnterAsync(caster, "Parallel Lives");

        var original = await SelfCastEventGame.Cast(game, caster, card);
        if (countered)
        {
            await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", original);
            await game.ResolveAsync();
            Assert.Empty(game.Players.SelectMany(tokens.Tokens));
            Assert.Equal(ZoneType.Graveyard, card.Zone);
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Hand, owner);
            await SelfCastEventGame.Cast(game, caster, card);
        }
        if (variant == Variant.Copy)
            using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, you);
        await game.ResolveAsync();

        foreach (var player in game.Players)
        {
            var expected = player == caster ? tokens.Count * (doubled ? 2 : 1) : 0;
            if (variant == Variant.Copy && player == you) expected += tokens.Count;
            var created = tokens.Tokens(player).ToArray();
            Assert.Equal(expected, created.Length);
            Assert.All(created, token => Assert.Same(player, token.Owner));
        }
    }
}
