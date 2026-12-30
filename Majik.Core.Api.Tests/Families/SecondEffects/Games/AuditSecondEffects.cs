using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

/// <summary>The four faults of the audit of 2026-12-26.</summary>
internal sealed class AuditSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        UrzaGame(SecondEffect.CopyOfManaOperand, "copy"),
        UrzaGame(SecondEffect.CopyOfManaOperand, "Controller"),
        UrzaGame(SecondEffect.NewSubtypeOfManaOperand, "Subtypes"),
        UrzaGame(SecondEffect.CopyOfManaOperand, "Types"),
        Game(SecondEffect.AlternatePriceUnderPlayPermission,
            new("modal-triggered", "operand/unpriced play permission", "alternative price", ReadTime.Offer),
            "ability[0].Effect.Modes[0].Effect",
            new EffectDef.ExileTopForPlay(2) { Expiry = ExilePlayExpiry.EndOfYourNextTurn },
            typeof(UnpricedPlayPermissionInAGameTests), nameof(UnpricedPlayPermissionInAGameTests.ThePrintedPriceIsOfferedAndPaid),
            [SecondEffectAuditTests.Dragon, SecondEffectAuditTests.Fireblast, "FromExile", "{0}", ZoneType.Exile, 4, 2]),
        Game(SecondEffect.CounterCancellationDuringDeath,
            new(TriggeredKeywordFamily.FamilyName, "source/undying", "counter cancellation", ReadTime.PreCheck), "ability[0]",
            new AbilityDef.Keyword(UndyingFactory.Keyword), typeof(SecondEffectAuditTests),
            nameof(SecondEffectAuditTests.UndyingReadsTheCountersBeforeTheyCancel), []),
    ];

    private static SecondEffectGame UrzaGame(SecondEffect effect, string characteristic)
    {
        var audit = SecondEffectAuditTests.Case(effect);
        var frame = (TapManaDef)SecondEffectAuditTests.ReadCitedLine(audit).Single();
        var copy = effect == SecondEffect.CopyOfManaOperand;
        return Game(effect, new(ConditionalLandManaFamily.FamilyName, "operand/mana condition", characteristic, ReadTime.Mana),
            "ability[0].Alternate", frame.Alternate!, typeof(BattlefieldCurrentTypesInAGameTests),
            copy ? nameof(BattlefieldCurrentTypesInAGameTests.TronCountsACopyOfTheMissingLand)
                : nameof(BattlefieldCurrentTypesInAGameTests.TronDoesNotCountALandMadeIntoAnIsland),
            copy ? [SecondEffectAuditTests.Plant, SecondEffectAuditTests.Mine, SecondEffectAuditTests.Tower, 2]
                : [SecondEffectAuditTests.Plant, SecondEffectAuditTests.Mine, SecondEffectAuditTests.Tower]);
    }

    // The card, citation and helpers are those the audit's game bodies arrange.
    private static SecondEffectGame Game(SecondEffect effect, ReadKey key, string slot, object node, Type type, string method, object[] row)
    {
        var audit = SecondEffectAuditTests.Case(effect);
        return new(key, audit.Card, audit.Citation, slot, node, type, method, row, [audit.Helper, .. audit.OtherCards]);
    }
}
