namespace KinSQL.Core.Results;

/// <param name="IsNumber">Shown aligned to the right.</param>
public sealed record ResultColumn(string Name, string TypeName, bool IsNumber);
