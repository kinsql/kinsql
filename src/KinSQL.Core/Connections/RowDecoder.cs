using KinSQL.Core.Results;

namespace KinSQL.Core.Connections;

/// <summary>Writes the values of a row as the database shows them, without losing anything.</summary>
public abstract class RowDecoder
{
    public abstract IReadOnlyList<ResultColumn> Columns { get; }

    /// <summary>Adds the cells of the row where the reader is.</summary>
    public abstract void Read(RowWriter row);
}
