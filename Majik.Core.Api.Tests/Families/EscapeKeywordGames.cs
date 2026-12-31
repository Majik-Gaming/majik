using Majik.Core.Api.Tests.NodePilot;
using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of <see cref="EscapeKeywordFamily"/> (CR 702.138a): a claimed card in the graveyard is offered, is cast for
/// its printed cost with exactly the printed number of other cards exiled from its owner's graveyard, and resolves.
/// </summary>
[PlaysFamily(EscapeKeywordFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class EscapeKeywordGames
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>
    {
        ["Sentinel's Eyes"] = "#4895: the card is refused until its text as an Aura is proved in a game.",
    };

    public static TheoryData<string> Cards() => FamilyRegistry.LineFamily(EscapeKeywordFamily.FamilyName).Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(Play, canPlay: name => !NotYet.ContainsKey(name));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimedCard_IsCastForItsEscapeCost(string name) => Play(name);

    private static async Task Play(string name)
    {
        using var game = Table.New();
        var (you, foe) = (game.Alice, game.Bob);
        game.SetTurn(you);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var printed = PrintedCastCostParser.Escape(row.OracleText!.Split('\n')
            .Single(line => line.StartsWith("Escape—", StringComparison.Ordinal)));
        var (cost, others) = (printed!.ManaCost, printed.ExileCount);
        for (var i = 0; i < 3; i++) game.Place(you, "Island", ZoneType.Library);
        game.Place(foe, "Grizzly Bears", ZoneType.Graveyard);
        var card = (Card)game.Place(you, name, ZoneType.Graveyard);
        // An Aura needs something to enchant to be cast at all (CR 601.2c, 303.4a).
        game.Place(you, "Grizzly Bears");
        var paid = Enumerable.Range(0, others - 1).Select(_ => game.Place(you, "Island", ZoneType.Graveyard)).ToList();
        game.AddMana(you, cost.ToBraceString());

        KeywordLines.Offer(game, you).CastOptions.Should()
            .NotContain(o => o.CardInstanceId == card.InstanceId, "one other card too few is in the graveyard (CR 601.2h)");
        paid.Add(game.Place(you, "Island", ZoneType.Graveyard));
        KeywordLines.Offer(game, you).CastOptions.Should().Contain(o => o.CardInstanceId == card.InstanceId);

        var script = game.Script(you);
        if (card.Definition?.Faces[0].Abilities.Any(frame => frame is EscapedEntryCountersDef { OrKind: not null }) == true)
            script.QueueYesNo(false);
        async Task Escape()
        {
            game.SetAgent(you, new OthersTargetsAgent(script, you));
            (await game.ActAsync(you, new PriorityAction.CastSpell(card, [],
                AlternativeCost: new EscapeAlternativeCost(cost, others, card)))).Should().BeTrue($"{name} escapes");
            game.SetAgent(you, script);
        }

        await Escape();
        paid.Should().OnlyContain(c => c.Zone == ZoneType.Exile);
        you.ManaPool.IsEmpty.Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(card is Permanent ? ZoneType.Battlefield : ZoneType.Graveyard);
        if (card is Permanent) return;

        // CR 702.138a: an escaped instant or sorcery can escape again once it has resolved.
        game.Place(you, "Island", ZoneType.Library);
        game.Place(foe, "Grizzly Bears", ZoneType.Graveyard);
        var next = Enumerable.Range(0, others).Select(_ => game.Place(you, "Island", ZoneType.Graveyard)).ToArray();
        game.AddMana(you, cost.ToBraceString());
        await Escape();
        next.Should().OnlyContain(c => c.Zone == ZoneType.Exile);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>Targets an opponent or their object so the spell leaves the caster's payment cards available.</summary>
    private sealed class OthersTargetsAgent(ScriptedAgent script, Player you) : StubAgent, IPlayerAgent
    {
        public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext context, TargetRequest request, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<object>>([.. request.LegalCandidates
                .OrderBy(candidate => candidate switch
                {
                    ICard card => ReferenceEquals(card.Owner, you),
                    Player player => ReferenceEquals(player, you),
                    _ => false,
                }).Take(Math.Max(request.MinTargets, 1))]);

        public Task<IReadOnlyList<object>> ChooseAsync(GameContext context, ChoiceRequest request, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<object>>([.. request.Candidates.Take(Math.Max(request.Min, 1))]);

        public Task<Majik.Core.Payments.PaymentAnswer> ChoosePaymentAsync(
            GameContext context, Majik.Core.Payments.PaymentRequest request, CancellationToken ct) =>
            script.ChoosePaymentAsync(context, request, ct);
    }
}
