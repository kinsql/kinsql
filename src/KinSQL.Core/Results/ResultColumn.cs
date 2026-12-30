namespace KinSQL.Core.Results;

/// <param name="IsNumber">Shown aligned to the right.</param>
public sealed record ResultColumn(string Name, string TypeName, bool IsNumber)
{
    /// <summary>A date or a time, whatever its exact type.</summary>
    public bool IsDate { get; } = TypeName.StartsWith("date", StringComparison.OrdinalIgnoreCase) || TypeName.StartsWith("time", StringComparison.OrdinalIgnoreCase);
}
