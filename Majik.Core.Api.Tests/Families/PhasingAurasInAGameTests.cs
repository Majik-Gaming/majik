using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class PhasingAurasInAGameTests
{
    internal static bool Selects(CardEntity card) =>
        card.OracleText?.Contains("Enchanted creature phases out.", StringComparison.Ordinal) == true
        && NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces[0].Abilities
            .OfType<ActivatedAbilityDef>().Any(IsPhaseAbility) == true;

    private static bool IsPhaseAbility(ActivatedAbilityDef ability) =>
        ability.Effect is EffectDef.PhaseOut { Who: Affected.AttachedHost { Attachment: Attachment.Enchanted } };

    public static TheoryData<string, int> Cards()
    {
        var cases = new TheoryData<string, int>();
        foreach (var card in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue).Where(Selects))
        {
            cases.Add(card.Name, 2);
            cases.Add(card.Name, 4);
        }
        return cases;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EnchantAndPhaseTogether(string name, int seats) => Play(name, seats);

    internal static async Task Play(string name, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var aura = (Permanent)game.Place(you, name, ZoneType.Hand);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var land = (Permanent)game.Place(game.Bob, "Forest");
        game.Script(you).OtherTargets = request =>
        {
            Assert.Contains(host, request.LegalCandidates);
            Assert.DoesNotContain(land, request.LegalCandidates);
            return [host];
        };
        game.AddMana(you, KeywordLines.Mana(aura.ManaCost));
        Assert.True(await game.CastAsync(you, aura));
        await game.ResolveAsync();
        Assert.Same(host, aura.AttachedTo);

        game.SetTurn(game.Bob, StepStateType.End);
        var activation = Assert.Single(aura.Abilities.OfType<ActivatedAbility>(),
            ability => ability.Definition is ActivatedAbilityDef frame && IsPhaseAbility(frame));
        var price = Assert.Single(((ActivatedAbilityDef)activation.Definition!).Costs.OfType<CostDef.Mana>());
        game.AddMana(you, KeywordLines.Mana(price.Cost));
        Assert.True(await game.ActivateAsync(you, activation));
        await game.ResolveAsync();
        Assert.Equal(game.Bob.Id, host.Phasing?.ReturnControllerId);
        Assert.Equal(host.Ref, aura.Phasing?.IndirectRoot);

        await game.RunTurnAsync(you);
        Assert.True(host.IsPhasedOut);
        Assert.True(aura.IsPhasedOut);
        await game.RunTurnAsync(game.Bob, turn: 3);
        Assert.True(host.IsPresentOnBattlefield);
        Assert.Same(host, aura.AttachedTo);
    }
}
