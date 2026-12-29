using Majik.Core.CardText;

namespace Majik.TestSupport;

/// <summary>The committed definition inputs.</summary>
public static class GeneratedDefinitionTestFiles
{
    public static string Folder => Path.Combine(Ratchet.RepoRoot(), DefinitionOutput.DirectoryPath);
    public static string FileName(string key) => key + DefinitionOutput.Suffix(DefinitionOutput.ActiveForm);
}
