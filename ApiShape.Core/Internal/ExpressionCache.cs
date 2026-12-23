namespace ApiShape.Internal;

/// <summary>
/// Parsed expressions by text, up to a limit. When full, adding one drops an expression that has not been used since the
/// last time room was needed (second chance), so one-off expressions from clients cannot push out, or lock out, the ones
/// in use. A dropped expression takes its plans with it. Hits take no lock.
/// </summary>
internal sealed class ExpressionCache(int limit)
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Queue<Entry> _candidates = new(); // guarded by _evictionLock; holds exactly the cached entries
    private readonly Lock _evictionLock = new();

    public int Count => _entries.Count;

    public bool Contains(string expression) => _entries.ContainsKey(expression);

    public bool TryGet(string expression, [NotNullWhen(true)] out ParsedFieldSelection? parsed)
    {
        if (!_entries.TryGetValue(expression, out var entry))
        {
            parsed = null;
            return false;
        }

        // Written only when it changes: a hot entry is shared by every core.
        if (!entry.Used)
            entry.Used = true;
        parsed = entry.Parsed;
        return true;
    }

    /// <summary>Caches <paramref name="parsed"/>, or returns what another thread cached for the same text first.</summary>
    public ParsedFieldSelection Add(string expression, ParsedFieldSelection parsed)
    {
        if (limit == 0)
            return parsed;

        lock (_evictionLock)
        {
            if (_entries.TryGetValue(expression, out var existing))
                return existing.Parsed;

            while (_candidates.Count >= limit)
            {
                var candidate = _candidates.Dequeue();
                if (candidate.Used)
                {
                    candidate.Used = false;
                    _candidates.Enqueue(candidate);
                }
                else
                {
                    _entries.TryRemove(candidate.Expression, out _);
                }
            }

            var entry = new Entry(expression, parsed);
            _candidates.Enqueue(entry);
            _entries[expression] = entry;
            return parsed;
        }
    }

    private sealed class Entry(string expression, ParsedFieldSelection parsed)
    {
        public readonly string Expression = expression;
        public readonly ParsedFieldSelection Parsed = parsed;
        public volatile bool Used;
    }
}
