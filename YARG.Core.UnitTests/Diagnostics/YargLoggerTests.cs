using System.Collections.Concurrent;
using Cysharp.Text;
using NUnit.Framework;
using YARG.Core.Logging;

namespace YARG.Core.UnitTests.Diagnostics;

[NonParallelizable]
public class YargLoggerTests
{
    [Test]
    public void BlockedListenerAllowsProducersToEnqueueAndFlushPreservesOrder()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var messages = new ConcurrentQueue<string>();
        var id = Guid.NewGuid().ToString();
        var first = id + "-1";
        var second = id + "-2";
        var third = id + "-3";
        var listener = new CallbackListener(message =>
        {
            if (message == first)
            {
                entered.Set();
                release.Wait();
            }
            if (message.StartsWith(id, StringComparison.Ordinal))
            {
                messages.Enqueue(message);
            }
        });

        YargLogger.AddLogListener(listener);
        Task? producer = null;
        try
        {
            YargLogger.LogInfo(first);
            Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True, "Writer did not reach the listener.");
            producer = Task.Factory.StartNew(() =>
            {
                YargLogger.LogInfo(second);
                YargLogger.LogInfo(third);
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            Assert.That(producer.Wait(TimeSpan.FromSeconds(2)), Is.True,
                "Enqueue waited for a listener already writing a different message.");
            release.Set();
            YargLogger.FlushLogQueue();
            Assert.That(messages.ToArray(), Is.EqualTo(new[] { first, second, third }));
        }
        finally
        {
            release.Set();
            producer?.GetAwaiter().GetResult();
            YargLogger.RemoveLogListener(listener);
        }
    }

    private sealed class CallbackListener(Action<string> callback) : BaseYargLogListener(new MessageOnlyYargLogFormatter())
    {
        public override void WriteLogItem(ref Utf16ValueStringBuilder output, LogItem item) => callback(output.ToString());
    }
}
