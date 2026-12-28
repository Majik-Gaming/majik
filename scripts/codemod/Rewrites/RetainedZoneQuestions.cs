using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Majik.Codemod.Rewrites;

/// <summary>Zone questions where an absent permanent still retains its identity and state (CR 702.26d).</summary>
internal static class RetainedZoneQuestions
{
    public static string? Reason(FileContext file, SyntaxNode site, ExpressionSyntax? expression)
    {
        var member = file.Model.GetEnclosingSymbol(site.SpanStart);
        while (member is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction })
            member = member.ContainingSymbol;
        var type = member?.ContainingType;
        var method = member?.AssociatedMemberName();
        var receiver = expression switch
        {
            MemberAccessExpressionSyntax access => access.Expression,
            ConditionalAccessExpressionSyntax access => access.Expression,
            _ => null,
        };
        var receiverSymbol = receiver is null ? null : file.Model.GetSymbolInfo(receiver).Symbol;

        if (receiverSymbol is IFieldSymbol && (method is "Sync" or "Attach" or "ActiveGate" or "DefaultActiveGate" or "OnTurnStarted"
            || site.Ancestors().OfType<VariableDeclaratorSyntax>().Any(v =>
                file.Model.GetDeclaredSymbol(v) is ILocalSymbol { Name: "shouldBeActive" })))
            return "registration lifetime survives phasing and unrelated zone moves";

        if (method == "IsActive" && EndsWhenInactive(type))
            return "effect lifetime uses IsActive to expire the retained effect";

        if (receiverSymbol is ILocalSymbol or IParameterSymbol && FollowsSacrifice(file, site, receiverSymbol))
            return "post-sacrifice check records whether the object physically left";

        if (receiverSymbol is not null && TakesOutOfTheBattlefieldList(file, site, receiverSymbol))
            return "zone membership for removal from a physical container";

        // In these readers the source's zone records identity, history or state that may
        // change while it is away. Match the declaring member, independent of file placement.
        return (type?.ToDisplayString(), method) switch
        {
            ("Majik.Core.Cards.Card", _) => "card movement, retained state or departure history",
            ("Majik.Core.Cards.Permanent", "IsFlipped" or "HasLeftTheBattlefield" or "AttachAura" or "SetPhasedStatus" or "MarkFaceDown" or "ClearFaceDownState" or "GetEffectiveLoyalty") =>
                "physical state or attachment retained across phasing",
            ("Majik.Core.Cards.TrackedObject", _) => "tracked object identity survives phasing",
            ("Majik.Core.Cards.BattlefieldRegistrations", _) or
                ("Majik.Core.CardData.KeywordBinder", "BindNumbered" or "BindProwess") or
                ("Majik.Core.CardData.SagaBinder", "Bind") => "registration lifetime survives phasing",
            ("Majik.Core.Cards.SeatCardView", _) => "public view of retained state",
            ("Majik.Core.Cards.CardNames", "Current") or
                ("Majik.Core.Cards.Creature", "GetPower" or "GetToughness") or
                ("Majik.Core.Mana.ManaUnit", "IsTreasureSource") or ("Majik.Core.Abilities.TapFacts", _) =>
                "characteristic, damage or mana read needs the last known view when absent",
            ("Majik.Core.Definitions.SelectedFaces", "PhysicalSelection" or "CopyOn") or
                ("Majik.Core.Effects.CreatureTypes", "ChosenFor") or
                ("Majik.Core.CardData.CardNameChoice", "ChosenFor") or
                ("Majik.Core.CardData.MDFCs.MdfcState", "RequireOutsideBattlefield") =>
                "physical face, copiable values or choice retained from entry",
            ("Majik.Core.Tokens.TokenFactory.PreparedCopy", "Dispose") or
                ("Majik.Core.Primitives.ReturnTransformed", "ReturnAsync" or "ExileThenReturnAsync") =>
                "entry bookkeeping tests where the object actually ended up",
            ("Majik.Core.CardData.OracleSpellBinder", "MoveToGraveyard") => "zone membership for removal from a physical container",
            ("Majik.Core.Zones.Zone", _) => "zone container identity",
            ("Majik.Core.Services.ZoneService", _) => "zone transfer, entry identity or rollback",
            ("Majik.Core.Services.EntryBatch", _) => "entry record and retained state",
            ("Majik.Core.Game.Proposals.PaidCosts", _) =>
                "payment rollback restores retained state",
            ("Majik.Core.Payments.ProducedMana", _) => "payment rollback restores retained state",
            ("Majik.Core.Game.CastCheckpoint", _) => "cast rollback restores retained state",
            ("Majik.Core.Game.Game", "EndFailedGoadDurations" or "ExpireGoads" or "RestoreGoadIndex" or "RestoreGoadsFrom") =>
                "goad expiration or copying also updates the retained object",
            ("Majik.Core.Game.Game", "LeaveWithEverything" or "CommanderCardsOf" or "RevealFaceDownAtGameEnd") =>
                "identity lookup for cleanup or records",
            ("Majik.Core.Effects.CopyGifts", "AwaitsEntry") => "copy waits for physical entry",
            ("Majik.Core.Effects.ControlGrant", "Settle") => "control handback may occur while phased out",
            ("Majik.Core.Effects.DefinedEffect", "StillUnderControl") => "duration expiration on the retained object",
            ("Majik.Core.Effects.StaticAbilityEffect", "HasEnded" or "NoteRegistered") =>
                "registration lifetime survives phasing",
            ("Majik.Core.CardData.Factories.EldraziMimicFactory", _) when receiverSymbol is ILocalSymbol { Name: "src" } =>
                "named entrant's characteristics need a last known read",
            ("Majik.Core.CardData.Factories.BloodchiefAscensionFactory", _) when site.Parent is ConditionalExpressionSyntax =>
                "intervening-if needs the counter count as the source phased out",
            ("Majik.Core.CardData.Factories.IndomitableCreativityFactory", "ResolveAsync")
                when receiverSymbol is IFieldSymbol { ContainingType.IsTupleType: true, Name: "Permanent" } =>
                "post-destruction filter records which objects physically left",
            ("Majik.Core.Definitions.EffectDef.IfYouDo", "Resolve") when site is BinaryExpressionSyntax =>
                "post-action check records whether the object physically left",
            ("Majik.Core.Definitions.ConditionDef.SourceWasKicked", "WasKicked") =>
                "conditional read needs the last known object",
            ("Majik.Core.Stack.Stack", "NameSourceObject") => "stack entry records source identity",
            ("Majik.Core.Abilities.TriggeredAbility", "SourceController") or
                ("Majik.Core.Abilities.TriggeringObject", "Defender") or
                ("Majik.Core.Abilities.ResolutionContext", "IsStillThatPermanent" or "SnapshotSharedSlotControllers") =>
                "slice 2b must choose live presence or last known identity",
            ("Majik.Core.Api.StateSnapshotter", _) => "slice 5 must choose retained public state and last known characteristics",
            ("Majik.Core.Api.RemoteAgent", _) => "slice 2b and slice 5 must choose action eligibility or retained public state",
            _ => null,
        };
    }

    private static bool FollowsSacrifice(FileContext file, SyntaxNode site, ISymbol receiver)
    {
        var guard = site.Ancestors().OfType<IfStatementSyntax>().FirstOrDefault();
        if (guard is null || !guard.Condition.Span.Contains(site.Span) || guard.Parent is not BlockSyntax block)
            return false;

        var index = block.Statements.IndexOf(guard);
        if (index < 1 || block.Statements[index - 1] is not ExpressionStatementSyntax
            { Expression: AwaitExpressionSyntax awaited })
            return false;

        foreach (var call in awaited.Expression.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
        {
            if (file.Model.GetOperation(call) is not IInvocationOperation { TargetMethod: var method } operation ||
                method.Name is not ("SacrificeAsync" or "SacrificeIfYouControlAsync") ||
                !Roslyn.IsType(method.ContainingType, "Majik.Core.Primitives", "Fx"))
                continue;

            var permanent = operation.Arguments.FirstOrDefault(argument => argument.Parameter?.Name == "permanent");
            if (permanent?.Syntax is ArgumentSyntax argumentSyntax &&
                SymbolEqualityComparer.Default.Equals(file.Model.GetSymbolInfo(argumentSyntax.Expression).Symbol, receiver))
                return true;
        }
        return false;
    }

    // CR 702.26d. The battlefield's list holds a phased-out permanent too, so the question before a
    // removal is which list the card is in.
    private static bool TakesOutOfTheBattlefieldList(FileContext file, SyntaxNode site, ISymbol receiver)
    {
        if (site.Parent is not IfStatementSyntax guard || guard.Condition != site) return false;
        var statement = guard.Statement is BlockSyntax { Statements: [var first, ..] } ? first : guard.Statement;
        return statement is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call }
            && file.Model.GetOperation(call) is IInvocationOperation { TargetMethod.Name: "RemoveCard" } removal
            && removal.Arguments is [{ Syntax: ArgumentSyntax removed }]
            && SymbolEqualityComparer.Default.Equals(file.Model.GetSymbolInfo(removed.Expression).Symbol, receiver);
    }

    private static bool EndsWhenInactive(INamedTypeSymbol? type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (!current.GetMembers("HasEnded").OfType<IMethodSymbol>().Any(m => m.Parameters.Length == 0))
                continue;
            return Roslyn.IsType(current, "Majik.Core.Effects", "ContinuousEffect");
        }
        return false;
    }

    private static string AssociatedMemberName(this ISymbol member) => member is IMethodSymbol { AssociatedSymbol: { } property }
        ? property.Name : member.Name;
}
