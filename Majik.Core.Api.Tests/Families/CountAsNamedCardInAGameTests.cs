using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(CountAsNamedCardFamily.FamilyName)]
public sealed class CountAsNamedCardInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static TheoryData<string> Cards() => FamilyRegistry.Reader<CountAsNamedCardFamily>().Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => Play(name, 2));

    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [MemberData(nameof(Cards))]
    public Task TheBuriedCardAddsToTheNamedSpellsCount(string name) => Play(name, 4);

    private static Task Play(string name, int seats)
    {
        var text = EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!;
        var line = Assert.Single(text.Split('\n'), row => row.Contains(" count it as a card named ", StringComparison.Ordinal));
        var names = line.Split(["effects from spells named ", " count it as a card named "], StringSplitOptions.None);
        Assert.Equal(3, names.Length);
        var countingSpell = names[1];
        var countedName = names[2].TrimEnd('.');
        var effect = NamedCardFactory.DeclaredDefinitionOf(countingSpell)?.Faces[0].Spell?.Effect;
        return effect is EffectDef.WhereX { Then: EffectDef.DealDamage }
            ? CountsForDamage(name, countingSpell, countedName, seats)
            : CardsByNameInAGameTests.CountContribution(name, countingSpell, countedName, seats, exiled: false, boost: 5);
    }

    // CR 109.2, 608.2h. The counting spell sees contributions from every graveyard at resolution.
    private static async Task CountsForDamage(string contributor, string spellName, string countedName, int seats)
    {
        var withoutContributions = await Resolve(exileBeforeResolution: true);
        var withContributions = await Resolve(exileBeforeResolution: false);
        Assert.Equal(withoutContributions.Damage + withContributions.Seats, withContributions.Damage);

        async Task<(int Damage, int Seats)> Resolve(bool exileBeforeResolution)
        {
            using var game = Table.New(atLeast: seats);
            var caster = game.Alice;
            var target = game.Players[^1];
            var buried = game.Players.Select(player => game.Place(player, contributor, ZoneType.Graveyard)).ToArray();
            game.Place(caster, countedName, ZoneType.Graveyard);
            Assert.All(buried, card => Assert.False(CardNames.Has(card, countedName)));

            var spell = game.Place(caster, spellName, ZoneType.Hand);
            game.SetTurn(caster);
            game.AddMana(caster, spell.ManaCost);
            Assert.True(await game.CastAsync(caster, spell, target));
            if (exileBeforeResolution)
                foreach (var card in buried)
                    await game.Services.Zones.MoveCardAsync(card, ZoneType.Graveyard, ZoneType.Exile,
                        Core.Abilities.ResolutionContext.For(caster, null, null, chosenTargets: null));

            var life = target.LifeTotal;
            await game.ResolveAsync();
            var damage = life - target.LifeTotal;
            Assert.True(damage > 0);
            return (damage, game.Players.Count);
        }
    }
}
