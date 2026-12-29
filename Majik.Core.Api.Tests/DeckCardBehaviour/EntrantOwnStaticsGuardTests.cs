using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "Guard")]
public sealed class EntrantOwnStaticsGuardTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DevoidEntryReadsAnotherColorlessCreatureOfTheEnteringController(bool hasAlly)
    {
        using var game = new TestGame(playersGame: true);
        game.Place(game.Bob, "Ornithopter");
        if (hasAlly) game.Place(game.Alice, "Ornithopter");
        var entrant = (Permanent)game.Place(game.Alice, "Eldrazi Aggressor", ZoneType.Hand);
        using var scope = game.Game.EnterScope();
        var move = new ZoneMoveIntent(entrant, ZoneType.Hand, ZoneType.Battlefield, game.Alice);

        var before = LegacyBoard.EntryCharacteristics(move, CharacteristicSet.Colors | CharacteristicSet.Abilities);
        Assert.NotNull(before);
        Assert.Empty(before.Colors);
        Assert.Equal(hasAlly, before.HasKeyword("Haste"));

        await game.Services.Zones.MoveCardAsync(entrant, ZoneType.Hand, ZoneType.Battlefield,
            Majik.Core.Abilities.ResolutionContext.For(game.Alice, null, game.Context(game.Alice), null), game.Alice);
        var after = LegacyBoard.Capture(game.Game).Compute()[entrant.Ref];
        Assert.Empty(after.Colors);
        Assert.Equal(hasAlly, after.HasKeyword("Haste"));
    }

    [Fact]
    public async Task PlayableDefinitionsWithEntryStaticsAgreeWithTheirArrivedObject()
    {
        var checkedCards = 0;
        var discrepancies = new List<string>();
        foreach (var row in EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue))
        {
            if (row.IsAnotherPrinting || NamedCardFactory.DefinitionOf(row.Name)?.Faces[0] is not { } face
                || row.Print.Faces[0].Printed.HasSubtype(CardSubtype.Aura)) continue; // CR 303.4f: no legal host on an empty battlefield.
            var writes = face.EntryStatics.Writes;
            using var game = new TestGame(playersGame: true);
            if (game.Game.CreateCard(game.Alice, row.Name) is not Permanent entrant) continue;
            game.Place(game.Alice, entrant, ZoneType.Hand);
            game.AnswerReadAhead(game.Alice, entrant);
            game.Script(game.Alice).QueueYesNo(false); // Riot and unleash.
            using var scope = game.Game.EnterScope();
            var move = new ZoneMoveIntent(entrant, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            // CR 614.12: the comparison uses the entry after its unconditional, fixed counter replacements.
            foreach (var counters in face.Abilities.OfType<OwnEntryCountersDef>())
                if (counters is { Condition: null, Amount: QuantityDef.Fixed })
                    move = counters.ReplacementFor(entrant).Replace(move, []) ?? move;
            var before = LegacyBoard.EntryCharacteristics(move, writes);
            await game.Services.Zones.MoveCardAsync(entrant, ZoneType.Hand, ZoneType.Battlefield,
                Majik.Core.Abilities.ResolutionContext.For(game.Alice, null, game.Context(game.Alice), null), game.Alice);
            // A frame that changes its own permanent and does not say so in EntryStatics is not read on entry.
            foreach (var effect in game.Services.Effects.RegisteredEffects)
                if (effect.ChangesCharacteristics && ReferenceEquals(effect.StaticAbilityOf, entrant)
                    && effect is IDefinedEffect { Def: var def } && EntryStaticAbilities.CanReachSource(def.Affects) && effect.IsLive()
                    && def.Parts.Aggregate(CharacteristicSet.None, (all, part) => all | part.Changes) is var written
                    && (written & ~writes) != 0)
                    discrepancies.Add($"{row.Name}: a static that writes {written} is missing from the entry's {writes}");
            if (writes == CharacteristicSet.None) continue;
            checkedCards++;

            if (!entrant.IsPresentOnBattlefield || before is null)
            {
                discrepancies.Add($"{row.Name}: no projected or arrived permanent");
                continue;
            }

            var after = LegacyBoard.Capture(game.Game).Compute()[entrant.Ref];
            if (!before.Types.SetEquals(after.Types) || !before.Subtypes.SetEquals(after.Subtypes)
                || !before.Supertypes.SetEquals(after.Supertypes) || !before.Colors.SetEquals(after.Colors)
                || !Keywords(before).SetEquals(Keywords(after)))
                discrepancies.Add($"{row.Name}: types, colors or keywords differ");
            // Entry counters and characteristics that count the entrant can change its live size.
            if (entrant.Counters.All.Count == 0 && (before.Power, before.Toughness) != (after.Power, after.Toughness))
                discrepancies.Add($"{row.Name}: size {before.Power}/{before.Toughness} became {after.Power}/{after.Toughness}");
        }
        output.WriteLine($"Compared {checkedCards} playable definitions.");
        Assert.True(checkedCards > 0);
        Assert.Empty(discrepancies);

        static HashSet<AbilityDef.Keyword> Keywords(ObjectCharacteristics row) =>
            row.Abilities.Select(ability => ability.Def).OfType<AbilityDef.Keyword>().ToHashSet();
    }
}
