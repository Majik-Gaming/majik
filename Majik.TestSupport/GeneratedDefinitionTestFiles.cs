using Majik.Core.CardText;

namespace Majik.TestSupport;

/// <summary>The committed definition inputs, or the exported texts used for a hosted packed-suite replay.</summary>
public static class GeneratedDefinitionTestFiles
{
    private const string ExportVariable = "MAJIK_TEST_DEFINITION_TEXTS";

    internal static string? Exported => Environment.GetEnvironmentVariable(ExportVariable);
    public static bool UsesData => Form == DefinitionForm.Data;
    private static DefinitionForm Form => Exported is null ? DefinitionOutput.ActiveForm : DefinitionForm.Data;
    public static string Folder => Exported ?? Path.Combine(Ratchet.RepoRoot(), DefinitionOutput.DirectoryPath);
    public static string FileName(string key) => key + DefinitionOutput.Suffix(Form);
}
