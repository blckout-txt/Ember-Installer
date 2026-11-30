using EmberInstaller.Logic;

namespace EmberInstaller.Tests;

public class TaskEngineTests
{
    private sealed class MemoryStore : ITaskStore
    {
        public readonly Dictionary<string, string> Saved = new();
        public TaskState? Load(string kind) => Saved.TryGetValue(kind, out var json) ? TaskState.Deserialize(json) : null;
        public void Save(TaskState state) => Saved[state.Kind] = state.Serialize();
        public void Clear(string kind) => Saved.Remove(kind);
    }

    private static List<string> Ran = [];

    private static TaskStep Step(string id, Action<StepContext>? body = null) =>
        new(id, "Step " + id, (ctx, _) =>
        {
            Ran.Add(id);
            body?.Invoke(ctx);
            return Task.CompletedTask;
        });

    private static TaskRunner Runner(ITaskStore store, params TaskStep[] steps) => new("setup", steps, store, _ => { });

    [Fact]
    public async Task RunsEveryStepInOrder()
    {
        Ran = [];
        var state = await Runner(new MemoryStore(), Step("a"), Step("b"), Step("c")).RunAsync();
        Assert.Equal(RunStatus.Done, state.Status);
        Assert.Equal(["a", "b", "c"], Ran);
        Assert.All(state.Steps, s => Assert.Equal(StepStatus.Done, s.Status));
    }

    [Fact]
    public async Task AFailureStopsAndARetryResumesAtTheFailedStep()
    {
        Ran = [];
        var store = new MemoryStore();
        bool fail = true;
        TaskStep[] steps = [Step("a"), Step("b", _ => { if (fail) throw new IOException("disk full"); }), Step("c")];

        var first = await Runner(store, steps).RunAsync();
        Assert.Equal(RunStatus.Failed, first.Status);
        Assert.Equal("Step b: disk full", first.Error);
        Assert.Equal(StepStatus.Failed, first.Steps[1].Status);

        fail = false;
        Ran = [];
        var second = await Runner(store, steps).RunAsync();
        Assert.Equal(RunStatus.Done, second.Status);
        Assert.Equal(["b", "c"], Ran);
    }

    [Fact]
    public async Task AStepThatWasRunningWhenTheAppDiedRunsAgain()
    {
        var store = new MemoryStore();
        // Simulate a crash: the saved state says step b was running
        var runner = Runner(store, Step("a"), Step("b"), Step("c"));
        var state = runner.LoadOrCreate();
        state.Steps[0].Status = StepStatus.Done;
        state.Steps[1].Status = StepStatus.Running;
        state.Data["apk"] = "/cache/base.apk";
        store.Save(state);
        Assert.True(runner.HasUnfinished);

        Ran = [];
        string? seen = null;
        var resumed = await Runner(store, Step("a"), Step("b", ctx => seen = ctx.Get("apk")), Step("c")).RunAsync();
        Assert.Equal(["b", "c"], Ran);
        Assert.Equal("/cache/base.apk", seen);
        Assert.Equal(RunStatus.Done, resumed.Status);
    }

    [Fact]
    public async Task DataSetByAStepIsSavedImmediately()
    {
        var store = new MemoryStore();
        await Runner(store, Step("a", ctx => ctx.Set("versionCode", "326")), Step("b", _ => throw new Exception("boom"))).RunAsync();
        Assert.Equal("326", store.Load("setup")!.Data["versionCode"]);
    }

    [Fact]
    public async Task CancellingPausesAndResumesTheSameStep()
    {
        var store = new MemoryStore();
        using var cts = new CancellationTokenSource();
        TaskStep[] steps =
        [
            Step("a"),
            new("b", "Step b", (_, token) =>
            {
                cts.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            }),
            Step("c"),
        ];
        var paused = await Runner(store, steps).RunAsync(cts.Token);
        Assert.Equal(RunStatus.Cancelled, paused.Status);
        Assert.Equal(StepStatus.Pending, paused.Steps[1].Status);
        Assert.Equal(1, paused.CurrentIndex);
    }

    [Fact]
    public async Task ADifferentStepListStartsOver()
    {
        var store = new MemoryStore();
        await Runner(store, Step("a"), Step("b", _ => throw new Exception("x"))).RunAsync();
        Ran = [];
        var state = await Runner(store, Step("a"), Step("z")).RunAsync();
        Assert.Equal(["a", "z"], Ran);
        Assert.Equal(RunStatus.Done, state.Status);
    }

    [Fact]
    public async Task SkippedStepsAreRecorded()
    {
        Ran = [];
        var state = await Runner(new MemoryStore(), Step("a"), new TaskStep("b", "Step b", (_, _) => { Ran.Add("b"); return Task.CompletedTask; }, _ => true)).RunAsync();
        Assert.Equal(["a"], Ran);
        Assert.Equal(StepStatus.Skipped, state.Steps[1].Status);
    }

    [Fact]
    public async Task AFinishedTaskStartsFreshNextTime()
    {
        var store = new MemoryStore();
        await Runner(store, Step("a")).RunAsync();
        Ran = [];
        await Runner(store, Step("a")).RunAsync();
        Assert.Equal(["a"], Ran);
    }

    [Fact]
    public void FileStoreWritesAtomicallyAndToleratesCorruption()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ember-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FileTaskStore(dir);
            var state = new TaskState { Kind = "setup", Steps = [new StepRecord { Id = "a" }] };
            store.Save(state);
            Assert.Equal("a", store.Load("setup")!.Steps[0].Id);
            File.WriteAllText(Path.Combine(dir, "setup.task.json"), "{ not json");
            Assert.Null(store.Load("setup"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
