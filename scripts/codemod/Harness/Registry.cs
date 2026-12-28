using Majik.Codemod.Rewrites;

namespace Majik.Codemod;

/// <summary>The rewrites there are. A new rewrite is a class in Rewrites/ and a line here.</summary>
public static class Registry
{
    public static IReadOnlyList<Rewrite> All { get; } =
    [
        new YouFromResolution(),
        new PermanentSource(),
        new LibraryAction(),
        new SelectBuiltBackFace(),
        new BulkZoneMoves(),
        new AwaitedDeparture(),
        new AwaitedDraws(),
        new SimultaneousWrites(),
        new ZoneTriggerConditions(),
        new FilteredObjectCosts(),
        new FilteredSpellReductions(),
        new PrintedAffinity(),
        new HandDiscardFunnel(),
        new DropDeadEventBus(),
        new ExileCastPriceArgument(),
        new RenameCastPrice(),
        new CardsWithRules(),
        new DefinitionRecordCases(),
        new DefinitionRefusals(),
        new AttachActivationFixtures(),
        new PlaceManaSourceFixtures(),
        new DepartureCases(),
        new CombatDamageAmount(),
        new FactoryByName(),
        new GeneratedCardByName(),
        new GeneratedInventoryReaders(),
        new TokenNames(),
        new CurrentTypeReads(),
        new PresentOnBattlefield(),
        new DispatchBotTargets(),
    ];
}
