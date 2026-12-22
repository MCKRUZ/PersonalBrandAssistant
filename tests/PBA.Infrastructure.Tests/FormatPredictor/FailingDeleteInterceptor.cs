using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>Throws on any DELETE against one table, so a test can prove one table's failure is isolated.
/// ExecuteDeleteAsync runs as a non-query, so the non-query hooks are the ones that fire.</summary>
internal sealed class FailingDeleteInterceptor(string table) : DbCommandInterceptor
{
    public int Fired { get; private set; }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        ThrowIfTargeted(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ThrowIfTargeted(command);
        return ValueTask.FromResult(result);
    }

    private void ThrowIfTargeted(DbCommand command)
    {
        if (command.CommandText.TrimStart().StartsWith($"DELETE FROM \"{table}\"", StringComparison.Ordinal))
        {
            Fired++;
            throw new InvalidOperationException($"simulated delete failure on {table}");
        }
    }
}
