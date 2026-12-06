namespace NexusForever.Server.GroupServer.Group
{
    /// <summary>
    /// Serialises group creation and teardown, where no stable group id may exist for the full operation.
    /// These paths update several shared group and character rows in one unit of work, so a per-character
    /// lock cannot protect them when different clients act on the same group concurrently.
    /// </summary>
    public static class GroupMutationLock
    {
        private static readonly SemaphoreSlim semaphore = new(1, 1);

        public static async Task ExecuteAsync(Func<Task> action)
        {
            await semaphore.WaitAsync();
            try
            {
                await action();
            }
            finally
            {
                semaphore.Release();
            }
        }
    }
}
