using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(TurnProhibitionActivationFamily.FamilyName)]
public sealed class TurnProhibitionActivationProofTests
{
    private static readonly TurnProhibitionActivationFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame { get; } = CardLineGame.OfCard(Play);

    public static TheoryData<string> Cards() => Family.Cards();

    public static bool Plays(CardEntity card, PrintedLine line) =>
        Family.Read(card, line) is { } reading && Family.Define(reading) is [var frame]
        && NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces is [var face] && face.Abilities.Contains(frame);

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task APaidActivationImposesItsPrintedRestriction(string card) => Play(card);

    private static async Task Play(string card)
    {
        var line = Assert.Single(Family.LinesOf(card)).Text;
        foreach (var seats in new[] { 2, 4 })
        {
            if (line.EndsWith("activated abilities can't be activated this turn.", StringComparison.Ordinal))
                await PlayTapBan(card, seats);
            else if (line.EndsWith("can't gain life this turn.", StringComparison.Ordinal))
                await RoilingVortexInAGameTests.PlayLifeProhibition(card, seats, teams: seats == 4, changeControl: false, copy: false);
            else
                await TurnProhibitionsInAGameTests.PlayCastingProhibition(card, seats);
        }
    }

    private static async Task PlayTapBan(string name, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        using var scope = game.Game.EnterScope();
        var source = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();
        Assert.True(source.IsTapped);
        Assert.Equal(2, game.Alice.EnergyCounters);

        await game.RunTurnAsync(game.Alice, turn: 2);
        game.SetTurn(game.Bob, StepStateType.PreCombatMain, turn: 3);
        var target = PermanentBanGame.Druid(game, game.Bob);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef frame && TurnProhibitionActivationFamily.IsTapBan(frame.Effect));
        Assert.True(await game.ActivateAsync(game.Alice, ability, target));
        await game.ResolveAsync();
        Assert.True(target.IsTapped);
        Assert.Equal(1, game.Alice.EnergyCounters);

        var mana = Assert.Single(target.Abilities.OfType<IManaAbility>());
        Assert.True(ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana));
        Assert.False(game.Services.Effects.HasRestriction(target, CombatRestriction.CannotAttack));
        Assert.False(game.Services.Effects.HasRestriction(target, CombatRestriction.CannotBlock));
        await game.RunTurnAsync(game.Alice, turn: 4);
        Assert.False(ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana));
    }
}
