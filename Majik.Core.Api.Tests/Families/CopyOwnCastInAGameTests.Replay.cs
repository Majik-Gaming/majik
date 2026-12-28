using System.Text.Json;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CopyOwnCastInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavingAtPriorityWithACopyOnStackKeepsItsEntryAndAppearance(int seats)
    {
        const int seed = 5732;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Hand, Fixture);
        GameSnapshot? snapshot = null;
        PromptDto? atCopy = null;
        string? fingerprint = null;
        Guid copyId = default;
        await table.RunAsync(prompt =>
        {
            if (live.LiveStack.Top is Spell { IsCopy: true } copy && snapshot is null)
            {
                var view = Assert.Single(live.GetState().Stack, entry => entry.Id == copy.Id);
                Assert.Equal("Spell", view.Kind);
                var card = Assert.IsType<CardSnapshotDto>(view.Card);
                Assert.Equal(Fixture, card.Name);
                Assert.False(card.IsToken);
                Assert.Equal(Line, Assert.Single(card.PrintedFaces!).OracleText);
                copyId = copy.Id;
                fingerprint = Fingerprint(live);
                atCopy = prompt;
                snapshot = live.SaveSnapshot();
            }
            return prompt.LegalActions?.CastableCardIds.Contains(source.InstanceId) == true
                ? LiveTable.Cast(source) : null;
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(snapshot);
        Assert.NotNull(atCopy);
        var token = Assert.Single(Tokens(live.Alice, Fixture));
        var tokenView = StateSnapshotter.SnapshotCard(token, live.Alice);
        Assert.True(tokenView.IsToken);
        Assert.Equal(Fixture, tokenView.Name);
        Assert.Equal(Line, Assert.Single(tokenView.FaceStatus!.SelectionSource.Faces!).OracleText);

        var prompts = new List<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(RoundTrip(snapshot), () => Position().Facade,
            game => game.SubscribePrompts(prompts.Add)).WaitAsync(HangGuard.Bound);
        Assert.Equal(copyId, Assert.IsType<Spell>(replay.LiveStack.Top).Id);
        Assert.Equal(atCopy.PlayerId, prompts.Last().PlayerId);
        Assert.Equal(atCopy.ExpectedKinds, prompts.Last().ExpectedKinds);
        Assert.Equal(fingerprint, Fingerprint(replay));

        LiveTable Position()
        {
            var alice = new Seat(Battlefield: ["Wastes"]);
            var row = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
            var printed = new CardEntity { Name = Fixture, TypeLine = "Artifact", ManaCost = "{1}", OracleText = Line, Layout = "normal" };
            var generated = DefinitionGenerator.Generate(printed);
            Assert.Empty(generated.Refusals);
            var abilities = Assert.IsType<GeneratedCard>(generated.Card).Definition.Faces[0].Abilities;
            var face = new FaceDef(SeedFaces.Printed(SeedFaces.RowFace(printed)), abilities);
            var definition = new CardDefinition(Fixture, Layout.Normal, Seq.Of(face));
            var sourceCard = (Card)DefinitionBuild.Build(definition, row.Alice);
            sourceCard.PrintedDefinition = definition;
            row.Facade.Game.Place(row.Alice, sourceCard, ZoneType.Hand);
            row.Seed = seed;
            row.KeepOpeningHands = true;
            return row;
        }
    }

    private static GameSnapshot RoundTrip(GameSnapshot snapshot) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
