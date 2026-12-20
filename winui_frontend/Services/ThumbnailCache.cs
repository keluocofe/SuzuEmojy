using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SuzuEmojy.WinUI.Services;

// Accessed on the owning UI dispatcher, including continuations after awaits.
// In-flight requests have separate lifetimes from the LRU of successful decodes.
internal sealed class ThumbnailCache<TKey, TValue>(int capacity) where TKey : notnull where TValue : class
{
    private sealed class Request
    {
        internal readonly CancellationTokenSource Lifetime = new();
        internal readonly Task<TValue?> Work;
        internal int Readers;

        internal Request(TKey key, Func<TKey, CancellationToken, Task<TValue?>> decode)
        {
            Work = decode(key, Lifetime.Token);
        }
    }

    private readonly Dictionary<TKey, Request> _pending = new();
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value)>> _entries = new();
    private readonly LinkedList<(TKey Key, TValue Value)> _recent = new();

    internal int Count => _entries.Count;

    internal async Task<TValue?> GetAsync(TKey key, Func<TKey, CancellationToken, Task<TValue?>> decode,
        CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (_entries.TryGetValue(key, out var hit))
        {
            _recent.Remove(hit);
            _recent.AddFirst(hit);
            return hit.Value.Value;
        }

        if (!_pending.TryGetValue(key, out var request))
        {
            request = new Request(key, decode);
            _pending.Add(key, request);
        }
        request.Readers++;
        try
        {
            var value = await request.Work.WaitAsync(cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (value is not null && _pending.TryGetValue(key, out var current) && current == request)
            {
                _pending.Remove(key);
                _entries.Add(key, _recent.AddFirst((key, value)));
                if (Count > capacity)
                {
                    _entries.Remove(_recent.Last!.Value.Key);
                    _recent.RemoveLast();
                }
            }
            return value;
        }
        finally
        {
            if (--request.Readers == 0)
            {
                if (_pending.TryGetValue(key, out var active) && active == request)
                    _pending.Remove(key);
                if (!request.Work.IsCompleted) request.Lifetime.Cancel();
                request.Lifetime.Dispose();
            }
        }
    }
}
