using System;
using System.Collections.Generic;
using System.Threading;

namespace FactoryCompass
{
    // Independent parts of one plan, drawn side by side. The answers come back
    // in the order of the parts, so a sheet never depends on which one was
    // ready first. The caller works as well: a nested call, or a computer
    // without a spare core, simply runs in turn.
    internal static class Workers
    {
        // The game draws its frames meanwhile and needs the other half.
        static readonly int most = Math.Max(0, Math.Min(6, Environment.ProcessorCount / 2) - 1);
        static int limit = most, busy;
        // Checks compare a plan drawn in turn with one drawn side by side.
        internal static int Helpers {
            get { return Volatile.Read(ref limit); }
            set { Volatile.Write(ref limit, Math.Max(0, Math.Min(most, value))); }
        }

        sealed class Batch
        {
            internal int Count, Next, Open, Failed = int.MaxValue;
            internal Exception Problem;
            internal Action<int> Work;
            internal Func<IDisposable> Session;

            internal void Take()
            {
                while (true)
                {
                    int i = Interlocked.Increment(ref Next) - 1;
                    // Parts after a failed one would not have been reached.
                    if (i >= Count || i > Volatile.Read(ref Failed)) return;
                    try { Work(i); }
                    catch (Exception ex)
                    {
                        lock (this) if (i < Failed) { Failed = i; Problem = ex; }
                    }
                }
            }
            internal void Help(object state)
            {
                var thread = Thread.CurrentThread;
                var before = thread.Priority;
                try
                {
                    thread.Priority = ThreadPriority.BelowNormal;
                    using (Session()) Take();
                }
                finally
                {
                    thread.Priority = before;
                    Interlocked.Decrement(ref busy);
                    lock (this) { Open--; Monitor.PulseAll(this); }
                }
            }
        }

        internal static void Each(int count, Action<int> work)
        {
            var batch = new Batch { Count = count, Work = work, Session = Layout.ShareRouting() };
            for (int i = 1; i < count; i++)
            {
                if (Interlocked.Increment(ref busy) > Helpers) { Interlocked.Decrement(ref busy); break; }
                lock (batch) batch.Open++;
                ThreadPool.QueueUserWorkItem(batch.Help);
            }
            batch.Take();
            lock (batch) while (batch.Open > 0) Monitor.Wait(batch);
            if (batch.Problem == null) return;
            if (batch.Problem is OperationCanceledException) throw new OperationCanceledException();
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(batch.Problem).Throw();
        }

        internal static T[] Map<T>(int count, Func<int, T> work)
        {
            var all = new T[count];
            Each(count, i => all[i] = work(i));
            return all;
        }
    }
}
