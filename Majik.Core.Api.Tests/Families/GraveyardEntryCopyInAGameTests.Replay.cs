using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GraveyardEntryCopyInAGameTests
{
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task ReplayAtTheCopyQuestionKeepsTheEarlierDeath(int seats, bool choose)
    {
        var table = CopyPromptTable(seats);
        using var live = table.Facade;
        var source = Find(live.Alice.Zones.Battlefield.GetCards(), "Hill Giant");
        var ezri = Assert.IsAssignableFrom<Permanent>(Find(live.Alice.Zones.Hand.GetCards(), Ezri));
        GameSnapshot? saved = null;
        PromptDto? asked = null;
        string? pending = null;
        string? afterChoice = null;
        table.Observe = prompt =>
        {
            if (asked is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                afterChoice ??= Fingerprint(live);
        };
        table.TargetAnswer = _ => new ChooseTargetsCommand([source.InstanceId]);
        table.ChoiceAnswer = prompt =>
        {
            if (prompt.Label?.Contains("enter as a copy", StringComparison.Ordinal) != true) return null;
            asked = prompt;
            pending = Fingerprint(live);
            saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()));
            return Pick(prompt, choose);
        };
        await table.RunAsync(table.InMain(
            () => LiveTable.Cast(Find(live.Alice.Zones.Hand.GetCards(), "Lightning Bolt")),
            () => LiveTable.Cast(ezri)));
        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(source.InstanceId, OptionId(Assert.IsType<PromptDto>(asked)));

        var prompts = new List<PromptDto>();
        Permanent? restoredCard = null;
        using var replay = await GameFacade.FromSnapshot(Assert.IsType<GameSnapshot>(saved), () => CopyPromptTable(seats).Facade,
            onFacadeCreated: restored =>
            {
                restoredCard = Assert.IsAssignableFrom<Permanent>(Find(restored.Alice.Zones.Hand.GetCards(), Ezri));
                restored.SubscribePrompts(prompt => { lock (prompts) prompts.Add(prompt); });
            }).WaitAsync(HangGuard.Bound);
        PromptDto open;
        lock (prompts) open = prompts[^1];
        Assert.Equal(asked!.Label, open.Label);
        Assert.Equal(OptionId(asked), OptionId(open));
        Assert.Equal(pending, Fingerprint(replay));

        await replay.SubmitAsync(Pick(open, choose) with { PlayerId = open.PlayerId }).WaitAsync(HangGuard.Bound);

        Assert.Equal(ZoneType.Battlefield, restoredCard!.Zone);
        Assert.Equal(choose ? 3 : 2, restoredCard.GetEffectivePower());
        Assert.Equal(ezri.GetEffectivePower(), restoredCard.GetEffectivePower());
        Assert.NotNull(afterChoice);
        Assert.Equal(afterChoice, Fingerprint(replay));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheControllerCanConcedeDuringTheCopyQuestion(int seats)
    {
        var table = CopyPromptTable(seats);
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        var ezri = table.In(table.Alice, ZoneType.Hand, Ezri);
        table.PreferTargets.Add(source.InstanceId);
        Task? concession = null;
        PromptDto? retired = null;
        table.CancelPrompt = prompt => ReferenceEquals(retired, prompt);
        table.Observe = prompt =>
        {
            if (concession is not null || prompt.Label?.Contains("enter as a copy", StringComparison.Ordinal) != true)
                return;
            retired = prompt;
            concession = live.ConcedeAsync(table.Alice.Id);
        };

        await table.RunAsync(table.InMain(
            () => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Lightning Bolt")),
            () => LiveTable.Cast(ezri)));

        Assert.Empty(table.Problems);
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.True(table.Alice.HasLost);
        Assert.NotEqual(ZoneType.Battlefield, ezri.Zone);
    }

    private static LiveTable CopyPromptTable(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(352985343));
        var positions = Enumerable.Repeat(new Seat(), seats).ToArray();
        positions[0] = new Seat(Hand: ["Lightning Bolt", Ezri], Battlefield: ["Hill Giant", "Mountain", "Plains", "Plains"],
            Graveyard: ["Grizzly Bears"]);
        var table = LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared, positions);
        table.KeepOpeningHands = true;
        return table;
    }

    private static ICard Find(IEnumerable<ICard> cards, string name) => cards.Single(card => card.Name == name);
    private static Guid OptionId(PromptDto prompt) => prompt.ChoiceOptions is { Count: > 0 } choices
        ? Assert.Single(choices).Id : Assert.Single(prompt.Candidates!).InstanceId;
    private static ChoiceCommand Pick(PromptDto prompt, bool choose) =>
        new(prompt.ChoiceView!.Kind, choose ? [OptionId(prompt)] : []);
    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
