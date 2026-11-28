using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace NexusForever.Database
{
    /// <summary>
    /// Identifies database failures and rate-limits repeated warnings from background work.
    /// Request handlers deliberately do not use this: their database failures still propagate to the caller.
    /// </summary>
    public static class BackgroundDatabaseFailureThrottle
    {
        private static readonly TimeSpan WarningInterval = TimeSpan.FromMinutes(1);
        private static readonly ConcurrentDictionary<string, FailureState> States = new();

        public static bool IsDatabaseFailure(Exception exception)
        {
            if (exception is AggregateException aggregate)
            {
                IReadOnlyCollection<Exception> innerExceptions = aggregate.Flatten().InnerExceptions;
                return innerExceptions.Count > 0 && innerExceptions.All(IsDatabaseFailure);
            }
            if (exception is DbException or DbUpdateException)
                return true;
            return exception.InnerException is not null && IsDatabaseFailure(exception.InnerException);
        }

        public static string GetMessage(Exception exception)
        {
            if (exception is AggregateException aggregate)
            {
                string[] messages = aggregate.Flatten().InnerExceptions
                    .Where(IsDatabaseFailure)
                    .Select(GetMessage)
                    .Distinct()
                    .ToArray();
                if (messages.Length > 0)
                    return string.Join("; ", messages);
            }

            for (Exception current = exception; current is not null; current = current.InnerException)
            {
                if (current is DbException)
                    return current.Message;
            }

            return exception.Message;
        }

        public static BackgroundDatabaseFailureNotice RecordFailure(string operation)
        {
            FailureState state = States.GetOrAdd(operation, _ => new FailureState());
            lock (state)
            {
                state.ConsecutiveFailures++;
                DateTime now = DateTime.UtcNow;
                bool shouldLog = state.ConsecutiveFailures == 1 || now >= state.NextWarningUtc;
                if (shouldLog)
                    state.NextWarningUtc = now + WarningInterval;
                return new BackgroundDatabaseFailureNotice(shouldLog, state.ConsecutiveFailures);
            }
        }

        public static void RecordSuccess(string operation)
        {
            States.TryRemove(operation, out _);
        }

        /// <summary>
        /// Run one independently scheduled database operation. A database outage ends only this attempt; the scheduler
        /// can invoke it again. Non-database exceptions still propagate so programming and integration errors stay loud.
        /// </summary>
        public static async Task RunAsync(string operation, Func<Task> action, Action<string> warning)
        {
            try
            {
                await action();
                RecordSuccess(operation);
            }
            catch (Exception exception) when (IsDatabaseFailure(exception))
            {
                BackgroundDatabaseFailureNotice notice = RecordFailure(operation);
                if (!notice.ShouldLog)
                    return;

                string state = notice.ConsecutiveFailures == 1 ? "failed" : "is still failing";
                warning($"Background database operation {operation} {state} ({notice.ConsecutiveFailures} consecutive failure(s)); "
                    + $"the server will retry on the next poll: {GetMessage(exception)}");
            }
        }

        private sealed class FailureState
        {
            public int ConsecutiveFailures { get; set; }
            public DateTime NextWarningUtc { get; set; }
        }
    }

    public readonly record struct BackgroundDatabaseFailureNotice(bool ShouldLog, int ConsecutiveFailures);
}
