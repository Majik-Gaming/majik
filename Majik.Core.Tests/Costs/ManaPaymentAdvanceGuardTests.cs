using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.Costs;

[Trait("Category", "Guard")]
public sealed class ManaPaymentAdvanceGuardTests
{
    [Fact]
    public void AdvanceExplainsEachDiscardedOrder()
    {
        const string path = "Majik.Core/Payments/ManaPaymentState.cs";
        var method = SyntaxFactory.ParseCompilationUnit(Ratchet.Working.Read(path)!)
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "Advance");
        var exits = method.DescendantNodes().OfType<StatementSyntax>().Where(s =>
            s.IsKind(SyntaxKind.YieldBreakStatement) || s.IsKind(SyntaxKind.ContinueStatement)
            || s is ReturnStatementSyntax { Expression: CollectionExpressionSyntax { Elements.Count: 0 } });
        foreach (var exit in exits)
        {
            var reason = exit.GetTrailingTrivia().ToFullString();
            Assert.True(reason.Contains("Refused:", StringComparison.Ordinal)
                || exit.Parent is BlockSyntax block && block.Statements.TakeWhile(s => s != exit)
                    .LastOrDefault()?.ToString() == "undecided?.Invoke();"
                || exit.Parent is IfStatementSyntax condition && condition.Condition.ToString().Contains(
                    "KeepsIntrinsicMana(land, basic, undecided)", StringComparison.Ordinal),
                $"Advance drops an order without a verdict at {exit.Parent}");
        }
    }

    [Fact]
    public void OpaqueReadAfterAnEnergyPaymentIsUndecided()
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var first = game.Place(payer, "Ornithopter");
        var second = game.Place(payer, "Island");
        ((Permanent)first).ClearSummoningSickness();
        var price = new ManaAbility(first, payer, ManaCost.Parse("{C}"), ManaRead.Cost(static () => true),
            ManaAbilityCosts.PayEnergy(1));
        var uncheckedRead = new ManaAbility(second, payer, ManaCost.Parse("{U}"), static () => true);
        payer.GainEnergy(1);

        var (_, paid) = Assert.Single(ManaPaymentState.Start(payer).Advance(price, ManaSpendContext.None));
        var skipped = 0;
        Assert.Empty(paid.Advance(uncheckedRead, ManaSpendContext.None, undecided: () => skipped++));
        Assert.Equal(1, skipped);
    }
}
