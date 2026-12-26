namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>Counts deleted rows per table, summing a table's statements, and lists tables that failed.</summary>
internal sealed class RetentionTally
{
    private readonly Dictionary<string, int> _deleted = new(StringComparer.Ordinal);
    private readonly List<string> _failed = [];

    public IReadOnlyDictionary<string, int> Deleted => new Dictionary<string, int>(_deleted);

    public IReadOnlyList<string> Failed => _failed.ToArray();

    public void Add(string table, int count) => _deleted[table] = _deleted.GetValueOrDefault(table) + count;

    public void Fail(string table)
    {
        if (!_failed.Contains(table, StringComparer.Ordinal))
        {
            _failed.Add(table);
        }
    }
}
