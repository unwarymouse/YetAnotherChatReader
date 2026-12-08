using Xunit;
using Yacr.Audio.Playback;
using Yacr.Core;
using Yacr.Core.Voices;

namespace Yacr.Tests;

public class SpeakWorkerTests
{
    private sealed class FakeOutput : IAudioOutput
    {
        public readonly List<AudioClip> Played = new();
        public readonly ManualResetEventSlim Gate = new(true);   // set = playback returns immediately
        public readonly ManualResetEventSlim Started = new(false);
        public int StopCalls;

        public void Play(AudioClip clip, Action? onStarted = null)
        {
            lock (Played) Played.Add(clip);
            Started.Set();
            onStarted?.Invoke();
            Gate.Wait(10_000);
        }

        public void Stop()
        {
            Interlocked.Increment(ref StopCalls);
            Gate.Set();
        }

        public int PlayedCount { get { lock (Played) return Played.Count; } }
    }

    private static readonly VoiceInfo Voice = new("fake", "v1", "[Fake] v1");

    private static (SpeakWorker Worker, FakeEngine Engine, FakeOutput Output, List<int> Done, List<string> Failed) Make()
    {
        var engine = new FakeEngine("fake", "[Fake]");
        var output = new FakeOutput();
        var worker = new SpeakWorker(kind => kind == "fake" ? engine : null, output);
        var done = new List<int>();
        var failed = new List<string>();
        worker.ItemDone += seq => { lock (done) done.Add(seq); };
        worker.Failed += msg => { lock (failed) failed.Add(msg); };
        worker.Start();
        return (worker, engine, output, done, failed);
    }

    private static int Count<T>(List<T> list) { lock (list) return list.Count; }

    [Fact]
    public void Enqueued_text_is_synthesized_scaled_by_volume_and_played()
    {
        var (worker, engine, output, done, _) = Make();
        using var _w = worker;

        int seq = worker.Enqueue("hello", Voice, 100, 0.5f);

        Assert.True(TestDirs.WaitFor(() => Count(done) == 1));
        Assert.Equal(0, seq);
        Assert.Equal(seq, done[0]);
        Assert.Equal(1, engine.SynthCalls);
        var clip = Assert.Single(output.Played);
        Assert.Equal(new[] { 0.25f, -0.25f, 0.125f, -0.125f }, clip.Samples);
        Assert.Equal(1, worker.NextSeq);
    }

    [Fact]
    public void Blank_text_finishes_without_synth_or_playback()
    {
        var (worker, engine, output, done, _) = Make();
        using var _w = worker;

        worker.Enqueue("   ", Voice, 100, 1f);

        Assert.True(TestDirs.WaitFor(() => Count(done) == 1));
        Assert.Equal(0, engine.SynthCalls);
        Assert.Equal(0, output.PlayedCount);
    }

    [Fact]
    public void Cancelled_queued_item_is_not_played()
    {
        var (worker, _, output, done, _) = Make();
        using var _w = worker;
        output.Gate.Reset();                       // first item blocks in playback

        int first = worker.Enqueue("one", Voice, 100, 1f);
        Assert.True(output.Started.Wait(5000));
        int second = worker.Enqueue("two", Voice, 100, 1f);
        int third = worker.Enqueue("three", Voice, 100, 1f);
        worker.CancelItem(third);
        output.Gate.Set();

        Assert.True(TestDirs.WaitFor(() => Count(done) == 3));
        Assert.Equal(2, output.PlayedCount);       // first + second only
        Assert.Contains(first, done);
        Assert.Contains(second, done);
        Assert.Contains(third, done);
    }

    [Fact]
    public void Cancelling_the_playing_item_stops_the_output()
    {
        var (worker, _, output, done, _) = Make();
        using var _w = worker;
        output.Gate.Reset();

        int seq = worker.Enqueue("long", Voice, 100, 1f);
        Assert.True(output.Started.Wait(5000));
        worker.CancelItems(new[] { seq });

        Assert.True(TestDirs.WaitFor(() => Count(done) == 1));
        Assert.True(output.StopCalls >= 1);
    }

    [Fact]
    public void SkipCurrent_stops_only_the_playing_item()
    {
        var (worker, _, output, done, _) = Make();
        using var _w = worker;
        output.Gate.Reset();

        worker.Enqueue("one", Voice, 100, 1f);
        Assert.True(output.Started.Wait(5000));
        worker.Enqueue("two", Voice, 100, 1f);
        worker.SkipCurrent();                      // FakeOutput.Stop releases the gate for good

        Assert.True(TestDirs.WaitFor(() => Count(done) == 2));
        Assert.Equal(2, output.PlayedCount);
    }

    [Fact]
    public void Next_item_is_prefetched_while_the_current_one_plays()
    {
        var (worker, engine, output, done, _) = Make();
        using var _w = worker;
        output.Gate.Reset();

        worker.Enqueue("one", Voice, 100, 1f);
        Assert.True(output.Started.Wait(5000));
        // onStarted already ran for item one with an empty queue; the second
        // item is prefetched when the first finishes and the second starts.
        worker.Enqueue("two", Voice, 100, 1f);
        worker.Enqueue("three", Voice, 100, 1f);
        output.Started.Reset();
        output.Gate.Set();                         // let "one" end; "two" plays, "three" prefetches
        Assert.True(TestDirs.WaitFor(() => Count(done) == 3));

        Assert.Equal(3, engine.SynthCalls);
        Assert.Equal(3, output.PlayedCount);
    }

    [Fact]
    public void Engine_failure_is_reported_and_the_worker_keeps_going()
    {
        var (worker, engine, output, done, failed) = Make();
        using var _w = worker;
        int calls = 0;
        engine.OnSynth = (_, _, _) =>
        {
            if (Interlocked.Increment(ref calls) == 1) throw new InvalidOperationException("boom");
            return new AudioClip(new[] { 0.1f }, 22050);
        };

        worker.Enqueue("bad", Voice, 100, 1f);
        worker.Enqueue("good", Voice, 100, 1f);

        Assert.True(TestDirs.WaitFor(() => Count(done) == 2));
        Assert.Equal("Speak failed: InvalidOperationException: boom", Assert.Single(failed));
        Assert.Equal(1, output.PlayedCount);
    }

    [Fact]
    public void Unknown_voice_kind_is_reported()
    {
        var (worker, _, _, done, failed) = Make();
        using var _w = worker;

        worker.Enqueue("x", new VoiceInfo("edge", "v", "[Edge] v"), 100, 1f);

        Assert.True(TestDirs.WaitFor(() => Count(done) == 1));
        Assert.Equal("Unknown voice kind: edge", Assert.Single(failed));
    }

    [Fact]
    public void Full_queue_drops_the_oldest_pending_item()
    {
        var (worker, _, output, done, _) = Make();
        using var _w = worker;
        int dropped = 0;
        worker.Dropped += n => Interlocked.Add(ref dropped, n);
        output.Gate.Reset();

        worker.Enqueue("playing", Voice, 100, 1f);
        Assert.True(output.Started.Wait(5000));
        // The queue holds MaxQueueSize pending items; 3 more evict the 3 oldest.
        int total = SpeakWorker.MaxQueueSize + 3;
        for (int i = 0; i < total; i++) worker.Enqueue($"m{i}", Voice, 100, 1f);

        Assert.True(TestDirs.WaitFor(() => dropped >= 1));
        output.Gate.Set();
        Assert.True(TestDirs.WaitFor(() => Count(done) == total + 1, 15_000));
        Assert.Equal(total + 1 - dropped, output.PlayedCount);
    }

    [Fact]
    public void CancelAll_drops_the_playing_and_queued_items_and_the_worker_goes_idle()
    {
        var (worker, _, output, done, _) = Make();
        using var _w = worker;
        Assert.True(worker.IsIdle);
        output.Gate.Reset();

        worker.Enqueue("one", Voice, 100, 1f);
        Assert.True(output.Started.Wait(5000));
        worker.Enqueue("two", Voice, 100, 1f);
        worker.Enqueue("three", Voice, 100, 1f);
        Assert.False(worker.IsIdle);

        worker.CancelAll();

        Assert.True(TestDirs.WaitFor(() => Count(done) == 3));
        Assert.True(TestDirs.WaitFor(() => worker.IsIdle));
        Assert.Equal(1, output.PlayedCount);       // only the interrupted first item
    }
}
