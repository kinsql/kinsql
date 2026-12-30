namespace KinSQL.Core.Results;

/// <param name="IsBinary">The cells hold bytes and not UTF-8 text.</param>
/// <param name="IsNumber">Shown aligned to the right.</param>
public sealed record ResultColumn(string Name, string TypeName, bool IsBinary, bool IsNumber);
