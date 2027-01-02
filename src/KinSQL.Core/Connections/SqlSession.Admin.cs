using System.Globalization;
using KinSQL.Core.Admin;
using KinSQL.Core.Sql;

namespace KinSQL.Core.Connections;

/// <summary>The part that looks at the server itself.</summary>
public abstract partial class SqlSession
{
    /// <summary>Says how the server would run a query.</summary>
    /// <param name="sql">Only one statement.</param>
    /// <param name="measure">Runs it, to have the real times. It is only possible with what does not change anything.</param>
    /// <remarks>MySQL and MariaDB do not explain a change in a transaction that only reads, and say so.</remarks>
    /// <param name="values">Like in <see cref="Start"/>. The plan that the server gives can have them inside.</param>
    /// <exception cref="QueryRefusedException">It would change something, or it is not known that it does not.</exception>
    public Task<QueryPlan> PlanAsync(string sql, bool measure, CancellationToken cancel = default, IReadOnlyList<ParameterValue>? values = null)
    {
        sql = sql.Trim().TrimEnd(';');
        // With two, the second one would run and not be explained.
        if (SqlOutline.Read(sql, Dialect.Syntax).Statements.Count != 1) throw new ArgumentException("It has to be one statement", nameof(sql));
        var query = ReadQuery(sql, values);
        if (measure && Dialect.RefuseToRead(query.Masked) is { } refusal) throw new QueryRefusedException(refusal);
        return ReadPlanAsync(query, measure, cancel);
    }

    /// <summary>It can run a query and say how long each step took.</summary>
    public virtual bool CanMeasurePlans => true;

    protected abstract Task<QueryPlan> ReadPlanAsync(SqlQuery query, bool measure, CancellationToken cancel);

    public abstract Task<DatabaseStatistics> MeasureAsync(string schema, CancellationToken cancel = default);

    /// <summary>All the tables of a schema with their columns, and the foreign keys between them.</summary>
    public abstract Task<SchemaModel> ReadModelAsync(string schema, CancellationToken cancel = default);

    /// <summary>The sessions of the server that this user can see.</summary>
    public virtual Task<IReadOnlyList<ServerProcess>> ListProcessesAsync(CancellationToken cancel = default) => throw new NotSupportedException();

    /// <summary>What stops it, to show it before it runs.</summary>
    /// <param name="endsSession">Closes it, and does not only stop what it runs.</param>
    public virtual string StopStatement(ServerProcess process, bool endsSession) => throw new NotSupportedException();

    /// <summary>Stops what another session runs, or closes it. It changes the work of somebody, so a connection that only reads cannot do it.</summary>
    /// <returns>False if it was not there any more, or if it was already with something else.</returns>
    /// <exception cref="QueryRefusedException">The connection only reads.</exception>
    public async Task<bool> StopAsync(ServerProcess process, bool endsSession, CancellationToken cancel = default)
    {
        if (!settings.CanWrite) throw new QueryRefusedException(new(RefusalReason.ReadOnlyConnection));
        return await StopProcessAsync(process, endsSession, cancel);
    }

    protected virtual Task<bool> StopProcessAsync(ServerProcess process, bool endsSession, CancellationToken cancel) => throw new NotSupportedException();

    protected static long? Integer(string? text) => long.TryParse(text, CultureInfo.InvariantCulture, out var number) ? number : null;
    protected static double? Real(string? text) => double.TryParse(text, CultureInfo.InvariantCulture, out var number) ? number : null;
    protected static TimeSpan? Time(string? seconds) => Real(seconds) is { } value ? TimeSpan.FromSeconds(Math.Max(0, value)) : null;
    protected static DateTimeOffset? Moment(string? seconds) => Real(seconds) is { } value ? DateTimeOffset.FromUnixTimeMilliseconds((long)(value * 1000)) : null;
}
