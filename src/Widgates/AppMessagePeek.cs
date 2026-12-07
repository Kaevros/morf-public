using System;
using System.Collections.Generic;
using System.Windows.Threading;

namespace Widgates
{
    internal sealed class AppMessagePeek : IDisposable
    {
        private const int MaxQueueSize = 5;
        private readonly DispatcherTimer timer;
        private readonly Func<DateTimeOffset> now;
        private readonly List<AppMessage> queue = new List<AppMessage>();
        private DateTimeOffset due;
        private TimeSpan remaining;
        private bool held;
        internal AppMessage Current { get; private set; }
        internal int Seconds { get; set; }
        internal bool Active { get { return Current != null; } }
        internal bool ClockRunning { get { return timer.IsEnabled; } }
        internal bool Held { get { return held; } }
        internal int Queued { get { return queue.Count; } }
        internal TimeSpan TotalDuration { get; private set; }
        internal TimeSpan RemainingDuration
        {
            get
            {
                if (!Active) return TimeSpan.Zero;
                TimeSpan left = held ? remaining : due - now();
                return left < TimeSpan.Zero ? TimeSpan.Zero : left;
            }
        }
        internal event Action Changed;
        internal AppMessagePeek(Dispatcher dispatcher, Func<DateTimeOffset> now = null)
        {
            this.now = now ?? (() => DateTimeOffset.UtcNow); Seconds = 5;
            timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher);
            timer.Tick += (_, __) => Expire();
        }
        internal void Offer(AppMessage message, bool allowed)
        {
            if (!allowed || message == null || now() - message.Created > TimeSpan.FromSeconds(10)
                || message.Created - now() > TimeSpan.FromSeconds(2)) return;
            if (!Active) { Show(message); return; }
            if (Current.Key == message.Key) return;
            if (SameConversation(Current, message))
            {
                Current = message; Notify(); // Preserve the original deadline under a burst.
                return;
            }
            queue.RemoveAll(x => SameConversation(x, message) || now() - x.Created > TimeSpan.FromSeconds(30));
            if (queue.Count >= MaxQueueSize) queue.RemoveAt(0);
            queue.Add(message);
        }
        private static bool SameConversation(AppMessage first, AppMessage second)
        {
            return string.Equals(first.AppId, second.AppId, StringComparison.OrdinalIgnoreCase)
                && (first.Sender == second.Sender || (first.MediaTrackIdentity != null && second.MediaTrackIdentity != null));
        }
        private void Show(AppMessage message)
        {
            timer.Stop(); held = false; Current = message;
            TotalDuration = TimeSpan.FromSeconds(Seconds == 3 || Seconds == 8 ? Seconds : 5);
            remaining = TotalDuration;
            due = now() + remaining; timer.Interval = remaining; timer.Start(); Notify();
        }
        internal void Expire()
        {
            timer.Stop();
            queue.RemoveAll(x => now() - x.Created > TimeSpan.FromSeconds(30));
            if (queue.Count == 0) { Cancel(); return; }
            var next = queue[0]; queue.RemoveAt(0); Show(next);
        }
        internal void Hold()
        {
            if (!Active || held) return;
            remaining = due - now(); held = true; timer.Stop();
        }
        internal void Release()
        {
            if (!Active || !held) return;
            held = false; timer.Interval = remaining < TimeSpan.FromMilliseconds(250) ? TimeSpan.FromMilliseconds(250) : remaining;
            due = now() + timer.Interval; timer.Start();
        }
        internal void Retain(ISet<string> keys)
        {
            queue.RemoveAll(x => !x.Sample && !keys.Contains(x.Key));
            if (Current != null && !Current.Sample && !keys.Contains(Current.Key)) Expire();
        }
        internal void Filter(Func<AppMessage, bool> keep, bool reserveQuietInterval = true)
        {
            queue.RemoveAll(x => !x.Sample && !keep(x));
            if (Current == null || Current.Sample || keep(Current)) return;
            timer.Stop(); held = false; Current = null;
            queue.RemoveAll(x => now() - x.Created > TimeSpan.FromSeconds(30));
            if (queue.Count > 0)
            {
                var next = queue[0]; queue.RemoveAt(0); Show(next);
            }
            else { queue.Clear(); TotalDuration = TimeSpan.Zero; Notify(); }
        }
        internal void Cancel(bool notify = true)
        {
            bool changed = Active; Current = null; queue.Clear(); held = false; TotalDuration = TimeSpan.Zero; timer.Stop();
            if (notify && changed) Notify();
        }
        private void Notify() { if (Changed != null) Changed(); }
        public void Dispose() { Cancel(false); }
    }
}
