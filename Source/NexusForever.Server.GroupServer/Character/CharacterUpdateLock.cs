using System.Collections.Concurrent;

namespace NexusForever.Server.GroupServer.Character
{
    /// <summary>
    /// Serialises concurrent replica updates for one character across all GroupServer handlers.
    /// Entries retire as soon as their last waiter leaves, so identities do not accumulate forever.
    /// </summary>
    public static class CharacterUpdateLock
    {
        private sealed record Key(Identity Identity, string Scope);

        private sealed class Entry
        {
            public readonly object Gate = new();
            public readonly SemaphoreSlim Semaphore = new(1, 1);
            public int Users;
            public bool Retired;
        }

        private static readonly ConcurrentDictionary<Key, Entry> entries = [];

        public static async Task ExecuteAsync(Identity identity, Func<Task> action)
        {
            Key key = new(identity, "replica-update");
            Entry entry = Reserve(key);
            await entry.Semaphore.WaitAsync();
            try
            {
                await action();
            }
            finally
            {
                entry.Semaphore.Release();
                Release(key, entry);
            }
        }

        public static async Task<T> ExecuteMaterialisationAsync<T>(Identity identity, Func<Task<T>> action)
        {
            Key key = new(identity, "materialisation");
            Entry entry = Reserve(key);
            await entry.Semaphore.WaitAsync();
            try
            {
                return await action();
            }
            finally
            {
                entry.Semaphore.Release();
                Release(key, entry);
            }
        }

        private static Entry Reserve(Key key)
        {
            while (true)
            {
                Entry entry = entries.GetOrAdd(key, _ => new Entry());
                lock (entry.Gate)
                {
                    if (entry.Retired)
                        continue;
                    entry.Users++;
                    return entry;
                }
            }
        }

        private static void Release(Key key, Entry entry)
        {
            lock (entry.Gate)
            {
                entry.Users--;
                if (entry.Users != 0)
                    return;

                entry.Retired = true;
                ((ICollection<KeyValuePair<Key, Entry>>)entries)
                    .Remove(new KeyValuePair<Key, Entry>(key, entry));
                entry.Semaphore.Dispose();
            }
        }
    }
}
