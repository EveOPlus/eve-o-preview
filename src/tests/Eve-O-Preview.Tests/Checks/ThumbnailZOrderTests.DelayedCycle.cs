using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Avalonia.Threading;
using EveOPreview.Configuration;
using EveOPreview.Input;
using EveOPreview.Services;
using EveOPreview.Services.Implementation;
using EveOPreview.Tests.Infrastructure;
using EveOPreview.View;
using Xunit;

namespace EveOPreview.Tests.Checks;

public sealed partial class ThumbnailZOrderTests
{
    // The private desktop cannot supply a real foreground queue. Control when
    // Windows accepts each request, while using the actual dispatcher, manager,
    // hotkey matching, preview windows and selection frames.
    private static void RunDelayedCycle(ThumbnailManager manager, IThumbnailConfiguration config,
        Preview[] views, List<nint> requests, List<(nint Source, bool Animate, nint Foreground)> minimizes,
        Action<nint> foreground, Func<nint> predicted, Func<int> cancellations, Action poll, Action<Preview> remove)
    {
        var a = views[0];
        var b = views[1];
        var c = views[2];
        var order = new SortedDictionary<int, string> { [1] = a.Title, [4] = b.Title, [9] = c.Title };
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        var changed = typeof(ThumbnailManager).GetMethod("ForegroundWindowChanged", hidden)
            .CreateDelegate<Action<nint>>(manager);
        var highlight = typeof(ThumbnailView).GetField("_isHighlightEnabled", hidden);
        void Selected(Preview expected)
        {
            Assert.Same(expected, manager.GetActiveClient());
            Assert.Same(expected, Assert.Single(views, v => (bool)highlight.GetValue(v)));
        }
        void Observe(Preview source, Preview selected)
        {
            foreground(source.Id);
            changed(source.Id);
            TestAvalonia.Pump();
            Selected(selected);
            poll();
            Selected(selected);
        }

        // A still owns foreground at the observer and the following poll.
        // Rewinding to A would make the next forward request repeat B.
        manager.CycleNextClient(true, order);
        Observe(a, b);
        Assert.Equal(c.Id, predicted());
        manager.CycleNextClient(true, order);
        Assert.Equal(new[] { b.Id, c.Id }, requests);
        Observe(b, c); // A later acceptance of the first request.
        Assert.Equal(a.Id, predicted());
        Assert.Empty(minimizes);
        changed(b.Id); // A delayed notification is only a hint.
        foreground(c.Id);
        TestAvalonia.Pump();
        Selected(c);
        AssertStack(c, b, a);
        Assert.Equal(2, requests.Count);
        if (config.MinimizeInactiveClients) Assert.Equal((a.Id, false, c.Id), Assert.Single(minimizes));
        else Assert.Empty(minimizes);

        manager.CycleNextClient(true, order);
        Observe(a, a);
        requests.Clear();
        manager.CycleNextClient(true, order);
        Observe(a, b);
        manager.CycleNextClient(false, order);
        Observe(a, a);
        Assert.Equal(new[] { b.Id, a.Id }, requests);
        Assert.Equal(c.Id, predicted());

        // Span multiple finite dispatch batches, including wrap and direction
        // changes, while acceptance lags behind the shortcut stream.
        var queue = new HotkeyDispatchQueue(action => Dispatcher.UIThread.Post(action, DispatcherPriority.Send), ex => throw ex);
        var matcher = new WindowsHotkeyMatcher(queue.Enqueue);
        matcher.Configure(new()
        {
            [ShortcutKeys.F8] = new("F8", () => manager.CycleNextClient(true, order)),
            [ShortcutKeys.F9] = new("F9", () => manager.CycleNextClient(false, order))
        }, _ => false);
        requests.Clear();
        var expected = new List<nint>();
        int cursor = 0;
        foreach (int key in new[] { 0x77, 0x78, 0x77 })
        {
            for (int press = 0; press < 16; press++)
            {
                Assert.True(matcher.Process(key, true));
                cursor = (cursor + (key == 0x77 ? 1 : 2)) % 3;
                expected.Add(views[cursor].Id);
            }
            Assert.True(matcher.Process(key, false));
            TestAvalonia.Pump();
            Assert.Equal(expected, requests);
            Observe(views[cursor], views[cursor]);
        }

        // A user switching away cancels the pending selection. Returning via
        // a different client must follow foreground without another request.
        manager.CycleNextClient(true, order);
        int count = requests.Count;
        int before = cancellations();
        foreground(999);
        changed(999);
        TestAvalonia.Pump();
        poll();
        Assert.Equal(before + 1, cancellations());
        Observe(a, a);
        Assert.Equal(count, requests.Count);

        if (!config.MinimizeInactiveClients)
        {
            Assert.Empty(minimizes);
            return;
        }

        // Replay the same 48 requests with every switch accepted. Keep all
        // confirmations and timer callbacks on this UI thread without pumping.
        var flush = typeof(ThumbnailManager).GetMethod("FlushOutgoing", hidden).CreateDelegate<Action>(manager);
        var lastMinimize = typeof(ThumbnailManager).GetField("_lastMinimize", hidden);
        void Confirm(nint id, bool repeating = true)
        {
            foreground(id);
            // Rendering a real preview can itself take longer than the repeat window.
            lastMinimize.SetValue(manager, Stopwatch.GetTimestamp() - (repeating ? 0 : Stopwatch.Frequency));
            manager.ConfirmClientForeground(id);
        }
        void SwitchTo(Preview target)
        {
            manager.SetActive(new(target.Id, target));
            Confirm(target.Id);
        }

        flush();
        requests.Clear();
        minimizes.Clear();
        for (int i = 0; i < expected.Count; i++)
        {
            var id = expected[i];
            manager.SetActive(new(id, manager.GetClientByPointer(id)));
            Confirm(id, repeating: i != 0);
            if (i == 0)
            {
                Assert.Equal((a.Id, false, b.Id), Assert.Single(minimizes));
                minimizes.Clear();
            }
            Assert.Empty(minimizes);
        }
        Assert.Equal(expected, requests);
        Selected(b);
        flush();
        flush(); // An obsolete tick cannot send another minimize.
        Assert.Equal(2, minimizes.Count);
        Assert.Contains((a.Id, false, b.Id), minimizes);
        Assert.Contains((c.Id, false, b.Id), minimizes);
        minimizes.Clear();

        SwitchTo(c);
        SwitchTo(a);
        manager.SetActive(new(b.Id, b)); // Reselect queued B while A still owns focus.
        flush();
        Assert.Empty(minimizes);
        Confirm(b.Id);
        config.SetPriorityClient(c.Title, true); // Recheck priority at dispatch.
        flush();
        Assert.Equal((a.Id, false, b.Id), Assert.Single(minimizes));
        config.SetPriorityClient(c.Title, false);
        minimizes.Clear();

        SwitchTo(c);
        foreground(999);
        poll();
        foreground(c.Id); // Returning cannot revive a cancelled minimize of B.
        flush();
        Assert.Empty(minimizes);

        SwitchTo(a);
        remove(c);
        flush();
        Assert.Null(manager.GetClientByPointer(c.Id));
        Assert.Empty(minimizes);
    }
}
