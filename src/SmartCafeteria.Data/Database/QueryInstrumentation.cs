using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;

namespace SmartCafeteria.Data.Database;

public sealed record QueryRecord(string Sql, double ElapsedMilliseconds);

public sealed class QueryLog
{
    private readonly ConcurrentQueue<QueryRecord> _records = new();

    public IReadOnlyList<QueryRecord> Records => _records.ToArray();
    public int Count => _records.Count;
    public double TotalMilliseconds => _records.Sum(r => r.ElapsedMilliseconds);

    public void Add(string sql, double elapsedMilliseconds)
        => _records.Enqueue(new QueryRecord(sql, elapsedMilliseconds));

    public void Reset() => _records.Clear();
}

/// <summary>Opt-in, ambient SQL instrumentation for benchmarks and query-count regression tests.
/// When no QueryLog is attached, DbContext opens a plain SqliteConnection with zero overhead.</summary>
public static class QueryInstrumentation
{
    private static readonly AsyncLocal<QueryLog?> _current = new();

    public static QueryLog? Current
    {
        get => _current.Value;
        set => _current.Value = value;
    }

    public static QueryLog Capture()
    {
        var log = new QueryLog();
        _current.Value = log;
        return log;
    }

    public static void Stop() => _current.Value = null;
}

internal sealed class InstrumentedSqliteConnection : SqliteConnection
{
    private readonly QueryLog _log;

    public InstrumentedSqliteConnection(string connectionString, QueryLog log) : base(connectionString)
    {
        _log = log;
    }

    protected override DbCommand CreateDbCommand() => new InstrumentedDbCommand(base.CreateDbCommand(), _log);
}

internal sealed class InstrumentedDbCommand : DbCommand
{
    private readonly DbCommand _inner;
    private readonly QueryLog _log;
    private readonly System.Diagnostics.Stopwatch _sw = new();

    private void Record()
    {
        if (!CommandText.TrimStart().StartsWith("PRAGMA", StringComparison.OrdinalIgnoreCase))
            _log.Add(CommandText, _sw.Elapsed.TotalMilliseconds);
    }

    public InstrumentedDbCommand(DbCommand inner, QueryLog log)
    {
        _inner = inner;
        _log = log;
    }

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string CommandText { get => _inner.CommandText; set => _inner.CommandText = value; }
    public override int CommandTimeout { get => _inner.CommandTimeout; set => _inner.CommandTimeout = value; }
    public override CommandType CommandType { get => _inner.CommandType; set => _inner.CommandType = value; }
    public override bool DesignTimeVisible { get => _inner.DesignTimeVisible; set => _inner.DesignTimeVisible = value; }
    public override UpdateRowSource UpdatedRowSource { get => _inner.UpdatedRowSource; set => _inner.UpdatedRowSource = value; }
    protected override DbConnection? DbConnection { get => _inner.Connection; set => _inner.Connection = value; }
    protected override DbParameterCollection DbParameterCollection => _inner.Parameters;
    protected override DbTransaction? DbTransaction { get => _inner.Transaction; set => _inner.Transaction = value; }

    public override void Cancel() => _inner.Cancel();
    public override void Prepare() => _inner.Prepare();
    protected override DbParameter CreateDbParameter() => _inner.CreateParameter();

    public override int ExecuteNonQuery()
    {
        _sw.Restart();
        try { return _inner.ExecuteNonQuery(); }
        finally { _sw.Stop(); Record(); }
    }

    public override object? ExecuteScalar()
    {
        _sw.Restart();
        try { return _inner.ExecuteScalar(); }
        finally { _sw.Stop(); Record(); }
    }

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        _sw.Restart();
        try { return _inner.ExecuteReader(behavior); }
        finally { _sw.Stop(); Record(); }
    }

    public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken)
    {
        _sw.Restart();
        try { return await _inner.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false); }
        finally { _sw.Stop(); Record(); }
    }

    public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
    {
        _sw.Restart();
        try { return await _inner.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false); }
        finally { _sw.Stop(); Record(); }
    }

    protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken)
    {
        _sw.Restart();
        try { return await _inner.ExecuteReaderAsync(behavior, cancellationToken).ConfigureAwait(false); }
        finally { _sw.Stop(); Record(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _inner.Dispose();
        base.Dispose(disposing);
    }

    public override ValueTask DisposeAsync()
    {
        _inner.Dispose();
        return base.DisposeAsync();
    }
}
