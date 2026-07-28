namespace Distribuidora.DatabaseMigrator;

public sealed record ScriptDefinition(
    int Version,
    string FileName,
    string Description,
    string FullPath,
    byte[] Content,
    string ChecksumSha256,
    bool ContainsTransactionControl)
{
    public string Text => System.Text.Encoding.UTF8.GetString(Content);
}